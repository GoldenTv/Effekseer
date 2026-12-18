using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Effekseer.Command;
using Effekseer.Data;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Value = Effekseer.Data.Value;
using Renderer = Effekseer.Data.RendererValues.ParamaterType;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		Node EffectNode(string id) => Find(id).Node as Node ?? throw new McpException("Choose a child of the root.");

		static T Option<T>(string text) where T : struct, Enum
		{
			foreach (var value in Enum.GetValues<T>())
			{
				if (value.ToString().Equals(text, StringComparison.OrdinalIgnoreCase)) return value;
			}
			throw new McpException($"Expected one of {string.Join(", ", Enum.GetNames<T>())}.");
		}

		static void Edit(Action apply)
		{
			CommandManager.StartCollection();
			var before = CommandManager.UndoCount;
			try
			{
				apply();
			}
			catch
			{
				CommandManager.EndCollection();
				if (CommandManager.UndoCount > before) CommandManager.Undo(removeCommand: true);
				throw;
			}
			CommandManager.EndCollection();
		}

		public sealed record Appearance(string Id, string Renderer, ColorInfo[] Colors, TextureInfo[] Textures,
			MaterialInfo Material, string[] CurveChannels);

		[McpServerTool(Name = "get_appearance", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Inspect this node's rendering settings, named color and texture slots, exposed material inputs and editable F-curve channels.")]
		public Task<Appearance> GetAppearance(string id, CancellationToken cancellationToken)
		{
			return editor.InvokeAsync(() =>
			{
				var node = EffectNode(id);
				return new Appearance(id, node.DrawingValues.Type.Value.ToString(), Colors(node.DrawingValues).Select(ReadColor).ToArray(),
					Textures(node).Select(ReadTexture).ToArray(), ReadMaterial(node.RendererCommonValues), Curves(node).Select(c => c.Name).ToArray());
			}, cancellationToken);
		}

		record ColorSlot(string Name, Value.EnumBase Mode, Value.Color Fixed, Value.ColorWithRandom Random,
			ColorEasingParamater Easing, StandardColor Standard = null);

		static ColorSlot StandardSlot(string name, StandardColor color) =>
			new ColorSlot(name, color.Type, color.Fixed, color.Random, color.Easing, color);

		static IEnumerable<ColorSlot> Colors(RendererValues drawing)
		{
			switch (drawing.Type.Value)
			{
				case Renderer.Sprite:
				case Renderer.Model:
					yield return StandardSlot("all", drawing.ColorAll);
					break;
				case Renderer.Ribbon:
					var ribbon = drawing.Ribbon;
					yield return new ColorSlot("all", ribbon.ColorAll, ribbon.ColorAll_Fixed, ribbon.ColorAll_Random, ribbon.ColorAll_Easing);
					break;
				case Renderer.Ring:
					var ring = drawing.Ring;
					yield return new ColorSlot("outer", ring.OuterColor, ring.OuterColor_Fixed, ring.OuterColor_Random, ring.OuterColor_Easing);
					yield return new ColorSlot("center", ring.CenterColor, ring.CenterColor_Fixed, ring.CenterColor_Random, ring.CenterColor_Easing);
					yield return new ColorSlot("inner", ring.InnerColor, ring.InnerColor_Fixed, ring.InnerColor_Random, ring.InnerColor_Easing);
					break;
				case Renderer.Track:
					yield return StandardSlot("left", drawing.TrailColorLeft);
					yield return StandardSlot("leftMiddle", drawing.TrailColorLeftMiddle);
					yield return StandardSlot("center", drawing.TrailColorCenter);
					yield return StandardSlot("centerMiddle", drawing.TrailColorCenterMiddle);
					yield return StandardSlot("right", drawing.TrailColorRight);
					yield return StandardSlot("rightMiddle", drawing.TrailColorRightMiddle);
					break;
			}
		}

		public sealed record GradientColorMarker(float Position, float R, float G, float B, float Intensity = 1.0f);
		public sealed record GradientAlphaMarker(float Position, float Alpha);
		public sealed record GradientSpec(GradientColorMarker[] ColorMarkers, GradientAlphaMarker[] AlphaMarkers);
		public sealed record ColorRange(string Space, int[] Min, int[] Max);
		public sealed record ColorInfo(string Slot, string Mode, string ColorSpace, int[] FixedRgba, ColorRange Random, ColorRange Start, ColorRange End, GradientSpec Gradient);

		static GradientSpec ReadGradient(Value.Gradient gradient)
		{
			var state = gradient.GetValue();
			return new GradientSpec(
				state.ColorMarkers.Select(m => new GradientColorMarker(m.Position, m.ColorR, m.ColorG, m.ColorB, m.Intensity)).ToArray(),
				state.AlphaMarkers.Select(m => new GradientAlphaMarker(m.Position, m.Alpha)).ToArray());
		}

		static Value.Gradient.State BuildGradientState(GradientSpec spec)
		{
			if (spec == null || spec.ColorMarkers == null || spec.ColorMarkers.Length == 0 || spec.AlphaMarkers == null || spec.AlphaMarkers.Length == 0)
				throw new McpException("Gradient requires at least one colorMarker and one alphaMarker.");
			if (spec.ColorMarkers.Length > 16 || spec.AlphaMarkers.Length > 16)
				throw new McpException("Gradient supports at most 16 colorMarkers and 16 alphaMarkers.");
			foreach (var c in spec.ColorMarkers)
			{
				if (c == null || !float.IsFinite(c.Position) || c.Position < 0 || c.Position > 1 ||
					!float.IsFinite(c.R) || c.R < 0 || c.R > 1 ||
					!float.IsFinite(c.G) || c.G < 0 || c.G > 1 ||
					!float.IsFinite(c.B) || c.B < 0 || c.B > 1 ||
					!float.IsFinite(c.Intensity) || c.Intensity < 0)
					throw new McpException("Color markers require position, r, g, b in [0,1] and nonnegative finite intensity.");
			}
			foreach (var a in spec.AlphaMarkers)
			{
				if (a == null || !float.IsFinite(a.Position) || a.Position < 0 || a.Position > 1 ||
					!float.IsFinite(a.Alpha) || a.Alpha < 0 || a.Alpha > 1)
					throw new McpException("Alpha markers require position and alpha in [0,1].");
			}
			return new Value.Gradient.State
			{
				ColorMarkers = spec.ColorMarkers.OrderBy(m => m.Position)
					.Select(m => new Value.Gradient.ColorMarker { Position = m.Position, ColorR = m.R, ColorG = m.G, ColorB = m.B, Intensity = m.Intensity }).ToArray(),
				AlphaMarkers = spec.AlphaMarkers.OrderBy(m => m.Position)
					.Select(m => new Value.Gradient.AlphaMarker { Position = m.Position, Alpha = m.Alpha }).ToArray(),
			};
		}

		static ColorRange Range(Value.ColorWithRandom color) => new ColorRange(color.ColorSpace.ToString(),
			[color.R.Min, color.G.Min, color.B.Min, color.A.Min], [color.R.Max, color.G.Max, color.B.Max, color.A.Max]);

		static ColorInfo ReadColor(ColorSlot slot)
		{
			var mode = (StandardColorType)slot.Mode.GetValueAsInt();
			var space = mode switch
			{
				StandardColorType.Random => slot.Random.ColorSpace.ToString(),
				StandardColorType.Easing => slot.Easing.Start.ColorSpace.ToString(),
				StandardColorType.Gradient => "RGBA",
				_ => slot.Fixed.ColorSpace.ToString(),
			};
			return new ColorInfo(slot.Name, mode.ToString(), space,
				[slot.Fixed.R.Value, slot.Fixed.G.Value, slot.Fixed.B.Value, slot.Fixed.A.Value],
				mode == StandardColorType.Random ? Range(slot.Random) : null,
				mode == StandardColorType.Easing ? Range(slot.Easing.Start) : null,
				mode == StandardColorType.Easing ? Range(slot.Easing.End) : null,
				mode == StandardColorType.Gradient && slot.Standard != null ? ReadGradient(slot.Standard.Gradient) : null);
		}

		static void SetRange(Value.ColorWithRandom color, int[] min, int[] max, ColorSpace space)
		{
			color.SetColorSpace(space, false, false);
			color.SetMin(min[0], min[1], min[2], min[3]);
			color.SetMax(max[0], max[1], max[2], max[3]);
		}

		public sealed record ColorResult(ColorInfo[] Colors);

		[McpServerTool(Name = "set_color", OpenWorld = false, UseStructuredContent = true)]
		[Description("Set node color. Modes: Fixed (uses rgba), Random (min=rgba, max=endRgba), Easing (start=rgba, end=endRgba), Gradient (Sprite/Model/Track only; uses gradient). " +
			"colorSpace: RGBA (0-255 each) or HSVA (hue 0-252, S/V/A 0-255). Use set_curve for FCurve mode.")]
		public Task<ColorResult> SetColor(
			[Description("Target node ID from list_nodes.")] string id,
			CancellationToken cancellationToken,
			[Description("4 integers [r,g,b,a] (or [h,s,v,a] when colorSpace=HSVA): fixed color, Random min, or Easing start.")] int[] rgba = null,
			[Description("Color slot: all, Ring(outer/center/inner), Track(left/leftMiddle/center/centerMiddle/right/rightMiddle).")] string slot = "all",
			[Description("Color mode: Fixed, Random, Easing or Gradient.")] string mode = "Fixed",
			[Description("4 integers [r,g,b,a] (or [h,s,v,a]): Random max or Easing end.")] int[] endRgba = null,
			[Description("Color space: RGBA or HSVA (hue 0-252).")] string colorSpace = "RGBA",
			[Description("Gradient object {colorMarkers:[{position,r,g,b,intensity}], alphaMarkers:[{position,alpha}]} (values in 0-1, intensity>=0).")] GradientSpec gradient = null)
		{
			return editor.InvokeAsync(() =>
			{
				var slots = Colors(EffectNode(id).DrawingValues).Where(c => slot == "all" || c.Name == slot).ToArray();
				if (slots.Length == 0) throw new McpException("Unknown color slot. Inspect get_appearance.");
				var type = Option<StandardColorType>(mode);
				if (type == StandardColorType.FCurve)
					throw new McpException("Use set_curve for color F-curves.");
				if (type == StandardColorType.Gradient)
				{
					if (rgba != null || endRgba != null)
						throw new McpException("Provide gradient (not rgba/endRgba) when mode is Gradient.");
					if (slots.Any(s => s.Standard == null))
						throw new McpException("Gradient color is only supported on Sprite, Model and Track nodes.");
					var state = BuildGradientState(gradient);
					Edit(() =>
					{
						foreach (var color in slots)
						{
							color.Mode.SetValue((int)StandardColorType.Gradient);
							color.Standard.Gradient.SetValue(state);
						}
					});
					return new ColorResult(slots.Select(ReadColor).ToArray());
				}
				if (gradient != null)
					throw new McpException("gradient is only used when mode is Gradient.");

				var space = Option<ColorSpace>(colorSpace);
				int maxFirst = space == ColorSpace.HSVA ? 252 : 255;
				bool Valid(int[] values) => values?.Length == 4 && values[0] >= 0 && values[0] <= maxFirst && values.Skip(1).All(v => v >= 0 && v <= 255);
				if (!Valid(rgba) || (type == StandardColorType.Fixed ? endRgba != null : !Valid(endRgba)))
					throw new McpException($"Provide 4 integer channels in [0,{maxFirst}] for ch0 and [0,255] for ch1–3, and endRgba only for Easing or Random.");
				if (type == StandardColorType.Random && rgba.Where((v, i) => v > endRgba[i]).Any())
					throw new McpException("Each minimum channel must be at most its maximum.");
				Edit(() =>
				{
					foreach (var color in slots)
					{
						color.Mode.SetValue((int)type);
						switch (type)
						{
							case StandardColorType.Fixed:
								color.Fixed.SetColorSpace(space, false, false);
								color.Fixed.SetValue(rgba[0], rgba[1], rgba[2], rgba[3]);
								break;
							case StandardColorType.Random:
								SetRange(color.Random, rgba, endRgba, space);
								break;
							case StandardColorType.Easing:
								SetRange(color.Easing.Start, rgba, rgba, space);
								SetRange(color.Easing.End, endRgba, endRgba, space);
								break;
						}
					}
				});
				return new ColorResult(slots.Select(ReadColor).ToArray());
			}, cancellationToken);
		}
	}
}
