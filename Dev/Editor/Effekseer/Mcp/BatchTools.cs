using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Effekseer.Data;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Renderer = Effekseer.Data.RendererValues.ParamaterType;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
		public sealed record NodeSpec(string Id = null, string ParentId = null, string Name = null,
			bool? IsRendered = null, string Renderer = null, CommonSpec Common = null, MotionSpec Location = null,
			MotionSpec Rotation = null, MotionSpec Scale = null, SpawnSpec Spawn = null, ForceFieldSpec[] ForceFields = null,
			RendererSpec RendererSettings = null, TextureSpec[] Textures = null, MaterialSpec Material = null,
			UvSpec[] Uvs = null, AdvancedSpec Advanced = null, ColorSpec[] Colors = null, DepthSpec Depth = null,
			KillRuleSpec KillRule = null, CollisionSpec Collision = null, SoundSpec Sound = null,
			string Key = null, string ParentKey = null, Dictionary<string, JsonElement> Properties = null, CurveSpec[] Curves = null);

		public sealed record BatchNode(string Key, NodeInfo Node);
		public sealed record BatchResult(BatchNode[] Nodes, History History);

		[McpServerTool(Name = "configure_nodes_batch", OpenWorld = false, UseStructuredContent = true)]
		[Description("Create or edit 1-256 nodes in order, in one undo step. Any error rolls back the entire batch. " +
			"Each item accepts configure_node fields plus key, parentKey, properties (including GpuParticles) then curves (set_advanced_curve). " +
			"Optional effectProperties applies global settings before nodes in the same transaction. " +
			"Use id to edit, parentId + name to create, or parentKey + name to create under an earlier item's key. Returns nodes in input order.")]
		public Task<BatchResult> ConfigureNodesBatch(NodeSpec[] nodes, CancellationToken cancellationToken,
			Dictionary<string, JsonElement> effectProperties = null)
		{
			return editor.InvokeAsync(() => ApplyBatch(nodes, effectProperties, cancellationToken), cancellationToken, timeoutSeconds: 30);
		}

		[McpServerTool(Name = "create_effect_from_json", Destructive = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Build a complete effect tree directly in Core from 1-256 JSON node specs, replacing the active hierarchy in one undoable edit. " +
			"Same fields as configure_nodes_batch, but omit live IDs. Top-level nodes need only name. Use key and parentKey for children. " +
			"Preserves the document path, timeline and unspecified global settings. Does not write files. Unsaved changes require discardChanges=true.")]
		public Task<BatchResult> CreateEffectFromJson(NodeSpec[] nodes, CancellationToken cancellationToken,
			Dictionary<string, JsonElement> effectProperties = null, bool discardChanges = false)
		{
			return editor.InvokeAsync(() => ApplyBatch(nodes, effectProperties, cancellationToken, replace: true, discardChanges: discardChanges),
				cancellationToken, timeoutSeconds: 30);
		}

		BatchResult ApplyBatch(NodeSpec[] nodes, Dictionary<string, JsonElement> effectProperties, CancellationToken cancellationToken,
			bool replace = false, bool discardChanges = false)
		{
			if (nodes == null || nodes.Length is < 1 or > 256)
				throw new McpException("Provide 1-256 node specifications.");

			if (replace) EnsureCanReplaceDocument(discardChanges);
			var existing = replace ? new Dictionary<string, NodeBase> { [Id(Core.Root)] = Core.Root }
				: Walk(Core.Root).ToDictionary(e => Id(e.Node), e => e.Node);
			var keys = new Dictionary<string, Node>(StringComparer.Ordinal);
			var results = new Node[nodes.Length];
			NodeBase Lookup(string id) => existing.TryGetValue(id, out var node) ? node
				: throw new McpException("Unknown node ID. Refresh list_nodes.");

			Edit(() =>
			{
				if (replace) Core.Root.ClearChildren();
				if (effectProperties != null) ApplyProperties(Core.Root, effectProperties);
				for (int i = 0; i < nodes.Length; i++)
				{
					cancellationToken.ThrowIfCancellationRequested();
					try
					{
						var s = nodes[i] ?? throw new McpException("Expected a node object.");
						if (replace)
						{
							if (s.Id != null || s.ParentId != null)
								throw new McpException("Use key and parentKey only. Omit parentKey for a top-level node.");
							if (s.ParentKey == null) s = s with { ParentId = Id(Core.Root) };
						}
						if (s.Key != null && (string.IsNullOrWhiteSpace(s.Key) || keys.ContainsKey(s.Key)))
							throw new McpException("key must be non-empty and unique.");
						if (s.ParentKey != null)
						{
							if (s.ParentId != null || !keys.TryGetValue(s.ParentKey, out var parent))
								throw new McpException("Use an earlier key for parentKey and omit parentId.");
							s = s with { ParentId = Id(parent) };
						}
						var node = ApplyNode(s, Lookup);
						results[i] = node;
						if (s.Key != null)
						{
							keys.Add(s.Key, node);
							existing[Id(node)] = node;
						}
					}
					catch (McpException e)
					{
						throw new McpException($"nodes[{i}]: {e.Message}");
					}
				}
			});
			if (replace) ClearDetachedSelection();
			var paths = Walk(Core.Root).ToDictionary(e => e.Node, e => e.Path);
			return new BatchResult(results.Select((n, i) => new BatchNode(nodes[i].Key, Describe(n, paths[n]))).ToArray(), CurrentHistory);
		}

		static Node ApplyNode(NodeSpec s, Func<string, NodeBase> lookup)
		{
			if ((s.Id == null) == (s.ParentId == null))
				throw new McpException("Provide either id (edit) or parentId (create).");
			if (s.Name != null) ValidateName(s.Name);
			var renderer = s.Renderer == null ? (Renderer?)null : ParseRenderer(s.Renderer);
			Node node;
			if (s.ParentId != null)
			{
				if (s.Name == null) throw new McpException("Creating a node requires a name.");
				var parent = lookup(s.ParentId);
				if (parent.GetLayerNumber() >= Constant.NodeLayerLimit)
					throw new McpException("Maximum node depth reached.");
				node = parent.AddChild();
				node.DrawingValues.Type.Value = renderer ?? Renderer.Sprite;
			}
			else
			{
				node = lookup(s.Id) as Node ?? throw new McpException("The root cannot be edited.");
				if (renderer.HasValue) node.DrawingValues.Type.Value = renderer.Value;
			}
			if (s.Name != null) node.Name.Value = s.Name;
			if (s.IsRendered.HasValue) node.IsRendered.Value = s.IsRendered.Value;
			if (s.Common != null) ApplyCommonSpec(node, s.Common);
			if (s.Location != null) ApplyMotionSpec(node, "location", s.Location);
			if (s.Rotation != null) ApplyMotionSpec(node, "rotation", s.Rotation);
			if (s.Scale != null) ApplyMotionSpec(node, "scale", s.Scale);
			if (s.Spawn != null) ApplySpawnSpec(node, s.Spawn);
			foreach (var ff in s.ForceFields ?? [])
				ApplyForceFieldSpec(node, ff ?? throw new McpException("forceFields entries cannot be null."));
			if (s.RendererSettings != null) ApplyRendererSpec(node, s.RendererSettings);
			// Material selects the texture slots. UV scroll defaults depend on texture dimensions.
			if (s.Material != null) ApplyMaterialSpec(node, s.Material);
			foreach (var tex in s.Textures ?? [])
				ApplyTextureSpec(node, tex ?? throw new McpException("textures entries cannot be null."));
			foreach (var uv in s.Uvs ?? [])
				ApplyUvSpec(node, uv ?? throw new McpException("uvs entries cannot be null."));
			if (s.Advanced != null) ApplyAdvancedSpec(node, s.Advanced);
			foreach (var col in s.Colors ?? [])
				ApplyColorSpec(node, col ?? throw new McpException("colors entries cannot be null."));
			if (s.Depth != null) ApplyDepthSpec(node, s.Depth);
			if (s.KillRule != null) ApplyKillRuleSpec(node, s.KillRule);
			if (s.Collision != null) ApplyCollisionSpec(node, s.Collision);
			if (s.Sound != null) ApplySoundSpec(node, s.Sound);
			if (s.Properties != null) ApplyProperties(node, s.Properties);
			if (s.Curves != null) PrepareCurves(node, s.Curves)();
			return node;
		}
	}
}
