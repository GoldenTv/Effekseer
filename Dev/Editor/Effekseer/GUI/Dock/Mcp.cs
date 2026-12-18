using System;
using Effekseer.Mcp;

namespace Effekseer.GUI.Dock
{
	class Mcp : DockPanel
	{
		string copiedNotice = string.Empty;
		DateTime copiedAt;

		public Mcp()
		{
			Label = Icons.PanelNetwork + "MCP Server###McpServer";
			TabToolTip = "MCP Server";
		}

		protected override void UpdateInternal()
		{
			var gui = Manager.NativeManager;
			var running = McpController.IsRunning;

			if (running)
			{
				gui.PushStyleColor(swig.ImGuiColFlags.Text, 0xff66dd66);
				gui.Text("Status: Running");
				gui.PopStyleColor();
			}
			else if (!string.IsNullOrEmpty(McpController.LastError))
			{
				gui.PushStyleColor(swig.ImGuiColFlags.Text, 0xff6666ff);
				gui.Text("Status: Error");
				gui.PopStyleColor();
			}
			else
			{
				gui.PushStyleColor(swig.ImGuiColFlags.Text, 0xffaaaaaa);
				gui.Text("Status: Stopped");
				gui.PopStyleColor();
			}

			gui.Separator();

			gui.BeginDisabled(running);
			var port = new int[] { McpController.Port };
			gui.PushItemWidth(140 * Manager.DpiScale);
			if (gui.InputInt("Port###mcpPort", port))
			{
				McpController.SetPort(port[0]);
			}
			gui.PopItemWidth();
			gui.EndDisabled();

			var autoStart = new bool[] { McpController.AutoStart };
			if (gui.Checkbox("Auto-start MCP###mcpAutoStart", autoStart))
			{
				McpController.SetAutoStart(autoStart[0]);
			}

			var url = McpController.EndpointUrl;
			gui.Text("Endpoint");
			gui.PushItemWidth(-1);
			gui.InputText("###mcpEndpoint", url, swig.InputTextFlags.ReadOnly);
			gui.PopItemWidth();

			if (running)
			{
				if (gui.Button("Stop###mcpToggle"))
				{
					McpController.Stop();
				}
			}
			else
			{
				if (gui.Button("Start###mcpToggle"))
				{
					McpController.Start();
				}
			}

			gui.SameLine();

			if (gui.Button("Copy URL###mcpCopy"))
			{
				gui.SetClipboardText(url);
				copiedNotice = "Copied!";
				copiedAt = DateTime.UtcNow;
			}

			if (!string.IsNullOrEmpty(copiedNotice))
			{
				if ((DateTime.UtcNow - copiedAt).TotalSeconds < 2.0)
				{
					gui.SameLine();
					gui.Text(copiedNotice);
				}
				else
				{
					copiedNotice = string.Empty;
				}
			}

			if (!string.IsNullOrEmpty(McpController.LastError))
			{
				gui.Separator();
				gui.PushStyleColor(swig.ImGuiColFlags.Text, 0xff6666ff);
				gui.TextWrapped(McpController.LastError);
				gui.PopStyleColor();
			}

			gui.Separator();
			gui.Text($"Tools: {EditorServer.RegisteredToolCount}   Requests: {McpController.RequestCount}");

			var lastTool = McpController.LastRequestTool;
			if (!string.IsNullOrEmpty(lastTool))
			{
				gui.Text($"Last: {lastTool} ({McpController.LastRequestTime})");
			}
		}
	}
}
