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
		public sealed record ImportResult(string ExtractDirectory, string[] Effects, string[] Resources, string OpenedEffect, bool IsChanged);

		static void EnsureCanReplaceDocument(bool discardChanges)
		{
			if (Core.IsChanged && !discardChanges)
				throw new McpException("The current effect has unsaved changes. Save first or set discardChanges to true.");
		}

		static string SafeCombineUnder(string rootDir, string relativePath)
		{
			var normalized = (relativePath ?? string.Empty).Replace('\\', '/');
			if (string.IsNullOrWhiteSpace(normalized) || Path.IsPathRooted(relativePath) || Path.IsPathRooted(normalized) ||
				normalized.Split('/').Any(part => part == ".." || part.Length == 0 || part.Contains(':')))
				throw new McpException($"Package contains unsafe path: {relativePath}");
			var fullRoot = Path.GetFullPath(rootDir);
			var rootPrefix = fullRoot.EndsWith(Path.DirectorySeparatorChar) ? fullRoot : fullRoot + Path.DirectorySeparatorChar;
			var destination = Path.GetFullPath(Path.Combine(fullRoot, normalized.Replace('/', Path.DirectorySeparatorChar)));
			if (!destination.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
				throw new McpException($"Package path escapes extract directory: {relativePath}");
			return destination;
		}

		[McpServerTool(Name = "new_effect", Destructive = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Create a new blank effect in the editor. Fails if the active effect has unsaved changes unless discardChanges is true.")]
		public Task<EffectSnapshot> NewEffect(CancellationToken cancellationToken, bool discardChanges = false)
		{
			return editor.InvokeAsync(() =>
			{
				EnsureCanReplaceDocument(discardChanges);
				Core.New();
				return new EffectSnapshot(FileName, Core.IsChanged,
					Walk(Core.Root).Select(entry => Describe(entry.Node, entry.Path)).ToList());
			}, cancellationToken);
		}

		[McpServerTool(Name = "open_effect", Destructive = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Open an existing .efkefc or .efkproj file in the editor. Returns curveWarnings for active empty or invalid F-curves. Use validate_effect for a full audit. Unsaved changes require discardChanges=true.")]
		public Task<EffectSnapshot> OpenEffect(string path, CancellationToken cancellationToken, bool discardChanges = false)
		{
			return editor.InvokeAsync(() =>
			{
				EnsureCanReplaceDocument(discardChanges);
				var target = ResolvePath(path, ".efkefc", ".efkproj");
				if (!File.Exists(target)) throw new McpException($"File not found: {target}");
				// Probe before Core.LoadFrom so an unreadable file never clears live caches or dynamic equations.
				if (Core.LoadFromFile(target) == null) throw new McpException($"Could not read effect file: {target}");
				if (!Core.LoadFrom(target)) throw new McpException($"Failed to load effect file: {target}");
				GUI.RecentFiles.AddRecentFile(target);
				return new EffectSnapshot(FileName, Core.IsChanged,
					Walk(Core.Root).Select(entry => Describe(entry.Node, entry.Path)).ToList(),
					InspectDocumentCurves().ToArray());
			}, cancellationToken);
		}

		[McpServerTool(Name = "import_package", Destructive = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Import an .efkpkg into extractDirectory. Validates every contained path and refuses to overwrite existing files unless overwrite is true. Optionally opens one extracted effect (by index or relative path).")]
		public Task<ImportResult> ImportPackage(string path, string extractDirectory, CancellationToken cancellationToken,
			bool overwrite = false, string openEffect = null, bool discardChanges = false)
		{
			return editor.InvokeAsync(() =>
			{
				var packagePath = ResolvePath(path, ".efkpkg");
				if (!File.Exists(packagePath)) throw new McpException($"File not found: {packagePath}");
				if (string.IsNullOrWhiteSpace(extractDirectory) || !Path.IsPathFullyQualified(extractDirectory))
					throw new McpException("Provide an absolute local extractDirectory.");
				var destinationDir = Path.GetFullPath(extractDirectory);
				if (OperatingSystem.IsWindows() && (destinationDir.StartsWith(@"\\") || destinationDir.AsSpan(2).Contains(':')))
					throw new McpException("Use a local drive for extractDirectory.");
				if (File.Exists(destinationDir)) throw new McpException("extractDirectory points to an existing file.");

				var package = new IO.EfkPkg();
				if (!package.Import(packagePath)) throw new McpException($"Invalid or unreadable .efkpkg: {packagePath}");

				var effectPaths = package.EffectFiles.Select(f => (File: f, Path: SafeCombineUnder(destinationDir, f.RelativePath))).ToArray();
				var resourcePaths = package.ResourceFiles.Select(f => (File: f, Path: SafeCombineUnder(destinationDir, f.RelativePath))).ToArray();
				foreach (var item in effectPaths.Concat(resourcePaths)) CheckDestination(item.Path, overwrite);

				string toOpen = null;
				if (openEffect != null)
				{
					EnsureCanReplaceDocument(discardChanges);
					if (effectPaths.Length == 0)
						throw new McpException("Package contains no effect files to open.");
					if (int.TryParse(openEffect, out var index))
					{
						if (index < 0 || index >= effectPaths.Length)
							throw new McpException($"openEffect index must be between 0 and {effectPaths.Length - 1}.");
						toOpen = effectPaths[index].Path;
					}
					else
					{
						var match = effectPaths.FirstOrDefault(e =>
							e.File.RelativePath.Replace('\\', '/').Equals(openEffect.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase) ||
							Path.GetFileName(e.Path).Equals(openEffect, StringComparison.OrdinalIgnoreCase));
						if (match.Path == null) throw new McpException($"Effect '{openEffect}' not found in package.");
						toOpen = match.Path;
					}
				}

				Directory.CreateDirectory(destinationDir);
				if (!package.ExtractFiles(destinationDir))
					throw new McpException("Failed to extract package files.");

				string opened = null;
				if (toOpen != null)
				{
					if (!Core.LoadFrom(toOpen)) throw new McpException($"Extracted package but failed to open {toOpen}.");
					GUI.RecentFiles.AddRecentFile(toOpen);
					opened = toOpen;
				}

				return new ImportResult(destinationDir,
					effectPaths.Select(e => e.Path).ToArray(),
					resourcePaths.Select(r => r.Path).ToArray(),
					opened, Core.IsChanged);
			}, cancellationToken);
		}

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
				if (!File.Exists(temporary)) throw new McpException("The exporter did not produce an output file.");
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
