using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Effekseer.Data;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Value = Effekseer.Data.Value;
using Renderer = Effekseer.Data.RendererValues.ParamaterType;
using UVType = Effekseer.Data.RendererCommonValues.UVType;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		public sealed record RendererInfo(string Type, string RenderingOrder, string Billboard,
			string SpriteColorMode, int[][] SpriteCornerColors, string SpritePositionMode, float[][] SpriteCornerPositions,
			string RingShape, int? VertexCount, string OuterMode, float[] OuterFixed, string InnerMode, float[] InnerFixed,
			string CenterRatioMode, float? CenterRatioFixed, float? StartingFade, float? EndingFade,
			float? StartingAngleFixed, float? EndingAngleFixed,
			bool? ViewpointDependent, string RibbonColorMode, int[][] RibbonColors, string RibbonPositionMode, float[] RibbonPositions,
			int? SplineDivision, string TrailSmoothing, string TrailTimeSource, string UvTileType, float? TileLength,
			int? TileEdgeHead, int? TileEdgeTail, float[] TileLoopingArea,
			float[] TrackSizes,
			string ModelReference, string ModelPath, int? ExternalModelIndex, string Culling);

		public sealed record UvInfo(string Slot, string Mode, float[] FixedStart, float[] FixedSize,
			float[] AnimStart, float[] AnimSize, int? FrameLength, bool? FrameLengthInfinite, int? FrameCountX, int? FrameCountY,
			string LoopType, IntRange StartSheet, string Interpolation,
			Vec2Range ScrollStart, Vec2Range ScrollSize, Vec2Range ScrollSpeed,
			int? FlipHorizontalProbability, string TextureReferenceTarget);

		public sealed record AdvancedRendererInfo(string FadeInType, float? FadeInFrame, string FadeInStartSpeed, string FadeInEndSpeed,
			string FadeOutType, float? FadeOutFrame, string FadeOutStartSpeed, string FadeOutEndSpeed,
			string ColorInheritType, float UvDistortionIntensity, string BlendType, float BlendUvDistortionIntensity,
			bool AlphaCutoffEnabled, string AlphaCutoffType, float AlphaCutoffThreshold, float EdgeThreshold, int[] EdgeColor, float EdgeColorScaling,
			bool FalloffEnabled, string FalloffBlendType, int[] FalloffBeginColor, int[] FalloffEndColor, float FalloffPow,
			bool SoftParticleEnabled, float SoftParticleDistance, float SoftParticleDistanceNear, float SoftParticleDistanceNearOffset);

		static int[] ReadColorBytes(Value.Color c) => [c.R.Value, c.G.Value, c.B.Value, c.A.Value];

		static void ApplyColorBytes(Value.Color target, int[] rgba, string label)
		{
			if (rgba == null || rgba.Length != 4 || rgba.Any(v => v < 0 || v > 255))
				throw new McpException($"{label} must be 4 integers in [0,255].");
			target.SetColorSpace(ColorSpace.RGBA, false, false);
			target.SetValue(rgba[0], rgba[1], rgba[2], rgba[3]);
		}

		static RendererInfo ReadRenderer(Node node)
		{
			var d = node.DrawingValues;
			var t = d.Type.Value;
			var uvTile = t is Renderer.Ribbon or Renderer.Track ? d.TextureUVType : null;
			return new RendererInfo(
				t.ToString(),
				t == Renderer.Sprite ? d.Sprite.RenderingOrder.Value.ToString() : t == Renderer.Ring ? d.Ring.RenderingOrder.Value.ToString() : null,
				t == Renderer.Sprite ? d.Sprite.Billboard.Value.ToString() : t == Renderer.Ring ? d.Ring.Billboard.Value.ToString() : t == Renderer.Model ? d.Model.Billboard.Value.ToString() : null,
				t == Renderer.Sprite ? d.Sprite.Color.Value.ToString() : null,
				t == Renderer.Sprite ? [ReadColorBytes(d.Sprite.Color_Fixed_LL), ReadColorBytes(d.Sprite.Color_Fixed_LR), ReadColorBytes(d.Sprite.Color_Fixed_UL), ReadColorBytes(d.Sprite.Color_Fixed_UR)] : null,
				t == Renderer.Sprite ? d.Sprite.Position.Value.ToString() : null,
				t == Renderer.Sprite ? [ReadVec2(d.Sprite.Position_Fixed_LL), ReadVec2(d.Sprite.Position_Fixed_LR), ReadVec2(d.Sprite.Position_Fixed_UL), ReadVec2(d.Sprite.Position_Fixed_UR)] : null,
				t == Renderer.Ring ? d.Ring.RingShape.Type.Value.ToString() : null,
				t == Renderer.Ring ? d.Ring.VertexCount.Value : null,
				t == Renderer.Ring ? d.Ring.Outer.Value.ToString() : null,
				t == Renderer.Ring ? ReadVec2(d.Ring.Outer_Fixed.Location) : null,
				t == Renderer.Ring ? d.Ring.Inner.Value.ToString() : null,
				t == Renderer.Ring ? ReadVec2(d.Ring.Inner_Fixed.Location) : null,
				t == Renderer.Ring ? d.Ring.CenterRatio.Value.ToString() : null,
				t == Renderer.Ring ? d.Ring.CenterRatio_Fixed.Value : null,
				t == Renderer.Ring ? d.Ring.RingShape.Crescent.StartingFade.Value : null,
				t == Renderer.Ring ? d.Ring.RingShape.Crescent.EndingFade.Value : null,
				t == Renderer.Ring ? d.Ring.RingShape.Crescent.StartingAngle_Fixed.Value : null,
				t == Renderer.Ring ? d.Ring.RingShape.Crescent.EndingAngle_Fixed.Value : null,
				t == Renderer.Ribbon ? d.Ribbon.ViewpointDependent.Value : null,
				t == Renderer.Ribbon ? d.Ribbon.Color.Value.ToString() : null,
				t == Renderer.Ribbon ? [ReadColorBytes(d.Ribbon.Color_Fixed_L), ReadColorBytes(d.Ribbon.Color_Fixed_R)] : null,
				t == Renderer.Ribbon ? d.Ribbon.Position.Value.ToString() : null,
				t == Renderer.Ribbon ? [d.Ribbon.Position_Fixed_L.Value, d.Ribbon.Position_Fixed_R.Value] : null,
				t == Renderer.Ribbon ? d.Ribbon.SplineDivision.Value : t == Renderer.Track ? d.Track.SplineDivision.Value : null,
				t == Renderer.Track ? d.TrailSmoothing.Value.ToString() : null,
				t is Renderer.Ribbon or Renderer.Track ? d.TrailTimeSource.Value.ToString() : null,
				uvTile?.Type.Value.ToString(),
				uvTile?.TileLength.Value,
				uvTile?.TileEdgeHead.Value,
				uvTile?.TileEdgeTail.Value,
				uvTile == null ? null : ReadVec2(uvTile.TileLoopingArea),
				t == Renderer.Track ? [d.Track.TrackSizeFor_Fixed.Value, d.Track.TrackSizeMiddle_Fixed.Value, d.Track.TrackSizeBack_Fixed.Value] : null,
				t == Renderer.Model ? d.Model.ModelReference.Value.ToString() : null,
				t == Renderer.Model ? d.Model.Model.RelativePath : null,
				t == Renderer.Model ? d.Model.ExternalModelIndex.Value : null,
				t == Renderer.Model ? d.Model.Culling.Value.ToString() : null);
		}

		[McpServerTool(Name = "set_renderer", OpenWorld = false, UseStructuredContent = true)]
		[Description("Configure renderer-specific settings for Sprite, Ring, Ribbon, Track or Model. Pass renderer to switch type first if needed.")]
		public Task<RendererInfo> SetRenderer(string id, CancellationToken cancellationToken,
			string renderer = null, string renderingOrder = null, string billboard = null,
			string spriteColorMode = null, int[] colorLL = null, int[] colorLR = null, int[] colorUL = null, int[] colorUR = null,
			string spritePositionMode = null, float[] posLL = null, float[] posLR = null, float[] posUL = null, float[] posUR = null,
			string ringShape = null, int? vertexCount = null,
			string outerMode = null, float[] outerFixed = null, Vec2Range outerInitial = null, Vec2Range outerVelocity = null, Vec2Range outerAcceleration = null,
			string innerMode = null, float[] innerFixed = null, Vec2Range innerInitial = null, Vec2Range innerVelocity = null, Vec2Range innerAcceleration = null,
			string centerRatioMode = null, float? centerRatioFixed = null, FloatRange centerRatioRandom = null,
			float? startingFade = null, float? endingFade = null, float? startingAngle = null, float? endingAngle = null,
			bool? viewpointDependent = null, string ribbonColorMode = null, int[] colorLeft = null, int[] colorRight = null,
			string ribbonPositionMode = null, float? posLeft = null, float? posRight = null,
			int? splineDivision = null, string trailSmoothing = null, string trailTimeSource = null,
			string uvTileType = null, float? tileLength = null, int? tileEdgeHead = null, int? tileEdgeTail = null, float[] tileLoopingArea = null,
			float? trackSizeFor = null, float? trackSizeMiddle = null, float? trackSizeBack = null,
			string modelReference = null, string modelPath = null, int? externalModelIndex = null, string culling = null)
		{
			return editor.InvokeAsync(() =>
			{
				var node = EffectNode(id);
				var d = node.DrawingValues;
				var type = renderer == null ? d.Type.Value : ParseRenderer(renderer);
				if (vertexCount.HasValue && (vertexCount < 3 || vertexCount > 256)) throw new McpException("vertexCount must be between 3 and 256.");
				if (splineDivision.HasValue && splineDivision < 1) throw new McpException("splineDivision must be >= 1.");
				if (tileLength.HasValue && (!float.IsFinite(tileLength.Value) || tileLength < 0.1f)) throw new McpException("tileLength must be >= 0.1.");
				if (tileEdgeHead.HasValue && tileEdgeHead < 0) throw new McpException("tileEdgeHead must be >= 0.");
				if (tileEdgeTail.HasValue && tileEdgeTail < 0) throw new McpException("tileEdgeTail must be >= 0.");
				if (posLeft.HasValue && !float.IsFinite(posLeft.Value)) throw new McpException("posLeft must be finite.");
				if (posRight.HasValue && !float.IsFinite(posRight.Value)) throw new McpException("posRight must be finite.");
				if (centerRatioFixed.HasValue && (!float.IsFinite(centerRatioFixed.Value) || centerRatioFixed < 0 || centerRatioFixed > 1))
					throw new McpException("centerRatioFixed must be in [0,1].");
				if (startingFade.HasValue && (!float.IsFinite(startingFade.Value) || startingFade < 0 || startingFade > 360))
					throw new McpException("startingFade must be in [0,360].");
				if (endingFade.HasValue && (!float.IsFinite(endingFade.Value) || endingFade < 0 || endingFade > 360))
					throw new McpException("endingFade must be in [0,360].");
				if (externalModelIndex.HasValue && (externalModelIndex < 0 || externalModelIndex >= ExternalModelValues.SlotCount))
					throw new McpException($"externalModelIndex must be between 0 and {ExternalModelValues.SlotCount - 1}.");
				string resolvedModel = null;
				if (!string.IsNullOrEmpty(modelPath))
				{
					resolvedModel = ResolvePath(modelPath, ModelExtensions);
					if (!File.Exists(resolvedModel)) throw new McpException($"Model file not found: {resolvedModel}");
				}
				else if (modelPath != null)
				{
					resolvedModel = string.Empty;
				}

				Edit(() =>
				{
					d.Type.Value = type;
					switch (type)
					{
						case Renderer.Sprite:
							var sp = d.Sprite;
							if (renderingOrder != null) sp.RenderingOrder.Value = Option<RenderingOrder>(renderingOrder);
							if (billboard != null) sp.Billboard.Value = Option<RendererValues.BillboardType>(billboard);
							if (spriteColorMode != null) sp.Color.Value = Option<RendererValues.SpriteParamater.ColorType>(spriteColorMode);
							if (colorLL != null) ApplyColorBytes(sp.Color_Fixed_LL, colorLL, "colorLL");
							if (colorLR != null) ApplyColorBytes(sp.Color_Fixed_LR, colorLR, "colorLR");
							if (colorUL != null) ApplyColorBytes(sp.Color_Fixed_UL, colorUL, "colorUL");
							if (colorUR != null) ApplyColorBytes(sp.Color_Fixed_UR, colorUR, "colorUR");
							if (spritePositionMode != null) sp.Position.Value = Option<RendererValues.SpriteParamater.PositionType>(spritePositionMode);
							if (posLL != null) ApplyVec2(sp.Position_Fixed_LL, posLL, "posLL");
							if (posLR != null) ApplyVec2(sp.Position_Fixed_LR, posLR, "posLR");
							if (posUL != null) ApplyVec2(sp.Position_Fixed_UL, posUL, "posUL");
							if (posUR != null) ApplyVec2(sp.Position_Fixed_UR, posUR, "posUR");
							break;

						case Renderer.Ring:
							var rg = d.Ring;
							if (ringShape != null) rg.RingShape.Type.Value = Option<RingShapeType>(ringShape);
							if (renderingOrder != null) rg.RenderingOrder.Value = Option<RenderingOrder>(renderingOrder);
							if (billboard != null) rg.Billboard.Value = Option<RendererValues.BillboardType>(billboard);
							if (vertexCount.HasValue) rg.VertexCount.Value = vertexCount.Value;
							if (outerMode != null) rg.Outer.Value = Option<RendererValues.RingParamater.LocationType>(outerMode);
							if (outerFixed != null) ApplyVec2(rg.Outer_Fixed.Location, outerFixed, "outerFixed");
							if (outerInitial != null) ApplyVec2Range(rg.Outer_PVA.Location, outerInitial, "outerInitial");
							if (outerVelocity != null) ApplyVec2Range(rg.Outer_PVA.Velocity, outerVelocity, "outerVelocity");
							if (outerAcceleration != null) ApplyVec2Range(rg.Outer_PVA.Acceleration, outerAcceleration, "outerAcceleration");
							if (innerMode != null) rg.Inner.Value = Option<RendererValues.RingParamater.LocationType>(innerMode);
							if (innerFixed != null) ApplyVec2(rg.Inner_Fixed.Location, innerFixed, "innerFixed");
							if (innerInitial != null) ApplyVec2Range(rg.Inner_PVA.Location, innerInitial, "innerInitial");
							if (innerVelocity != null) ApplyVec2Range(rg.Inner_PVA.Velocity, innerVelocity, "innerVelocity");
							if (innerAcceleration != null) ApplyVec2Range(rg.Inner_PVA.Acceleration, innerAcceleration, "innerAcceleration");
							if (centerRatioMode != null) rg.CenterRatio.Value = Option<RendererValues.RingParamater.CenterRatioType>(centerRatioMode);
							if (centerRatioFixed.HasValue) rg.CenterRatio_Fixed.Value = centerRatioFixed.Value;
							if (centerRatioRandom != null) ApplyFloatRange(rg.CenterRatio_Random, centerRatioRandom, "centerRatioRandom", 0f, 1f);
							if (startingFade.HasValue) rg.RingShape.Crescent.StartingFade.Value = startingFade.Value;
							if (endingFade.HasValue) rg.RingShape.Crescent.EndingFade.Value = endingFade.Value;
							if (startingAngle.HasValue)
							{
								if (!float.IsFinite(startingAngle.Value)) throw new McpException("startingAngle must be finite.");
								rg.RingShape.Crescent.StartingAngle.Value = FixedRandomEasingType.Fixed;
								rg.RingShape.Crescent.StartingAngle_Fixed.Value = startingAngle.Value;
							}
							if (endingAngle.HasValue)
							{
								if (!float.IsFinite(endingAngle.Value)) throw new McpException("endingAngle must be finite.");
								rg.RingShape.Crescent.EndingAngle.Value = FixedRandomEasingType.Fixed;
								rg.RingShape.Crescent.EndingAngle_Fixed.Value = endingAngle.Value;
							}
							break;

						case Renderer.Ribbon:
							var rb = d.Ribbon;
							if (viewpointDependent.HasValue) rb.ViewpointDependent.Value = viewpointDependent.Value;
							if (ribbonColorMode != null) rb.Color.Value = Option<RendererValues.RibbonParamater.ColorType>(ribbonColorMode);
							if (colorLeft != null) ApplyColorBytes(rb.Color_Fixed_L, colorLeft, "colorLeft");
							if (colorRight != null) ApplyColorBytes(rb.Color_Fixed_R, colorRight, "colorRight");
							if (ribbonPositionMode != null) rb.Position.Value = Option<RendererValues.RibbonParamater.PositionType>(ribbonPositionMode);
							if (posLeft.HasValue) rb.Position_Fixed_L.Value = posLeft.Value;
							if (posRight.HasValue) rb.Position_Fixed_R.Value = posRight.Value;
							if (splineDivision.HasValue) rb.SplineDivision.Value = splineDivision.Value;
							if (trailTimeSource != null) d.TrailTimeSource.Value = Option<TrailTimeSourceType>(trailTimeSource);
							if (uvTileType != null) d.TextureUVType.Type.Value = Option<TextureUVType>(uvTileType);
							if (tileLength.HasValue) d.TextureUVType.TileLength.Value = tileLength.Value;
							if (tileEdgeHead.HasValue) d.TextureUVType.TileEdgeHead.Value = tileEdgeHead.Value;
							if (tileEdgeTail.HasValue) d.TextureUVType.TileEdgeTail.Value = tileEdgeTail.Value;
							if (tileLoopingArea != null) ApplyVec2(d.TextureUVType.TileLoopingArea, tileLoopingArea, "tileLoopingArea");
							break;

						case Renderer.Track:
							var tr = d.Track;
							if (trackSizeFor.HasValue)
							{
								if (!float.IsFinite(trackSizeFor.Value) || trackSizeFor < 0) throw new McpException("trackSizeFor must be >= 0.");
								tr.TrackSizeFor.Value = TrackSizeType.Fixed;
								tr.TrackSizeFor_Fixed.Value = trackSizeFor.Value;
							}
							if (trackSizeMiddle.HasValue)
							{
								if (!float.IsFinite(trackSizeMiddle.Value) || trackSizeMiddle < 0) throw new McpException("trackSizeMiddle must be >= 0.");
								tr.TrackSizeMiddle.Value = TrackSizeType.Fixed;
								tr.TrackSizeMiddle_Fixed.Value = trackSizeMiddle.Value;
							}
							if (trackSizeBack.HasValue)
							{
								if (!float.IsFinite(trackSizeBack.Value) || trackSizeBack < 0) throw new McpException("trackSizeBack must be >= 0.");
								tr.TrackSizeBack.Value = TrackSizeType.Fixed;
								tr.TrackSizeBack_Fixed.Value = trackSizeBack.Value;
							}
							if (splineDivision.HasValue) tr.SplineDivision.Value = splineDivision.Value;
							if (trailSmoothing != null) d.TrailSmoothing.Value = Option<TrailSmoothingType>(trailSmoothing);
							if (trailTimeSource != null) d.TrailTimeSource.Value = Option<TrailTimeSourceType>(trailTimeSource);
							if (uvTileType != null) d.TextureUVType.Type.Value = Option<TextureUVType>(uvTileType);
							if (tileLength.HasValue) d.TextureUVType.TileLength.Value = tileLength.Value;
							if (tileEdgeHead.HasValue) d.TextureUVType.TileEdgeHead.Value = tileEdgeHead.Value;
							if (tileEdgeTail.HasValue) d.TextureUVType.TileEdgeTail.Value = tileEdgeTail.Value;
							if (tileLoopingArea != null) ApplyVec2(d.TextureUVType.TileLoopingArea, tileLoopingArea, "tileLoopingArea");
							break;

						case Renderer.Model:
							var md = d.Model;
							if (modelReference != null) md.ModelReference.Value = Option<ModelReferenceType>(modelReference);
							if (resolvedModel != null) md.Model.SetAbsolutePath(resolvedModel);
							if (externalModelIndex.HasValue) md.ExternalModelIndex.Value = externalModelIndex.Value;
							if (billboard != null) md.Billboard.Value = Option<RendererValues.BillboardType>(billboard);
							if (culling != null) md.Culling.Value = Option<CullingValues>(culling);
							break;
					}
				});
				return ReadRenderer(node);
			}, cancellationToken);
		}

		record UvTarget(string Slot, Value.Enum<UVType> Mode, RendererCommonValues.UVFixedParamater Fixed,
			RendererCommonValues.UVAnimationParamater Anim, Value.Enum<RendererCommonValues.FlipbookInterpolationType> Interp,
			RendererCommonValues.UVScrollParamater Scroll);

		static IEnumerable<UvTarget> UvTargets(Node node)
		{
			var rc = node.RendererCommonValues;
			yield return new UvTarget("color", rc.UV, rc.UVFixed, rc.UVAnimation.AnimationParams, rc.UVAnimation.FlipbookInterpolationType, rc.UVScroll);
			var adv = node.AdvancedRendererCommonValuesValues;
			yield return new UvTarget("alpha", adv.AlphaTextureParam.UV, adv.AlphaTextureParam.UVFixed, adv.AlphaTextureParam.UVAnimation, null, adv.AlphaTextureParam.UVScroll);
			yield return new UvTarget("uvDistortion", adv.UVDistortionTextureParam.UV, adv.UVDistortionTextureParam.UVFixed, adv.UVDistortionTextureParam.UVAnimation, null, adv.UVDistortionTextureParam.UVScroll);
			var bt = adv.BlendTextureParams;
			yield return new UvTarget("blend", bt.BlendTextureParam.UV, bt.BlendTextureParam.UVFixed, bt.BlendTextureParam.UVAnimation, null, bt.BlendTextureParam.UVScroll);
			yield return new UvTarget("blendAlpha", bt.BlendAlphaTextureParam.UV, bt.BlendAlphaTextureParam.UVFixed, bt.BlendAlphaTextureParam.UVAnimation, null, bt.BlendAlphaTextureParam.UVScroll);
			yield return new UvTarget("blendUvDistortion", bt.BlendUVDistortionTextureParam.UV, bt.BlendUVDistortionTextureParam.UVFixed, bt.BlendUVDistortionTextureParam.UVAnimation, null, bt.BlendUVDistortionTextureParam.UVScroll);
		}

		static UvInfo ReadUv(Node node, UvTarget t) => new UvInfo(
			t.Slot, t.Mode.Value.ToString(),
			ReadVec2(t.Fixed.Start), ReadVec2(t.Fixed.Size),
			ReadVec2(t.Anim.Start), ReadVec2(t.Anim.Size),
			t.Anim.FrameLength.Value.Value, t.Anim.FrameLength.Infinite.Value,
			t.Anim.FrameCountX.Value, t.Anim.FrameCountY.Value,
			t.Anim.LoopType.Value.ToString(), ReadIntRange(t.Anim.StartSheet),
			t.Interp?.Value.ToString(),
			ReadVec2Range(t.Scroll.Start), ReadVec2Range(t.Scroll.Size), ReadVec2Range(t.Scroll.Speed),
			t.Slot == "color" ? node.RendererCommonValues.UVFlipHorizontalProbability.Value : null,
			t.Slot == "color" ? node.RendererCommonValues.UVTextureReferenceTarget.Value.ToString() : null);

		static UvInfo[] ReadUvs(Node node) => UvTargets(node).Select(t => ReadUv(node, t)).ToArray();

		[McpServerTool(Name = "set_uv", OpenWorld = false, UseStructuredContent = true)]
		[Description("Configure UV settings for slot color, alpha, uvDistortion, blend, blendAlpha or blendUvDistortion. Modes: Default, Fixed, Animation, Scroll, FCurve (use set_curve for FCurve keys).")]
		public Task<UvInfo> SetUv(string id, CancellationToken cancellationToken, string slot = "color", string mode = null,
			float[] start = null, float[] size = null,
			int? frameLength = null, bool? frameLengthInfinite = null, int? frameCountX = null, int? frameCountY = null,
			string loopType = null, IntRange startSheet = null, string interpolation = null,
			Vec2Range scrollStart = null, Vec2Range scrollSize = null, Vec2Range scrollSpeed = null,
			int? flipHorizontalProbability = null, string textureReferenceTarget = null)
		{
			return editor.InvokeAsync(() =>
			{
				var node = EffectNode(id);
				var target = UvTargets(node).SingleOrDefault(u => u.Slot == slot)
					?? throw new McpException("Unknown UV slot. Use color, alpha, uvDistortion, blend, blendAlpha or blendUvDistortion.");
				var t = mode == null ? target.Mode.Value : Option<UVType>(mode);
				if (frameLength.HasValue && frameLength < 1) throw new McpException("frameLength must be >= 1.");
				if (frameCountX.HasValue && frameCountX < 1) throw new McpException("frameCountX must be >= 1.");
				if (frameCountY.HasValue && frameCountY < 1) throw new McpException("frameCountY must be >= 1.");
				if (flipHorizontalProbability.HasValue && (flipHorizontalProbability < 0 || flipHorizontalProbability > 100))
					throw new McpException("flipHorizontalProbability must be in [0,100].");

				Edit(() =>
				{
					target.Mode.Value = t;
					if (t == UVType.Fixed)
					{
						if (start != null) ApplyVec2(target.Fixed.Start, start, "start");
						if (size != null) ApplyVec2(target.Fixed.Size, size, "size");
					}
					else if (t == UVType.Animation)
					{
						if (start != null) ApplyVec2(target.Anim.Start, start, "start");
						if (size != null) ApplyVec2(target.Anim.Size, size, "size");
						if (frameLengthInfinite.HasValue) target.Anim.FrameLength.Infinite.Value = frameLengthInfinite.Value;
						if (frameLength.HasValue) { target.Anim.FrameLength.Infinite.Value = false; target.Anim.FrameLength.Value.Value = frameLength.Value; }
						if (frameCountX.HasValue) target.Anim.FrameCountX.Value = frameCountX.Value;
						if (frameCountY.HasValue) target.Anim.FrameCountY.Value = frameCountY.Value;
						if (loopType != null) target.Anim.LoopType.Value = Option<RendererCommonValues.LoopType>(loopType);
						if (startSheet != null) ApplyIntRange(target.Anim.StartSheet, startSheet, "startSheet", 0);
						if (interpolation != null)
						{
							if (target.Interp == null) throw new McpException("Flipbook interpolation is only supported on the color slot.");
							target.Interp.Value = Option<RendererCommonValues.FlipbookInterpolationType>(interpolation);
						}
					}
					else if (t == UVType.Scroll)
					{
						if (scrollStart != null) ApplyVec2Range(target.Scroll.Start, scrollStart, "scrollStart");
						if (scrollSize != null) ApplyVec2Range(target.Scroll.Size, scrollSize, "scrollSize");
						if (scrollSpeed != null) ApplyVec2Range(target.Scroll.Speed, scrollSpeed, "scrollSpeed");
					}
					if (flipHorizontalProbability.HasValue)
					{
						if (target.Slot != "color") throw new McpException("flipHorizontalProbability is only supported on the color slot.");
						node.RendererCommonValues.UVFlipHorizontalProbability.Value = flipHorizontalProbability.Value;
					}
					if (textureReferenceTarget != null)
					{
						if (target.Slot != "color") throw new McpException("textureReferenceTarget is only supported on the color slot.");
						node.RendererCommonValues.UVTextureReferenceTarget.Value = Option<UVTextureReferenceTargetType>(textureReferenceTarget);
					}
				});
				return ReadUv(node, target);
			}, cancellationToken);
		}

		static AdvancedRendererInfo ReadAdvanced(Node node)
		{
			var rc = node.RendererCommonValues;
			var adv = node.AdvancedRendererCommonValuesValues;
			var ac = adv.AlphaCutoffParam;
			var fo = adv.FalloffParam;
			var sp = adv.SoftParticleParams;
			return new AdvancedRendererInfo(
				rc.FadeInType.Value.ToString(), rc.FadeInType.Value == RendererCommonValues.FadeInMethod.Use ? rc.FadeIn.Frame.Value : null,
				rc.FadeIn.StartSpeed.Value.ToString(), rc.FadeIn.EndSpeed.Value.ToString(),
				rc.FadeOutType.Value.ToString(), rc.FadeOutType.Value != RendererCommonValues.FadeOutMethod.None ? rc.FadeOut.Frame.Value : null,
				rc.FadeOut.StartSpeed.Value.ToString(), rc.FadeOut.EndSpeed.Value.ToString(),
				rc.ColorInheritType.Value.ToString(),
				adv.UVDistortionTextureParam.UVDistortionIntensity.Value,
				adv.BlendTextureParams.BlendTextureParam.BlendType.Value.ToString(),
				adv.BlendTextureParams.BlendUVDistortionTextureParam.UVDistortionIntensity.Value,
				ac.Enabled.Value, ac.Type.Value.ToString(), ac.Fixed.Threshold.Value,
				ac.EdgeParam.EdgeThreshold.Value, ReadColorBytes(ac.EdgeParam.EdgeColor), ac.EdgeParam.EdgeColorScaling.Value,
				fo.Enabled.Value, fo.ColorBlendType.Value.ToString(), ReadColorBytes(fo.BeginColor), ReadColorBytes(fo.EndColor), fo.Pow.Value,
				sp.Enabled.Value, sp.Distance.Value, sp.DistanceNear.Value, sp.DistanceNearOffset.Value);
		}

		[McpServerTool(Name = "set_advanced_renderer", OpenWorld = false, UseStructuredContent = true)]
		[Description("Configure fade-in/out, color inheritance, UV distortion intensity, blend layer type, alpha cutoff/edge, falloff and soft particles in one undo step.")]
		public Task<AdvancedRendererInfo> SetAdvancedRenderer(string id, CancellationToken cancellationToken,
			string fadeInType = null, float? fadeInFrame = null, string fadeInStartSpeed = null, string fadeInEndSpeed = null,
			string fadeOutType = null, float? fadeOutFrame = null, string fadeOutStartSpeed = null, string fadeOutEndSpeed = null,
			string colorInheritType = null, float? uvDistortionIntensity = null, string blendType = null, float? blendUvDistortionIntensity = null,
			bool? alphaCutoffEnabled = null, string alphaCutoffType = null, float? alphaCutoffThreshold = null,
			float? edgeThreshold = null, int[] edgeColor = null, float? edgeColorScaling = null,
			bool? falloffEnabled = null, string falloffBlendType = null, int[] falloffBeginColor = null, int[] falloffEndColor = null, float? falloffPow = null,
			bool? softParticleEnabled = null, float? softParticleDistance = null, float? softParticleDistanceNear = null, float? softParticleDistanceNearOffset = null)
		{
			return editor.InvokeAsync(() =>
			{
				var node = EffectNode(id);
				var rc = node.RendererCommonValues;
				var adv = node.AdvancedRendererCommonValuesValues;
				if (fadeInFrame.HasValue && (!float.IsFinite(fadeInFrame.Value) || fadeInFrame < 0)) throw new McpException("fadeInFrame must be >= 0.");
				if (fadeOutFrame.HasValue && (!float.IsFinite(fadeOutFrame.Value) || fadeOutFrame < 0)) throw new McpException("fadeOutFrame must be >= 0.");
				if (uvDistortionIntensity.HasValue && (!float.IsFinite(uvDistortionIntensity.Value) || uvDistortionIntensity < -100 || uvDistortionIntensity > 100))
					throw new McpException("uvDistortionIntensity must be in [-100,100].");
				if (blendUvDistortionIntensity.HasValue && (!float.IsFinite(blendUvDistortionIntensity.Value) || blendUvDistortionIntensity < -100 || blendUvDistortionIntensity > 100))
					throw new McpException("blendUvDistortionIntensity must be in [-100,100].");
				if (alphaCutoffThreshold.HasValue && (!float.IsFinite(alphaCutoffThreshold.Value) || alphaCutoffThreshold < 0 || alphaCutoffThreshold > 1))
					throw new McpException("alphaCutoffThreshold must be in [0,1].");
				if (edgeThreshold.HasValue && (!float.IsFinite(edgeThreshold.Value) || edgeThreshold < 0 || edgeThreshold > 1))
					throw new McpException("edgeThreshold must be in [0,1].");
				if (edgeColorScaling.HasValue && (!float.IsFinite(edgeColorScaling.Value) || edgeColorScaling < 0))
					throw new McpException("edgeColorScaling must be >= 0.");
				if (falloffPow.HasValue && (!float.IsFinite(falloffPow.Value) || falloffPow < 1 || falloffPow > 100))
					throw new McpException("falloffPow must be in [1,100].");
				if (softParticleDistance.HasValue && (!float.IsFinite(softParticleDistance.Value) || softParticleDistance < 0))
					throw new McpException("softParticleDistance must be >= 0.");
				if (softParticleDistanceNear.HasValue && (!float.IsFinite(softParticleDistanceNear.Value) || softParticleDistanceNear < 0))
					throw new McpException("softParticleDistanceNear must be >= 0.");
				if (softParticleDistanceNearOffset.HasValue && (!float.IsFinite(softParticleDistanceNearOffset.Value) || softParticleDistanceNearOffset < 0))
					throw new McpException("softParticleDistanceNearOffset must be >= 0.");

				Edit(() =>
				{
					if (fadeInType != null) rc.FadeInType.Value = Option<RendererCommonValues.FadeInMethod>(fadeInType);
					if (fadeInFrame.HasValue) { rc.FadeInType.Value = RendererCommonValues.FadeInMethod.Use; rc.FadeIn.Frame.Value = fadeInFrame.Value; }
					if (fadeInStartSpeed != null) rc.FadeIn.StartSpeed.Value = Option<EasingStart>(fadeInStartSpeed);
					if (fadeInEndSpeed != null) rc.FadeIn.EndSpeed.Value = Option<EasingEnd>(fadeInEndSpeed);
					if (fadeOutType != null) rc.FadeOutType.Value = Option<RendererCommonValues.FadeOutMethod>(fadeOutType);
					if (fadeOutFrame.HasValue)
					{
						if (rc.FadeOutType.Value == RendererCommonValues.FadeOutMethod.None)
							rc.FadeOutType.Value = RendererCommonValues.FadeOutMethod.WithinLifetime;
						rc.FadeOut.Frame.Value = fadeOutFrame.Value;
					}
					if (fadeOutStartSpeed != null) rc.FadeOut.StartSpeed.Value = Option<EasingStart>(fadeOutStartSpeed);
					if (fadeOutEndSpeed != null) rc.FadeOut.EndSpeed.Value = Option<EasingEnd>(fadeOutEndSpeed);
					if (colorInheritType != null) rc.ColorInheritType.Value = Option<ParentEffectType>(colorInheritType);
					if (uvDistortionIntensity.HasValue) adv.UVDistortionTextureParam.UVDistortionIntensity.Value = uvDistortionIntensity.Value;
					if (blendType != null) adv.BlendTextureParams.BlendTextureParam.BlendType.Value = Option<AdvancedAlphaBlendType>(blendType);
					if (blendUvDistortionIntensity.HasValue) adv.BlendTextureParams.BlendUVDistortionTextureParam.UVDistortionIntensity.Value = blendUvDistortionIntensity.Value;
					var ac = adv.AlphaCutoffParam;
					if (alphaCutoffEnabled.HasValue) ac.Enabled.Value = alphaCutoffEnabled.Value;
					if (alphaCutoffType != null) { ac.Type.Value = Option<AlphaCutoffParameter.ParameterType>(alphaCutoffType); ac.Enabled.Value = true; }
					if (alphaCutoffThreshold.HasValue) { EnsureStatic(ac.Fixed.Threshold.IsDynamicEquationEnabled, "alphaCutoffThreshold"); ac.Fixed.Threshold.Value = alphaCutoffThreshold.Value; ac.Enabled.Value = true; }
					if (edgeThreshold.HasValue) ac.EdgeParam.EdgeThreshold.Value = edgeThreshold.Value;
					if (edgeColor != null) ApplyColorBytes(ac.EdgeParam.EdgeColor, edgeColor, "edgeColor");
					if (edgeColorScaling.HasValue) ac.EdgeParam.EdgeColorScaling.Value = edgeColorScaling.Value;
					var fo = adv.FalloffParam;
					if (falloffEnabled.HasValue) fo.Enabled.Value = falloffEnabled.Value;
					if (falloffBlendType != null) fo.ColorBlendType.Value = Option<FalloffParameter.BlendType>(falloffBlendType);
					if (falloffBeginColor != null) ApplyColorBytes(fo.BeginColor, falloffBeginColor, "falloffBeginColor");
					if (falloffEndColor != null) ApplyColorBytes(fo.EndColor, falloffEndColor, "falloffEndColor");
					if (falloffPow.HasValue) fo.Pow.Value = falloffPow.Value;
					var sp = adv.SoftParticleParams;
					if (softParticleEnabled.HasValue) sp.Enabled.Value = softParticleEnabled.Value;
					if (softParticleDistance.HasValue) sp.Distance.Value = softParticleDistance.Value;
					if (softParticleDistanceNear.HasValue) sp.DistanceNear.Value = softParticleDistanceNear.Value;
					if (softParticleDistanceNearOffset.HasValue) sp.DistanceNearOffset.Value = softParticleDistanceNearOffset.Value;
				});
				return ReadAdvanced(node);
			}, cancellationToken);
		}
	}
}
