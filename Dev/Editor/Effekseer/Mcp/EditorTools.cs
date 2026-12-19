using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Effekseer.Command;
using Effekseer.GUI;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		readonly EditorServer editor;

		internal EditorTools(EditorServer editor)
		{
			this.editor = editor;
		}

		public sealed record Timeline(int Start, int End, float Frame, bool Playing, bool Paused, bool IsLoop);
		public sealed record History(int UndoCount, int RedoCount);
		public sealed record CameraInfo(float[] Focus, float Distance, float AngleX, float AngleY,
			string Projection, string ViewerMode, float RateOfMagnification);
		public sealed record BloomInfo(bool Enabled, float Intensity, float Threshold, float SoftKnee);
		public sealed record TonemapInfo(string Algorithm, float Exposure);
		public sealed record GridInfo(bool Shown, bool XY, bool XZ, bool YZ, int[] Color, float Length);
		public sealed record EnvironmentInfo(int[] BackgroundColor, string BackgroundImage, float[] LightDirection,
			int[] LightColor, int[] LightAmbientColor, bool GroundShown, bool GroundCollision, float GroundHeight,
			int GroundExtent, BloomInfo Bloom, TonemapInfo Tonemap, GridInfo Grid);
		public sealed record Capabilities(string Version, int Port, string FileName, bool IsChanged, string RootId,
			string SelectedId, int ViewportWidth, int ViewportHeight, Timeline Timeline, History History, string[] Tools);

		static string FileName => Path.GetFileName(Core.Root.GetFullPath()) ?? string.Empty;
		static History CurrentHistory => new History(CommandManager.UndoCount, CommandManager.RedoCount);

		static Timeline CurrentTimeline()
		{
			var viewer = Manager.Viewer;
			return new Timeline(Core.StartFrame, Core.EndFrame, viewer.Current, viewer.IsPlaying && !viewer.IsPaused, viewer.IsPaused, Core.IsLoop);
		}

		static CameraInfo CurrentCamera()
		{
			var vp = Manager.Viewer.ViewPointController;
			var focus = vp.GetFocusPosition();
			return new CameraInfo([focus.X, focus.Y, focus.Z], vp.GetDistance(), vp.GetAngleX(), vp.GetAngleY(),
				vp.GetProjectionType().ToString(), Core.Option.ViewerMode.Value.ToString(), vp.RateOfMagnification);
		}

		static EnvironmentInfo CurrentEnvironment()
		{
			var env = Core.Environment;
			var bg = env.Background;
			var light = env.Lighting;
			var ground = env.Ground;
			var post = env.PostEffect;
			var opt = Core.Option;
			return new EnvironmentInfo(
				[bg.BackgroundColor.R.Value, bg.BackgroundColor.G.Value, bg.BackgroundColor.B.Value, bg.BackgroundColor.A.Value],
				bg.BackgroundImage.RelativePath,
				[light.LightDirection.X.Value, light.LightDirection.Y.Value, light.LightDirection.Z.Value],
				[light.LightColor.R.Value, light.LightColor.G.Value, light.LightColor.B.Value, light.LightColor.A.Value],
				[light.LightAmbientColor.R.Value, light.LightAmbientColor.G.Value, light.LightAmbientColor.B.Value, light.LightAmbientColor.A.Value],
				ground.IsShown.Value, ground.IsCollisionEnabled.Value, ground.Height.Value, ground.Extent.Value,
				new BloomInfo(post.BloomSwitch.Value == Effekseer.Data.EnvironmentPostEffectValues.EffectSwitch.On,
					post.Bloom.Intensity.Value, post.Bloom.Threshold.Value, post.Bloom.SoftKnee.Value),
				new TonemapInfo(post.TonemapSelector.Value.ToString(), post.TonemapReinhard.Exposure.Value),
				new GridInfo(opt.IsGridShown.Value, opt.IsXYGridShown.Value, opt.IsXZGridShown.Value, opt.IsYZGridShown.Value,
					[opt.GridColor.R.Value, opt.GridColor.G.Value, opt.GridColor.B.Value, opt.GridColor.A.Value], opt.GridLength.Value));
		}

		static ReadOnlyMemory<byte> CaptureViewportSafe()
		{
			if (Manager.MainViewImage == null || Manager.HardwareDevice?.GraphicsDevice == null)
				throw new McpException("The preview viewport is not open.");
			return Manager.CaptureViewport();
		}

		static byte[] CaptureOffscreenFramePng(int frame, int width, int height, string materialPath = null, bool backgroundOnly = false)
		{
			if (width < 16 || width > 4096 || height < 16 || height > 4096)
				throw new McpException("width and height must be between 16 and 4096.");
			var viewer = Manager.Viewer ?? throw new McpException("The preview viewer is not ready.");
			var workDir = Path.Combine(Path.GetTempPath(), "effekseer-mcp-cap-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(workDir);
			try
			{
				var outPath = Path.Combine(workDir, "frame.png");
				var recParam = new swig.RecordingParameter
				{
					RecordingMode = swig.RecordingModeType.SpriteSheet,
					Count = 1,
					HorizontalCount = 1,
					Freq = 1,
					OffsetFrame = frame,
					Transparence = swig.TransparenceType.None,
					Scale = 1,
				};
				var prevDir = Directory.GetCurrentDirectory();
				try
				{
					Directory.SetCurrentDirectory(Application.StartDirectory);
					using var recorder = viewer.CreateOffscreenRecorder(outPath, recParam, width, height, materialPath, backgroundOnly)
						?? throw new McpException("Failed to initialize offscreen renderer.");
					try
					{
						while (!recorder.IsCompleted()) recorder.Step(1);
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
				if (!File.Exists(outPath)) throw new McpException("Offscreen capture produced no image.");
				return File.ReadAllBytes(outPath);
			}
			finally
			{
				try { Directory.Delete(workDir, true); } catch { }
			}
		}

		[McpServerTool(Name = "get_capabilities", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Discover the active effect, session node IDs, viewport size, playback, undo history and registered tools.")]
		public Task<Capabilities> GetCapabilities(McpServer server, CancellationToken cancellationToken)
		{
			var tools = server.ServerOptions.ToolCollection.Select(tool => tool.ProtocolTool.Name).Order().ToArray();
			return editor.InvokeAsync(() => new Capabilities(Core.Version, editor.Port, FileName, Core.IsChanged,
				Id(Core.Root), Core.SelectedNode == null ? null : Id(Core.SelectedNode),
				Manager.MainViewImage?.GetWidth() ?? 0, Manager.MainViewImage?.GetHeight() ?? 0,
				CurrentTimeline(), CurrentHistory, tools), cancellationToken);
		}

		[McpServerTool(Name = "get_undo_stack", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Count available undo and redo steps in the shared editor history, including manual changes.")]
		public Task<History> GetUndoStack(CancellationToken cancellationToken)
		{
			return editor.InvokeAsync(() => CurrentHistory, cancellationToken);
		}

		[McpServerTool(Name = "undo", OpenWorld = false, UseStructuredContent = true)]
		[Description("Undo one step in the shared editor history. This can include a manual edit.")]
		public Task<History> Undo(CancellationToken cancellationToken)
		{
			return editor.InvokeAsync(() =>
			{
				if (!CommandManager.Undo()) throw new McpException("No undo step available.");
				ClearDetachedSelection();
				return CurrentHistory;
			}, cancellationToken);
		}

		[McpServerTool(Name = "redo", OpenWorld = false, UseStructuredContent = true)]
		[Description("Redo one step in the shared editor history.")]
		public Task<History> Redo(CancellationToken cancellationToken)
		{
			return editor.InvokeAsync(() =>
			{
				if (!CommandManager.Redo()) throw new McpException("No redo step available.");
				ClearDetachedSelection();
				return CurrentHistory;
			}, cancellationToken);
		}

		[McpServerTool(Name = "animation_timeline", Destructive = false, OpenWorld = false, UseStructuredContent = true)]
		[Description("Control the preview timeline. action: state, play, pause, stop or seek. Seek takes an integer frame within [startFrame, endFrame] and pauses there.")]
		public Task<Timeline> TimelineAction(CancellationToken cancellationToken,
			[Description("Timeline command: state, play, pause, stop or seek.")] string action = "state",
			[Description("Integer target frame (only valid when action=seek).")] int? frame = null)
		{
			return editor.InvokeAsync(() =>
			{
				if (action != "seek" && frame.HasValue) throw new McpException("Only seek accepts a frame.");
				var viewer = Manager.Viewer;
				switch (action)
				{
					case "state":
						break;
					case "play":
						if (!viewer.IsPlaying) viewer.PlayViewer();
						else if (viewer.IsPaused) viewer.PauseAndResumeViewer();
						break;
					case "pause":
						if (viewer.IsPlaying && !viewer.IsPaused) viewer.PauseAndResumeViewer();
						break;
					case "stop":
						viewer.StopViewer();
						break;
					case "seek":
						if (!frame.HasValue || frame < Core.StartFrame || frame > Core.EndFrame)
							throw new McpException($"Frame must be between {Core.StartFrame} and {Core.EndFrame}.");
						if (!viewer.IsPlaying) viewer.PlayViewer();
						if (!viewer.IsPaused) viewer.PauseAndResumeViewer();
						viewer.Current = frame.Value;
						break;
					default:
						throw new McpException("Use state, play, pause, stop or seek.");
				}
				return CurrentTimeline();
			}, cancellationToken);
		}

		[McpServerTool(Name = "capture_screenshot", ReadOnly = true, OpenWorld = false)]
		[Description("Return a PNG of the rendered effect with its current camera. Pass width and height (e.g. 512x512) for clean offscreen rendering independent of the docked viewport size; omit both to capture the live viewport directly.")]
		public async Task<CallToolResult> CaptureScreenshot(CancellationToken cancellationToken,
			[Description("Optional offscreen render width in [16, 4096]. Must be paired with height.")] int? width = null,
			[Description("Optional offscreen render height in [16, 4096]. Must be paired with width.")] int? height = null)
		{
			if (width.HasValue != height.HasValue)
				throw new McpException("Provide both width and height, or omit both.");
			if (width.HasValue)
			{
				var bytes = await editor.InvokeAsync(() =>
				{
					var frame = Math.Clamp((int)MathF.Round(Manager.Viewer.Current), Core.StartFrame, Core.EndFrame);
					return CaptureOffscreenFramePng(frame, width.Value, height.Value);
				}, cancellationToken, timeoutSeconds: 30);
				return new CallToolResult { Content = [ImageContentBlock.FromBytes(bytes, "image/png")] };
			}
			var image = await editor.InvokeAsync(CaptureViewportSafe, cancellationToken);
			return new CallToolResult { Content = [ImageContentBlock.FromBytes(image, "image/png")] };
		}

		[McpServerTool(Name = "capture_frames", ReadOnly = true, OpenWorld = false)]
		[Description("Capture PNG screenshots at up to 16 integer frames within the playback range, restoring the previous playback state afterwards. Pass width and height (e.g. 512x512) for clean offscreen renders unaffected by docked viewport aspect ratio.")]
		public async Task<CallToolResult> CaptureFrames(
			[Description("1 to 16 integer frame numbers within [startFrame, endFrame].")] int[] frames,
			CancellationToken cancellationToken,
			[Description("Optional offscreen render width in [16, 4096]. Must be paired with height.")] int? width = null,
			[Description("Optional offscreen render height in [16, 4096]. Must be paired with width.")] int? height = null)
		{
			if (frames == null || frames.Length == 0 || frames.Length > 16)
				throw new McpException("Provide between 1 and 16 frames.");
			if (width.HasValue != height.HasValue)
				throw new McpException("Provide both width and height, or omit both.");
			if (width.HasValue && (width < 16 || width > 4096 || height < 16 || height > 4096))
				throw new McpException("width and height must be between 16 and 4096.");

			var content = new System.Collections.Generic.List<ContentBlock>(frames.Length * 2);
			void Append(int frame, ReadOnlyMemory<byte> image)
			{
				content.Add(new TextContentBlock { Text = $"frame={frame}" });
				content.Add(ImageContentBlock.FromBytes(image, "image/png"));
			}
			if (width.HasValue)
			{
				var root = await editor.InvokeAsync(() => { CheckFrames(frames); return Core.Root; }, cancellationToken);
				foreach (var frame in frames)
				{
					var bytes = await editor.InvokeAsync(() =>
					{
						if (Core.Root != root) throw new McpException("Document changed during capture.");
						return CaptureOffscreenFramePng(frame, width.Value, height.Value);
					}, cancellationToken, trackStats: false, timeoutSeconds: 30);
					Append(frame, bytes);
				}
			}
			else
			{
				var images = await SampleViewport(frames, CaptureViewportSafe, cancellationToken);
				for (int i = 0; i < frames.Length; i++) Append(frames[i], images[i]);
			}
			return new CallToolResult { Content = content };
		}

		readonly SemaphoreSlim viewportSampling = new(1, 1);

		async Task<T[]> SampleViewport<T>(int[] frames, Func<T> sample, CancellationToken token,
			[System.Runtime.CompilerServices.CallerMemberName] string caller = null)
		{
			if (!await viewportSampling.WaitAsync(0, token)) throw new McpException("Another viewport capture is in progress.");
			try
			{
				var state = await editor.InvokeAsync(() =>
				{
					CheckFrames(frames);
					return (Root: Core.Root, Before: CurrentTimeline());
				}, token, caller);
				var results = new T[frames.Length];
				bool moved = false;
				try
				{
					for (int i = 0; i < frames.Length; i++)
					{
						int frame = frames[i];
						await editor.InvokeAsync(() =>
						{
							if (Core.Root != state.Root) throw new McpException("Document changed while sampling.");
							var viewer = Manager.Viewer;
							if (!viewer.IsPlaying) viewer.PlayViewer();
							if (!viewer.IsPaused) viewer.PauseAndResumeViewer();
							moved = true;
							viewer.Current = frame;
							return true;
						}, token, trackStats: false);
						// The editor services one queued action per draw.
						results[i] = await editor.InvokeAsync(() =>
						{
							if (Core.Root != state.Root || !Manager.Viewer.IsPaused || Manager.Viewer.Current != frame)
								throw new McpException("Timeline changed while sampling.");
							return sample();
						}, token, trackStats: false);
					}
					return results;
				}
				finally
				{
					if (moved) await editor.InvokeAsync(() =>
					{
						if (Core.Root != state.Root) return false;
						var viewer = Manager.Viewer;
						var previous = state.Before;
						if (!previous.Playing && !previous.Paused) viewer.StopViewer();
						else
						{
							if (!viewer.IsPlaying) viewer.PlayViewer();
							if (!viewer.IsPaused) viewer.PauseAndResumeViewer();
							viewer.Current = Math.Clamp(previous.Frame, Core.StartFrame, Core.EndFrame);
							if (previous.Playing && viewer.IsPaused) viewer.PauseAndResumeViewer();
						}
						return true;
					}, CancellationToken.None, trackStats: false);
				}
			}
			finally { viewportSampling.Release(); }
		}

		[McpServerTool(Name = "set_timeline_range", Destructive = false, OpenWorld = false, UseStructuredContent = true)]
		[Description("Set the playback range (startFrame, endFrame) and/or loop flag for the active effect.")]
		public Task<Timeline> SetTimelineRange(CancellationToken cancellationToken,
			[Description("Start frame >= 0 (must be < endFrame).")] int? startFrame = null,
			[Description("End frame <= 1000000 (must be > startFrame).")] int? endFrame = null,
			[Description("Loop playback at endFrame.")] bool? isLoop = null)
		{
			return editor.InvokeAsync(() =>
			{
				if (!startFrame.HasValue && !endFrame.HasValue && !isLoop.HasValue)
					throw new McpException("Specify startFrame, endFrame or isLoop.");
				var start = startFrame ?? Core.StartFrame;
				var end = endFrame ?? Core.EndFrame;
				if (start < 0 || end <= start || end > 1000000)
					throw new McpException("Require 0 <= startFrame < endFrame <= 1000000.");
				// Core.StartFrame/EndFrame clamp against each other, so widen before narrowing.
				if (start > Core.EndFrame)
				{
					Core.EndFrame = end;
					Core.StartFrame = start;
				}
				else
				{
					Core.StartFrame = start;
					Core.EndFrame = end;
				}
				if (isLoop.HasValue) Core.IsLoop = isLoop.Value;
				return CurrentTimeline();
			}, cancellationToken);
		}

		[McpServerTool(Name = "get_camera", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Read the preview viewport camera focus, distance, angles, projection and viewer mode.")]
		public Task<CameraInfo> GetCamera(CancellationToken cancellationToken)
		{
			return editor.InvokeAsync(CurrentCamera, cancellationToken);
		}

		[McpServerTool(Name = "set_camera", Destructive = false, OpenWorld = false, UseStructuredContent = true)]
		[Description("Update the preview viewport camera. Focus is [x,y,z]. Angles are degrees (angleX clamped to [-90,90]). Projection: Perspective or Orthographic. ViewerMode: _3D or _2D.")]
		public Task<CameraInfo> SetCamera(CancellationToken cancellationToken,
			[Description("Camera focus point [x, y, z].")] float[] focus = null,
			[Description("Distance from focus (> 0).")] float? distance = null,
			[Description("Vertical pitch angle in degrees (clamped to [-90, 90]).")] float? angleX = null,
			[Description("Horizontal yaw angle in degrees.")] float? angleY = null,
			[Description("Projection mode: Perspective or Orthographic.")] string projection = null,
			[Description("Viewer mode: _3D or _2D.")] string viewerMode = null)
		{
			return editor.InvokeAsync(() =>
			{
				if (focus == null && !distance.HasValue && !angleX.HasValue && !angleY.HasValue && projection == null && viewerMode == null)
					throw new McpException("Specify at least one camera field.");
				if (focus != null && (focus.Length != 3 || !focus.All(float.IsFinite)))
					throw new McpException("Focus must be 3 finite numbers [x,y,z].");
				if (distance.HasValue && (!float.IsFinite(distance.Value) || distance.Value <= 0))
					throw new McpException("Distance must be positive and finite.");
				if (angleX.HasValue && !float.IsFinite(angleX.Value)) throw new McpException("angleX must be finite.");
				if (angleY.HasValue && !float.IsFinite(angleY.Value)) throw new McpException("angleY must be finite.");

				var mode = viewerMode == null ? (Effekseer.Data.OptionValues.ViewMode?)null : Option<Effekseer.Data.OptionValues.ViewMode>(viewerMode);
				var proj = projection == null ? (Effekseer.swig.ProjectionType?)null : Option<Effekseer.swig.ProjectionType>(projection);

				if (mode.HasValue) Core.Option.ViewerMode.Value = mode.Value;
				var vp = Manager.Viewer.ViewPointController;
				if (proj.HasValue) vp.SetProjectionType(proj.Value);
				if (focus != null) vp.SetFocusPosition(new Effekseer.swig.Vector3F(focus[0], focus[1], focus[2]));
				if (distance.HasValue) vp.SetDistance(distance.Value);
				if (angleX.HasValue) vp.SetAngleX(Math.Clamp(angleX.Value, -90.0f, 90.0f));
				if (angleY.HasValue) vp.SetAngleY(angleY.Value);
				return CurrentCamera();
			}, cancellationToken);
		}

		[McpServerTool(Name = "reset_camera", Destructive = false, OpenWorld = false, UseStructuredContent = true)]
		[Description("Reset the preview viewport camera to the default framing for the active 3D or 2D viewer mode.")]
		public Task<CameraInfo> ResetCamera(CancellationToken cancellationToken)
		{
			return editor.InvokeAsync(() =>
			{
				var vp = Manager.Viewer.ViewPointController;
				vp.SetFocusPosition(new Effekseer.swig.Vector3F(0, 0, 0));
				vp.SetDistance(15.0f);
				if (Core.Option.ViewerMode.Value == Effekseer.Data.OptionValues.ViewMode._2D)
				{
					vp.SetProjectionType(Effekseer.swig.ProjectionType.Orthographic);
					vp.SetAngleX(0.0f);
					vp.SetAngleY(0.0f);
				}
				else
				{
					vp.SetProjectionType(Effekseer.swig.ProjectionType.Perspective);
					vp.SetAngleX(30.0f);
					vp.SetAngleY(-30.0f);
				}
				return CurrentCamera();
			}, cancellationToken);
		}

		[McpServerTool(Name = "get_environment", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Read preview environment & viewport grid settings: background color/image, light direction/colors, ground plane, bloom, tonemap and editor guide grid.")]
		public Task<EnvironmentInfo> GetEnvironment(CancellationToken cancellationToken)
		{
			return editor.InvokeAsync(CurrentEnvironment, cancellationToken);
		}

		[McpServerTool(Name = "set_environment", Destructive = false, OpenWorld = false, UseStructuredContent = true)]
		[Description("Update preview environment and viewport guide grid settings (not part of the effect file). Colors are RGBA [r,g,b,a] 0–255. Set gridShown=false to hide white viewport grid lines.")]
		public Task<EnvironmentInfo> SetEnvironment(CancellationToken cancellationToken,
			[Description("Background RGBA [r,g,b,a] 0-255.")] int[] backgroundColor = null,
			[Description("Background image path (.png/.dds/.tga), or empty string to clear.")] string backgroundImage = null,
			[Description("Directional light vector [x,y,z] (each clamped to [-1,1]).")] float[] lightDirection = null,
			[Description("Directional light RGBA [r,g,b,a] 0-255.")] int[] lightColor = null,
			[Description("Ambient light RGBA [r,g,b,a] 0-255.")] int[] lightAmbientColor = null,
			[Description("Show checkered environment ground plane.")] bool? groundShown = null,
			[Description("Enable environment ground collision preview.")] bool? groundCollision = null,
			[Description("Ground plane Y height in [-1000, 1000].")] float? groundHeight = null,
			[Description("Ground plane half-extent in [1, 1000].")] int? groundExtent = null,
			[Description("Enable bloom post-effect.")] bool? bloomEnabled = null,
			[Description("Bloom intensity >= 0.")] float? bloomIntensity = null,
			[Description("Bloom threshold >= 0.")] float? bloomThreshold = null,
			[Description("Bloom soft knee >= 0.")] float? bloomSoftKnee = null,
			[Description("Tonemap algorithm: Off or Reinhard.")] string tonemap = null,
			[Description("Reinhard tonemap exposure > 0.")] float? tonemapExposure = null,
			[Description("Show/hide viewport guide grid & axis lines (Core.Option.IsGridShown).")] bool? gridShown = null,
			[Description("Show/hide XY viewport grid plane.")] bool? xyGridShown = null,
			[Description("Show/hide XZ viewport grid plane.")] bool? xzGridShown = null,
			[Description("Show/hide YZ viewport grid plane.")] bool? yzGridShown = null,
			[Description("Viewport grid RGBA color [r,g,b,a] 0-255.")] int[] gridColor = null,
			[Description("Viewport grid cell spacing (>= 0.1).")] float? gridLength = null)
		{
			return editor.InvokeAsync(() =>
			{
				static void CheckColor(int[] rgba, string label)
				{
					if (rgba != null && (rgba.Length != 4 || rgba.Any(v => v < 0 || v > 255)))
						throw new McpException($"{label} must be 4 integers in [0,255].");
				}
				CheckColor(backgroundColor, "backgroundColor");
				CheckColor(lightColor, "lightColor");
				CheckColor(lightAmbientColor, "lightAmbientColor");
				CheckColor(gridColor, "gridColor");
				if (lightDirection != null && (lightDirection.Length != 3 || !lightDirection.All(float.IsFinite)))
					throw new McpException("lightDirection must be 3 finite numbers.");
				if (groundHeight.HasValue && (!float.IsFinite(groundHeight.Value) || groundHeight < -1000f || groundHeight > 1000f))
					throw new McpException("groundHeight must be between -1000 and 1000.");
				if (groundExtent.HasValue && (groundExtent < 1 || groundExtent > 1000))
					throw new McpException("groundExtent must be between 1 and 1000.");
				if (bloomIntensity.HasValue && (!float.IsFinite(bloomIntensity.Value) || bloomIntensity < 0))
					throw new McpException("bloomIntensity must be nonnegative and finite.");
				if (bloomThreshold.HasValue && (!float.IsFinite(bloomThreshold.Value) || bloomThreshold < 0))
					throw new McpException("bloomThreshold must be nonnegative and finite.");
				if (bloomSoftKnee.HasValue && (!float.IsFinite(bloomSoftKnee.Value) || bloomSoftKnee < 0))
					throw new McpException("bloomSoftKnee must be nonnegative and finite.");
				if (tonemapExposure.HasValue && (!float.IsFinite(tonemapExposure.Value) || tonemapExposure <= 0))
					throw new McpException("tonemapExposure must be positive and finite.");
				if (gridLength.HasValue && (!float.IsFinite(gridLength.Value) || gridLength.Value < 0.1f))
					throw new McpException("gridLength must be finite and >= 0.1.");
				var tm = tonemap == null ? (Effekseer.Data.EnvironmentPostEffectValues.TonemapAlgorithm?)null
					: Option<Effekseer.Data.EnvironmentPostEffectValues.TonemapAlgorithm>(tonemap);

				string imagePath = null;
				if (!string.IsNullOrEmpty(backgroundImage))
				{
					imagePath = ResolvePath(backgroundImage, ".png", ".dds", ".tga");
					var image = new Utils.TextureInformation();
					if (!image.Load(imagePath) || image.Width < 1 || image.Height < 1)
						throw new McpException("The background image is missing or unreadable.");
				}
				else if (backgroundImage != null)
				{
					imagePath = string.Empty;
				}

				var env = Core.Environment;
				if (backgroundColor != null) env.Background.BackgroundColor.SetValue(backgroundColor[0], backgroundColor[1], backgroundColor[2], backgroundColor[3]);
				if (imagePath != null) env.Background.BackgroundImage.SetAbsolutePath(imagePath);
				if (lightDirection != null)
				{
					env.Lighting.LightDirection.X.SetValue(Math.Clamp(lightDirection[0], -1f, 1f));
					env.Lighting.LightDirection.Y.SetValue(Math.Clamp(lightDirection[1], -1f, 1f));
					env.Lighting.LightDirection.Z.SetValue(Math.Clamp(lightDirection[2], -1f, 1f));
				}
				if (lightColor != null) env.Lighting.LightColor.SetValue(lightColor[0], lightColor[1], lightColor[2], lightColor[3]);
				if (lightAmbientColor != null) env.Lighting.LightAmbientColor.SetValue(lightAmbientColor[0], lightAmbientColor[1], lightAmbientColor[2], lightAmbientColor[3]);
				if (groundShown.HasValue) env.Ground.IsShown.SetValue(groundShown.Value);
				if (groundCollision.HasValue) env.Ground.IsCollisionEnabled.SetValue(groundCollision.Value);
				if (groundHeight.HasValue) env.Ground.Height.SetValue(groundHeight.Value);
				if (groundExtent.HasValue) env.Ground.Extent.SetValue(groundExtent.Value);
				if (bloomEnabled.HasValue)
					env.PostEffect.BloomSwitch.SetValue(bloomEnabled.Value ? Effekseer.Data.EnvironmentPostEffectValues.EffectSwitch.On : Effekseer.Data.EnvironmentPostEffectValues.EffectSwitch.Off);
				if (bloomIntensity.HasValue) env.PostEffect.Bloom.Intensity.SetValue(bloomIntensity.Value);
				if (bloomThreshold.HasValue) env.PostEffect.Bloom.Threshold.SetValue(bloomThreshold.Value);
				if (bloomSoftKnee.HasValue) env.PostEffect.Bloom.SoftKnee.SetValue(bloomSoftKnee.Value);
				if (tm.HasValue) env.PostEffect.TonemapSelector.SetValue(tm.Value);
				if (tonemapExposure.HasValue) env.PostEffect.TonemapReinhard.Exposure.SetValue(tonemapExposure.Value);

				var opt = Core.Option;
				if (gridShown.HasValue) opt.IsGridShown.SetValue(gridShown.Value);
				if (xyGridShown.HasValue) opt.IsXYGridShown.SetValue(xyGridShown.Value);
				if (xzGridShown.HasValue) opt.IsXZGridShown.SetValue(xzGridShown.Value);
				if (yzGridShown.HasValue) opt.IsYZGridShown.SetValue(yzGridShown.Value);
				if (gridColor != null) opt.GridColor.SetValue(gridColor[0], gridColor[1], gridColor[2], gridColor[3]);
				if (gridLength.HasValue) opt.GridLength.SetValue(gridLength.Value);
				return CurrentEnvironment();
			}, cancellationToken);
		}
	}
}
