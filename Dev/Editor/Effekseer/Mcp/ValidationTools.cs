using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Effekseer.Data;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		public sealed record CurveRow(string Id, string Path, string Name, string Channel, bool Active, string Timeline,
			int KeyCount, int? FirstFrame, int? LastFrame, float[] Samples, Keyframe[] Keys);
		public sealed record CurveReport(int Total, int? NextOffset, int[] SampleFrames, CurveRow[] Curves);

		[McpServerTool(Name = "inspect_curves_batch", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Inspect F-curves project-wide in tree order. Includes empty active axes. Optionally filter by node ids and exact channel names, include dormant channels (activeOnly=false), keys and up to 32 samples in each channel's timeline units. Page with nextOffset.")]
		public Task<CurveReport> InspectCurvesBatch(CancellationToken cancellationToken, string[] ids = null, string[] channels = null,
			int[] sampleFrames = null, bool activeOnly = true, bool includeKeys = false, int offset = 0, int limit = 1024)
		{
			return editor.InvokeAsync(() =>
			{
				if (offset < 0 || limit is < 1 or > 4096 || sampleFrames?.Length > 32 || sampleFrames?.Any(f => f < 0 || f > 1000000) == true)
					throw new McpException("Use offset >= 0, limit 1-4096 and up to 32 sample frames in [0,1000000].");
				if (ids?.Length == 0 || channels?.Length == 0) throw new McpException("Omit empty filters.");
				var remaining = ids?.ToHashSet();
				var filter = channels?.ToHashSet();
				var unmatched = channels?.ToHashSet();
				var rows = new List<CurveRow>();
				int count = 0, keys = 0;
				foreach (var (entry, path) in Walk(Core.Root))
				{
					if (entry is not Node node || remaining?.Remove(Id(node)) == false) continue;
					cancellationToken.ThrowIfCancellationRequested();
					foreach (var c in Curves(node))
					{
						if (filter?.Contains(c.Name) == false) continue;
						unmatched?.Remove(c.Name);
						if (activeOnly && !c.Active) continue;
						count++;
						if (count <= offset || rows.Count >= limit) continue;
						var values = c.Curve.Keys;
						int keyCount = values.Count();
						keys += keyCount;
						if (includeKeys && keys > 32768)
							throw new McpException("Too many keys. Reduce limit, filter channels or omit includeKeys.");
						rows.Add(new(Id(node), path, node.Name.Value, c.Name, c.Active, c.Timeline.Value.ToString(),
							keyCount, values.FirstOrDefault()?.Frame, values.LastOrDefault()?.Frame,
							sampleFrames?.Select(c.Curve.GetValue).ToArray(), includeKeys ? ReadCurve(c).Keys : null));
					}
				}
				if (remaining?.Count > 0) throw new McpException("Unknown node ID or root. Refresh list_nodes.");
				if (unmatched?.Count > 0) throw new McpException("Unknown channels for these nodes: " + string.Join(", ", unmatched));
				int next = offset + rows.Count;
				return new CurveReport(count, next < count ? next : null, sampleFrames, rows.ToArray());
			}, cancellationToken);
		}

		public sealed record ValidationIssue(string Code, string Message, string Id = null, string Path = null, string Name = null, string[] Channels = null);
		public sealed record ValidationReport(bool Passed, int Nodes, int ActiveChannels, int Keys, int AssetReferences, ValidationIssue[] Issues);

		IEnumerable<ValidationIssue> InspectDocumentCurves()
		{
			foreach (var (entry, path) in Walk(Core.Root))
				if (entry is Node node)
					foreach (var issue in InspectCurveGroups(node, path, Curves(node).Where(c => c.Active))) yield return issue;
		}

		IEnumerable<ValidationIssue> InspectCurveGroups(Node node, string path, IEnumerable<CurveChannel> active)
		{
			// Sibling axes share a selector. A single animated axis with constant siblings is valid.
			foreach (var group in active.GroupBy(c => c.Selector))
			{
				if (!group.Any(c => c.Curve.Keys.Any()))
					yield return new("emptyCurve", "F-curve mode has no keys on any channel. Check source nesting or set the curve explicitly.",
						Id(node), path, node.Name.Value, group.Select(c => c.Name).ToArray());
				foreach (var c in group)
				{
					var curve = c.Curve;
					int? previous = null;
					bool invalid = curve.Sampling.Value <= 0 || !float.IsFinite(curve.OffsetMin.Value) ||
						!float.IsFinite(curve.OffsetMax.Value) || curve.OffsetMin.Value > curve.OffsetMax.Value;
					foreach (var k in curve.Keys)
					{
						invalid |= k.Frame <= previous || !float.IsFinite(k.ValueAsFloat) || !float.IsFinite(k.LeftX)
							|| !float.IsFinite(k.LeftY) || !float.IsFinite(k.RightX) || !float.IsFinite(k.RightY);
						previous = k.Frame;
					}
					if (invalid) yield return new("invalidCurve", "Check key order, finite values, offsets and sampling.",
						Id(node), path, node.Name.Value, [c.Name]);
				}
			}
		}

		[McpServerTool(Name = "validate_effect", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Audit the active effect for empty or invalid active F-curves, incomplete nodes, lifetime, scale, LOD, GPU and asset problems. Reports actionable node IDs without changing the document. Passed means no warnings.")]
		public Task<ValidationReport> ValidateEffect(CancellationToken cancellationToken, bool checkAssets = true)
		{
			return editor.InvokeAsync(() =>
			{
				var issues = new List<ValidationIssue>();
				int nodes = 0, active = 0, keys = 0;
				try { ValidateLodDistances(); }
				catch (McpException e) { issues.Add(new("invalidLod", e.Message)); }
				foreach (var (entry, path) in Walk(Core.Root))
				{
					if (entry is not Node node) continue;
					cancellationToken.ThrowIfCancellationRequested();
					nodes++;
					void Warn(string code, string message) => issues.Add(new(code, message, Id(node), path, node.Name.Value));
					var channels = Curves(node).Where(c => c.Active).ToArray();
					active += channels.Length;
					keys += channels.Sum(c => c.Curve.Keys.Count());
					issues.AddRange(InspectCurveGroups(node, path, channels));
					var common = node.CommonValues;
					if (string.IsNullOrWhiteSpace(node.Name.Value)) Warn("missingName", "Node has no name.");
					if (common.Life.Min <= 0 || common.Life.Min > common.Life.Max) Warn("invalidLife", "Check lifetime range.");
					if ((common.LodParameter.MatchingLODs.Value & Core.LodValues.GetEnabledLevelsBits()) == 0)
						Warn("unmatchedLod", "Node matches no enabled LOD.");
					var scale = node.ScalingValues;
					if (scale.Type.Value == ScaleValues.ParamaterType.Fixed && !scale.Fixed.Scale.IsDynamicEquationEnabled.Value &&
						ReadVec3(scale.Fixed.Scale).All(v => v == 0)) Warn("zeroScale", "All fixed scale axes are zero.");
					if (node.GpuParticles.Enabled.Value)
					{
						try { ValidateGpu(node.GpuParticles); }
						catch (McpException e) { Warn("invalidGpu", e.Message); }
					}
					if (node.DrawingValues.Type.Value == RendererValues.ParamaterType.None && node.Children.Count == 0 &&
						!node.GpuParticles.Enabled.Value && node.SoundValues.Type.Value == SoundValues.ParamaterType.None)
						Warn("emptyLeaf", "Leaf has no renderer, GPU emitter or sound.");
					var renderer = node.RendererCommonValues;
					if (renderer.Material.Value == RendererCommonValues.MaterialType.File && string.IsNullOrEmpty(renderer.MaterialFile.Path.AbsolutePath))
						Warn("missingMaterial", "File material has no path.");
				}
				if (nodes == 0) issues.Add(new("emptyEffect", "The effect has no nodes."));
				var assets = checkAssets ? ReadAssets(cancellationToken, listNearby: false, issues: issues) : null;
				return new ValidationReport(issues.Count == 0, nodes, active, keys, assets?.References.Length ?? 0, issues.ToArray());
			}, cancellationToken, timeoutSeconds: 30);
		}
	}
}
