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

		public sealed record ColorRange(string Space, int[] Min, int[] Max);
		public sealed record ColorInfo(string Slot, string Mode, int[] FixedRgba, ColorRange Random, ColorRange Start, ColorRange End);

		static ColorRange Range(Value.ColorWithRandom color) => new ColorRange(color.ColorSpace.ToString(),
			[color.R.Min, color.G.Min, color.B.Min, color.A.Min], [color.R.Max, color.G.Max, color.B.Max, color.A.Max]);

		static ColorInfo ReadColor(ColorSlot slot)
		{
			var mode = (StandardColorType)slot.Mode.GetValueAsInt();
			return new ColorInfo(slot.Name, mode.ToString(), slot.Fixed.GetBytes().Select(v => (int)v).ToArray(),
				mode == StandardColorType.Random ? Range(slot.Random) : null,
				mode == StandardColorType.Easing ? Range(slot.Easing.Start) : null,
				mode == StandardColorType.Easing ? Range(slot.Easing.End) : null);
		}

		static void SetRange(Value.ColorWithRandom color, int[] min, int[] max)
		{
			color.SetColorSpace(ColorSpace.RGBA, false, false);
			color.SetMin(min[0], min[1], min[2], min[3]);
			color.SetMax(max[0], max[1], max[2], max[3]);
		}

		public sealed record ColorResult(ColorInfo[] Colors);

		[McpServerTool(Name = "set_color", OpenWorld = false, UseStructuredContent = true)]
		[Description("Set RGBA [r,g,b,a] using integers 0–255. Fixed uses rgba alone. Easing uses rgba and endRgba. Random uses them as min and max. Slot all covers all ring bands or track colors. Use set_curve for color F-curves.")]
		public Task<ColorResult> SetColor(string id, int[] rgba, CancellationToken cancellationToken, string slot = "all",
			string mode = "Fixed", int[] endRgba = null)
		{
			return editor.InvokeAsync(() =>
			{
				var slots = Colors(EffectNode(id).DrawingValues).Where(c => slot == "all" || c.Name == slot).ToArray();
				if (slots.Length == 0) throw new McpException("Unknown color slot. Inspect get_appearance.");
				var type = Option<StandardColorType>(mode);
				if (type is not (StandardColorType.Fixed or StandardColorType.Random or StandardColorType.Easing))
					throw new McpException("Use Fixed, Random or Easing.");
				static bool Valid(int[] values) => values?.Length == 4 && values.All(v => v >= 0 && v <= 255);
				if (!Valid(rgba) || (type == StandardColorType.Fixed ? endRgba != null : !Valid(endRgba)))
					throw new McpException("Provide RGBA channels in [0,255] and an endRgba only for Easing or Random.");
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
								color.Fixed.SetColorSpace(ColorSpace.RGBA, false, false);
								color.Fixed.SetValue(rgba[0], rgba[1], rgba[2], rgba[3]);
								break;
							case StandardColorType.Random:
								SetRange(color.Random, rgba, endRgba);
								break;
							case StandardColorType.Easing:
								SetRange(color.Easing.Start, rgba, rgba);
								SetRange(color.Easing.End, endRgba, endRgba);
								break;
						}
					}
				});
				return new ColorResult(slots.Select(ReadColor).ToArray());
			}, cancellationToken);
		}
	}
}
