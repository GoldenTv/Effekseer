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
		public sealed record RingPvaInfo(Vec2Range Location, Vec2Range Velocity, Vec2Range Acceleration);
		public sealed record RingEasingInfo(Vec2Range Start, Vec2Range End, string StartSpeed, string EndSpeed);

		public sealed record RendererInfo(string Type, string RenderingOrder, string Billboard,
			string SpriteColorMode, int[][] SpriteCornerColors, string SpritePositionMode, float[][] SpriteCornerPositions,
			string RingShape, int? VertexCount, string OuterMode, float[] OuterFixed, RingPvaInfo OuterPva, RingEasingInfo OuterEasing,
			string InnerMode, float[] InnerFixed, RingPvaInfo InnerPva, RingEasingInfo InnerEasing,
			string CenterRatioMode, float? CenterRatioFixed, FloatRange CenterRatioRandom, EasingInfo CenterRatioEasing,
			float? StartingFade, float? EndingFade, float? StartingAngleFixed, float? EndingAngleFixed,
			bool? ViewpointDependent, string RibbonColorMode, int[][] RibbonColors, string RibbonPositionMode, float[] RibbonPositions,
			int? SplineDivision, string TrailSmoothing, string TrailTimeSource, string UvTileType, float? TileLength,
			int? TileEdgeHead, int? TileEdgeTail, float[] TileLoopingArea,
			float[] TrackSizes,
			string ModelReference, string ModelPath, int? ProceduralModelIndex, int? ExternalModelIndex, string Culling);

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

		static RingPvaInfo ReadRingPva(RendererValues.RingParamater.PVALocation pva) =>
			new RingPvaInfo(ReadVec2Range(pva.Location), ReadVec2Range(pva.Velocity), ReadVec2Range(pva.Acceleration));

		static RingEasingInfo ReadRingEasing(Vector2DEasingParamater e) =>
			new RingEasingInfo(ReadVec2Range(e.Start), ReadVec2Range(e.End), e.StartSpeed.Value.ToString(), e.EndSpeed.Value.ToString());

		static void ApplyVector2DEasing(Vector2DEasingParamater target, Vec2Range start, Vec2Range end, string startSpeed, string endSpeed, string prefix)
		{
			if (start != null) ApplyVec2Range(target.Start, start, prefix + "Start");
			if (end != null) ApplyVec2Range(target.End, end, prefix + "End");
			if (startSpeed != null) target.StartSpeed.Value = Option<EasingStart>(startSpeed);
			if (endSpeed != null) target.EndSpeed.Value = Option<EasingEnd>(endSpeed);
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
				t == Renderer.Ring && d.Ring.Outer.Value == RendererValues.RingParamater.LocationType.Fixed ? ReadVec2(d.Ring.Outer_Fixed.Location) : null,
				t == Renderer.Ring && d.Ring.Outer.Value == RendererValues.RingParamater.LocationType.PVA ? ReadRingPva(d.Ring.Outer_PVA) : null,
				t == Renderer.Ring && d.Ring.Outer.Value == RendererValues.RingParamater.LocationType.Easing ? ReadRingEasing(d.Ring.Outer_Easing) : null,
				t == Renderer.Ring ? d.Ring.Inner.Value.ToString() : null,
				t == Renderer.Ring && d.Ring.Inner.Value == RendererValues.RingParamater.LocationType.Fixed ? ReadVec2(d.Ring.Inner_Fixed.Location) : null,
				t == Renderer.Ring && d.Ring.Inner.Value == RendererValues.RingParamater.LocationType.PVA ? ReadRingPva(d.Ring.Inner_PVA) : null,
				t == Renderer.Ring && d.Ring.Inner.Value == RendererValues.RingParamater.LocationType.Easing ? ReadRingEasing(d.Ring.Inner_Easing) : null,
				t == Renderer.Ring ? d.Ring.CenterRatio.Value.ToString() : null,
				t == Renderer.Ring && d.Ring.CenterRatio.Value == RendererValues.RingParamater.CenterRatioType.Fixed ? d.Ring.CenterRatio_Fixed.Value : null,
				t == Renderer.Ring && d.Ring.CenterRatio.Value == RendererValues.RingParamater.CenterRatioType.Random ? ReadFloatRange(d.Ring.CenterRatio_Random) : null,
				t == Renderer.Ring && d.Ring.CenterRatio.Value == RendererValues.RingParamater.CenterRatioType.Easing ? ReadEasing(d.Ring.CenterRatio_Easing) : null,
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
				t == Renderer.Model && d.Model.ModelReference.Value == ModelReferenceType.ProceduralModel ? d.Model.Reference.Index : null,
				t == Renderer.Model ? d.Model.ExternalModelIndex.Value : null,
				t == Renderer.Model ? d.Model.Culling.Value.ToString() : null);
		}

		[McpServerTool(Name = "set_renderer", OpenWorld = false, UseStructuredContent = true)]
		[Description("Configure renderer-specific settings (Sprite, Ring, Ribbon, Track, Model). Note: alpha blend/emissive/zWrite/zTest are in set_material. " +
			"Vec2Range is {min:[x,y], max?:[x,y]}; FloatRange is {min, max?}. Ring outer/inner support Fixed (outerFixed), PVA (outerInitial/Velocity/Acceleration), and Easing (outerStart/End/StartSpeed/EndSpeed).")]
		public Task<RendererInfo> SetRenderer(
			[Description("Target node ID from list_nodes.")] string id,
			CancellationToken cancellationToken,
			[Description("Optional renderer type to switch to: None, Sprite, Ribbon, Track, Ring or Model.")] string renderer = null,
			[Description("Sprite/Ring draw order: FirstCreatedInstanceIsFirst or FirstCreatedInstanceIsLast.")] string renderingOrder = null,
			[Description("Sprite/Ring/Model billboard: Billboard, RotatedBillboard, DirectionalBillboard, YAxisFixed or Fixed.")] string billboard = null,
			[Description("Sprite vertex color mode: Default or Fixed.")] string spriteColorMode = null,
			[Description("Sprite lower-left RGBA [r,g,b,a] 0-255.")] int[] colorLL = null,
			[Description("Sprite lower-right RGBA [r,g,b,a] 0-255.")] int[] colorLR = null,
			[Description("Sprite upper-left RGBA [r,g,b,a] 0-255.")] int[] colorUL = null,
			[Description("Sprite upper-right RGBA [r,g,b,a] 0-255.")] int[] colorUR = null,
			[Description("Sprite vertex position mode: Default or Fixed.")] string spritePositionMode = null,
			[Description("Sprite lower-left [x,y].")] float[] posLL = null,
			[Description("Sprite lower-right [x,y].")] float[] posLR = null,
			[Description("Sprite upper-left [x,y].")] float[] posUL = null,
			[Description("Sprite upper-right [x,y].")] float[] posUR = null,
			[Description("Ring shape: Donut or Crescent.")] string ringShape = null,
			[Description("Ring vertex count in [3, 256].")] int? vertexCount = null,
			[Description("Ring outer location mode: Fixed, PVA or Easing.")] string outerMode = null,
			[Description("Ring outer [radius, height] (outerMode=Fixed).")] float[] outerFixed = null,
			[Description("Ring outer initial Vec2Range {min:[r,h], max?:[r,h]} (outerMode=PVA).")] Vec2Range outerInitial = null,
			[Description("Ring outer velocity Vec2Range {min:[r,h], max?:[r,h]} (outerMode=PVA).")] Vec2Range outerVelocity = null,
			[Description("Ring outer acceleration Vec2Range {min:[r,h], max?:[r,h]} (outerMode=PVA).")] Vec2Range outerAcceleration = null,
			[Description("Ring outer start Vec2Range {min:[r,h], max?:[r,h]} (outerMode=Easing).")] Vec2Range outerStart = null,
			[Description("Ring outer end Vec2Range {min:[r,h], max?:[r,h]} (outerMode=Easing).")] Vec2Range outerEnd = null,
			[Description("Ring outer easing start speed: StartSlowly3..Start..StartRapidly3 (outerMode=Easing).")] string outerStartSpeed = null,
			[Description("Ring outer easing end speed: EndSlowly3..End..EndRapidly3 (outerMode=Easing).")] string outerEndSpeed = null,
			[Description("Ring inner location mode: Fixed, PVA or Easing.")] string innerMode = null,
			[Description("Ring inner [radius, height] (innerMode=Fixed).")] float[] innerFixed = null,
			[Description("Ring inner initial Vec2Range {min:[r,h], max?:[r,h]} (innerMode=PVA).")] Vec2Range innerInitial = null,
			[Description("Ring inner velocity Vec2Range {min:[r,h], max?:[r,h]} (innerMode=PVA).")] Vec2Range innerVelocity = null,
			[Description("Ring inner acceleration Vec2Range {min:[r,h], max?:[r,h]} (innerMode=PVA).")] Vec2Range innerAcceleration = null,
			[Description("Ring inner start Vec2Range {min:[r,h], max?:[r,h]} (innerMode=Easing).")] Vec2Range innerStart = null,
			[Description("Ring inner end Vec2Range {min:[r,h], max?:[r,h]} (innerMode=Easing).")] Vec2Range innerEnd = null,
			[Description("Ring inner easing start speed: StartSlowly3..Start..StartRapidly3 (innerMode=Easing).")] string innerStartSpeed = null,
			[Description("Ring inner easing end speed: EndSlowly3..End..EndRapidly3 (innerMode=Easing).")] string innerEndSpeed = null,
			[Description("Ring center ratio mode: Fixed, Random or Easing.")] string centerRatioMode = null,
			[Description("Ring fixed center ratio in [0, 1] (centerRatioMode=Fixed).")] float? centerRatioFixed = null,
			[Description("Ring random center ratio FloatRange {min, max?} in [0, 1] (centerRatioMode=Random).")] FloatRange centerRatioRandom = null,
			[Description("Ring center ratio start FloatRange in [0, 1] (centerRatioMode=Easing).")] FloatRange centerRatioStart = null,
			[Description("Ring center ratio middle FloatRange in [0, 1] (centerRatioMode=Easing).")] FloatRange centerRatioMiddle = null,
			[Description("Ring center ratio end FloatRange in [0, 1] (centerRatioMode=Easing).")] FloatRange centerRatioEnd = null,
			[Description("Enable middle point for centerRatio Easing.")] bool? centerRatioMiddleEnabled = null,
			[Description("EasingType for centerRatio Easing (LeftRightSpeed, Linear, EaseOutCubic, etc.).")] string centerRatioEasingType = null,
			[Description("Start speed for centerRatio LeftRightSpeed Easing.")] string centerRatioStartSpeed = null,
			[Description("End speed for centerRatio LeftRightSpeed Easing.")] string centerRatioEndSpeed = null,
			[Description("Crescent starting fade angle in [0, 360].")] float? startingFade = null,
			[Description("Crescent ending fade angle in [0, 360].")] float? endingFade = null,
			[Description("Crescent fixed starting angle in degrees.")] float? startingAngle = null,
			[Description("Crescent fixed ending angle in degrees.")] float? endingAngle = null,
			[Description("Ribbon viewpoint-dependent facing.")] bool? viewpointDependent = null,
			[Description("Ribbon vertex color mode: Default or Fixed.")] string ribbonColorMode = null,
			[Description("Ribbon left RGBA [r,g,b,a] 0-255.")] int[] colorLeft = null,
			[Description("Ribbon right RGBA [r,g,b,a] 0-255.")] int[] colorRight = null,
			[Description("Ribbon width mode: Default or Fixed.")] string ribbonPositionMode = null,
			[Description("Ribbon left edge offset.")] float? posLeft = null,
			[Description("Ribbon right edge offset.")] float? posRight = null,
			[Description("Ribbon/Track spline subdivision >= 1.")] int? splineDivision = null,
			[Description("Track smoothing: Disabled or Enabled.")] string trailSmoothing = null,
			[Description("Ribbon/Track time source: FirstParticle or ParticleGroup.")] string trailTimeSource = null,
			[Description("Ribbon/Track UV tile mode: Strech, Tile or TilePerParticle.")] string uvTileType = null,
			[Description("Ribbon/Track UV tile length >= 0.1.")] float? tileLength = null,
			[Description("Ribbon/Track UV head edge pixels >= 0.")] int? tileEdgeHead = null,
			[Description("Ribbon/Track UV tail edge pixels >= 0.")] int? tileEdgeTail = null,
			[Description("Ribbon/Track UV looping area [start, end].")] float[] tileLoopingArea = null,
			[Description("Track front width >= 0.")] float? trackSizeFor = null,
			[Description("Track middle width >= 0.")] float? trackSizeMiddle = null,
			[Description("Track back width >= 0.")] float? trackSizeBack = null,
			[Description("Model source: File, ProceduralModel or ExternalModel.")] string modelReference = null,
			[Description("Model file path (.efkmodel/.fbx/.mqo/.gltf/.glb/.obj/.geo/.bgeo), or empty string to clear.")] string modelPath = null,
			[Description("Procedural model index from get_procedural_models (implies modelReference=ProceduralModel unless set).")] int? proceduralModelIndex = null,
			[Description("External model slot index.")] int? externalModelIndex = null,
			[Description("Model culling: Front, Back or Double.")] string culling = null)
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
				if (proceduralModelIndex.HasValue && (proceduralModelIndex < 0 || proceduralModelIndex >= Core.ProceduralModel.ProceduralModels.Values.Count))
					throw new McpException("proceduralModelIndex is out of range. Inspect get_procedural_models.");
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

							var outMode = outerMode == null ? rg.Outer.Value : Option<RendererValues.RingParamater.LocationType>(outerMode);
							if (outMode != RendererValues.RingParamater.LocationType.Fixed && outerFixed != null)
								throw new McpException("outerFixed requires outerMode=Fixed.");
							if (outMode != RendererValues.RingParamater.LocationType.PVA && (outerInitial != null || outerVelocity != null || outerAcceleration != null))
								throw new McpException("outerInitial, outerVelocity and outerAcceleration require outerMode=PVA.");
							if (outMode != RendererValues.RingParamater.LocationType.Easing && (outerStart != null || outerEnd != null || outerStartSpeed != null || outerEndSpeed != null))
								throw new McpException("outerStart, outerEnd, outerStartSpeed and outerEndSpeed require outerMode=Easing.");
							rg.Outer.Value = outMode;
							if (outMode == RendererValues.RingParamater.LocationType.Fixed)
							{
								if (outerFixed != null) ApplyVec2(rg.Outer_Fixed.Location, outerFixed, "outerFixed");
							}
							else if (outMode == RendererValues.RingParamater.LocationType.PVA)
							{
								if (outerInitial != null) ApplyVec2Range(rg.Outer_PVA.Location, outerInitial, "outerInitial");
								if (outerVelocity != null) ApplyVec2Range(rg.Outer_PVA.Velocity, outerVelocity, "outerVelocity");
								if (outerAcceleration != null) ApplyVec2Range(rg.Outer_PVA.Acceleration, outerAcceleration, "outerAcceleration");
							}
							else if (outMode == RendererValues.RingParamater.LocationType.Easing)
							{
								ApplyVector2DEasing(rg.Outer_Easing, outerStart, outerEnd, outerStartSpeed, outerEndSpeed, "outer");
							}

							var inMode = innerMode == null ? rg.Inner.Value : Option<RendererValues.RingParamater.LocationType>(innerMode);
							if (inMode != RendererValues.RingParamater.LocationType.Fixed && innerFixed != null)
								throw new McpException("innerFixed requires innerMode=Fixed.");
							if (inMode != RendererValues.RingParamater.LocationType.PVA && (innerInitial != null || innerVelocity != null || innerAcceleration != null))
								throw new McpException("innerInitial, innerVelocity and innerAcceleration require innerMode=PVA.");
							if (inMode != RendererValues.RingParamater.LocationType.Easing && (innerStart != null || innerEnd != null || innerStartSpeed != null || innerEndSpeed != null))
								throw new McpException("innerStart, innerEnd, innerStartSpeed and innerEndSpeed require innerMode=Easing.");
							rg.Inner.Value = inMode;
							if (inMode == RendererValues.RingParamater.LocationType.Fixed)
							{
								if (innerFixed != null) ApplyVec2(rg.Inner_Fixed.Location, innerFixed, "innerFixed");
							}
							else if (inMode == RendererValues.RingParamater.LocationType.PVA)
							{
								if (innerInitial != null) ApplyVec2Range(rg.Inner_PVA.Location, innerInitial, "innerInitial");
								if (innerVelocity != null) ApplyVec2Range(rg.Inner_PVA.Velocity, innerVelocity, "innerVelocity");
								if (innerAcceleration != null) ApplyVec2Range(rg.Inner_PVA.Acceleration, innerAcceleration, "innerAcceleration");
							}
							else if (inMode == RendererValues.RingParamater.LocationType.Easing)
							{
								ApplyVector2DEasing(rg.Inner_Easing, innerStart, innerEnd, innerStartSpeed, innerEndSpeed, "inner");
							}

							var crMode = centerRatioMode == null ? rg.CenterRatio.Value : Option<RendererValues.RingParamater.CenterRatioType>(centerRatioMode);
							if (crMode != RendererValues.RingParamater.CenterRatioType.Fixed && centerRatioFixed.HasValue)
								throw new McpException("centerRatioFixed requires centerRatioMode=Fixed.");
							if (crMode != RendererValues.RingParamater.CenterRatioType.Random && centerRatioRandom != null)
								throw new McpException("centerRatioRandom requires centerRatioMode=Random.");
							if (crMode != RendererValues.RingParamater.CenterRatioType.Easing && (centerRatioStart != null || centerRatioMiddle != null || centerRatioEnd != null ||
								centerRatioMiddleEnabled.HasValue || centerRatioEasingType != null || centerRatioStartSpeed != null || centerRatioEndSpeed != null))
								throw new McpException("centerRatioStart/Middle/End/Easing fields require centerRatioMode=Easing.");
							rg.CenterRatio.Value = crMode;
							if (crMode == RendererValues.RingParamater.CenterRatioType.Fixed)
							{
								if (centerRatioFixed.HasValue) rg.CenterRatio_Fixed.Value = centerRatioFixed.Value;
							}
							else if (crMode == RendererValues.RingParamater.CenterRatioType.Random)
							{
								if (centerRatioRandom != null) ApplyFloatRange(rg.CenterRatio_Random, centerRatioRandom, "centerRatioRandom", 0f, 1f);
							}
							else if (crMode == RendererValues.RingParamater.CenterRatioType.Easing)
							{
								ApplyFloatEasing(rg.CenterRatio_Easing, centerRatioStart, centerRatioMiddle, centerRatioEnd,
									centerRatioMiddleEnabled, centerRatioEasingType, centerRatioStartSpeed, centerRatioEndSpeed, 0f, 1f);
							}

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
							else if (proceduralModelIndex.HasValue) md.ModelReference.Value = ModelReferenceType.ProceduralModel;
							if (resolvedModel != null) md.Model.SetAbsolutePath(resolvedModel);
							if (proceduralModelIndex.HasValue) md.Reference.SetValueWithIndex(proceduralModelIndex.Value);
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
			RendererCommonValues.UVScrollParamater Scroll, RendererCommonValues.UVFCurveParamater Curve, bool LayerEnabled = true);

		static IEnumerable<UvTarget> UvTargets(Node node)
		{
			var rc = node.RendererCommonValues;
			yield return new UvTarget("color", rc.UV, rc.UVFixed, rc.UVAnimation.AnimationParams, rc.UVAnimation.FlipbookInterpolationType, rc.UVScroll,
				rc.UVFCurve);
			var adv = node.AdvancedRendererCommonValuesValues;
			yield return new UvTarget("alpha", adv.AlphaTextureParam.UV, adv.AlphaTextureParam.UVFixed, adv.AlphaTextureParam.UVAnimation, null, adv.AlphaTextureParam.UVScroll,
				adv.AlphaTextureParam.UVFCurve, adv.AlphaTextureParam.Enabled.Value);
			yield return new UvTarget("uvDistortion", adv.UVDistortionTextureParam.UV, adv.UVDistortionTextureParam.UVFixed, adv.UVDistortionTextureParam.UVAnimation, null, adv.UVDistortionTextureParam.UVScroll,
				adv.UVDistortionTextureParam.UVFCurve, adv.UVDistortionTextureParam.Enabled.Value);
			var bt = adv.BlendTextureParams;
			yield return new UvTarget("blend", bt.BlendTextureParam.UV, bt.BlendTextureParam.UVFixed, bt.BlendTextureParam.UVAnimation, null, bt.BlendTextureParam.UVScroll,
				bt.BlendTextureParam.UVFCurve, bt.Enabled.Value);
			yield return new UvTarget("blendAlpha", bt.BlendAlphaTextureParam.UV, bt.BlendAlphaTextureParam.UVFixed, bt.BlendAlphaTextureParam.UVAnimation, null, bt.BlendAlphaTextureParam.UVScroll,
				bt.BlendAlphaTextureParam.UVFCurve, bt.Enabled.Value && bt.EnableBlendAlphaTexture.Value);
			yield return new UvTarget("blendUvDistortion", bt.BlendUVDistortionTextureParam.UV, bt.BlendUVDistortionTextureParam.UVFixed, bt.BlendUVDistortionTextureParam.UVAnimation, null, bt.BlendUVDistortionTextureParam.UVScroll,
				bt.BlendUVDistortionTextureParam.UVFCurve, bt.Enabled.Value && bt.EnableBlendUVDistortionTexture.Value);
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

		static float[] TryReadTextureSize(Node node, string slot)
		{
			var tex = Textures(node).FirstOrDefault(t => t.Name == slot) ?? Textures(node).FirstOrDefault(t => t.Name == "color");
			var abs = tex?.Path?.AbsolutePath;
			if (string.IsNullOrEmpty(abs) || !File.Exists(abs)) return null;
			var info = new Utils.TextureInformation();
			return info.Load(abs) && info.Width > 0 && info.Height > 0 ? [info.Width, info.Height] : null;
		}

		[McpServerTool(Name = "set_uv", OpenWorld = false, UseStructuredContent = true)]
		[Description("Configure UV settings for a texture slot. Modes: Default, Fixed, Animation, Scroll, FCurve (use set_curve for FCurve keys). " +
			"Vec2Range is {min:[u,v], max?:[u,v]}; IntRange is {min, max?}.")]
		public Task<UvInfo> SetUv(
			[Description("Target node ID from list_nodes.")] string id,
			CancellationToken cancellationToken,
			[Description("UV slot: color, alpha, uvDistortion, blend, blendAlpha or blendUvDistortion.")] string slot = "color",
			[Description("UV mode: Default, Fixed, Animation, Scroll or FCurve.")] string mode = null,
			[Description("UV start [u,v] in pixels (Fixed or Animation).")] float[] start = null,
			[Description("UV size [w,h] in pixels (Fixed or Animation).")] float[] size = null,
			[Description("Frames per sheet >= 1 (Animation only). Cannot combine with frameLengthInfinite=true.")] int? frameLength = null,
			[Description("Infinite frame length (Animation only). Cannot combine with frameLength.")] bool? frameLengthInfinite = null,
			[Description("Horizontal sheet count >= 1 (Animation only).")] int? frameCountX = null,
			[Description("Vertical sheet count >= 1 (Animation only).")] int? frameCountY = null,
			[Description("Animation loop type (Animation only): Once, Loop or ReverceLoop.")] string loopType = null,
			[Description("Start sheet IntRange {min, max?} >= 0 (Animation only).")] IntRange startSheet = null,
			[Description("Flipbook interpolation (color slot, Animation only): None or Lerp.")] string interpolation = null,
			[Description("Scroll start Vec2Range {min:[u,v], max?:[u,v]} (Scroll only).")] Vec2Range scrollStart = null,
			[Description("Scroll size Vec2Range {min:[w,h], max?:[w,h]} (Scroll only).")] Vec2Range scrollSize = null,
			[Description("Scroll speed Vec2Range {min:[du,dv], max?:[du,dv]} (Scroll only).")] Vec2Range scrollSpeed = null,
			[Description("Horizontal flip chance 0-100 (color slot only).")] int? flipHorizontalProbability = null,
			[Description("Reference texture size target (color slot only): None, Texture1, Texture2, Texture3 or Texture4.")] string textureReferenceTarget = null)
		{
			return editor.InvokeAsync(() =>
			{
				var node = EffectNode(id);
				var target = UvTargets(node).SingleOrDefault(u => u.Slot == slot)
					?? throw new McpException("Unknown UV slot. Use color, alpha, uvDistortion, blend, blendAlpha or blendUvDistortion.");
				var t = mode == null ? target.Mode.Value : Option<UVType>(mode);
				if (frameLengthInfinite == true && frameLength.HasValue)
					throw new McpException("Cannot set both frameLengthInfinite=true and frameLength.");
				if (t is not (UVType.Fixed or UVType.Animation) && (start != null || size != null))
					throw new McpException("start and size require mode=Fixed or mode=Animation.");
				if (t != UVType.Animation && (frameLength.HasValue || frameLengthInfinite.HasValue || frameCountX.HasValue || frameCountY.HasValue ||
					loopType != null || startSheet != null || interpolation != null))
					throw new McpException("Animation parameters require mode=Animation.");
				if (t != UVType.Scroll && (scrollStart != null || scrollSize != null || scrollSpeed != null))
					throw new McpException("scrollStart, scrollSize and scrollSpeed require mode=Scroll.");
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
						if (scrollSize != null)
						{
							ApplyVec2Range(target.Scroll.Size, scrollSize, "scrollSize");
						}
						else if (target.Scroll.Size.X.Min == 0f && target.Scroll.Size.X.Max == 0f &&
							target.Scroll.Size.Y.Min == 0f && target.Scroll.Size.Y.Max == 0f)
						{
							var autoSize = TryReadTextureSize(node, target.Slot);
							if (autoSize != null) ApplyVec2Range(target.Scroll.Size, new Vec2Range(autoSize), "scrollSize");
						}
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
		public Task<AdvancedRendererInfo> SetAdvancedRenderer(
			[Description("Target node ID from list_nodes.")] string id,
			CancellationToken cancellationToken,
			[Description("Fade-in mode: None or Use.")] string fadeInType = null,
			[Description("Fade-in duration in frames >= 0 (auto-sets fadeInType=Use unless fadeInType=None).")] float? fadeInFrame = null,
			[Description("Fade-in start speed: StartSlowly3..Start..StartRapidly3.")] string fadeInStartSpeed = null,
			[Description("Fade-in end speed: EndSlowly3..End..EndRapidly3.")] string fadeInEndSpeed = null,
			[Description("Fade-out mode: None, WithinLifetime or AfterRemoved.")] string fadeOutType = null,
			[Description("Fade-out duration in frames >= 0 (auto-sets WithinLifetime if currently None).")] float? fadeOutFrame = null,
			[Description("Fade-out start speed: StartSlowly3..Start..StartRapidly3.")] string fadeOutStartSpeed = null,
			[Description("Fade-out end speed: EndSlowly3..End..EndRapidly3.")] string fadeOutEndSpeed = null,
			[Description("Parent color inheritance: NotBind, NotBind_Root, WhenCreating or Already.")] string colorInheritType = null,
			[Description("UV distortion intensity in [-100, 100].")] float? uvDistortionIntensity = null,
			[Description("Blend texture mode: Blend, Add, Sub or Mul.")] string blendType = null,
			[Description("Blend UV distortion intensity in [-100, 100].")] float? blendUvDistortionIntensity = null,
			[Description("Enable/disable alpha cutoff.")] bool? alphaCutoffEnabled = null,
			[Description("Alpha cutoff mode: Fixed, FourPointInterpolation, Easing or FCurve.")] string alphaCutoffType = null,
			[Description("Fixed alpha cutoff threshold in [0, 1].")] float? alphaCutoffThreshold = null,
			[Description("Alpha cutoff edge threshold in [0, 1].")] float? edgeThreshold = null,
			[Description("Alpha cutoff edge RGBA [r,g,b,a] 0-255.")] int[] edgeColor = null,
			[Description("Alpha cutoff edge color scaling >= 0.")] float? edgeColorScaling = null,
			[Description("Enable/disable Fresnel falloff.")] bool? falloffEnabled = null,
			[Description("Falloff blend type: Add, Sub or Mul.")] string falloffBlendType = null,
			[Description("Falloff begin RGBA [r,g,b,a] 0-255.")] int[] falloffBeginColor = null,
			[Description("Falloff end RGBA [r,g,b,a] 0-255.")] int[] falloffEndColor = null,
			[Description("Falloff power exponent in [1, 100].")] float? falloffPow = null,
			[Description("Enable/disable soft particles.")] bool? softParticleEnabled = null,
			[Description("Soft particle far distance >= 0.")] float? softParticleDistance = null,
			[Description("Soft particle near distance >= 0.")] float? softParticleDistanceNear = null,
			[Description("Soft particle near offset >= 0.")] float? softParticleDistanceNearOffset = null)
		{
			return editor.InvokeAsync(() =>
			{
				var node = EffectNode(id);
				var rc = node.RendererCommonValues;
				var adv = node.AdvancedRendererCommonValuesValues;
				var parsedFadeIn = fadeInType == null ? (RendererCommonValues.FadeInMethod?)null : Option<RendererCommonValues.FadeInMethod>(fadeInType);
				var parsedFadeOut = fadeOutType == null ? (RendererCommonValues.FadeOutMethod?)null : Option<RendererCommonValues.FadeOutMethod>(fadeOutType);
				if (parsedFadeIn == RendererCommonValues.FadeInMethod.None && fadeInFrame.HasValue)
					throw new McpException("Cannot set fadeInFrame when fadeInType=None.");
				if (parsedFadeOut == RendererCommonValues.FadeOutMethod.None && fadeOutFrame.HasValue)
					throw new McpException("Cannot set fadeOutFrame when fadeOutType=None.");
				if (alphaCutoffEnabled == false && (alphaCutoffType != null || alphaCutoffThreshold.HasValue))
					throw new McpException("Cannot set alphaCutoffType or alphaCutoffThreshold when alphaCutoffEnabled=false.");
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
					if (parsedFadeIn.HasValue) rc.FadeInType.Value = parsedFadeIn.Value;
					if (fadeInFrame.HasValue) { rc.FadeInType.Value = RendererCommonValues.FadeInMethod.Use; rc.FadeIn.Frame.Value = fadeInFrame.Value; }
					if (fadeInStartSpeed != null) rc.FadeIn.StartSpeed.Value = Option<EasingStart>(fadeInStartSpeed);
					if (fadeInEndSpeed != null) rc.FadeIn.EndSpeed.Value = Option<EasingEnd>(fadeInEndSpeed);
					if (parsedFadeOut.HasValue) rc.FadeOutType.Value = parsedFadeOut.Value;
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
