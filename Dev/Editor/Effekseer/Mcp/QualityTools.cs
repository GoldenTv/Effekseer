using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		public sealed record FrameBounds(int X, int Y, int Width, int Height);
		public sealed record FrameMeasurement(int Frame, int VisiblePixels, float Coverage, FrameBounds Bounds,
			int EdgePixels, float WhiteFraction, float MeanLuma, float? Motion, float? ReferenceError, string[] Warnings);
		public sealed record FrameReport(int Width, int Height, FrameMeasurement[] Frames, bool Passed);

		static FrameMeasurement Measure(int frame, Pixels image, Pixels background, Pixels previous, Pixels reference,
			int threshold, float minCoverage, float maxWhiteFraction, float tolerance)
		{
			var (width, height, rgb) = image;
			if (reference != null && (reference.Width != width || reference.Height != height))
				throw new McpException($"Reference for frame {frame} must be {width}x{height}.");
			int left = width, top = height, right = -1, bottom = -1, visible = 0, edges = 0, white = 0;
			long movement = 0, difference = 0;
			double luma = 0;
			for (int i = 0; i < rgb.Length; i += 4)
			{
				int contrast = 0;
				for (int j = i; j < i + 3; j++)
				{
					contrast = Math.Max(contrast, Math.Abs(rgb[j] - background.Data[j]));
					if (previous != null) movement += Math.Abs(rgb[j] - previous.Data[j]);
					if (reference != null) difference += Math.Abs(rgb[j] - reference.Data[j]);
				}
				if (contrast < threshold) continue;
				int x = (i / 4) % width, y = (i / 4) / width;
				visible++;
				left = Math.Min(left, x);
				top = Math.Min(top, y);
				right = Math.Max(right, x);
				bottom = Math.Max(bottom, y);
				if (x == 0 || y == 0 || x == width - 1 || y == height - 1) edges++;
				if (rgb[i] >= 250 && rgb[i + 1] >= 250 && rgb[i + 2] >= 250) white++;
				luma += 0.2126 * rgb[i] + 0.7152 * rgb[i + 1] + 0.0722 * rgb[i + 2];
			}
			var bounds = visible == 0 ? null : new FrameBounds(left, top, right - left + 1, bottom - top + 1);
			float total = width * height, normalizer = total * 3 * 255;
			float coverage = visible / total, whiteFraction = white / (float)Math.Max(visible, 1);
			var warnings = new List<string>();
			if (visible == 0) warnings.Add("empty");
			else if (coverage < minCoverage) warnings.Add("lowCoverage");
			if (edges > 0) warnings.Add("touchesEdge");
			if (whiteFraction > maxWhiteFraction) warnings.Add("whiteHighlights");
			if (reference != null && difference / normalizer > tolerance) warnings.Add("referenceMismatch");
			return new(frame, visible, coverage, bounds, edges, whiteFraction, (float)(luma / (255 * Math.Max(visible, 1))),
				previous == null ? null : movement / normalizer, reference == null ? null : difference / normalizer, warnings.ToArray());
		}

		[McpServerTool(Name = "analyze_frames", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Measure 1-16 offscreen frames against a detached background render. Reports bounds, edge contact, visible area, white highlights and motion. Optional references: one same-size PNG per frame. Motion and referenceError are mean absolute RGB differences in [0,1]. Passed means no heuristic warnings. No playback changes.")]
		public async Task<FrameReport> AnalyzeFrames(int[] frames, CancellationToken cancellationToken, int width = 256, int height = 256,
			int threshold = 8, float minCoverage = 0.001f, float maxWhiteFraction = 0.9f, string[] references = null, float tolerance = 0)
		{
			if (width is < 16 or > 2048 || height is < 16 or > 2048 || threshold is < 1 or > 255
				|| !(minCoverage >= 0 && minCoverage <= 1 && maxWhiteFraction >= 0 && maxWhiteFraction <= 1 && tolerance >= 0 && tolerance <= 1))
				throw new McpException("Use dimensions 16-2048, threshold 1-255 and fractions in [0,1].");
			var scene = await editor.InvokeAsync(() =>
			{
				CheckFrames(frames);
				if (references != null && frames.Length != references.Length) throw new McpException("Supply one reference PNG per frame.");
				var paths = references?.Select(p => ResolvePath(p, ".png")).ToArray();
				return (Root: Core.Root, Paths: paths, Background: CaptureOffscreenFramePng(0, width, height, backgroundOnly: true));
			}, cancellationToken, timeoutSeconds: 30);
			var background = DecodePng(scene.Background);
			Pixels previous = null;
			var report = new List<FrameMeasurement>();
			for (int i = 0; i < frames.Length; i++)
			{
				cancellationToken.ThrowIfCancellationRequested();
				var reference = scene.Paths == null ? null : ReadPng(scene.Paths[i]);
				var frame = frames[i];
				var png = await editor.InvokeAsync(() =>
				{
					if (Core.Root != scene.Root) throw new McpException("Document changed during analysis.");
					return CaptureOffscreenFramePng(frame, width, height);
				}, cancellationToken, trackStats: false, timeoutSeconds: 30);
				var image = DecodePng(png);
				report.Add(Measure(frame, image, background, previous, reference, threshold, minCoverage, maxWhiteFraction, tolerance));
				previous = image;
			}
			return new(width, height, report.ToArray(), report.All(r => r.Warnings.Length == 0));
		}

		static void CheckFrames(int[] frames)
		{
			if (frames == null || frames.Length is < 1 or > 16) throw new McpException("Provide 1-16 frames.");
			foreach (int frame in frames)
				if (frame < Core.StartFrame || frame > Core.EndFrame)
					throw new McpException($"Frame {frame} must be between {Core.StartFrame} and {Core.EndFrame}.");
		}

		public sealed record ProfileReport(PerformanceStats[] Samples, int PeakInstances, int PeakDrawCalls, int PeakVertices,
			int PeakCpuMicroseconds, int? PeakGpuMicroseconds, string[] Exceeded, bool Passed);

		[McpServerTool(Name = "profile_effect", OpenWorld = false, UseStructuredContent = true)]
		[Description("Seek 1-16 timeline frames and measure live viewport counters after each draw, restoring playback afterwards. Optional inclusive budgets are compared to peak values. Timings are samples, not benchmarks. Missing GPU time fails a requested GPU budget.")]
		public async Task<ProfileReport> ProfileEffect(int[] frames, CancellationToken cancellationToken, int? maxInstances = null,
			int? maxDrawCalls = null, int? maxVertices = null, int? maxCpuMicroseconds = null, int? maxGpuMicroseconds = null)
		{
			if (maxInstances < 0 || maxDrawCalls < 0 || maxVertices < 0 || maxCpuMicroseconds < 0 || maxGpuMicroseconds < 0)
				throw new McpException("Use nonnegative budgets.");
			var samples = await SampleViewport(frames, ReadPerformance, cancellationToken);
			var exceeded = new List<string>();
			int instances = samples.Max(s => s.Instances), draws = samples.Max(s => s.DrawCalls), vertices = samples.Max(s => s.Vertices);
			int cpu = samples.Max(s => s.CpuMicroseconds);
			int? gpu = samples.Max(s => s.GpuMicroseconds);
			if (instances > maxInstances) exceeded.Add("instances");
			if (draws > maxDrawCalls) exceeded.Add("drawCalls");
			if (vertices > maxVertices) exceeded.Add("vertices");
			if (cpu > maxCpuMicroseconds) exceeded.Add("cpuMicroseconds");
			if (gpu > maxGpuMicroseconds) exceeded.Add("gpuMicroseconds");
			if (maxGpuMicroseconds != null && samples.Any(s => s.GpuMicroseconds == null)) exceeded.Add("gpuUnavailable");
			return new(samples, instances, draws, vertices, cpu, gpu, exceeded.ToArray(), exceeded.Count == 0);
		}
	}
}
