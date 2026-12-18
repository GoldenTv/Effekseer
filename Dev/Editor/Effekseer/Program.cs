using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using EfkN = Effekseer.swig.EffekseerNative;

namespace Effekseer
{
	class Program
	{
		[STAThread]
		[HandleProcessCorruptedStateExceptions]
		static int Main(string[] args)
		{
			// HACK code for mac
			// To load libMonoPosix at first
			try
			{
				var dummy = Effekseer.Utils.Zlib.Decompress(new byte[] { 1, 2, 3, 4 });
			}
			catch (Exception e)
			{
				App.ExportError(e);
				return 1;
			}

			bool gui = true;
			bool enableMcp = false;
			int mcpPort = Mcp.EditorServer.DefaultPort;
			string input = string.Empty;
			string output = string.Empty;
			string format = "efk";
			string export = string.Empty;
			float magnification = 0.0f;
			bool materialCache = false;

			for (int i = 0; i < args.Length; i++)
			{
				if (args[i] == "-cui")
				{
					gui = false;
				}
				else if (args[i] == "--mcp")
				{
					enableMcp = true;
				}
				else if (args[i] == "--mcp-port")
				{
					i++;
					if (i >= args.Length || !int.TryParse(args[i], out mcpPort) || mcpPort < 1024 || mcpPort > 65535)
					{
						throw new ArgumentException("--mcp-port requires an integer between 1024 and 65535.");
					}
					enableMcp = true;
				}
				else if (args[i] == "-in")
				{
					i++;
					if (i < args.Length)
					{
						input = args[i];
					}
				}
				else if (args[i] == "-o")
				{
					i++;
					if (i < args.Length)
					{
						output = args[i];
					}
				}
				else if (args[i] == "-f")
				{
					i++;
					if (i < args.Length)
					{
						format = args[i];
					}
				}
				else if (args[i] == "-e")
				{
					i++;
					if (i < args.Length)
					{
						export = args[i];
					}
				}
				else if (args[i] == "-m")
				{
					i++;
					if (i < args.Length)
					{
						float.TryParse(args[i], out magnification);
					}
				}
				else if (args[i] == "--materialcache")
				{
					materialCache = true;
				}
				else
				{
					input = args[i];
				}
			}

			if (System.Diagnostics.Debugger.IsAttached)
			{
				return Exec(gui, enableMcp, mcpPort, input, output, export, format, magnification, materialCache);
			}
			else
			{
				try
				{
					return Exec(gui, enableMcp, mcpPort, input, output, export, format, magnification, materialCache);
				}
				catch (Exception e)
				{
					App.ExportError(e);
				}
			}

			return 1;
		}

		static int Exec(bool gui, bool enableMcp, int mcpPort, string input, string output, string export, string format, float magnification, bool materialCache)
		{
			var app = new App();
			if (!app.Initialize(gui))
			{
				return 1;
			}

			try
			{
				if (input != string.Empty)
				{
					Core.LoadFrom(input);
				}

				if (output != string.Empty)
				{
					Core.SaveTo(output);
				}

				if (export != string.Empty)
				{
					if (magnification == 0.0f)
					{
						magnification = Core.Option.Magnification;
					}

					if (format == "gltf")
					{
						var option = new Effekseer.Exporter.glTFExporterOption();
						option.Scale = magnification;
						var exporter = new Effekseer.Exporter.glTFExporter();
						exporter.Export(export, option);
					}
					else if (format == "glb")
					{
						var option = new Effekseer.Exporter.glTFExporterOption();
						option.Scale = magnification;
						option.Format = Exporter.glTFExporterFormat.glb;
						var exporter = new Effekseer.Exporter.glTFExporter();
						exporter.Export(export, option);
					}
					else
					{
						var binaryExporter = new Binary.Exporter();
						var binary = binaryExporter.Export(Core.Root, magnification);
						System.IO.File.WriteAllBytes(export, binary);
					}
				}
			}
			catch (Exception e)
			{
				System.Console.Error.WriteLine(e.Message);
			}

			try
			{
				if (materialCache)
				{
					if (!IO.MaterialCacheGenerator.GenerateMaterialCaches())
					{
						Core.Dispose();
						return 1;
					}
				}
			}
			catch (Exception e)
			{
				System.Console.Error.WriteLine(e.Message);
			}

			if (gui)
			{
				try
				{
					if (enableMcp)
					{
						if (!Mcp.McpController.Start(mcpPort))
						{
							swig.GUIManager.show(Mcp.McpController.LastError, "MCP startup failed", swig.DialogStyle.Warning, swig.DialogButtons.OK);
						}
					}
					else if (Mcp.McpController.AutoStart)
					{
						Mcp.McpController.Start();
					}

					app.Run();
				}
				finally
				{
					Mcp.McpController.Shutdown();
				}
			}

			Core.Dispose();

			return 0;
		}
	}
}