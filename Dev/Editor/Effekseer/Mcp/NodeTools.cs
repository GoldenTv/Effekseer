using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Effekseer.Command;
using Effekseer.Data;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Renderer = Effekseer.Data.RendererValues.ParamaterType;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		// Export assigns new EditorNodeId values. Keep identity tied to the live object across edits and undo.
		readonly ConditionalWeakTable<NodeBase, string> ids = new ConditionalWeakTable<NodeBase, string>();

		string Id(NodeBase node) => ids.GetValue(node, _ => Guid.NewGuid().ToString("N"));

		public sealed record NodeInfo(string Id, string ParentId, string Path, string Name, string Renderer, bool IsRendered, bool IsSelected);
		public sealed record EffectSnapshot(string FileName, bool IsChanged, List<NodeInfo> Nodes, ValidationIssue[] CurveWarnings = null);
		public sealed record Position([property: JsonRequired] float X, [property: JsonRequired] float Y, [property: JsonRequired] float Z);
		public sealed record NodeDetails(NodeInfo Node, string ParentId, string[] Children, int? LifeMin, int? LifeMax,
			int? MaxGeneration, bool Infinite, string PositionMode, Position FixedPosition);

		static IEnumerable<(NodeBase Node, string Path)> Walk(NodeBase node, string path = "/")
		{
			yield return (node, path);
			var prefix = path == "/" ? "/" : path + "/";
			for (int i = 0; i < node.Children.Count; i++)
			{
				foreach (var entry in Walk(node.Children[i], prefix + i)) yield return entry;
			}
		}

		(NodeBase Node, string Path) Find(string id)
		{
			foreach (var entry in Walk(Core.Root))
			{
				if (Id(entry.Node) == id) return entry;
			}
			throw new McpException("Unknown node ID in this effect. Refresh list_nodes.");
		}

		static void ClearDetachedSelection()
		{
			if (Core.SelectedNode != null && !Walk(Core.Root).Any(entry => entry.Node == Core.SelectedNode))
				Core.SelectedNode = null;
		}

		NodeInfo Describe(NodeBase node, string path)
		{
			var renderer = node is Node child ? child.DrawingValues.Type.Value.ToString() : "Root";
			return new NodeInfo(Id(node), node.Parent == null ? null : Id(node.Parent), path, node.Name.Value, renderer, node.IsRendered.Value, node == Core.SelectedNode);
		}

		NodeDetails Details(NodeBase node, string path)
		{
			var child = node as Node;
			var common = child?.CommonValues;
			var location = child?.LocationValues;
			var position = location?.Type.Value == LocationValues.ParamaterType.Fixed ? location.Fixed.Location : null;
			return new NodeDetails(Describe(node, path), node.Parent == null ? null : Id(node.Parent),
				node.Children.Internal.Select(Id).ToArray(), common?.Life.Min, common?.Life.Max,
				common?.MaxGeneration.Value.Value, common?.MaxGeneration.Infinite.Value ?? false,
				location?.Type.Value.ToString(), position == null ? null : new Position(position.X.Value, position.Y.Value, position.Z.Value));
		}

		[McpServerTool(Name = "list_nodes", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("List live nodes in tree order. Paths are zero-based indices from root (/). Use IDs for edits. IDs last until the effect is reloaded.")]
		public Task<EffectSnapshot> ListNodes(CancellationToken cancellationToken)
		{
			return editor.InvokeAsync(() => new EffectSnapshot(FileName, Core.IsChanged,
				Walk(Core.Root).Select(entry => Describe(entry.Node, entry.Path)).ToList()), cancellationToken);
		}

		[McpServerTool(Name = "get_node", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Inspect a node by ID, including parent, children, lifetime, generation and position.")]
		public Task<NodeDetails> GetNode(string id, CancellationToken cancellationToken)
		{
			return editor.InvokeAsync(() =>
			{
				var (node, path) = Find(id);
				return Details(node, path);
			}, cancellationToken);
		}

		[McpServerTool(Name = "select_node", Destructive = false, OpenWorld = false, UseStructuredContent = true)]
		[Description("Select the node with this ID in the editor.")]
		public Task<NodeInfo> SelectNode(string id, CancellationToken cancellationToken)
		{
			return editor.InvokeAsync(() =>
			{
				var (node, path) = Find(id);
				Core.SelectedNode = node;
				return Describe(node, path);
			}, cancellationToken);
		}

		[McpServerTool(Name = "add_node", Destructive = false, OpenWorld = false, UseStructuredContent = true)]
		[Description("Append a child to parentId as one undo step. Use the root ID to create a top-level node. Renderer: None, Sprite, Ribbon, Track, Ring or Model.")]
		public Task<NodeDetails> AddNode(
			[Description("Parent node ID (use rootId for top-level nodes).")] string parentId,
			[Description("Single-line non-empty node name.")] string name,
			CancellationToken cancellationToken,
			[Description("Renderer type: None, Sprite, Ribbon, Track, Ring or Model.")] string renderer = "Sprite")
		{
			return editor.InvokeAsync(() =>
			{
				var (parent, path) = Find(parentId);
				if (parent.GetLayerNumber() >= Constant.NodeLayerLimit) throw new McpException("Maximum node depth reached.");
				ValidateName(name);
				var type = ParseRenderer(renderer);
				var childPath = path.TrimEnd('/') + "/" + parent.Children.Count;
				Node child = null;
				Edit(() =>
				{
					child = parent.AddChild();
					child.Name.Value = name;
					child.DrawingValues.Type.Value = type;
				});
				return Details(child, childPath);
			}, cancellationToken);
		}

		[McpServerTool(Name = "update_node", OpenWorld = false, UseStructuredContent = true)]
		[Description("Change basic node fields in one undo step. lifeFrames sets a fixed lifetime. maxGeneration sets a finite limit. " +
			"fixedPosition takes {x,y,z} and requires Fixed position mode. Renderer: None, Sprite, Ribbon, Track, Ring or Model.")]
		public Task<NodeDetails> UpdateNode(
			[Description("Target node ID from list_nodes.")] string id,
			CancellationToken cancellationToken,
			[Description("New single-line node name.")] string name = null,
			[Description("Whether this node is rendered in preview/export.")] bool? isRendered = null,
			[Description("Renderer type: None, Sprite, Ribbon, Track, Ring or Model.")] string renderer = null,
			[Description("Fixed lifetime in frames (>= 1).")] int? lifeFrames = null,
			[Description("Finite generation count (>= 1).")] int? maxGeneration = null,
			[Description("Fixed position object {x, y, z} (node must be in Fixed location mode).")] Position fixedPosition = null)
		{
			return editor.InvokeAsync(() =>
			{
				var (target, path) = Find(id);
				if (target is not Node node) throw new McpException("The root cannot be edited.");
				if (name == null && isRendered == null && renderer == null && lifeFrames == null && maxGeneration == null && fixedPosition == null)
					throw new McpException("Specify at least one field.");
				if (name != null) ValidateName(name);
				var type = renderer == null ? node.DrawingValues.Type.Value : ParseRenderer(renderer);
				var common = node.CommonValues;
				if (lifeFrames.HasValue && (lifeFrames < 1 || lifeFrames > int.MaxValue / 2 || common.Life.IsDynamicEquationEnabled.Value))
					throw new McpException("Use a positive lifetime up to 1073741823 frames on a node without a dynamic lifetime.");
				if (maxGeneration.HasValue && (maxGeneration < 1 || common.MaxGeneration.IsDynamicEquationEnabled.Value))
					throw new McpException("Use a positive generation limit on a node without a dynamic generation count.");
				var location = node.LocationValues;
				var position = location.Fixed.Location;
				if (fixedPosition != null && (location.Type.Value != LocationValues.ParamaterType.Fixed || position.IsDynamicEquationEnabled.Value ||
					!float.IsFinite(fixedPosition.X) || !float.IsFinite(fixedPosition.Y) || !float.IsFinite(fixedPosition.Z)))
					throw new McpException("A fixed position requires finite coordinates and a static, fixed-position node.");

				Edit(() =>
				{
					if (name != null) node.Name.Value = name;
					if (isRendered.HasValue) node.IsRendered.Value = isRendered.Value;
					if (renderer != null) node.DrawingValues.Type.Value = type;
					if (lifeFrames.HasValue)
					{
						common.Life.Max = lifeFrames.Value;
						common.Life.Min = lifeFrames.Value;
					}
					if (maxGeneration.HasValue)
					{
						common.MaxGeneration.Infinite.Value = false;
						common.MaxGeneration.Value.Value = maxGeneration.Value;
					}
					if (fixedPosition != null)
					{
						position.X.Value = fixedPosition.X;
						position.Y.Value = fixedPosition.Y;
						position.Z.Value = fixedPosition.Z;
					}
				});
				return Details(node, path);
			}, cancellationToken);
		}

		[McpServerTool(Name = "duplicate_node", Destructive = false, OpenWorld = false, UseStructuredContent = true)]
		[Description("Duplicate a node and its subtree as one undo step. Defaults to the same parent. Optional name renames the duplicated root node.")]
		public Task<NodeDetails> DuplicateNode(string id, CancellationToken cancellationToken, string parentId = null, string name = null)
		{
			return editor.InvokeAsync(() =>
			{
				var (target, _) = Find(id);
				if (target is not Node source) throw new McpException("The root cannot be duplicated.");
				var parent = parentId == null ? source.Parent : Find(parentId).Node;
				if (name != null) ValidateName(name);
				var serialized = Core.Copy(source);
				if (string.IsNullOrEmpty(serialized)) throw new McpException("Failed to serialize node.");

				Node clone = null;
				Edit(() =>
				{
					clone = parent.AddChild();
					Core.Paste(clone, serialized);
					if (name != null) clone.Name.Value = name;
					if (Core.Root.GetDeepestLayerNumberInChildren() > Constant.NodeLayerLimit)
						throw new McpException("Maximum node depth reached.");
				});
				return Details(clone, Find(Id(clone)).Path);
			}, cancellationToken);
		}

		[McpServerTool(Name = "move_node", OpenWorld = false, UseStructuredContent = true)]
		[Description("Move a node to another parent and/or zero-based child index as one undo step. Prevents moving the root, cycles, or exceeding maximum node depth.")]
		public Task<NodeDetails> MoveNode(string id, CancellationToken cancellationToken, string parentId = null, int? index = null)
		{
			return editor.InvokeAsync(() =>
			{
				var (target, _) = Find(id);
				if (target is not Node node) throw new McpException("The root cannot be moved.");
				var oldParent = node.Parent;
				var newParent = parentId == null ? oldParent : Find(parentId).Node;
				if (parentId == null && !index.HasValue) throw new McpException("Specify parentId or index.");
				if (newParent == node || node.HasNode(newParent, true))
					throw new McpException("A node cannot be moved inside itself or its descendant.");
				if (index.HasValue && index.Value < 0)
					throw new McpException("Index must be nonnegative.");

				var currentIndex = oldParent.Children.Internal.IndexOf(node);
				var targetIndex = index ?? (newParent == oldParent ? currentIndex : newParent.Children.Count);

				Edit(() =>
				{
					oldParent.RemoveChild(node);
					var clamped = Math.Min(targetIndex, newParent.Children.Count);
					newParent.AddChild(node, clamped);
					if (Core.Root.GetDeepestLayerNumberInChildren() > Constant.NodeLayerLimit)
						throw new McpException("Maximum node depth reached.");
				});
				return Details(node, Find(Id(node)).Path);
			}, cancellationToken);
		}

		[McpServerTool(Name = "remove_node", Destructive = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Remove a node and its whole subtree by ID. Undo restores the subtree. Returns the parent.")]
		public Task<NodeDetails> RemoveNode(string id, CancellationToken cancellationToken)
		{
			return editor.InvokeAsync(() =>
			{
				var (target, path) = Find(id);
				if (target is not Node node) throw new McpException("The root cannot be removed.");
				var parent = node.Parent;
				parent.RemoveChild(node);
				ClearDetachedSelection();
				return Details(parent, path.Substring(0, Math.Max(1, path.LastIndexOf('/'))));
			}, cancellationToken);
		}

		static void ValidateName(string name)
		{
			if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl))
				throw new McpException("Provide a nonempty, single-line node name.");
		}

		static Renderer ParseRenderer(string renderer)
		{
			foreach (var type in Enum.GetValues<Renderer>())
			{
				if (type.ToString().Equals(renderer, StringComparison.OrdinalIgnoreCase)) return type;
			}
			throw new McpException("Unknown renderer. Use None, Sprite, Ribbon, Track, Ring or Model.");
		}
	}
}
