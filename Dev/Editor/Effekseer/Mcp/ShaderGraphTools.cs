using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		[DllImport("Viewer", CallingConvention = CallingConvention.Cdecl)]
		static extern IntPtr McpMaterialCatalog();

		[DllImport("Viewer", CallingConvention = CallingConvention.Cdecl)]
		static extern IntPtr McpMaterialBuild([MarshalAs(UnmanagedType.LPUTF8Str)] string json,
			[MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr data, out int length);

		public sealed record ShaderType(Dictionary<string, string> Inputs, Dictionary<string, string> Outputs,
			Dictionary<string, string> Parameters, string[] ParameterOrder);
		public sealed record ShaderNode(string Id, string Type, float X, float Y, Dictionary<string, JsonElement> Parameters,
			bool? Preview = null, string Summary = null, string Detail = null, float? CommentWidth = null, float? CommentHeight = null);
		public sealed record ShaderLink(string From, string Output, string To, string Input);
		public sealed record ShaderCustomData(float[] Values, string Summary, string Detail);
		public sealed record ShaderGraph(string GraphId, ShaderNode[] Nodes, ShaderLink[] Links,
			ShaderCustomData[] CustomData = null, string[] ValueTextures = null);
		public sealed record GraphCreated(ShaderGraph Graph, string[] NodeTypes, ShaderType Output);
		public sealed record ShaderEdit(ShaderNode Node, ShaderType Schema);
		readonly Dictionary<string, ShaderGraph> graphs = new();
		static readonly Lazy<Dictionary<string, ShaderType>> shaderTypes = new(() =>
			JsonSerializer.Deserialize<Dictionary<string, ShaderType>>(Marshal.PtrToStringUTF8(McpMaterialCatalog()), propertyJson));

		ShaderGraph Graph(string id) => id != null && graphs.TryGetValue(id, out var graph)
			? graph : throw new McpException("Unknown graphId. Create a graph in this server session.");

		static ShaderNode Shader(ShaderGraph graph, string id) => graph.Nodes.FirstOrDefault(n => n.Id == id)
			?? throw new McpException($"Unknown shader node '{id}'.");

		static byte[] BuildGraph(ShaderGraph graph, string path)
		{
			var error = McpMaterialBuild(JsonSerializer.Serialize(graph, propertyJson), path?.Replace('\\', '/'), out var data, out var size);
			if (error != IntPtr.Zero) throw new McpException(Marshal.PtrToStringUTF8(error));
			if (path == null) return null;
			if (size <= 0) throw new McpException("Material export produced no data.");
			var bytes = new byte[size];
			Marshal.Copy(data, bytes, 0, size);
			return bytes;
		}

		static JsonElement ShaderValue(string key, string type, JsonElement value)
		{
			McpException Invalid() => new McpException($"Invalid {type} value for {key}.");
			if (value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) throw Invalid();
			try
			{
				switch (type)
				{
					case "texture":
						var path = ResolvePath(value.Deserialize<string>(), ".png", ".dds", ".tga");
						if (!new Utils.TextureInformation().Load(path)) throw new McpException("Missing or unreadable shader texture.");
						return JsonSerializer.SerializeToElement(path.Replace('\\', '/'));
					case "string":
						string text = value.Deserialize<string>();
						if (text.Length > 1024 || text.Contains('\0')) throw Invalid();
						if (key == "Name" && !Regex.IsMatch(text, @"\A[A-Za-z_][A-Za-z0-9_]{0,62}\z"))
							throw new McpException("Use a shader identifier such as Tint or Speed1.");
						break;
					case "bool": value.Deserialize<bool>(); break;
					case "int": value.Deserialize<int>(); break;
					case "enum":
						var index = value.Deserialize<int>();
						if (index < 0 || index > (key == "Condition" ? 5 : 1)) throw Invalid();
						break;
					case "float":
						if (!float.IsFinite(value.Deserialize<float>())) throw Invalid();
						break;
					case "float2": case "float3": case "float4":
						CheckVec(value.Deserialize<float[]>(), type[^1] - '0', key);
						break;
					case "gradient":
						var gradient = value.Deserialize<GradientSpec>(propertyJson);
						if (gradient?.ColorMarkers == null || gradient.AlphaMarkers == null) throw Invalid();
						// Empty marker lists are legal in the native graph, including SampleGradient defaults.
						// Use a placeholder only when validating the other list, never in saved data.
						BuildGradientState(new GradientSpec(
							gradient.ColorMarkers.Length == 0 ? [new(0, 1, 1, 1)] : gradient.ColorMarkers,
							gradient.AlphaMarkers.Length == 0 ? [new(0, 1)] : gradient.AlphaMarkers));
						if (gradient.ColorMarkers.Length > 8 || gradient.AlphaMarkers.Length > 8)
							throw new McpException("Shader gradients allow 8 markers of each kind.");
						return JsonSerializer.SerializeToElement(gradient with
						{
							ColorMarkers = gradient.ColorMarkers.OrderBy(c => c.Position).ToArray(),
							AlphaMarkers = gradient.AlphaMarkers.OrderBy(a => a.Position).ToArray()
						}, propertyJson);
					default: throw Invalid();
				}
				return value.Clone();
			}
			catch (JsonException) { throw Invalid(); }
		}

		static ShaderEdit WithShaderValues(ShaderNode node, Dictionary<string, JsonElement> values)
		{
			var schema = shaderTypes.Value[node.Type];
			var parameters = new Dictionary<string, JsonElement>(node.Parameters);
			foreach (var (key, value) in values)
			{
				if (!schema.Parameters.TryGetValue(key, out var kind))
					throw new McpException($"{node.Type} parameters: {string.Join(", ", schema.Parameters.Keys)}.");
				parameters[key] = ShaderValue(key, kind, value);
			}
			return new ShaderEdit(node with { Parameters = parameters }, schema);
		}

		string DraftId(string resetGraphId)
		{
			if (resetGraphId != null) return Graph(resetGraphId).GraphId;
			if (graphs.Count >= 64) throw new McpException("Close a draft or reuse one with resetGraphId (64 drafts maximum).");
			return Guid.NewGuid().ToString("N");
		}

		[McpServerTool(Name = "create_material_graph", OpenWorld = false, UseStructuredContent = true)]
		[Description("Create an in-memory material graph with node 'output'. Returns graph.graphId and native node types. " +
			"Use get_core_schema(graphId) to inspect a draft. Compile before stopping the MCP server. Pass resetGraphId to replace a draft.")]
		public Task<GraphCreated> CreateMaterialGraph(CancellationToken cancellationToken, bool lit = false, string resetGraphId = null)
		{
			return editor.InvokeAsync(() =>
			{
				var id = DraftId(resetGraphId);
				var output = new ShaderNode("output", "Output", 400, 0, new() { ["ShadingModel"] = JsonSerializer.SerializeToElement(lit ? 0 : 1) });
				var graph = new ShaderGraph(id, [output], []);
				var catalog = shaderTypes.Value;
				graphs[id] = graph;
				return new GraphCreated(graph, catalog.Keys.ToArray(), catalog["Output"]);
			}, cancellationToken);
		}

		[McpServerTool(Name = "add_shader_node", OpenWorld = false, UseStructuredContent = true)]
		[Description("Add a native shader node. Example type='Constant3', nodeId='tint', parameters={'Value':[1,0.4,0.1]}. Returns pin and parameter names.")]
		public Task<ShaderEdit> AddShaderNode(string graphId, string type, CancellationToken cancellationToken, string nodeId = null,
			Dictionary<string, JsonElement> parameters = null, float? x = null, float? y = null)
		{
			return editor.InvokeAsync(() =>
			{
				var g = Graph(graphId);
				if (g.Nodes.Length >= 128 || type == null || !shaderTypes.Value.ContainsKey(type) || type == "Output")
					throw new McpException("Choose a listed non-Output type. Each graph supports 128 nodes including output.");
				var id = nodeId ?? Guid.NewGuid().ToString("N");
				if (string.IsNullOrWhiteSpace(id) || id.Length > 80 || id.Any(char.IsControl) || g.Nodes.Any(n => n.Id == id))
					throw new McpException("Use a unique, nonempty nodeId up to 80 characters.");
				int i = g.Nodes.Length - 1;
				var node = new ShaderNode(id, type, x ?? 100 - i / 4 * 270, y ?? i % 4 * 260, new());
				if (!float.IsFinite(node.X) || !float.IsFinite(node.Y)) throw new McpException("Use finite node coordinates.");
				var edit = WithShaderValues(node, parameters ?? new());
				graphs[graphId] = g with { Nodes = [.. g.Nodes, edit.Node] };
				return edit;
			}, cancellationToken);
		}

		[McpServerTool(Name = "connect_shader_nodes", OpenWorld = false, UseStructuredContent = true)]
		[Description("Connect named shader pins. Example from='tint', output='Output', to='output', input='Emissive'. Set replace=true to rewire an occupied input.")]
		public Task<ShaderLink> ConnectShaderNodes(string graphId, string from, string to, string input, CancellationToken cancellationToken,
			string output = "Output", bool replace = false)
		{
			return editor.InvokeAsync(() =>
			{
				var g = Graph(graphId);
				var src = shaderTypes.Value[Shader(g, from).Type];
				var dst = shaderTypes.Value[Shader(g, to).Type];
				if (output == null || input == null || !src.Outputs.ContainsKey(output) || !dst.Inputs.ContainsKey(input))
					throw new McpException($"Outputs: {string.Join(", ", src.Outputs.Keys)}. Inputs: {string.Join(", ", dst.Inputs.Keys)}.");
				var link = new ShaderLink(from, output, to, input);
				var other = g.Links.Where(l => l.To != to || l.Input != input).ToArray();
				if (!replace && other.Length != g.Links.Length) throw new McpException("Input already connected. Use replace=true.");
				var candidate = g with { Links = [.. other, link] };
				BuildGraph(candidate, null);
				graphs[graphId] = candidate;
				return link;
			}, cancellationToken);
		}

		[McpServerTool(Name = "set_shader_parameter", OpenWorld = false, UseStructuredContent = true)]
		[Description("Change a graph node property by native name. Use numbers, vectors, booleans, texture paths or gradient markers. Output.ShadingModel: 0 lit, 1 unlit.")]
		public Task<ShaderEdit> SetShaderParameter(string graphId, string nodeId, string parameter, JsonElement value, CancellationToken cancellationToken)
		{
			return editor.InvokeAsync(() =>
			{
				var g = Graph(graphId);
				if (string.IsNullOrEmpty(parameter)) throw new McpException("Provide a parameter name.");
				var edit = WithShaderValues(Shader(g, nodeId), new() { [parameter] = value });
				graphs[graphId] = g with { Nodes = g.Nodes.Select(n => n.Id == nodeId ? edit.Node : n).ToArray() };
				return edit;
			}, cancellationToken);
		}

		[McpServerTool(Name = "compile_material", Destructive = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Validate and save an editable .efkmat. Use copyTextures=true for a portable sibling texture folder, required for textures on another drive. Returns this folder as sidecar. Use set_material to bind the result.")]
		public Task<FileResult> CompileMaterial(string graphId, string path, CancellationToken cancellationToken, bool overwrite = false,
			bool copyTextures = false)
		{
			return editor.InvokeAsync(() =>
			{
				var graph = Graph(graphId);
				if (!graph.Links.Any(l => l.To == "output")) throw new McpException("Connect a node to output before compiling.");
				var dest = ResolvePath(path, ".efkmat");
				return SaveMaterial(graph, dest, overwrite, copyTextures, cancellationToken);
			}, cancellationToken, timeoutSeconds: 30);
		}

		static FileResult SaveMaterial(ShaderGraph graph, string dest, bool overwrite, bool copyTextures, CancellationToken token)
		{
			CheckDestination(dest, overwrite);
			var parent = Path.GetDirectoryName(dest);
			if (!Directory.Exists(parent)) throw new McpException("Choose an existing output directory.");
			var folder = Path.ChangeExtension(dest, ".textures");
			var mapped = new Dictionary<string, string>();
			var created = new List<string>();
			bool madeFolder = false;
			string MapTexture(string source, string nodeId)
			{
				if (mapped.TryGetValue(source, out var known)) return known;
				if (!new Utils.TextureInformation().Load(source))
					throw new McpException($"Missing or invalid texture on node '{nodeId}': {source}. Repair it with set_shader_parameter.");
				if (!copyTextures)
				{
					if (Path.IsPathFullyQualified(Path.GetRelativePath(parent, source)))
						throw new McpException("Use copyTextures=true or save the material on the texture drive.");
					return mapped[source] = source;
				}
				if (!Directory.Exists(folder))
				{
					Directory.CreateDirectory(folder);
					madeFolder = true;
				}
				if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
					throw new McpException("Choose a regular folder for bundled textures.");
				using var file = File.OpenRead(source);
				var hash = System.Security.Cryptography.SHA256.HashData(file);
				// The native material keys color-space metadata by path, even for identical bytes.
				var prefix = graph.ValueTextures?.Contains(source) == true ? "value-" : "color-";
				var target = Path.Combine(folder, prefix + Convert.ToHexString(hash) + Path.GetExtension(source).ToLowerInvariant());
				if (File.Exists(target))
				{
					using var existing = File.OpenRead(target);
					if (!System.Security.Cryptography.SHA256.HashData(existing).SequenceEqual(hash))
						throw new McpException("A bundled texture was modified. Choose another destination.");
				}
				else
				{
					file.Position = 0;
					using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
					created.Add(target);
					file.CopyTo(output);
				}
				return mapped[source] = target.Replace('\\', '/');
			}
			try
			{
				var nodes = graph.Nodes.Select(n =>
				{
					token.ThrowIfCancellationRequested();
					var values = new Dictionary<string, JsonElement>(n.Parameters);
					foreach (var (key, value) in n.Parameters)
						if (shaderTypes.Value[n.Type].Parameters[key] == "texture")
							values[key] = JsonSerializer.SerializeToElement(MapTexture(value.GetString(), n.Id));
					return n with { Parameters = values };
				}).ToArray();
				var export = graph with { Nodes = nodes, ValueTextures = graph.ValueTextures?.Where(mapped.ContainsKey).Select(p => mapped[p]).ToArray() };
				var result = WriteFiles(dest, overwrite, tmp =>
				{
					File.WriteAllBytes(tmp, BuildGraph(export, dest));
					if (!new Utils.MaterialInformation().Load(tmp)) throw new McpException("Material verification failed.");
					token.ThrowIfCancellationRequested();
				});
				return copyTextures && mapped.Count > 0 ? result with { Sidecar = folder } : result;
			}
			catch
			{
				foreach (var path in created) File.Delete(path);
				if (madeFolder && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
				throw;
			}
		}

		[McpServerTool(Name = "preview_material", ReadOnly = true, OpenWorld = false)]
		[Description("Render a saved .efkmat on a temporary billboard at the origin using the current camera. Returns a PNG without editing the open project.")]
		public Task<CallToolResult> PreviewMaterial(string path, CancellationToken cancellationToken, int width = 384, int height = 384, int frame = 1)
		{
			return editor.InvokeAsync(() =>
			{
				var file = ResolvePath(path, ".efkmat");
				if (frame is < 0 or > 99 || !new Utils.MaterialInformation().Load(file))
					throw new McpException("Use a readable material and frame 0-99.");
				return PngResult(CaptureOffscreenFramePng(frame, width, height, file));
			}, cancellationToken, timeoutSeconds: 30);
		}
	}
}
