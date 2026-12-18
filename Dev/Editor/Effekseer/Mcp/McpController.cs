using System;
using System.IO;
using System.Xml;
using Effekseer.GUI;

namespace Effekseer.Mcp
{
	internal static class McpController
	{
		const string ConfigFileName = "config.mcp.xml";
		static readonly object Gate = new object();
		static EditorServer server;
		static bool loaded;
		static bool dirty;

		internal static int Port { get; private set; } = EditorServer.DefaultPort;
		internal static bool AutoStart { get; private set; }
		internal static string LastError { get; private set; } = string.Empty;

		internal static void SetPort(int port)
		{
			Port = ClampPort(port);
			dirty = true;
			SaveConfig();
		}

		internal static void SetAutoStart(bool autoStart)
		{
			AutoStart = autoStart;
			dirty = true;
			SaveConfig();
		}

		internal static bool IsRunning
		{
			get
			{
				lock (Gate) return server != null;
			}
		}

		internal static int ActivePort
		{
			get
			{
				lock (Gate) return server?.Port ?? Port;
			}
		}

		internal static string EndpointUrl => $"http://127.0.0.1:{ActivePort}/mcp";

		internal static long RequestCount
		{
			get
			{
				lock (Gate) return server?.RequestCount ?? 0;
			}
		}

		internal static string LastRequestTool
		{
			get
			{
				lock (Gate) return server?.LastRequestTool ?? string.Empty;
			}
		}

		internal static string LastRequestTime
		{
			get
			{
				lock (Gate) return server?.LastRequestTime ?? string.Empty;
			}
		}

		static string ConfigPath => Path.Combine(Manager.GetEntryDirectory(), ConfigFileName);

		internal static void LoadConfig()
		{
			if (loaded) return;
			loaded = true;
			try
			{
				if (!File.Exists(ConfigPath)) return;
				var doc = new XmlDocument();
				doc.Load(ConfigPath);
				var root = doc["McpConfig"];
				if (root == null) return;
				if (int.TryParse(root["Port"]?.InnerText, out var parsedPort) && IsValidPort(parsedPort))
				{
					Port = parsedPort;
				}
				if (bool.TryParse(root["AutoStart"]?.InnerText, out var parsedAutoStart))
				{
					AutoStart = parsedAutoStart;
				}
			}
			catch
			{
				// Ignore malformed config and keep defaults.
			}
		}

		internal static void SaveConfig()
		{
			try
			{
				var doc = new XmlDocument();
				var root = doc.CreateElement("McpConfig");
				var portElem = doc.CreateElement("Port");
				portElem.InnerText = ClampPort(Port).ToString();
				var autoElem = doc.CreateElement("AutoStart");
				autoElem.InnerText = AutoStart ? "true" : "false";
				root.AppendChild(portElem);
				root.AppendChild(autoElem);
				doc.AppendChild(root);
				doc.Save(ConfigPath);
			}
			catch
			{
				// Non-fatal if entry directory is read-only.
			}
		}

		internal static bool IsValidPort(int port) => port >= 1024 && port <= 65535;
		internal static int ClampPort(int port) => Math.Clamp(port, 1024, 65535);

		internal static bool Start(int? overridePort = null)
		{
			lock (Gate)
			{
				if (server != null) return true;
				var targetPort = overridePort ?? Port;
				if (!IsValidPort(targetPort))
				{
					LastError = "Port must be between 1024 and 65535.";
					return false;
				}

				EditorServer candidate = null;
				try
				{
					candidate = new EditorServer(targetPort);
					candidate.Start();
					server = candidate;
					LastError = string.Empty;
					return true;
				}
				catch (Exception e)
				{
					LastError = e.Message;
					try
					{
						candidate?.Dispose();
					}
					catch
					{
					}
					return false;
				}
			}
		}

		internal static void Stop()
		{
			EditorServer existing;
			lock (Gate)
			{
				existing = server;
				server = null;
			}
			if (existing != null)
			{
				try
				{
					existing.Dispose();
				}
				catch (Exception e)
				{
					LastError = e.Message;
				}
			}
		}

		internal static void Update()
		{
			EditorServer active;
			lock (Gate) active = server;
			active?.Update();
		}

		internal static void Shutdown()
		{
			if (dirty) SaveConfig();
			Stop();
		}
	}
}
