using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Effekseer.Exporter;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		public sealed record FileResult(string Path, long Bytes, string Sidecar, bool IsChanged);

		static string ResolvePath(string path, params string[] extensions)
		{
			if (string.IsNullOrWhiteSpace(path)) throw new McpException("Provide a local file path.");
			if (!Path.IsPathFullyQualified(path))
			{
				var project = Core.Root.GetFullPath();
				if (string.IsNullOrEmpty(project) || Path.IsPathRooted(path))
					throw new McpException("Use an absolute path for a new effect.");
				path = Path.Combine(Path.GetDirectoryName(project), path);
			}
			path = Path.GetFullPath(path);
			if (OperatingSystem.IsWindows() && (path.StartsWith(@"\\") || path.AsSpan(2).Contains(':')))
				throw new McpException("Use a local drive and a regular file.");
			if (!extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
				throw new McpException("Expected a file ending in " + string.Join(", ", extensions));
			return path;
		}

		static void CheckDestination(string path, bool overwrite)
		{
			if (Directory.Exists(path)) throw new McpException("The destination is a directory.");
			if (File.Exists(path) && !overwrite) throw new McpException($"File exists: {path}. Choose another path or set overwrite to true.");
		}

		// Generate in the destination directory. Publish the manifest only once its buffer is in place.
		static FileResult WriteFiles(string path, bool overwrite, Action<string> generate)
		{
			var sidecar = Path.GetExtension(path).Equals(".gltf", StringComparison.OrdinalIgnoreCase)
				? Path.ChangeExtension(path, ".bin") : null;
			CheckDestination(path, overwrite);
			if (sidecar != null) CheckDestination(sidecar, overwrite);
			var directory = Path.GetDirectoryName(path);
			if (!Directory.Exists(directory)) throw new McpException("Choose an existing output directory.");
			var work = Path.Combine(directory, ".effekseer-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(work);
			try
			{
				var temporary = Path.Combine(work, Path.GetFileNameWithoutExtension(path) + Path.GetExtension(path).ToLowerInvariant());
				generate(temporary);
				var length = new FileInfo(temporary).Length;
				if (length == 0) throw new McpException("The exporter produced an empty file.");
				var previous = Path.Combine(work, "original.buffer");
				if (sidecar != null)
				{
					var buffer = Path.ChangeExtension(temporary, ".bin");
					if (overwrite && File.Exists(sidecar)) File.Replace(buffer, sidecar, previous);
					else File.Move(buffer, sidecar);
				}
				try
				{
					File.Move(temporary, path, overwrite);
				}
				catch
				{
					if (sidecar != null)
					{
						if (File.Exists(previous)) File.Move(previous, sidecar, true);
						else File.Delete(sidecar);
					}
					throw;
				}
				return new FileResult(path, length, sidecar, Core.IsChanged);
			}
			finally
			{
				Directory.Delete(work, true);
			}
		}

		[McpServerTool(Name = "save_effect", Destructive = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Save the live document as .efkefc. Omit path to save the current .efkefc in place. An explicit path is Save As and requires overwrite=true to replace an existing file. Relative paths start at the effect directory.")]
		public Task<FileResult> SaveEffect(CancellationToken cancellationToken, string path = null, bool overwrite = false)
		{
			return editor.InvokeAsync(() =>
			{
				var destination = ResolvePath(path ?? Core.Root.GetFullPath(), ".efkefc");
				FileResult result = null;
				Core.SaveTo(destination, bytes =>
				{
					result = WriteFiles(destination, path == null || overwrite, temp => File.WriteAllBytes(temp, bytes));
				});
				GUI.RecentFiles.AddRecentFile(destination);
				return result with { IsChanged = Core.IsChanged };
			}, cancellationToken);
		}

		[McpServerTool(Name = "export_effect", Destructive = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Export live edits to a runtime .efk, packaged .efkpkg, or Effekseer .glb/.gltf (.gltf also writes .bin). Explicit overwrite applies to every output. Scale applies to .efk, .glb and .gltf. The editor stays on its current document.")]
		public Task<FileResult> ExportEffect(string path, CancellationToken cancellationToken, bool overwrite = false, float? scale = null)
		{
			return editor.InvokeAsync(() =>
			{
				var destination = ResolvePath(path, ".efk", ".efkpkg", ".glb", ".gltf");
				var extension = Path.GetExtension(destination).ToLowerInvariant();
				var magnification = scale ?? Core.Option.ExternalMagnification.Value;
				if (!float.IsFinite(magnification) || magnification <= 0) throw new McpException("Scale must be positive and finite.");
				if (extension == ".efkpkg" && scale.HasValue) throw new McpException("Packages retain the project scale.");
				return WriteFiles(destination, overwrite, temporary =>
				{
					if (extension == ".efkpkg")
					{
						var package = new IO.EfkPkg();
						package.AddLiveEffect();
						package.Export(temporary);
						return;
					}

					// Relative texture and model references must resolve from the exported effect.
					var original = Core.Root.GetFullPath();
					try
					{
						Core.Root.SetFullPath(destination);
						if (extension == ".efk")
						{
							var binary = new Binary.Exporter().Export(Core.Root, magnification);
							File.WriteAllBytes(temporary, binary);
						}
						else
						{
							var options = new glTFExporterOption
							{
								UseGltf2 = true,
								Scale = magnification,
								Format = extension == ".glb" ? glTFExporterFormat.glb : glTFExporterFormat.glTF
							};
							if (!new glTFExporter().Export(temporary, options)) throw new McpException("glTF export failed.");
						}
					}
					finally
					{
						Core.Root.SetFullPath(original);
					}
				});
			}, cancellationToken);
		}
	}
}
