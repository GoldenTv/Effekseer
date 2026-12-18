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

		public sealed record Timeline(int Start, int End, float Frame, bool Playing, bool Paused);
		public sealed record History(int UndoCount, int RedoCount);
		public sealed record Capabilities(string Version, string FileName, bool IsChanged, string RootId,
			string SelectedId, Timeline Timeline, History History, string[] Tools);

		static string FileName => Path.GetFileName(Core.Root.GetFullPath()) ?? string.Empty;
		static History CurrentHistory => new History(CommandManager.UndoCount, CommandManager.RedoCount);

		static Timeline CurrentTimeline()
		{
			var viewer = Manager.Viewer;
			return new Timeline(Core.StartFrame, Core.EndFrame, viewer.Current, viewer.IsPlaying && !viewer.IsPaused, viewer.IsPaused);
		}

		[McpServerTool(Name = "get_capabilities", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Discover the active effect, session node IDs, playback, undo history and registered tools.")]
		public Task<Capabilities> GetCapabilities(McpServer server, CancellationToken cancellationToken)
		{
			var tools = server.ServerOptions.ToolCollection.Select(tool => tool.ProtocolTool.Name).Order().ToArray();
			return editor.InvokeAsync(() => new Capabilities(Core.Version, FileName, Core.IsChanged,
				Id(Core.Root), Core.SelectedNode == null ? null : Id(Core.SelectedNode), CurrentTimeline(), CurrentHistory, tools), cancellationToken);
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
		[Description("Control the preview. Use state, play, pause, stop or seek. Seek takes an integer frame within the playback range and pauses there.")]
		public Task<Timeline> TimelineAction(CancellationToken cancellationToken, string action = "state", int? frame = null)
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
		[Description("Return a PNG of the rendered effect viewport with its current camera. Seek first to capture a specific frame.")]
		public async Task<CallToolResult> CaptureScreenshot(CancellationToken cancellationToken)
		{
			var image = await editor.InvokeAsync(Manager.CaptureViewport, cancellationToken);
			return new CallToolResult { Content = [ImageContentBlock.FromBytes(image, "image/png")] };
		}
	}
}
