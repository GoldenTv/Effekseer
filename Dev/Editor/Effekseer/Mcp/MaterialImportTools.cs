using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		// Parse only the editable DATA chunk. Never pass an unchecked file to the native compiler.
		static JsonElement ReadGraphData(string path)
		{
			using var stream = File.OpenRead(path);
			using var reader = new BinaryReader(stream);
			if (stream.Length is < 24 or > 16777216 || !reader.ReadBytes(4).AsSpan().SequenceEqual("EFKM"u8)
				|| reader.ReadInt32() is < 0 or > (int)Utils.MaterialVersion.Version18)
				throw new McpException("Expected an Effekseer material up to version 1.80 and 16 MiB.");
			stream.Position = 16;
			JsonElement data = default;
			while (stream.Position < stream.Length)
			{
				if (stream.Length - stream.Position < 8) throw new McpException("Truncated material header.");
				bool editable = reader.ReadBytes(4).AsSpan().SequenceEqual("DATA"u8);
				int length = reader.ReadInt32();
				if (length < 0 || length > stream.Length - stream.Position)
					throw new McpException("Invalid material chunk length.");
				if (!editable) { stream.Position += length; continue; }
				if (data.ValueKind != JsonValueKind.Undefined || length == 0)
					throw new McpException("Expected one nonempty DATA chunk.");
				var bytes = reader.ReadBytes(length);
				using var doc = JsonDocument.Parse(bytes.AsMemory(0, bytes[^1] == 0 ? length - 1 : length));
				data = doc.RootElement.Clone();
			}
			if (data.ValueKind != JsonValueKind.Object || data.GetProperty("Project").GetString() != "EffekseerMaterial")
				throw new McpException("Material has no editable Effekseer graph.");
			return data;
		}

		static ShaderGraph ImportGraph(string file, string id)
		{
			var root = ReadGraphData(file);
			var nodes = root.GetProperty("Nodes");
			var links = root.GetProperty("Links");
			if (nodes.GetArrayLength() is < 1 or > 128 || links.GetArrayLength() > 2048)
				throw new McpException("Use a graph with 1-128 nodes and up to 2048 links.");
			string Texture(string relative) => ResolvePath(Path.Combine(Path.GetDirectoryName(file), relative), ".png", ".dds", ".tga").Replace('\\', '/');
			static float[] Vector(JsonElement prop, int count) => Enumerable.Range(1, count).Select(i => prop.GetProperty($"Value{i}").GetSingle()).ToArray();
			static (string, string) DescriptionOf(JsonElement descriptions)
			{
				if (descriptions.ValueKind == JsonValueKind.Undefined || descriptions.GetArrayLength() == 0) return (null, null);
				var desc = descriptions[0];
				if (descriptions.GetArrayLength() > 1)
				{
					var second = descriptions[1];
					if (second.GetProperty("Summary").GetString() != "" || second.GetProperty("Detail").GetString() != "") desc = second;
				}
				return (desc.GetProperty("Summary").GetString(), desc.GetProperty("Detail").GetString());
			}
			var byGuid = new Dictionary<ulong, ShaderNode>();
			foreach (var n in nodes.EnumerateArray())
			{
				var type = n.GetProperty("Type").GetString();
				var guid = n.GetProperty("GUID").GetUInt64();
				if (!shaderTypes.Value.TryGetValue(type, out var schema) || schema.ParameterOrder == null)
					throw new McpException($"Cannot open {type}. Use the matching Viewer build and a supported node type.");
				var props = n.GetProperty("Props");
				if (props.GetArrayLength() > schema.ParameterOrder.Length)
					throw new McpException($"Unsupported properties on {type}.");
				var values = new Dictionary<string, JsonElement>();
				for (int i = 0; i < props.GetArrayLength(); i++)
				{
					var p = props[i];
					var key = schema.ParameterOrder[i];
					var kind = schema.Parameters[key];
					var value = kind switch
					{
						"float" => p.GetProperty("Value1"),
						"float2" or "float3" or "float4" => JsonSerializer.SerializeToElement(Vector(p, kind[^1] - '0')),
						"gradient" => JsonSerializer.SerializeToElement(new { colorMarkers = p.GetProperty("Colors"), alphaMarkers = p.GetProperty("Alphas") }),
						_ => p.GetProperty("Value")
					};
					if (kind == "texture")
					{
						var relative = value.GetString();
						if (relative == "") continue;
						// Missing textures may be repaired in the draft before compile.
						values[key] = JsonSerializer.SerializeToElement(Texture(relative));
					}
					else values[key] = ShaderValue(key, kind, value);
				}
				n.TryGetProperty("Descs", out var descriptions);
				var (summary, detail) = DescriptionOf(descriptions);
				float Number(string name) => n.TryGetProperty(name, out var v) && float.IsFinite(v.GetSingle())
					? v.GetSingle() : throw new McpException($"Invalid {name} on {type}.");
				var node = new ShaderNode(type == "Output" ? "output" : $"n{guid}", type, Number("PosX"), Number("PosY"), values,
					n.TryGetProperty("IsPreviewOpened", out var preview) ? preview.GetBoolean() : null, summary, detail,
					type == "Comment" ? Number("CommentSizeX") : null, type == "Comment" ? Number("CommentSizeY") : null);
				if (!byGuid.TryAdd(guid, node)) throw new McpException("Duplicate material node GUID.");
			}
			if (byGuid.Values.Count(n => n.Type == "Output") != 1) throw new McpException("Expected one output node.");
			var occupied = new HashSet<(string, string)>();
			var edges = new List<ShaderLink>();
			foreach (var link in links.EnumerateArray())
			{
				var from = byGuid[link.GetProperty("OutputGUID").GetUInt64()];
				var to = byGuid[link.GetProperty("InputGUID").GetUInt64()];
				var output = link.GetProperty("OutputPin").GetString();
				var input = link.GetProperty("InputPin").GetString();
				if (from.Type == "SampleTexture" && output == "Output") output = "RGBA";
				if (!shaderTypes.Value[from.Type].Outputs.ContainsKey(output) || !shaderTypes.Value[to.Type].Inputs.ContainsKey(input)
					|| !occupied.Add((to.Id, input))) throw new McpException("Invalid or duplicate material link.");
				edges.Add(new(from.Id, output, to.Id, input));
			}

			var custom = new List<ShaderCustomData>();
			if (root.TryGetProperty("CustomData", out var data))
			{
				if (data.GetArrayLength() > 2) throw new McpException("Expected at most two custom data channels.");
				foreach (var entry in data.EnumerateArray())
				{
					var (summary, detail) = DescriptionOf(root.TryGetProperty("CustomDataDescs", out var descs) ? descs[custom.Count] : default);
					var values = Vector(entry, 4);
					CheckVec(values, 4, "CustomData");
					// Older materials omit CustomDataDescs. Native save writes empty strings.
					custom.Add(new(values, summary ?? "", detail ?? ""));
				}
			}
			var textures = root.TryGetProperty("Textures", out var textureList)
				? textureList.EnumerateArray().Where(t => t.GetProperty("Type").GetInt32() == 1 && t.GetProperty("Path").GetString() != "")
					.Select(t => Texture(t.GetProperty("Path").GetString())).Distinct().ToArray() : [];
			return new(id, byGuid.Values.ToArray(), edges.ToArray(), custom.ToArray(), textures);
		}

		[McpServerTool(Name = "open_material_graph", OpenWorld = false, UseStructuredContent = true)]
		[Description("Open a local .efkmat as an editable draft. Returns graphId, node IDs, parameters and links. Only compile_material writes a file. Optional resetGraphId replaces a draft on success.")]
		public Task<ShaderGraph> OpenMaterialGraph(string path, CancellationToken cancellationToken, string resetGraphId = null)
		{
			return editor.InvokeAsync(() =>
			{
				try
				{
					var graph = ImportGraph(ResolvePath(path, ".efkmat"), DraftId(resetGraphId));
					BuildGraph(graph, null);
					return graphs[graph.GraphId] = graph;
				}
				catch (Exception ex) when (ex is JsonException or IOException or KeyNotFoundException or FormatException
					or InvalidOperationException or ArgumentException or IndexOutOfRangeException or OverflowException)
				{
					throw new McpException($"Could not read editable material data: {ex.Message}");
				}
			}, cancellationToken);
		}

		[McpServerTool(Name = "edit_material_graph", OpenWorld = false, UseStructuredContent = true)]
		[Description("Edit a draft. action=move requires nodeId,x,y. disconnect takes nodeId and input. remove deletes a non-output node plus its links. clone returns an independent draft. close discards the draft and returns its last state. No file or effect edits.")]
		public Task<ShaderGraph> EditMaterialGraph(string graphId, string action, CancellationToken cancellationToken,
			string nodeId = null, string input = null, float? x = null, float? y = null)
		{
			return editor.InvokeAsync(() =>
			{
				var g = Graph(graphId);
				switch (action)
				{
					case "move" when x.HasValue && y.HasValue && float.IsFinite(x.Value) && float.IsFinite(y.Value):
						var moved = Shader(g, nodeId) with { X = x.Value, Y = y.Value };
						g = g with { Nodes = g.Nodes.Select(n => n.Id == nodeId ? moved : n).ToArray() };
						break;
					case "disconnect":
						var other = g.Links.Where(l => l.To != nodeId || l.Input != input).ToArray();
						if (other.Length == g.Links.Length) throw new McpException("No link to that input.");
						g = g with { Links = other };
						break;
					case "remove":
						if (Shader(g, nodeId).Type == "Output") throw new McpException("The output node is required.");
						g = g with { Nodes = g.Nodes.Where(n => n.Id != nodeId).ToArray(),
							Links = g.Links.Where(l => l.From != nodeId && l.To != nodeId).ToArray() };
						break;
					case "clone": g = g with { GraphId = DraftId(null) }; break;
					case "close": graphs.Remove(graphId); return g;
					default: throw new McpException("Use move with finite x,y, disconnect, remove, clone or close.");
				}
				return graphs[g.GraphId] = g;
			}, cancellationToken);
		}
	}
}
