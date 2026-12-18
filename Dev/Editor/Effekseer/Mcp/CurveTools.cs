using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Effekseer.Data;
using Effekseer.Data.Value;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using TimelineMode = Effekseer.Data.Value.Enum<Effekseer.Data.Value.FCurveTimelineMode>;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		record CurveChannel(string Name, IFCurve Curve, TimelineMode Timeline, EnumBase Selector, int Mode);
		public sealed record Handle([property: JsonRequired] float X, [property: JsonRequired] float Y);
		public sealed record Keyframe([property: JsonRequired] int Frame, [property: JsonRequired] float Value,
			string Interpolation = "Linear", Handle Left = null, Handle Right = null);
		public sealed record CurveInfo(string Channel, bool Active, string Timeline, string StartEdge, string EndEdge,
			int Sampling, float OffsetMin, float OffsetMax, Keyframe[] Keys, float? Sample);

		static IEnumerable<CurveChannel> Curves(Node node)
		{
			static IEnumerable<CurveChannel> Vector(string name, FCurveVector3D curve, EnumBase selector, int mode)
			{
				yield return new CurveChannel(name + ".x", curve.X, curve.Timeline, selector, mode);
				yield return new CurveChannel(name + ".y", curve.Y, curve.Timeline, selector, mode);
				yield return new CurveChannel(name + ".z", curve.Z, curve.Timeline, selector, mode);
			}

			var location = node.LocationValues;
			foreach (var c in Vector("position", location.LocationFCurve.FCurve, location.Type, (int)LocationValues.ParamaterType.LocationFCurve))
				yield return c;
			var rotation = node.RotationValues;
			foreach (var c in Vector("rotation", rotation.RotationFCurve.FCurve, rotation.Type, (int)RotationValues.ParamaterType.RotationFCurve))
				yield return c;
			var scale = node.ScalingValues;
			foreach (var c in Vector("scale", scale.FCurve.FCurve, scale.Type, (int)ScaleValues.ParamaterType.FCurve))
				yield return c;
			yield return new CurveChannel("scale.uniform", scale.SingleFCurve.S, scale.SingleFCurve.Timeline,
				scale.Type, (int)ScaleValues.ParamaterType.SingleFCurve);

			var common = node.RendererCommonValues;
			var uv = common.UVFCurve;
			const int uvMode = (int)RendererCommonValues.UVType.FCurve;
			yield return new CurveChannel("uvStart.x", uv.Start.X, uv.Start.Timeline, common.UV, uvMode);
			yield return new CurveChannel("uvStart.y", uv.Start.Y, uv.Start.Timeline, common.UV, uvMode);
			yield return new CurveChannel("uvSize.x", uv.Size.X, uv.Size.Timeline, common.UV, uvMode);
			yield return new CurveChannel("uvSize.y", uv.Size.Y, uv.Size.Timeline, common.UV, uvMode);

			foreach (var slot in Colors(node.DrawingValues))
			{
				if (slot.Standard == null) continue;
				var prefix = slot.Name == "all" ? "color." : $"color.{slot.Name}.";
				var curve = slot.Standard.FCurve.FCurve;
				const int colorMode = (int)StandardColorType.FCurve;
				yield return new CurveChannel(prefix + "r", curve.R, curve.Timeline, slot.Mode, colorMode);
				yield return new CurveChannel(prefix + "g", curve.G, curve.Timeline, slot.Mode, colorMode);
				yield return new CurveChannel(prefix + "b", curve.B, curve.Timeline, slot.Mode, colorMode);
				yield return new CurveChannel(prefix + "a", curve.A, curve.Timeline, slot.Mode, colorMode);
			}
		}

		CurveChannel Channel(string id, string name) =>
			Curves(EffectNode(id)).FirstOrDefault(c => c.Name == name) ?? throw new McpException("Unknown channel. Check get_appearance for curveChannels.");

		static CurveInfo ReadCurve(CurveChannel channel, int? sample = null)
		{
			var curve = channel.Curve;
			var keys = curve.Keys.Select(k => new Keyframe(k.Frame, k.ValueAsFloat, k.InterpolationType.ToString(),
				new Handle(k.LeftX, k.LeftY), new Handle(k.RightX, k.RightY))).ToArray();
			return new CurveInfo(channel.Name, channel.Selector.GetValueAsInt() == channel.Mode, channel.Timeline.Value.ToString(),
				curve.StartType.Value.ToString(), curve.EndType.Value.ToString(), curve.Sampling.Value,
				curve.OffsetMin.Value, curve.OffsetMax.Value, keys, sample.HasValue ? curve.GetValue(sample.Value) : null);
		}

		[McpServerTool(Name = "get_curve", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Read F-curve keys, handles, timeline, edges and optional sample at an integer frame or lifetime percent. Use get_appearance for channels.")]
		public Task<CurveInfo> GetCurve(
			[Description("Target node ID from list_nodes.")] string id,
			[Description("Channel name from get_appearance curveChannels (e.g. position.x, rotation.z, scale.uniform, uvStart.x, color.a).")] string channel,
			CancellationToken cancellationToken,
			[Description("Optional integer frame or lifetime percent to evaluate.")] int? sample = null)
		{
			return editor.InvokeAsync(() => ReadCurve(Channel(id, channel), sample), cancellationToken);
		}

		static FCurveKey<T> BuildKey<T>(Keyframe key, T value) where T : struct, IComparable<T>, IEquatable<T>
		{
			var result = new FCurveKey<T>(key.Frame, value);
			result.SetInterpolationType(Option<FCurveInterpolation>(key.Interpolation));
			if (key.Left != null) result.SetLeftDirectly(key.Left.X, key.Left.Y);
			if (key.Right != null) result.SetRightDirectly(key.Right.X, key.Right.Y);
			return result;
		}

		static Action PrepareKeys(IFCurve curve, Keyframe[] keys)
		{
			int previous = -1;
			foreach (var key in keys)
			{
				if (key == null || key.Frame <= previous || key.Frame > 1000000 || !float.IsFinite(key.Value))
					throw new McpException("Use finite values and increasing, unique frames between 0 and 1000000.");
				if (key.Left != null && (!float.IsFinite(key.Left.X) || !float.IsFinite(key.Left.Y) || key.Left.X > key.Frame) ||
					key.Right != null && (!float.IsFinite(key.Right.X) || !float.IsFinite(key.Right.Y) || key.Right.X < key.Frame))
					throw new McpException("Handles require finite coordinates with left.x <= frame <= right.x.");
				previous = key.Frame;
			}

			if (curve is FCurve<int> color)
			{
				if (keys.Any(k => k.Value < 0 || k.Value > 255 || k.Value != MathF.Truncate(k.Value)))
					throw new McpException("Color keys must be integers between 0 and 255.");
				var points = keys.Select(k => BuildKey(k, (int)k.Value)).ToArray();
				return () => color.SetKeys(points);
			}

			var floats = keys.Select(k => BuildKey(k, k.Value)).ToArray();
			return () => ((FCurve<float>)curve).SetKeys(floats);
		}

		[McpServerTool(Name = "set_curve", OpenWorld = false, UseStructuredContent = true)]
		[Description("Replace one F-curve's sorted keys and activate the F-curve mode by default. Keys: [{frame, value, interpolation:'Linear'|'Bezier', left?:{x,y}, right?:{x,y}}]. [] clears keys.")]
		public Task<CurveInfo> SetCurve(
			[Description("Target node ID from list_nodes.")] string id,
			[Description("Channel name from get_appearance curveChannels (e.g. position.x, rotation.y, scale.uniform, color.a).")] string channel,
			[Description("Sorted unique-frame keys [{frame, value, interpolation?:'Linear'|'Bezier', left?:{x,y}, right?:{x,y}}].")] Keyframe[] keys,
			CancellationToken cancellationToken,
			[Description("Timeline mode (shared by sibling channels): Time or Percent.")] string timeline = null,
			[Description("Edge before first key: Constant, Loop or LoopInversely.")] string startEdge = null,
			[Description("Edge after last key: Constant, Loop or LoopInversely.")] string endEdge = null,
			[Description("Sampling resolution integer in [1, 1000000].")] int? sampling = null,
			[Description("Minimum random offset (<= offsetMax).")] float? offsetMin = null,
			[Description("Maximum random offset (>= offsetMin).")] float? offsetMax = null,
			[Description("Switch the property's mode to FCurve (default true).")] bool activate = true)
		{
			return editor.InvokeAsync(() =>
			{
				var target = Channel(id, channel);
				var curve = target.Curve;
				if (keys == null) throw new McpException("Provide an array of keys.");
				var setKeys = PrepareKeys(curve, keys);
				var mode = timeline == null ? target.Timeline.Value : Option<FCurveTimelineMode>(timeline);
				var start = startEdge == null ? curve.StartType.Value : Option<FCurveEdge>(startEdge);
				var end = endEdge == null ? curve.EndType.Value : Option<FCurveEdge>(endEdge);
				var min = offsetMin ?? curve.OffsetMin.Value;
				var max = offsetMax ?? curve.OffsetMax.Value;
				if (min > max || !float.IsFinite(min) || !float.IsFinite(max)) throw new McpException("Invalid offset range.");
				if (sampling < 1 || sampling > 1000000) throw new McpException("Sampling must be between 1 and 1000000.");
				Edit(() =>
				{
					target.Timeline.Value = mode;
					curve.StartType.Value = start;
					curve.EndType.Value = end;
					if (sampling.HasValue) curve.Sampling.Value = sampling.Value;
					curve.OffsetMin.Value = min;
					curve.OffsetMax.Value = max;
					setKeys();
					if (activate) target.Selector.SetValue(target.Mode);
				});
				return ReadCurve(target);
			}, cancellationToken);
		}
	}
}
