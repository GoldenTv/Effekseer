using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Effekseer.Data;
using Effekseer.GUI;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		public sealed record MediaExportResult(string Format, string[] Outputs, int FrameCount, int Width, int Height, long TotalBytes);
		public sealed record AssetRef(string NodeId, string NodeName, string Kind, string Slot, string RelativePath,
			string AbsolutePath, bool Exists, int? Width, int? Height);
		public sealed record AssetDiagnostics(string EffectPath, AssetRef[] References, string[] NearbyFiles, string[] Warnings);

		[McpServerTool(Name = "export_media", Destructive = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Render the active effect offscreen to a PNG sprite sheet, PNG image sequence, GIF, AVI or MP4 (H264 on Windows) using the current camera and environment. Independent of viewport pane size.")]
		public Task<MediaExportResult> ExportMedia(
			[Description("Output file path (.png for spritesheet/sequence, .gif, .avi or .mp4).")] string path,
			CancellationToken cancellationToken,
			[Description("Export format: spritesheet, sequence, gif, avi or mp4.")] string format = "spritesheet",
			[Description("Frame width in [16, 4096] (default 256).")] int width = 256,
			[Description("Frame height in [16, 4096] (default 256).")] int height = 256,
			[Description("First recorded frame >= 0 (default 1).")] int startFrame = 1,
			[Description("Last recorded frame >= startFrame (default active endFrame).")] int? endFrame = null,
			[Description("Step between captured frames >= 1 (default 1).")] int frequency = 1,
			[Description("Columns per row for spritesheet >= 1 (default 4).")] int horizontalCount = 4,
			[Description("Transparency mode: None, Original, Generate or Generate2.")] string transparent = "None",
			[Description("Output resolution multiplier in [1, 4] (default 1).")] int scale = 1,
			[Description("Overwrite existing output files.")] bool overwrite = false)
		{
			return editor.InvokeAsync(() =>
			{
				var fmt = (format ?? "spritesheet").ToLowerInvariant();
				string expectedExt;
				swig.RecordingModeType mode;
				switch (fmt)
				{
					case "spritesheet": expectedExt = ".png"; mode = swig.RecordingModeType.SpriteSheet; break;
					case "sequence": expectedExt = ".png"; mode = swig.RecordingModeType.Sprite; break;
					case "gif": expectedExt = ".gif"; mode = swig.RecordingModeType.Gif; break;
					case "avi": expectedExt = ".avi"; mode = swig.RecordingModeType.Avi; break;
					case "mp4":
					case "h264":
						if (!OperatingSystem.IsWindows()) throw new McpException("mp4/h264 recording is only supported on Windows.");
						expectedExt = ".mp4"; mode = swig.RecordingModeType.H264;
						break;
					default:
						throw new McpException("format must be spritesheet, sequence, gif, avi or mp4.");
				}

				var transp = Option<swig.TransparenceType>(transparent);
				if (width < 16 || width > 4096 || height < 16 || height > 4096)
					throw new McpException("width and height must be in [16, 4096].");
				if (scale < 1 || scale > 4) throw new McpException("scale must be in [1, 4].");
				if (width * scale > 8192 || height * scale > 8192)
					throw new McpException("width*scale and height*scale must be <= 8192.");
				if (frequency < 1) throw new McpException("frequency must be >= 1.");
				if (horizontalCount < 1) throw new McpException("horizontalCount must be >= 1.");

				var end = endFrame ?? Core.EndFrame;
				if (startFrame < 0 || end < startFrame || end > 1000000 || frequency > 1000000)
					throw new McpException("Require 0 <= startFrame <= endFrame <= 1000000 and frequency <= 1000000.");
				var count = (end - startFrame) / frequency + 1;
				if (count > 600) throw new McpException("At most 600 frames can be exported in one call.");
				if (mode == swig.RecordingModeType.SpriteSheet)
				{
					long columns = horizontalCount, rows = (count + columns - 1) / columns;
					long sheetWidth = columns * width * scale, sheetHeight = rows * height * scale;
					if (sheetWidth > 16384 || sheetHeight > 16384 || sheetWidth * sheetHeight > 67108864)
						throw new McpException("Sheet exceeds 16384 per axis or 64 MiPixels. Reduce dimensions or use sequence.");
				}
				if (mode == swig.RecordingModeType.H264 && (width * scale % 2 != 0 || height * scale % 2 != 0 || frequency > 60))
					throw new McpException("H.264 requires even scaled dimensions and a frequency of 1-60.");

				var destination = ResolvePath(path, expectedExt);
				var directory = Path.GetDirectoryName(destination);
				if (!Directory.Exists(directory)) throw new McpException("Choose an existing output directory.");

				var baseName = Path.GetFileNameWithoutExtension(destination);
				var expectedFiles = new List<string>();
				if (mode == swig.RecordingModeType.Sprite)
				{
					for (int i = 0; i < count; i++)
					{
						expectedFiles.Add(Path.Combine(directory, $"{baseName}.{i}{expectedExt}"));
						if (transp == swig.TransparenceType.Generate2)
							expectedFiles.Add(Path.Combine(directory, $"{baseName}_add.{i}{expectedExt}"));
					}
				}
				else
				{
					expectedFiles.Add(destination);
					if (transp == swig.TransparenceType.Generate2)
						expectedFiles.Add(Path.Combine(directory, $"{baseName}_add{expectedExt}"));
				}

				foreach (var f in expectedFiles) CheckDestination(f, overwrite);

				// Stage every frame first. An interrupted sequence must not replace a prior export.
				var work = Path.Combine(directory, ".effekseer-media-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(work);
				bool keepBackups = false;
				try
				{
					var viewer = Manager.Viewer ?? throw new McpException("The preview viewer is not ready.");
					var prevDir = Directory.GetCurrentDirectory();
					try
					{
						Directory.SetCurrentDirectory(Application.StartDirectory);
						var recParam = new swig.RecordingParameter
						{
							RecordingMode = mode,
							Count = count,
							HorizontalCount = horizontalCount,
							Freq = frequency,
							OffsetFrame = startFrame,
							Transparence = transp,
							Scale = scale,
						};

						using var recorder = viewer.CreateOffscreenRecorder(Path.Combine(work, Path.GetFileName(destination)), recParam, width, height)
							?? throw new McpException("Failed to start media recorder.");
						try
						{
							while (!recorder.IsCompleted())
							{
								cancellationToken.ThrowIfCancellationRequested();
								recorder.Step(4);
							}
						}
						finally
						{
							recorder.End();
						}
					}
					finally
					{
						Directory.SetCurrentDirectory(prevDir);
					}
					var staged = expectedFiles.Select(f => new FileInfo(Path.Combine(work, Path.GetFileName(f)))).ToArray();
					if (staged.Any(f => !f.Exists || f.Length == 0))
						throw new McpException("Recorder produced an incomplete export. Check encoder availability and dimensions.");
					long total = staged.Sum(f => f.Length);
					cancellationToken.ThrowIfCancellationRequested();
					int published = 0;
					string Backup(int i) => Path.Combine(work, $"prior-{i}.bak");
					try
					{
						for (; published < staged.Length; published++)
						{
							var target = expectedFiles[published];
							if (overwrite && File.Exists(target)) File.Replace(staged[published].FullName, target, Backup(published));
							else File.Move(staged[published].FullName, target);
						}
					}
					catch
					{
						for (int i = published - 1; i >= 0; i--)
						{
							try
							{
								if (File.Exists(Backup(i))) File.Move(Backup(i), expectedFiles[i], true);
								else File.Delete(expectedFiles[i]);
							}
							catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { keepBackups = true; }
						}
						if (keepBackups) throw new McpException($"Could not restore every output. Recovery files are in {work}.");
						throw;
					}
					return new MediaExportResult(fmt, expectedFiles.ToArray(), count, width * scale, height * scale, total);
				}
				finally
				{
					if (!keepBackups) Directory.Delete(work, true);
				}
			}, cancellationToken, timeoutSeconds: 60);
		}

		[McpServerTool(Name = "inspect_assets", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Inspect all textures, models, curves, materials and sounds referenced by the active effect, list nearby asset files, and report health warnings (missing files, zero-size UVScroll, etc.).")]
		public Task<AssetDiagnostics> InspectAssets(CancellationToken cancellationToken)
		{
			return editor.InvokeAsync(() => ReadAssets(cancellationToken, listNearby: true), cancellationToken);
		}

		AssetDiagnostics ReadAssets(CancellationToken cancellationToken, bool listNearby, List<ValidationIssue> issues = null)
		{
			var refs = new List<AssetRef>();
			var warnings = new List<string>();
			var seenNodes = 0;
			string nodePath = null;
			void Warn(string code, string message, string id, string name)
			{
				warnings.Add(message);
				issues?.Add(new(code, message, id, nodePath, name));
			}

			void AddRef(string nodeId, string nodeName, string kind, string slot, Data.Value.Path path, bool checkImageSize = false)
			{
				if (path == null) return;
				var rel = path.RelativePath ?? string.Empty;
				var abs = path.AbsolutePath ?? string.Empty;
				if (string.IsNullOrEmpty(rel) && string.IsNullOrEmpty(abs)) return;
				bool exists = !string.IsNullOrEmpty(abs) && File.Exists(abs);
				int? w = null, h = null;
				if (exists && checkImageSize)
				{
					var ti = new Utils.TextureInformation();
					if (ti.Load(abs) && ti.Width > 0 && ti.Height > 0) { w = ti.Width; h = ti.Height; }
					else Warn("invalidTexture", $"{nodeName} ({slot}): texture could not be decoded ({abs}).", nodeId, nodeName);
				}
				else if (!exists)
				{
					Warn("missingAsset", $"{nodeName} ({slot}): missing {kind} file '{rel}'.", nodeId, nodeName);
				}
				refs.Add(new AssetRef(nodeId, nodeName, kind, slot, rel, abs, exists, w, h));
			}

			foreach (var (nodeBase, path) in Walk(Core.Root))
			{
				if (nodeBase is not Node node) continue;
				cancellationToken.ThrowIfCancellationRequested();
				nodePath = path;
				seenNodes++;
				var nid = Id(node);
				var nname = node.Name.Value;

				foreach (var tex in Textures(node))
					AddRef(nid, nname, "Texture", tex.Name, tex.Path, checkImageSize: true);

				var gpu = node.GpuParticles;
				if (gpu.Enabled.Value)
				{
					AddRef(nid, nname, "Texture", "gpu.color", gpu.RenderMaterial.ColorTexture.Path, true);
					AddRef(nid, nname, "Texture", "gpu.normal", gpu.RenderMaterial.NormalTexture.Path, true);
					if (gpu.EmitShape.Shape.Value == GpuParticlesValues.EmitShapeParams.ShapeType.Model)
						AddRef(nid, nname, "Model", "gpu.emit", gpu.EmitShape.ModelPath);
					if (gpu.RenderShape.Shape.Value == GpuParticlesValues.RenderShapeParams.ShapeType.Model)
						AddRef(nid, nname, "Model", "gpu.render", gpu.RenderShape.ModelPath);
				}

				if (node.RendererCommonValues.Material.Value == RendererCommonValues.MaterialType.File)
					AddRef(nid, nname, "Material", "material", node.RendererCommonValues.MaterialFile.Path);

				if (node.DrawingValues.Type.Value == RendererValues.ParamaterType.Model &&
					node.DrawingValues.Model.ModelReference.Value == ModelReferenceType.File)
				{
					AddRef(nid, nname, "Model", "renderer.model", node.DrawingValues.Model.Model);
					if (string.IsNullOrEmpty(node.DrawingValues.Model.Model.AbsolutePath))
						Warn("missingModel", $"{nname}: Model renderer uses ModelReference=File with no model path.", nid, nname);
				}
				else if (node.DrawingValues.Type.Value == RendererValues.ParamaterType.Model &&
					node.DrawingValues.Model.ModelReference.Value == ModelReferenceType.ProceduralModel &&
					node.DrawingValues.Model.Reference.Index < 0)
				{
					Warn("missingModel", $"{nname}: Model renderer uses ProceduralModel with no model bound.", nid, nname);
				}

				if (node.LocationValues.Type.Value == LocationValues.ParamaterType.NurbsCurve)
					AddRef(nid, nname, "Curve", "location.nurbsCurve", node.LocationValues.NurbsCurve.FilePath);

				if (node.GenerationLocationValues.Type.Value == GenerationLocationValues.ParameterType.Model &&
					node.GenerationLocationValues.Model.ModelReference.Value == ModelReferenceType.File)
					AddRef(nid, nname, "Model", "spawn.model", node.GenerationLocationValues.Model.Model);

				if (node.SoundValues.Type.Value == SoundValues.ParamaterType.Use)
					AddRef(nid, nname, "Sound", "sound", node.SoundValues.Sound.Wave);

				foreach (var uv in UvTargets(node))
				{
					if (uv.Mode.Value == RendererCommonValues.UVType.Scroll &&
						uv.Scroll.Size.X.Min == 0f && uv.Scroll.Size.X.Max == 0f &&
						uv.Scroll.Size.Y.Min == 0f && uv.Scroll.Size.Y.Max == 0f)
					{
						Warn("zeroUvScroll", $"{nname} (uv.{uv.Slot}): UVScroll has zero scrollSize [0,0]; set scrollSize to texture pixel dimensions.", nid, nname);
					}
				}
			}

			nodePath = null;
			if (seenNodes == 0) warnings.Add("Effect has no child nodes under Root.");
			AddRef(null, "Environment", "Texture", "environment.backgroundImage", Core.Environment.Background.BackgroundImage, checkImageSize: true);

			var effectPath = Core.Root.GetFullPath() ?? string.Empty;
			var nearby = new List<string>();
			if (listNearby && !string.IsNullOrEmpty(effectPath))
			{
				var dir = Path.GetDirectoryName(effectPath);
				if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
				{
					var assetExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
						{ ".png", ".dds", ".tga", ".efkmat", ".efkmodel", ".fbx", ".glb", ".gltf", ".obj", ".mqo", ".efkcurve", ".wav" };
					var options = new EnumerationOptions { RecurseSubdirectories = true,
						IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
					foreach (var f in Directory.EnumerateFiles(dir, "*", options))
					{
						cancellationToken.ThrowIfCancellationRequested();
						if (assetExts.Contains(Path.GetExtension(f)))
						{
							nearby.Add(Path.GetRelativePath(dir, f).Replace('\\', '/'));
							if (nearby.Count >= 100) break;
						}
					}
				}
			}

			return new AssetDiagnostics(effectPath, refs.ToArray(), nearby.ToArray(), warnings.ToArray());
		}
	}
}
