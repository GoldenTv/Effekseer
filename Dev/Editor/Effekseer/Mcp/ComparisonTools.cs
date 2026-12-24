using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Effekseer.GUI;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		public sealed record RenderCost(int Instances, int DrawCalls, int Vertices, int CpuMicroseconds, int? GpuMicroseconds);
		public sealed record ComparedFrame(int Frame, float MeanRgbError, int ChangedPixels, RenderCost Baseline, RenderCost Candidate, RenderCost Delta);
		public sealed record ComparisonReport(string BaselinePath, string CandidatePath, int Width, int Height, int Seed,
			ComparedFrame[] Frames, float MaxMeanRgbError, bool WithinTolerance, string OutputPath);

		static RenderCost Cost(Viewer.PreviewFrame f) => new(f.Instances, f.DrawCalls, f.Vertices, f.CpuMicroseconds, f.GpuMicroseconds);

		static ComparedFrame CompareFrame(int index, int frame, Viewer.PreviewFrame a, Viewer.PreviewFrame b, Pixels sheet)
		{
			var left = DecodePng(a.Png);
			var right = DecodePng(b.Png);
			int changed = 0;
			long sum = 0;
			for (int y = 0; y < left.Height; y++)
			{
				int stride = left.Width * 4;
				int row = (index * left.Height + y) * stride * 3;
				if (sheet != null)
				{
					Buffer.BlockCopy(left.Data, y * stride, sheet.Data, row, stride);
					Buffer.BlockCopy(right.Data, y * stride, sheet.Data, row + stride, stride);
				}
				for (int x = 0; x < stride; x += 4)
				{
					int pixel = y * stride + x;
					int dst = row + 2 * stride + x;
					int error = 0;
					for (int c = 0; c < 3; c++)
					{
						int diff = Math.Abs(left.Data[pixel + c] - right.Data[pixel + c]);
						error += diff;
						if (sheet != null) sheet.Data[dst + c] = (byte)diff;
					}
					if (sheet != null) sheet.Data[dst + 3] = 255;
					if (error != 0) changed++;
					sum += error;
				}
			}
			var delta = new RenderCost(b.Instances - a.Instances, b.DrawCalls - a.DrawCalls, b.Vertices - a.Vertices,
				b.CpuMicroseconds - a.CpuMicroseconds, b.GpuMicroseconds - a.GpuMicroseconds);
			return new(frame, sum / (left.Width * left.Height * 3f * 255f), changed, Cost(a), Cost(b), delta);
		}

		static string ComparisonSource(string path)
		{
			var resolved = ResolvePath(path, ".efkefc", ".efkproj");
			var file = new FileInfo(resolved);
			if (!file.Exists || file.Length is <= 0 or > 67108864)
				throw new McpException("Choose a nonempty .efkproj or .efkefc up to 64 MiB.");
			return resolved;
		}

		static byte[] ExportComparison(string path, float scale)
		{
			try { return Core.ExportDetached(path, scale); }
			catch (Exception e) { throw new McpException($"Cannot load {Path.GetFileName(path)} for comparison: {e.Message}"); }
		}

		[McpServerTool(Name = "compare_effects", Destructive = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Compare two .efkefc/.efkproj versions, or omit candidatePath to compare with the live effect including unsaved edits. " +
			"Render 1-16 matched frames offscreen with shared camera, environment, default behavior and seed. Returns mean absolute RGB error [0,1], changed pixel count and performance deltas (candidate minus baseline). " +
			"Optional outputPath writes a PNG with baseline, candidate and absolute difference columns. Does not open documents or change playback.")]
		public async Task<ComparisonReport> CompareEffects(string baselinePath, int[] frames, CancellationToken cancellationToken,
			string candidatePath = null, int width = 256, int height = 256, int seed = 1, float tolerance = 0,
			string outputPath = null, bool overwrite = false)
		{
			if (frames == null || frames.Length is < 1 or > 16 || frames.Any(f => f < 0 || f > 10000) || frames.Sum() > 32000)
				throw new McpException("Use 1-16 frames in [0,10000] with a sum up to 32000.");
			if (width is < 16 or > 2048 || height is < 16 or > 2048 || !(tolerance >= 0 && tolerance <= 1))
				throw new McpException("Use dimensions 16-2048 and tolerance in [0,1].");
			if (outputPath != null && (width * 3 > 4096 || height * frames.Length > 4096))
				throw new McpException("PNG sheet exceeds 4096 pixels per axis. Reduce dimensions or frame count.");
			var input = await editor.InvokeAsync(() =>
			{
				string baseline = ComparisonSource(baselinePath);
				string candidate = candidatePath == null ? null : ComparisonSource(candidatePath);
				string output = outputPath == null ? null : ResolvePath(outputPath, ".png");
				if (output != null) CheckDestination(output, overwrite);
				float scale = Core.Option.Magnification;
				var live = candidate == null ? new Binary.Exporter().Export(Core.Root, scale) : null;
				return (Baseline: baseline, Candidate: candidate, Output: output, Scale: scale, Live: live, Path: Core.Root.GetFullPath());
			}, cancellationToken, timeoutSeconds: 30);

			var a = ExportComparison(input.Baseline, input.Scale);
			cancellationToken.ThrowIfCancellationRequested();
			var b = input.Live ?? ExportComparison(input.Candidate, input.Scale);
			var sheet = input.Output == null ? null : new Pixels(width * 3, height * frames.Length, new byte[width * height * frames.Length * 12]);
			var results = new List<ComparedFrame>();
			foreach (var frame in frames)
			{
				var pair = await editor.InvokeAsync(() =>
				{
					var viewer = Manager.Viewer ?? throw new McpException("The preview viewer is not ready.");
					var left = viewer.RenderPreview(a, input.Baseline, width, height, frame, seed);
					cancellationToken.ThrowIfCancellationRequested();
					var right = viewer.RenderPreview(b, input.Candidate ?? input.Path ?? string.Empty, width, height, frame, seed);
					return (left, right);
				}, cancellationToken, trackStats: false, timeoutSeconds: 30);
				results.Add(CompareFrame(results.Count, frame, pair.left, pair.right, sheet));
			}
			if (sheet != null)
			{
				var bytes = sheet.Png();
				await editor.InvokeAsync(() => WriteFiles(input.Output, overwrite, temp => File.WriteAllBytes(temp, bytes)),
					cancellationToken, trackStats: false);
			}
			float max = results.Max(row => row.MeanRgbError);
			return new(input.Baseline, input.Candidate, width, height, seed, results.ToArray(), max, max <= tolerance, input.Output);
		}
	}
}
