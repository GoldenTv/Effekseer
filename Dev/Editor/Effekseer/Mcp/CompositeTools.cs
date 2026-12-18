using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Effekseer.Data;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Renderer = Effekseer.Data.RendererValues.ParamaterType;
using UVType = Effekseer.Data.RendererCommonValues.UVType;
using Filter = Effekseer.Data.RendererCommonValues.FilterType;
using Wrap = Effekseer.Data.RendererCommonValues.WrapType;
using Material = Effekseer.Data.RendererCommonValues.MaterialType;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		public sealed record CommonSpec(IntRange Life = null, int? MaxGeneration = null, bool? InfiniteGeneration = null,
			string GenerationTiming = null, FloatRange GenerationTime = null, FloatRange GenerationTimeOffset = null,
			string ToStartGeneration = null, string ToStopGeneration = null, string Trigger = null, IntRange TriggerCount = null,
			string LocationEffectType = null, string RotationEffectType = null, string ScaleEffectType = null,
			FloatRange MaxFollowSpeed = null, FloatRange SteeringSpeed = null,
			bool? RemoveWhenLifeIsExtinct = null, bool? RemoveWhenParentIsRemoved = null,
			bool? RemoveWhenAllChildrenAreRemoved = null, string TriggerToRemove = null);

		public sealed record MotionSpec(string Mode = null, float[] FixedValue = null,
			Vec3Range Initial = null, Vec3Range Velocity = null, Vec3Range Acceleration = null,
			Vec3Range Start = null, Vec3Range Middle = null, Vec3Range End = null,
			FloatRange ScalarInitial = null, FloatRange ScalarVelocity = null, FloatRange ScalarAcceleration = null,
			FloatRange ScalarStart = null, FloatRange ScalarMiddle = null, FloatRange ScalarEnd = null,
			Vec3Range Axis = null, bool? MiddleEnabled = null, string EasingType = null, string StartSpeed = null, string EndSpeed = null,
			string CurvePath = null, float? CurveScale = null, float? MoveSpeed = null, string LoopType = null, string VelocityAxis = null);

		public sealed record SpawnSpec(string Type = null, bool? EffectsRotation = null,
			Vec3Range PointLocation = null, FloatRange Radius = null, FloatRange RotationX = null, FloatRange RotationY = null,
			string AxisDirection = null, int? Division = null, FloatRange AngleStart = null, FloatRange AngleEnd = null, FloatRange AngleNoise = null,
			Vec3Range LineStart = null, Vec3Range LineEnd = null, FloatRange LineNoise = null, string SubType = null,
			string ModelReference = null, string ModelPath = null, int? ProceduralModelIndex = null, int? ExternalModelIndex = null, string Coordinate = null);

		public sealed record ForceFieldSpec(int Slot, string Type = null, float? Power = null, float[] Position = null, float[] Rotation = null,
			bool? Gravitation = null, string VortexType = null, string TurbulenceType = null,
			int? Seed = null, float? FieldScale = null, int? Octave = null,
			float[] Gravity = null, float? AttractiveControl = null, float? AttractiveMinRange = null, float? AttractiveMaxRange = null,
			string FalloffType = null, float? FalloffPower = null, float? FalloffMinDistance = null, float? FalloffMaxDistance = null,
			float? TubeRadiusPower = null, float? TubeMinRadius = null, float? TubeMaxRadius = null,
			float? ConeAnglePower = null, float? ConeMinAngle = null, float? ConeMaxAngle = null);

		public sealed record RendererSpec(string RenderingOrder = null, string Billboard = null,
			string SpriteColorMode = null, int[] ColorLL = null, int[] ColorLR = null, int[] ColorUL = null, int[] ColorUR = null,
			string SpritePositionMode = null, float[] PosLL = null, float[] PosLR = null, float[] PosUL = null, float[] PosUR = null,
			string RingShape = null, int? VertexCount = null,
			string OuterMode = null, float[] OuterFixed = null, Vec2Range OuterInitial = null, Vec2Range OuterVelocity = null, Vec2Range OuterAcceleration = null,
			Vec2Range OuterStart = null, Vec2Range OuterEnd = null, string OuterStartSpeed = null, string OuterEndSpeed = null,
			string InnerMode = null, float[] InnerFixed = null, Vec2Range InnerInitial = null, Vec2Range InnerVelocity = null, Vec2Range InnerAcceleration = null,
			Vec2Range InnerStart = null, Vec2Range InnerEnd = null, string InnerStartSpeed = null, string InnerEndSpeed = null,
			string CenterRatioMode = null, float? CenterRatioFixed = null, FloatRange CenterRatioRandom = null,
			FloatRange CenterRatioStart = null, FloatRange CenterRatioMiddle = null, FloatRange CenterRatioEnd = null,
			bool? CenterRatioMiddleEnabled = null, string CenterRatioEasingType = null, string CenterRatioStartSpeed = null, string CenterRatioEndSpeed = null,
			float? StartingFade = null, float? EndingFade = null, float? StartingAngle = null, float? EndingAngle = null,
			bool? ViewpointDependent = null, string RibbonColorMode = null, int[] ColorLeft = null, int[] ColorRight = null,
			string RibbonPositionMode = null, float? PosLeft = null, float? PosRight = null,
			int? SplineDivision = null, string TrailSmoothing = null, string TrailTimeSource = null,
			string UvTileType = null, float? TileLength = null, int? TileEdgeHead = null, int? TileEdgeTail = null, float[] TileLoopingArea = null,
			float? TrackSizeFor = null, float? TrackSizeMiddle = null, float? TrackSizeBack = null,
			string ModelReference = null, string ModelPath = null, int? ProceduralModelIndex = null, int? ExternalModelIndex = null, string Culling = null);

		public sealed record UvSpec(string Slot = "color", string Mode = null, float[] Start = null, float[] Size = null,
			int? FrameLength = null, bool? FrameLengthInfinite = null, int? FrameCountX = null, int? FrameCountY = null,
			string LoopType = null, IntRange StartSheet = null, string Interpolation = null,
			Vec2Range ScrollStart = null, Vec2Range ScrollSize = null, Vec2Range ScrollSpeed = null,
			int? FlipHorizontalProbability = null, string TextureReferenceTarget = null);

		public sealed record AdvancedSpec(string FadeInType = null, float? FadeInFrame = null, string FadeInStartSpeed = null, string FadeInEndSpeed = null,
			string FadeOutType = null, float? FadeOutFrame = null, string FadeOutStartSpeed = null, string FadeOutEndSpeed = null,
			string ColorInheritType = null, float? UvDistortionIntensity = null, string BlendType = null, float? BlendUvDistortionIntensity = null,
			bool? AlphaCutoffEnabled = null, string AlphaCutoffType = null, float? AlphaCutoffThreshold = null,
			float? EdgeThreshold = null, int[] EdgeColor = null, float? EdgeColorScaling = null,
			bool? FalloffEnabled = null, string FalloffBlendType = null, int[] FalloffBeginColor = null, int[] FalloffEndColor = null, float? FalloffPow = null,
			bool? SoftParticleEnabled = null, float? SoftParticleDistance = null, float? SoftParticleDistanceNear = null, float? SoftParticleDistanceNearOffset = null);

		public sealed record TextureSpec(string Slot = "color", string Path = null, string Filter = null, string Wrap = null);
		public sealed record MaterialSpec(string Type = null, string Path = null, string Blend = null, float? Emissive = null,
			float? Distortion = null, bool? ZWrite = null, bool? ZTest = null);
		public sealed record ColorSpec(string Slot = "all", string Mode = "Fixed", int[] Rgba = null, int[] EndRgba = null,
			string ColorSpace = "RGBA", GradientSpec Gradient = null);
		public sealed record DepthSpec(float? DepthOffset = null, bool? ScaleDependsOnDepthOffset = null, bool? DepthOffsetDependsOnScale = null,
			string ZSort = null, int? DepthClipping = null, bool? DepthClippingInfinite = null,
			float? SuppressionOfScalingByDepth = null, int? DrawingPriority = null);
		public sealed record KillRuleSpec(string Type = null, bool? ApplyScaleAndRotation = null,
			float[] BoxCenter = null, float[] BoxSize = null, bool? BoxKillInside = null,
			string PlaneAxis = null, float? PlaneOffset = null,
			float[] SphereCenter = null, float? SphereRadius = null, bool? SphereKillInside = null);
		public sealed record CollisionSpec(bool? GroundEnabled = null, bool? SceneEnabled = null, FloatRange Bounce = null,
			float? Height = null, FloatRange Friction = null, string CoordinateSystem = null, FloatRange LifetimeReduction = null);
		public sealed record SoundSpec(bool? Enabled = null, string WavePath = null, FloatRange Volume = null, FloatRange Pitch = null,
			string PanType = null, FloatRange Pan = null, float? Distance = null, IntRange Delay = null);

		public sealed record ConfigureNodeResult(string Id, NodeDetails Details, NodeProperties Properties, Appearance Appearance);

		[McpServerTool(Name = "configure_node", OpenWorld = false, UseStructuredContent = true)]
		[Description("Create a new node (pass parentId + name) or update an existing node (pass id) with all properties in ONE call and ONE atomic undo step. " +
			"Accepts common, location, rotation, scale, spawn, forceFields[], rendererSettings, textures[], material, uvs[], advanced, colors[], depth, killRule, collision and sound. " +
			"Textures are applied before uvs so UVScroll auto-fills scrollSize from texture pixel dimensions.")]
		public Task<ConfigureNodeResult> ConfigureNode(CancellationToken cancellationToken,
			[Description("Existing node ID to configure (mutually exclusive with parentId).")] string id = null,
			[Description("Parent node ID to create a new child under (mutually exclusive with id; requires name).")] string parentId = null,
			[Description("Node name (required when creating with parentId; optional rename when updating id).")] string name = null,
			[Description("Whether this node is rendered.")] bool? isRendered = null,
			[Description("Renderer type: None, Sprite, Ribbon, Track, Ring or Model.")] string renderer = null,
			[Description("Basic Settings (CommonValues) object matching set_common.")] CommonSpec common = null,
			[Description("Location motion object matching set_motion(property='location').")] MotionSpec location = null,
			[Description("Rotation motion object matching set_motion(property='rotation').")] MotionSpec rotation = null,
			[Description("Scale motion object matching set_motion(property='scale').")] MotionSpec scale = null,
			[Description("Spawn shape object matching set_spawn.")] SpawnSpec spawn = null,
			[Description("Array of LocalForceField configs (each with slot 1-4) matching set_force_field.")] ForceFieldSpec[] forceFields = null,
			[Description("Renderer-specific settings object matching set_renderer.")] RendererSpec rendererSettings = null,
			[Description("Array of texture slot configs matching set_texture.")] TextureSpec[] textures = null,
			[Description("Material & blend settings object matching set_material.")] MaterialSpec material = null,
			[Description("Array of UV slot configs matching set_uv.")] UvSpec[] uvs = null,
			[Description("Advanced render settings object matching set_advanced_renderer.")] AdvancedSpec advanced = null,
			[Description("Array of color slot configs matching set_color.")] ColorSpec[] colors = null,
			[Description("Depth settings object matching set_depth.")] DepthSpec depth = null,
			[Description("Kill rule object matching set_kill_rule.")] KillRuleSpec killRule = null,
			[Description("Collision object matching set_collision.")] CollisionSpec collision = null,
			[Description("Sound object matching set_sound.")] SoundSpec sound = null)
		{
			return editor.InvokeAsync(() =>
			{
				if ((id == null) == (parentId == null))
					throw new McpException("Provide either id (to edit) or parentId (to create), not both.");
				if (parentId != null && string.IsNullOrWhiteSpace(name))
					throw new McpException("Creating a node with parentId requires a non-empty name.");
				if (name != null) ValidateName(name);

				NodeBase parentNode = null;
				Node existingNode = null;
				if (parentId != null)
				{
					parentNode = Find(parentId).Node;
					if (parentNode.GetLayerNumber() >= Constant.NodeLayerLimit)
						throw new McpException("Maximum node depth reached.");
				}
				else
				{
					existingNode = EffectNode(id);
				}

				var parsedRenderer = renderer != null ? ParseRenderer(renderer) : (parentId != null ? Renderer.Sprite : (Renderer?)null);

				Node node = null;
				Edit(() =>
				{
					if (parentNode != null)
					{
						node = parentNode.AddChild();
						node.Name.Value = name;
						node.DrawingValues.Type.Value = parsedRenderer ?? Renderer.Sprite;
					}
					else
					{
						node = existingNode;
						if (name != null) node.Name.Value = name;
						if (parsedRenderer.HasValue) node.DrawingValues.Type.Value = parsedRenderer.Value;
					}

					if (isRendered.HasValue) node.IsRendered.Value = isRendered.Value;
					if (common != null) ApplyCommonSpec(node, common);
					if (location != null) ApplyMotionSpec(node, "location", location);
					if (rotation != null) ApplyMotionSpec(node, "rotation", rotation);
					if (scale != null) ApplyMotionSpec(node, "scale", scale);
					if (spawn != null) ApplySpawnSpec(node, spawn);
					if (forceFields != null)
					{
						foreach (var ff in forceFields)
						{
							if (ff == null) throw new McpException("forceFields entries cannot be null.");
							ApplyForceFieldSpec(node, ff);
						}
					}
					if (rendererSettings != null) ApplyRendererSpec(node, rendererSettings);
					// Apply material before textures if switching to Lighting/File exposes new slots, and textures before uvs so scrollSize auto-fills.
					if (material != null) ApplyMaterialSpec(node, material);
					if (textures != null)
					{
						foreach (var tex in textures)
						{
							if (tex == null) throw new McpException("textures entries cannot be null.");
							ApplyTextureSpec(node, tex);
						}
					}
					if (uvs != null)
					{
						foreach (var uv in uvs)
						{
							if (uv == null) throw new McpException("uvs entries cannot be null.");
							ApplyUvSpec(node, uv);
						}
					}
					if (advanced != null) ApplyAdvancedSpec(node, advanced);
					if (colors != null)
					{
						foreach (var col in colors)
						{
							if (col == null) throw new McpException("colors entries cannot be null.");
							ApplyColorSpec(node, col);
						}
					}
					if (depth != null) ApplyDepthSpec(node, depth);
					if (killRule != null) ApplyKillRuleSpec(node, killRule);
					if (collision != null) ApplyCollisionSpec(node, collision);
					if (sound != null) ApplySoundSpec(node, sound);
				});

				var nid = Id(node);
				var path = Find(nid).Path;
				var props = new NodeProperties(nid, ReadCommon(node.CommonValues), ReadLocation(node.LocationValues),
					ReadRotation(node.RotationValues), ReadScale(node.ScalingValues), ReadSpawn(node.GenerationLocationValues),
					new[] { 1, 2, 3, 4 }.Select(s => ReadForceField(node, s)).ToArray(),
					ReadRenderer(node), ReadUvs(node), ReadAdvanced(node),
					ReadDepth(node.DepthValues), ReadKillRule(node.KillRulesValues),
					ReadCollision(node.CollisionsValues), ReadSound(node.SoundValues));
				var app = new Appearance(nid, node.DrawingValues.Type.Value.ToString(),
					Colors(node.DrawingValues).Select(ReadColor).ToArray(),
					Textures(node).Select(ReadTexture).ToArray(),
					ReadMaterial(node.RendererCommonValues),
					Curves(node).Select(c => c.Name).ToArray());
				return new ConfigureNodeResult(nid, Details(node, path), props, app);
			}, cancellationToken);
		}

		static void ApplyCommonSpec(Node node, CommonSpec s)
		{
			var c = node.CommonValues;
			if (s.InfiniteGeneration == true && s.MaxGeneration.HasValue)
				throw new McpException("Cannot set both infiniteGeneration=true and maxGeneration.");
			if (s.MaxGeneration.HasValue && s.MaxGeneration.Value < 1) throw new McpException("maxGeneration must be >= 1.");
			if (s.Life != null) ApplyIntRange(c.Life, s.Life, "life", 1, int.MaxValue / 2);
			if (s.InfiniteGeneration.HasValue) { EnsureStatic(c.MaxGeneration.IsDynamicEquationEnabled, "maxGeneration"); c.MaxGeneration.Infinite.Value = s.InfiniteGeneration.Value; }
			if (s.MaxGeneration.HasValue) { EnsureStatic(c.MaxGeneration.IsDynamicEquationEnabled, "maxGeneration"); c.MaxGeneration.Infinite.Value = false; c.MaxGeneration.Value.Value = s.MaxGeneration.Value; }
			if (s.GenerationTiming != null) c.Generation.Timing.Value = Option<CommonValues.GenerationTimingType>(s.GenerationTiming);
			if (s.GenerationTime != null) ApplyFloatRange(c.Generation.GenerationTime, s.GenerationTime, "generationTime", 0.00001f);
			if (s.GenerationTimeOffset != null) ApplyFloatRange(c.Generation.GenerationTimeOffset, s.GenerationTimeOffset, "generationTimeOffset");
			if (s.ToStartGeneration != null) c.Generation.ToStartGeneration.Value = Option<TriggerType>(s.ToStartGeneration);
			if (s.ToStopGeneration != null) c.Generation.ToStopGeneration.Value = Option<TriggerType>(s.ToStopGeneration);
			if (s.Trigger != null) c.Generation.Trigger.Value = Option<TriggerType>(s.Trigger);
			if (s.TriggerCount != null) ApplyIntRange(c.Generation.TriggerCount, s.TriggerCount, "triggerCount", 0);
			if (s.LocationEffectType != null) c.LocationEffectType.Value = Option<TranslationParentEffectType>(s.LocationEffectType);
			if (s.RotationEffectType != null) c.RotationEffectType.Value = Option<ParentEffectType>(s.RotationEffectType);
			if (s.ScaleEffectType != null) c.ScaleEffectType.Value = Option<ParentEffectType>(s.ScaleEffectType);
			if (s.MaxFollowSpeed != null) ApplyFloatRange(c.SteeringBehaviorParam.MaxFollowSpeed, s.MaxFollowSpeed, "maxFollowSpeed", 0f);
			if (s.SteeringSpeed != null) ApplyFloatRange(c.SteeringBehaviorParam.SteeringSpeed, s.SteeringSpeed, "steeringSpeed", 0f, 100f);
			if (s.RemoveWhenLifeIsExtinct.HasValue) c.Removal.WhenLifeIsExtinct.Value = s.RemoveWhenLifeIsExtinct.Value;
			if (s.RemoveWhenParentIsRemoved.HasValue) c.Removal.WhenParentIsRemoved.Value = s.RemoveWhenParentIsRemoved.Value;
			if (s.RemoveWhenAllChildrenAreRemoved.HasValue) c.Removal.WhenAllChildrenAreRemoved.Value = s.RemoveWhenAllChildrenAreRemoved.Value;
			if (s.TriggerToRemove != null) c.Removal.TriggerToRemove.Value = Option<TriggerType>(s.TriggerToRemove);
		}

		static void ApplyMotionSpec(Node node, string prop, MotionSpec m)
		{
			string resolvedCurve = null;
			if (!string.IsNullOrEmpty(m.CurvePath))
			{
				resolvedCurve = ResolvePath(m.CurvePath, CurveExtensions);
				if (!File.Exists(resolvedCurve)) throw new McpException($"Curve file not found: {resolvedCurve}");
			}
			else if (m.CurvePath != null) resolvedCurve = string.Empty;
			if (m.MoveSpeed.HasValue && (!float.IsFinite(m.MoveSpeed.Value) || m.MoveSpeed.Value < 0))
				throw new McpException("moveSpeed must be nonnegative and finite.");
			if (m.CurveScale.HasValue && !float.IsFinite(m.CurveScale.Value))
				throw new McpException("curveScale must be finite.");

			bool hasVecPva = m.Initial != null || m.Velocity != null || m.Acceleration != null;
			bool hasVecEase = m.Start != null || m.Middle != null || m.End != null;
			bool hasScalarVelAcc = m.ScalarVelocity != null || m.ScalarAcceleration != null;
			bool hasScalarEase = m.ScalarStart != null || m.ScalarMiddle != null || m.ScalarEnd != null;
			bool hasEaseMeta = m.MiddleEnabled.HasValue || m.EasingType != null || m.StartSpeed != null || m.EndSpeed != null;
			bool hasNurbs = resolvedCurve != null || m.CurveScale.HasValue || m.MoveSpeed.HasValue || m.LoopType != null;

			if (prop == "location")
			{
				var loc = node.LocationValues;
				var t = m.Mode == null ? loc.Type.Value : Option<LocationValues.ParamaterType>(m.Mode);
				if (m.FixedValue != null && t != LocationValues.ParamaterType.Fixed) throw new McpException("location.fixedValue requires mode=Fixed.");
				if (hasVecPva && t != LocationValues.ParamaterType.PVA) throw new McpException("location PVA fields require mode=PVA.");
				if ((hasVecEase || hasEaseMeta) && t != LocationValues.ParamaterType.Easing) throw new McpException("location easing fields require mode=Easing.");
				if (hasNurbs && t != LocationValues.ParamaterType.NurbsCurve) throw new McpException("location NURBS fields require mode=NurbsCurve.");
				if (m.ScalarInitial != null && t != LocationValues.ParamaterType.ViewOffset) throw new McpException("location.scalarInitial requires mode=ViewOffset.");
				if (hasScalarVelAcc || hasScalarEase || m.Axis != null || m.VelocityAxis != null) throw new McpException("Invalid scalar/axis fields for location.");
				loc.Type.Value = t;
				switch (t)
				{
					case LocationValues.ParamaterType.Fixed: if (m.FixedValue != null) ApplyVec3(loc.Fixed.Location, m.FixedValue, "location.fixedValue"); break;
					case LocationValues.ParamaterType.PVA:
						if (m.Initial != null) ApplyVec3Range(loc.PVA.Location, m.Initial, "location.initial");
						if (m.Velocity != null) ApplyVec3Range(loc.PVA.Velocity, m.Velocity, "location.velocity");
						if (m.Acceleration != null) ApplyVec3Range(loc.PVA.Acceleration, m.Acceleration, "location.acceleration");
						break;
					case LocationValues.ParamaterType.Easing: ApplyVector3DEasing(loc.Easing, m.Start, m.Middle, m.End, m.MiddleEnabled, m.EasingType, m.StartSpeed, m.EndSpeed); break;
					case LocationValues.ParamaterType.NurbsCurve:
						if (resolvedCurve != null) loc.NurbsCurve.FilePath.SetAbsolutePath(resolvedCurve);
						if (m.CurveScale.HasValue) loc.NurbsCurve.Scale.Value = m.CurveScale.Value;
						if (m.MoveSpeed.HasValue) loc.NurbsCurve.MoveSpeed.Value = m.MoveSpeed.Value;
						if (m.LoopType != null) loc.NurbsCurve.LoopType.Value = Option<LocationValues.NurbsCurveParameter.NurbsLoopType>(m.LoopType);
						break;
					case LocationValues.ParamaterType.ViewOffset: if (m.ScalarInitial != null) ApplyFloatRange(loc.ViewOffset.Distance, m.ScalarInitial, "location.scalarInitial", 0f); break;
				}
			}
			else if (prop == "rotation")
			{
				var rot = node.RotationValues;
				var t = m.Mode == null ? rot.Type.Value : Option<RotationValues.ParamaterType>(m.Mode);
				if (m.FixedValue != null && t != RotationValues.ParamaterType.Fixed) throw new McpException("rotation.fixedValue requires mode=Fixed.");
				if (hasVecPva && t != RotationValues.ParamaterType.PVA) throw new McpException("rotation PVA fields require mode=PVA.");
				if (hasVecEase && t != RotationValues.ParamaterType.Easing) throw new McpException("rotation start/middle/end require mode=Easing.");
				if ((m.ScalarInitial != null || hasScalarVelAcc) && t != RotationValues.ParamaterType.AxisPVA) throw new McpException("rotation scalar PVA fields require mode=AxisPVA.");
				if (hasScalarEase && t != RotationValues.ParamaterType.AxisEasing) throw new McpException("rotation scalar easing fields require mode=AxisEasing.");
				if (m.Axis != null && t is not (RotationValues.ParamaterType.AxisPVA or RotationValues.ParamaterType.AxisEasing)) throw new McpException("rotation.axis requires mode=AxisPVA or AxisEasing.");
				if (hasEaseMeta && t is not (RotationValues.ParamaterType.Easing or RotationValues.ParamaterType.AxisEasing)) throw new McpException("rotation easing meta requires Easing or AxisEasing.");
				if (m.VelocityAxis != null && t != RotationValues.ParamaterType.RotateToVelocity) throw new McpException("rotation.velocityAxis requires mode=RotateToVelocity.");
				if (hasNurbs) throw new McpException("NURBS fields are only valid for location.");
				rot.Type.Value = t;
				switch (t)
				{
					case RotationValues.ParamaterType.Fixed: if (m.FixedValue != null) ApplyVec3(rot.Fixed.Rotation, m.FixedValue, "rotation.fixedValue"); break;
					case RotationValues.ParamaterType.PVA:
						if (m.Initial != null) ApplyVec3Range(rot.PVA.Rotation, m.Initial, "rotation.initial");
						if (m.Velocity != null) ApplyVec3Range(rot.PVA.Velocity, m.Velocity, "rotation.velocity");
						if (m.Acceleration != null) ApplyVec3Range(rot.PVA.Acceleration, m.Acceleration, "rotation.acceleration");
						break;
					case RotationValues.ParamaterType.Easing: ApplyVector3DEasing(rot.Easing, m.Start, m.Middle, m.End, m.MiddleEnabled, m.EasingType, m.StartSpeed, m.EndSpeed); break;
					case RotationValues.ParamaterType.AxisPVA:
						if (m.Axis != null) ApplyVec3Range(rot.AxisPVA.Axis, m.Axis, "rotation.axis");
						if (m.ScalarInitial != null) ApplyFloatRange(rot.AxisPVA.Rotation, m.ScalarInitial, "rotation.scalarInitial");
						if (m.ScalarVelocity != null) ApplyFloatRange(rot.AxisPVA.Velocity, m.ScalarVelocity, "rotation.scalarVelocity");
						if (m.ScalarAcceleration != null) ApplyFloatRange(rot.AxisPVA.Acceleration, m.ScalarAcceleration, "rotation.scalarAcceleration");
						break;
					case RotationValues.ParamaterType.AxisEasing:
						if (m.Axis != null) ApplyVec3Range(rot.AxisEasing.Axis, m.Axis, "rotation.axis");
						ApplyFloatEasing(rot.AxisEasing.Easing, m.ScalarStart, m.ScalarMiddle, m.ScalarEnd, m.MiddleEnabled, m.EasingType, m.StartSpeed, m.EndSpeed);
						break;
					case RotationValues.ParamaterType.RotateToVelocity: if (m.VelocityAxis != null) rot.Velocity.Axis.Value = Option<PlaneAxisType>(m.VelocityAxis); break;
				}
			}
			else
			{
				var sc = node.ScalingValues;
				var t = m.Mode == null ? sc.Type.Value : Option<ScaleValues.ParamaterType>(m.Mode);
				if (m.FixedValue != null && t != ScaleValues.ParamaterType.Fixed) throw new McpException("scale.fixedValue requires mode=Fixed.");
				if (hasVecPva && t != ScaleValues.ParamaterType.PVA) throw new McpException("scale PVA fields require mode=PVA.");
				if (hasVecEase && t != ScaleValues.ParamaterType.Easing) throw new McpException("scale start/middle/end require mode=Easing.");
				if ((m.ScalarInitial != null || hasScalarVelAcc) && t != ScaleValues.ParamaterType.SinglePVA) throw new McpException("scale scalar PVA fields require mode=SinglePVA.");
				if (hasScalarEase && t != ScaleValues.ParamaterType.SingleEasing) throw new McpException("scale scalar easing fields require mode=SingleEasing.");
				if (hasEaseMeta && t is not (ScaleValues.ParamaterType.Easing or ScaleValues.ParamaterType.SingleEasing)) throw new McpException("scale easing meta requires Easing or SingleEasing.");
				if (m.Axis != null || m.VelocityAxis != null || hasNurbs) throw new McpException("Invalid axis/velocityAxis/NURBS fields for scale.");
				sc.Type.Value = t;
				switch (t)
				{
					case ScaleValues.ParamaterType.Fixed: if (m.FixedValue != null) ApplyVec3(sc.Fixed.Scale, m.FixedValue, "scale.fixedValue"); break;
					case ScaleValues.ParamaterType.PVA:
						if (m.Initial != null) ApplyVec3Range(sc.PVA.Scale, m.Initial, "scale.initial");
						if (m.Velocity != null) ApplyVec3Range(sc.PVA.Velocity, m.Velocity, "scale.velocity");
						if (m.Acceleration != null) ApplyVec3Range(sc.PVA.Acceleration, m.Acceleration, "scale.acceleration");
						break;
					case ScaleValues.ParamaterType.Easing: ApplyVector3DEasing(sc.Easing, m.Start, m.Middle, m.End, m.MiddleEnabled, m.EasingType, m.StartSpeed, m.EndSpeed); break;
					case ScaleValues.ParamaterType.SinglePVA:
						if (m.ScalarInitial != null) ApplyFloatRange(sc.SinglePVA.Scale, m.ScalarInitial, "scale.scalarInitial");
						if (m.ScalarVelocity != null) ApplyFloatRange(sc.SinglePVA.Velocity, m.ScalarVelocity, "scale.scalarVelocity");
						if (m.ScalarAcceleration != null) ApplyFloatRange(sc.SinglePVA.Acceleration, m.ScalarAcceleration, "scale.scalarAcceleration");
						break;
					case ScaleValues.ParamaterType.SingleEasing: ApplyFloatEasing(sc.SingleEasing, m.ScalarStart, m.ScalarMiddle, m.ScalarEnd, m.MiddleEnabled, m.EasingType, m.StartSpeed, m.EndSpeed); break;
				}
			}
		}

		static void ApplySpawnSpec(Node node, SpawnSpec sp)
		{
			var s = node.GenerationLocationValues;
			var t = sp.Type == null ? s.Type.Value : Option<GenerationLocationValues.ParameterType>(sp.Type);
			if (sp.PointLocation != null && t != GenerationLocationValues.ParameterType.Point) throw new McpException("spawn.pointLocation requires type=Point.");
			if ((sp.RotationX != null || sp.RotationY != null) && t != GenerationLocationValues.ParameterType.Sphere) throw new McpException("spawn.rotationX/Y require type=Sphere.");
			if (sp.Radius != null && t is not (GenerationLocationValues.ParameterType.Sphere or GenerationLocationValues.ParameterType.Circle)) throw new McpException("spawn.radius requires Sphere or Circle.");
			if ((sp.AxisDirection != null || sp.AngleStart != null || sp.AngleEnd != null || sp.AngleNoise != null) && t != GenerationLocationValues.ParameterType.Circle) throw new McpException("spawn circle fields require type=Circle.");
			if (sp.Division.HasValue && t is not (GenerationLocationValues.ParameterType.Circle or GenerationLocationValues.ParameterType.Line)) throw new McpException("spawn.division requires Circle or Line.");
			if ((sp.LineStart != null || sp.LineEnd != null || sp.LineNoise != null) && t != GenerationLocationValues.ParameterType.Line) throw new McpException("spawn line fields require type=Line.");
			if ((sp.ModelReference != null || sp.ModelPath != null || sp.ProceduralModelIndex.HasValue || sp.ExternalModelIndex.HasValue || sp.Coordinate != null) && t != GenerationLocationValues.ParameterType.Model)
				throw new McpException("spawn model fields require type=Model.");
			if (sp.Division.HasValue && sp.Division.Value < 1) throw new McpException("spawn.division must be >= 1.");
			if (sp.ProceduralModelIndex.HasValue && (sp.ProceduralModelIndex < 0 || sp.ProceduralModelIndex >= Core.ProceduralModel.ProceduralModels.Values.Count))
				throw new McpException("spawn.proceduralModelIndex is out of range.");
			if (sp.ExternalModelIndex.HasValue && (sp.ExternalModelIndex < 0 || sp.ExternalModelIndex >= ExternalModelValues.SlotCount))
				throw new McpException($"spawn.externalModelIndex must be between 0 and {ExternalModelValues.SlotCount - 1}.");
			string resolvedModel = null;
			if (!string.IsNullOrEmpty(sp.ModelPath))
			{
				resolvedModel = ResolvePath(sp.ModelPath, ModelExtensions);
				if (!File.Exists(resolvedModel)) throw new McpException($"Model file not found: {resolvedModel}");
			}
			else if (sp.ModelPath != null) resolvedModel = string.Empty;

			s.Type.Value = t;
			if (sp.EffectsRotation.HasValue) s.EffectsRotation.Value = sp.EffectsRotation.Value;
			switch (t)
			{
				case GenerationLocationValues.ParameterType.Point:
					if (sp.PointLocation != null) ApplyVec3Range(s.Point.Location, sp.PointLocation, "spawn.pointLocation");
					break;
				case GenerationLocationValues.ParameterType.Sphere:
					if (sp.Radius != null) ApplyFloatRange(s.Sphere.Radius, sp.Radius, "spawn.radius", 0f);
					if (sp.RotationX != null) ApplyFloatRange(s.Sphere.RotationX, sp.RotationX, "spawn.rotationX");
					if (sp.RotationY != null) ApplyFloatRange(s.Sphere.RotationY, sp.RotationY, "spawn.rotationY");
					break;
				case GenerationLocationValues.ParameterType.Circle:
					if (sp.AxisDirection != null) s.Circle.AxisDirection.Value = Option<AxisType>(sp.AxisDirection);
					if (sp.Division.HasValue) s.Circle.Division.Value = sp.Division.Value;
					if (sp.Radius != null) ApplyFloatRange(s.Circle.Radius, sp.Radius, "spawn.radius");
					if (sp.AngleStart != null) ApplyFloatRange(s.Circle.AngleStart, sp.AngleStart, "spawn.angleStart");
					if (sp.AngleEnd != null) ApplyFloatRange(s.Circle.AngleEnd, sp.AngleEnd, "spawn.angleEnd");
					if (sp.AngleNoise != null) ApplyFloatRange(s.Circle.AngleNoize, sp.AngleNoise, "spawn.angleNoise");
					if (sp.SubType != null) s.Circle.Type.Value = Option<GenerationLocationValues.CircleType>(sp.SubType);
					break;
				case GenerationLocationValues.ParameterType.Line:
					if (sp.Division.HasValue) s.Line.Division.Value = sp.Division.Value;
					if (sp.LineStart != null) ApplyVec3Range(s.Line.PositionStart, sp.LineStart, "spawn.lineStart");
					if (sp.LineEnd != null) ApplyVec3Range(s.Line.PositionEnd, sp.LineEnd, "spawn.lineEnd");
					if (sp.LineNoise != null) ApplyFloatRange(s.Line.PositionNoize, sp.LineNoise, "spawn.lineNoise");
					if (sp.SubType != null) s.Line.Type.Value = Option<GenerationLocationValues.LineType>(sp.SubType);
					break;
				case GenerationLocationValues.ParameterType.Model:
					if (sp.ModelReference != null) s.Model.ModelReference.Value = Option<ModelReferenceType>(sp.ModelReference);
					else if (sp.ProceduralModelIndex.HasValue) s.Model.ModelReference.Value = ModelReferenceType.ProceduralModel;
					if (resolvedModel != null) s.Model.Model.SetAbsolutePath(resolvedModel);
					if (sp.ProceduralModelIndex.HasValue) s.Model.Reference.SetValueWithIndex(sp.ProceduralModelIndex.Value);
					if (sp.ExternalModelIndex.HasValue) s.Model.ExternalModelIndex.Value = sp.ExternalModelIndex.Value;
					if (sp.Coordinate != null) s.Model.Coordinate.Value = Option<GenerationLocationValues.ModelCoordinateType>(sp.Coordinate);
					if (sp.SubType != null) s.Model.Type.Value = Option<GenerationLocationValues.ModelType>(sp.SubType);
					break;
			}
		}

		static void ApplyForceFieldSpec(Node node, ForceFieldSpec f)
		{
			var ff = ForceFieldSlot(node, f.Slot);
			var t = f.Type == null ? ff.Type.Value : Option<LocalForceFieldType>(f.Type);
			var foType = f.FalloffType == null ? ff.Falloff.Type.Value : Option<ForceFieldFalloffType>(f.FalloffType);
			if (f.Gravitation.HasValue && t != LocalForceFieldType.Force) throw new McpException("forceField.gravitation requires type=Force.");
			if (f.VortexType != null && t != LocalForceFieldType.Vortex) throw new McpException("forceField.vortexType requires type=Vortex.");
			if ((f.TurbulenceType != null || f.Seed.HasValue || f.FieldScale.HasValue || f.Octave.HasValue) && t != LocalForceFieldType.Turbulence)
				throw new McpException("forceField turbulence fields require type=Turbulence.");
			if (f.Gravity != null && t != LocalForceFieldType.Gravity) throw new McpException("forceField.gravity requires type=Gravity.");
			if ((f.AttractiveControl.HasValue || f.AttractiveMinRange.HasValue || f.AttractiveMaxRange.HasValue) && t != LocalForceFieldType.AttractiveForce)
				throw new McpException("forceField attractive fields require type=AttractiveForce.");
			if ((f.FalloffPower.HasValue || f.FalloffMinDistance.HasValue || f.FalloffMaxDistance.HasValue) && foType == ForceFieldFalloffType.None)
				throw new McpException("forceField falloff fields require falloffType != None.");
			if ((f.TubeRadiusPower.HasValue || f.TubeMinRadius.HasValue || f.TubeMaxRadius.HasValue) && foType != ForceFieldFalloffType.Tube)
				throw new McpException("forceField tube fields require falloffType=Tube.");
			if ((f.ConeAnglePower.HasValue || f.ConeMinAngle.HasValue || f.ConeMaxAngle.HasValue) && foType != ForceFieldFalloffType.Cone)
				throw new McpException("forceField cone fields require falloffType=Cone.");

			if (f.Power.HasValue && !float.IsFinite(f.Power.Value)) throw new McpException("forceField.power must be finite.");
			if (f.Seed.HasValue && f.Seed.Value < 0) throw new McpException("forceField.seed must be >= 0.");
			if (f.FieldScale.HasValue && (!float.IsFinite(f.FieldScale.Value) || f.FieldScale.Value < 0)) throw new McpException("forceField.fieldScale must be >= 0.");
			if (f.Octave.HasValue && (f.Octave < 1 || f.Octave > 10)) throw new McpException("forceField.octave must be in [1,10].");
			if (f.AttractiveControl.HasValue && !float.IsFinite(f.AttractiveControl.Value)) throw new McpException("forceField.attractiveControl must be finite.");
			if (f.AttractiveMinRange.HasValue && (!float.IsFinite(f.AttractiveMinRange.Value) || f.AttractiveMinRange < 0 || f.AttractiveMinRange > 1000)) throw new McpException("forceField.attractiveMinRange must be in [0,1000].");
			if (f.AttractiveMaxRange.HasValue && (!float.IsFinite(f.AttractiveMaxRange.Value) || f.AttractiveMaxRange < 0 || f.AttractiveMaxRange > 1000)) throw new McpException("forceField.attractiveMaxRange must be in [0,1000].");
			if ((f.AttractiveMinRange.HasValue || f.AttractiveMaxRange.HasValue) &&
				(f.AttractiveMinRange ?? ff.AttractiveForce.MinRange.Value) > (f.AttractiveMaxRange ?? ff.AttractiveForce.MaxRange.Value))
				throw new McpException("forceField.attractiveMinRange must be <= attractiveMaxRange.");

			ff.Type.Value = t;
			if (f.Power.HasValue) ff.Power.Value = f.Power.Value;
			if (f.Position != null) ApplyVec3(ff.Position, f.Position, "forceField.position");
			if (f.Rotation != null) ApplyVec3(ff.Rotation, f.Rotation, "forceField.rotation");
			switch (t)
			{
				case LocalForceFieldType.Force: if (f.Gravitation.HasValue) ff.Force.Gravitation.Value = f.Gravitation.Value; break;
				case LocalForceFieldType.Vortex: if (f.VortexType != null) ff.Vortex.VortexType.Value = Option<ForceFieldVortexType>(f.VortexType); break;
				case LocalForceFieldType.Turbulence:
					if (f.TurbulenceType != null) ff.Turbulence.TurbulenceType.Value = Option<ForceFieldTurbulenceType>(f.TurbulenceType);
					if (f.Seed.HasValue) ff.Turbulence.Seed.Value = f.Seed.Value;
					if (f.FieldScale.HasValue) ff.Turbulence.FieldScale.Value = f.FieldScale.Value;
					if (f.Octave.HasValue) ff.Turbulence.Octave.Value = f.Octave.Value;
					break;
				case LocalForceFieldType.Gravity: if (f.Gravity != null) ApplyVec3(ff.Gravity.Gravity, f.Gravity, "forceField.gravity"); break;
				case LocalForceFieldType.AttractiveForce:
					if (f.AttractiveControl.HasValue) ff.AttractiveForce.Control.Value = f.AttractiveControl.Value;
					if (f.AttractiveMinRange.HasValue) ff.AttractiveForce.MinRange.Value = f.AttractiveMinRange.Value;
					if (f.AttractiveMaxRange.HasValue) ff.AttractiveForce.MaxRange.Value = f.AttractiveMaxRange.Value;
					break;
			}
			var fo = ff.Falloff;
			fo.Type.Value = foType;
			if (f.FalloffPower.HasValue) { if (!float.IsFinite(f.FalloffPower.Value)) throw new McpException("falloffPower must be finite."); fo.Power.Value = f.FalloffPower.Value; }
			if (f.FalloffMinDistance.HasValue || f.FalloffMaxDistance.HasValue)
			{
				var min = f.FalloffMinDistance ?? fo.MinDistance.Value;
				var max = f.FalloffMaxDistance ?? fo.MaxDistance.Value;
				if (!float.IsFinite(min) || !float.IsFinite(max) || min < 0 || max < 0 || min > max) throw new McpException("Invalid falloff distance range.");
				fo.MinDistance.Value = min; fo.MaxDistance.Value = max;
			}
			if (f.TubeRadiusPower.HasValue) { if (!float.IsFinite(f.TubeRadiusPower.Value)) throw new McpException("tubeRadiusPower must be finite."); fo.Tube.RadiusPower.Value = f.TubeRadiusPower.Value; }
			if (f.TubeMinRadius.HasValue || f.TubeMaxRadius.HasValue)
			{
				var min = f.TubeMinRadius ?? fo.Tube.MinRadius.Value;
				var max = f.TubeMaxRadius ?? fo.Tube.MaxRadius.Value;
				if (!float.IsFinite(min) || !float.IsFinite(max) || min < 0 || max < 0 || min > max) throw new McpException("Invalid tube radius range.");
				fo.Tube.MinRadius.Value = min; fo.Tube.MaxRadius.Value = max;
			}
			if (f.ConeAnglePower.HasValue) { if (!float.IsFinite(f.ConeAnglePower.Value)) throw new McpException("coneAnglePower must be finite."); fo.Cone.AnglePower.Value = f.ConeAnglePower.Value; }
			if (f.ConeMinAngle.HasValue || f.ConeMaxAngle.HasValue)
			{
				var min = f.ConeMinAngle ?? fo.Cone.MinAngle.Value;
				var max = f.ConeMaxAngle ?? fo.Cone.MaxAngle.Value;
				if (!float.IsFinite(min) || !float.IsFinite(max) || min < 0 || max < 0 || min > max) throw new McpException("Invalid cone angle range.");
				fo.Cone.MinAngle.Value = min; fo.Cone.MaxAngle.Value = max;
			}
		}

		static void ApplyRendererSpec(Node node, RendererSpec r)
		{
			var d = node.DrawingValues;
			if (r.VertexCount.HasValue && (r.VertexCount < 3 || r.VertexCount > 256)) throw new McpException("vertexCount must be in [3,256].");
			if (r.SplineDivision.HasValue && r.SplineDivision < 1) throw new McpException("splineDivision must be >= 1.");
			if (r.TileLength.HasValue && (!float.IsFinite(r.TileLength.Value) || r.TileLength < 0.1f)) throw new McpException("tileLength must be >= 0.1.");
			if (r.TileEdgeHead.HasValue && r.TileEdgeHead < 0) throw new McpException("tileEdgeHead must be >= 0.");
			if (r.TileEdgeTail.HasValue && r.TileEdgeTail < 0) throw new McpException("tileEdgeTail must be >= 0.");
			if (r.CenterRatioFixed.HasValue && (!float.IsFinite(r.CenterRatioFixed.Value) || r.CenterRatioFixed < 0 || r.CenterRatioFixed > 1)) throw new McpException("centerRatioFixed must be in [0,1].");
			if (r.StartingFade.HasValue && (!float.IsFinite(r.StartingFade.Value) || r.StartingFade < 0 || r.StartingFade > 360)) throw new McpException("startingFade must be in [0,360].");
			if (r.EndingFade.HasValue && (!float.IsFinite(r.EndingFade.Value) || r.EndingFade < 0 || r.EndingFade > 360)) throw new McpException("endingFade must be in [0,360].");
			if (r.ProceduralModelIndex.HasValue && (r.ProceduralModelIndex < 0 || r.ProceduralModelIndex >= Core.ProceduralModel.ProceduralModels.Values.Count))
				throw new McpException("proceduralModelIndex is out of range.");
			if (r.ExternalModelIndex.HasValue && (r.ExternalModelIndex < 0 || r.ExternalModelIndex >= ExternalModelValues.SlotCount))
				throw new McpException($"externalModelIndex must be in [0,{ExternalModelValues.SlotCount - 1}].");
			string resolvedModel = null;
			if (!string.IsNullOrEmpty(r.ModelPath))
			{
				resolvedModel = ResolvePath(r.ModelPath, ModelExtensions);
				if (!File.Exists(resolvedModel)) throw new McpException($"Model file not found: {resolvedModel}");
			}
			else if (r.ModelPath != null) resolvedModel = string.Empty;

			switch (d.Type.Value)
			{
				case Renderer.Sprite:
					var sp = d.Sprite;
					if (r.RenderingOrder != null) sp.RenderingOrder.Value = Option<RenderingOrder>(r.RenderingOrder);
					if (r.Billboard != null) sp.Billboard.Value = Option<RendererValues.BillboardType>(r.Billboard);
					if (r.SpriteColorMode != null) sp.Color.Value = Option<RendererValues.SpriteParamater.ColorType>(r.SpriteColorMode);
					if (r.ColorLL != null) ApplyColorBytes(sp.Color_Fixed_LL, r.ColorLL, "colorLL");
					if (r.ColorLR != null) ApplyColorBytes(sp.Color_Fixed_LR, r.ColorLR, "colorLR");
					if (r.ColorUL != null) ApplyColorBytes(sp.Color_Fixed_UL, r.ColorUL, "colorUL");
					if (r.ColorUR != null) ApplyColorBytes(sp.Color_Fixed_UR, r.ColorUR, "colorUR");
					if (r.SpritePositionMode != null) sp.Position.Value = Option<RendererValues.SpriteParamater.PositionType>(r.SpritePositionMode);
					if (r.PosLL != null) ApplyVec2(sp.Position_Fixed_LL, r.PosLL, "posLL");
					if (r.PosLR != null) ApplyVec2(sp.Position_Fixed_LR, r.PosLR, "posLR");
					if (r.PosUL != null) ApplyVec2(sp.Position_Fixed_UL, r.PosUL, "posUL");
					if (r.PosUR != null) ApplyVec2(sp.Position_Fixed_UR, r.PosUR, "posUR");
					break;
				case Renderer.Ring:
					var rg = d.Ring;
					if (r.RingShape != null) rg.RingShape.Type.Value = Option<RingShapeType>(r.RingShape);
					if (r.RenderingOrder != null) rg.RenderingOrder.Value = Option<RenderingOrder>(r.RenderingOrder);
					if (r.Billboard != null) rg.Billboard.Value = Option<RendererValues.BillboardType>(r.Billboard);
					if (r.VertexCount.HasValue) rg.VertexCount.Value = r.VertexCount.Value;
					var outMode = r.OuterMode == null ? rg.Outer.Value : Option<RendererValues.RingParamater.LocationType>(r.OuterMode);
					if (outMode != RendererValues.RingParamater.LocationType.Fixed && r.OuterFixed != null) throw new McpException("outerFixed requires outerMode=Fixed.");
					if (outMode != RendererValues.RingParamater.LocationType.PVA && (r.OuterInitial != null || r.OuterVelocity != null || r.OuterAcceleration != null)) throw new McpException("outer PVA fields require outerMode=PVA.");
					if (outMode != RendererValues.RingParamater.LocationType.Easing && (r.OuterStart != null || r.OuterEnd != null || r.OuterStartSpeed != null || r.OuterEndSpeed != null)) throw new McpException("outer easing fields require outerMode=Easing.");
					rg.Outer.Value = outMode;
					if (outMode == RendererValues.RingParamater.LocationType.Fixed && r.OuterFixed != null) ApplyVec2(rg.Outer_Fixed.Location, r.OuterFixed, "outerFixed");
					else if (outMode == RendererValues.RingParamater.LocationType.PVA)
					{
						if (r.OuterInitial != null) ApplyVec2Range(rg.Outer_PVA.Location, r.OuterInitial, "outerInitial");
						if (r.OuterVelocity != null) ApplyVec2Range(rg.Outer_PVA.Velocity, r.OuterVelocity, "outerVelocity");
						if (r.OuterAcceleration != null) ApplyVec2Range(rg.Outer_PVA.Acceleration, r.OuterAcceleration, "outerAcceleration");
					}
					else if (outMode == RendererValues.RingParamater.LocationType.Easing)
						ApplyVector2DEasing(rg.Outer_Easing, r.OuterStart, r.OuterEnd, r.OuterStartSpeed, r.OuterEndSpeed, "outer");

					var inMode = r.InnerMode == null ? rg.Inner.Value : Option<RendererValues.RingParamater.LocationType>(r.InnerMode);
					if (inMode != RendererValues.RingParamater.LocationType.Fixed && r.InnerFixed != null) throw new McpException("innerFixed requires innerMode=Fixed.");
					if (inMode != RendererValues.RingParamater.LocationType.PVA && (r.InnerInitial != null || r.InnerVelocity != null || r.InnerAcceleration != null)) throw new McpException("inner PVA fields require innerMode=PVA.");
					if (inMode != RendererValues.RingParamater.LocationType.Easing && (r.InnerStart != null || r.InnerEnd != null || r.InnerStartSpeed != null || r.InnerEndSpeed != null)) throw new McpException("inner easing fields require innerMode=Easing.");
					rg.Inner.Value = inMode;
					if (inMode == RendererValues.RingParamater.LocationType.Fixed && r.InnerFixed != null) ApplyVec2(rg.Inner_Fixed.Location, r.InnerFixed, "innerFixed");
					else if (inMode == RendererValues.RingParamater.LocationType.PVA)
					{
						if (r.InnerInitial != null) ApplyVec2Range(rg.Inner_PVA.Location, r.InnerInitial, "innerInitial");
						if (r.InnerVelocity != null) ApplyVec2Range(rg.Inner_PVA.Velocity, r.InnerVelocity, "innerVelocity");
						if (r.InnerAcceleration != null) ApplyVec2Range(rg.Inner_PVA.Acceleration, r.InnerAcceleration, "innerAcceleration");
					}
					else if (inMode == RendererValues.RingParamater.LocationType.Easing)
						ApplyVector2DEasing(rg.Inner_Easing, r.InnerStart, r.InnerEnd, r.InnerStartSpeed, r.InnerEndSpeed, "inner");

					var crMode = r.CenterRatioMode == null ? rg.CenterRatio.Value : Option<RendererValues.RingParamater.CenterRatioType>(r.CenterRatioMode);
					rg.CenterRatio.Value = crMode;
					if (crMode == RendererValues.RingParamater.CenterRatioType.Fixed && r.CenterRatioFixed.HasValue) rg.CenterRatio_Fixed.Value = r.CenterRatioFixed.Value;
					else if (crMode == RendererValues.RingParamater.CenterRatioType.Random && r.CenterRatioRandom != null) ApplyFloatRange(rg.CenterRatio_Random, r.CenterRatioRandom, "centerRatioRandom", 0f, 1f);
					else if (crMode == RendererValues.RingParamater.CenterRatioType.Easing)
						ApplyFloatEasing(rg.CenterRatio_Easing, r.CenterRatioStart, r.CenterRatioMiddle, r.CenterRatioEnd, r.CenterRatioMiddleEnabled, r.CenterRatioEasingType, r.CenterRatioStartSpeed, r.CenterRatioEndSpeed, 0f, 1f);

					if (r.StartingFade.HasValue) rg.RingShape.Crescent.StartingFade.Value = r.StartingFade.Value;
					if (r.EndingFade.HasValue) rg.RingShape.Crescent.EndingFade.Value = r.EndingFade.Value;
					if (r.StartingAngle.HasValue) { if (!float.IsFinite(r.StartingAngle.Value)) throw new McpException("startingAngle must be finite."); rg.RingShape.Crescent.StartingAngle.Value = FixedRandomEasingType.Fixed; rg.RingShape.Crescent.StartingAngle_Fixed.Value = r.StartingAngle.Value; }
					if (r.EndingAngle.HasValue) { if (!float.IsFinite(r.EndingAngle.Value)) throw new McpException("endingAngle must be finite."); rg.RingShape.Crescent.EndingAngle.Value = FixedRandomEasingType.Fixed; rg.RingShape.Crescent.EndingAngle_Fixed.Value = r.EndingAngle.Value; }
					break;
				case Renderer.Ribbon:
					var rb = d.Ribbon;
					if (r.ViewpointDependent.HasValue) rb.ViewpointDependent.Value = r.ViewpointDependent.Value;
					if (r.RibbonColorMode != null) rb.Color.Value = Option<RendererValues.RibbonParamater.ColorType>(r.RibbonColorMode);
					if (r.ColorLeft != null) ApplyColorBytes(rb.Color_Fixed_L, r.ColorLeft, "colorLeft");
					if (r.ColorRight != null) ApplyColorBytes(rb.Color_Fixed_R, r.ColorRight, "colorRight");
					if (r.RibbonPositionMode != null) rb.Position.Value = Option<RendererValues.RibbonParamater.PositionType>(r.RibbonPositionMode);
					if (r.PosLeft.HasValue) { if (!float.IsFinite(r.PosLeft.Value)) throw new McpException("posLeft must be finite."); rb.Position_Fixed_L.Value = r.PosLeft.Value; }
					if (r.PosRight.HasValue) { if (!float.IsFinite(r.PosRight.Value)) throw new McpException("posRight must be finite."); rb.Position_Fixed_R.Value = r.PosRight.Value; }
					if (r.SplineDivision.HasValue) rb.SplineDivision.Value = r.SplineDivision.Value;
					if (r.TrailTimeSource != null) d.TrailTimeSource.Value = Option<TrailTimeSourceType>(r.TrailTimeSource);
					if (r.UvTileType != null) d.TextureUVType.Type.Value = Option<TextureUVType>(r.UvTileType);
					if (r.TileLength.HasValue) d.TextureUVType.TileLength.Value = r.TileLength.Value;
					if (r.TileEdgeHead.HasValue) d.TextureUVType.TileEdgeHead.Value = r.TileEdgeHead.Value;
					if (r.TileEdgeTail.HasValue) d.TextureUVType.TileEdgeTail.Value = r.TileEdgeTail.Value;
					if (r.TileLoopingArea != null) ApplyVec2(d.TextureUVType.TileLoopingArea, r.TileLoopingArea, "tileLoopingArea");
					break;
				case Renderer.Track:
					var tr = d.Track;
					if (r.TrackSizeFor.HasValue) { if (!float.IsFinite(r.TrackSizeFor.Value) || r.TrackSizeFor < 0) throw new McpException("trackSizeFor must be >= 0."); tr.TrackSizeFor.Value = TrackSizeType.Fixed; tr.TrackSizeFor_Fixed.Value = r.TrackSizeFor.Value; }
					if (r.TrackSizeMiddle.HasValue) { if (!float.IsFinite(r.TrackSizeMiddle.Value) || r.TrackSizeMiddle < 0) throw new McpException("trackSizeMiddle must be >= 0."); tr.TrackSizeMiddle.Value = TrackSizeType.Fixed; tr.TrackSizeMiddle_Fixed.Value = r.TrackSizeMiddle.Value; }
					if (r.TrackSizeBack.HasValue) { if (!float.IsFinite(r.TrackSizeBack.Value) || r.TrackSizeBack < 0) throw new McpException("trackSizeBack must be >= 0."); tr.TrackSizeBack.Value = TrackSizeType.Fixed; tr.TrackSizeBack_Fixed.Value = r.TrackSizeBack.Value; }
					if (r.SplineDivision.HasValue) tr.SplineDivision.Value = r.SplineDivision.Value;
					if (r.TrailSmoothing != null) d.TrailSmoothing.Value = Option<TrailSmoothingType>(r.TrailSmoothing);
					if (r.TrailTimeSource != null) d.TrailTimeSource.Value = Option<TrailTimeSourceType>(r.TrailTimeSource);
					if (r.UvTileType != null) d.TextureUVType.Type.Value = Option<TextureUVType>(r.UvTileType);
					if (r.TileLength.HasValue) d.TextureUVType.TileLength.Value = r.TileLength.Value;
					if (r.TileEdgeHead.HasValue) d.TextureUVType.TileEdgeHead.Value = r.TileEdgeHead.Value;
					if (r.TileEdgeTail.HasValue) d.TextureUVType.TileEdgeTail.Value = r.TileEdgeTail.Value;
					if (r.TileLoopingArea != null) ApplyVec2(d.TextureUVType.TileLoopingArea, r.TileLoopingArea, "tileLoopingArea");
					break;
				case Renderer.Model:
					var md = d.Model;
					if (r.ModelReference != null) md.ModelReference.Value = Option<ModelReferenceType>(r.ModelReference);
					else if (r.ProceduralModelIndex.HasValue) md.ModelReference.Value = ModelReferenceType.ProceduralModel;
					if (resolvedModel != null) md.Model.SetAbsolutePath(resolvedModel);
					if (r.ProceduralModelIndex.HasValue) md.Reference.SetValueWithIndex(r.ProceduralModelIndex.Value);
					if (r.ExternalModelIndex.HasValue) md.ExternalModelIndex.Value = r.ExternalModelIndex.Value;
					if (r.Billboard != null) md.Billboard.Value = Option<RendererValues.BillboardType>(r.Billboard);
					if (r.Culling != null) md.Culling.Value = Option<CullingValues>(r.Culling);
					break;
			}
		}

		static void ApplyTextureSpec(Node node, TextureSpec spec)
		{
			var slotName = string.IsNullOrEmpty(spec.Slot) ? "color" : spec.Slot;
			var texture = Textures(node).SingleOrDefault(t => t.Name == slotName)
				?? throw new McpException($"Unavailable texture slot '{slotName}'.");
			if (spec.Path == null && spec.Filter == null && spec.Wrap == null)
				throw new McpException($"Texture '{slotName}' requires path, filter or wrap.");
			if (texture.Filter == null && (spec.Filter != null || spec.Wrap != null))
				throw new McpException("The material file controls sampling.");
			var newFilter = spec.Filter == null ? texture.Filter?.Value : Option<Filter>(spec.Filter);
			var newWrap = spec.Wrap == null ? texture.Wrap?.Value : Option<Wrap>(spec.Wrap);
			var path = spec.Path;
			if (!string.IsNullOrEmpty(path))
			{
				path = ResolvePath(path, ".png", ".dds", ".tga");
				var image = new Utils.TextureInformation();
				if (!image.Load(path) || image.Width < 1 || image.Height < 1)
					throw new McpException($"The texture '{path}' is missing or unreadable.");
			}
			if (path != null)
			{
				texture.Path.SetAbsolutePath(path);
				if (texture.Enabled != null) texture.Enabled.Value = path.Length > 0;
				if (texture.ParentEnabled != null && path.Length > 0) texture.ParentEnabled.Value = true;
			}
			if (newFilter.HasValue) texture.Filter.Value = newFilter.Value;
			if (newWrap.HasValue) texture.Wrap.Value = newWrap.Value;
		}

		static void ApplyMaterialSpec(Node node, MaterialSpec spec)
		{
			var common = node.RendererCommonValues;
			var material = spec.Type == null ? common.Material.Value : Option<Material>(spec.Type);
			var alpha = spec.Blend == null ? common.AlphaBlend.Value : Option<AlphaBlendType>(spec.Blend);
			if (spec.Path != null && spec.Type == null) material = Material.File;
			if (spec.Path != null && material != Material.File) throw new McpException("Only File materials accept a path.");
			if (spec.Emissive.HasValue && (material is not (Material.Default or Material.Lighting) || spec.Emissive < 0 || !float.IsFinite(spec.Emissive.Value)))
				throw new McpException("Emissive must be nonnegative and requires Default or Lighting.");
			if (spec.Distortion.HasValue && (material != Material.BackDistortion || !float.IsFinite(spec.Distortion.Value)))
				throw new McpException("Distortion requires BackDistortion and a finite number.");
			var path = spec.Path;
			if (material == Material.File && (spec.Type != null || path != null))
			{
				path = ResolvePath(path ?? common.MaterialFile.Path.AbsolutePath, ".efkmat");
				if (!new Utils.MaterialInformation().Load(path)) throw new McpException("Missing or incompatible .efkmat file.");
			}
			if (path != null) common.MaterialFile.Path.SetAbsolutePath(path);
			common.Material.Value = material;
			common.AlphaBlend.Value = alpha;
			if (spec.Emissive.HasValue) common.EmissiveScaling.Value = spec.Emissive.Value;
			if (spec.Distortion.HasValue) common.DistortionIntensity.Value = spec.Distortion.Value;
			if (spec.ZWrite.HasValue) common.ZWrite.Value = spec.ZWrite.Value;
			if (spec.ZTest.HasValue) common.ZTest.Value = spec.ZTest.Value;
		}

		static void ApplyUvSpec(Node node, UvSpec u)
		{
			var slot = string.IsNullOrEmpty(u.Slot) ? "color" : u.Slot;
			var target = UvTargets(node).SingleOrDefault(x => x.Slot == slot)
				?? throw new McpException($"Unknown UV slot '{slot}'.");
			var t = u.Mode == null ? target.Mode.Value : Option<UVType>(u.Mode);
			if (u.FrameLengthInfinite == true && u.FrameLength.HasValue) throw new McpException("Cannot set both frameLengthInfinite=true and frameLength.");
			if (t is not (UVType.Fixed or UVType.Animation) && (u.Start != null || u.Size != null)) throw new McpException("uv start/size require Fixed or Animation.");
			if (t != UVType.Animation && (u.FrameLength.HasValue || u.FrameLengthInfinite.HasValue || u.FrameCountX.HasValue || u.FrameCountY.HasValue || u.LoopType != null || u.StartSheet != null || u.Interpolation != null))
				throw new McpException("uv animation fields require mode=Animation.");
			if (t != UVType.Scroll && (u.ScrollStart != null || u.ScrollSize != null || u.ScrollSpeed != null))
				throw new McpException("uv scroll fields require mode=Scroll.");
			if (u.FrameLength.HasValue && u.FrameLength < 1) throw new McpException("frameLength must be >= 1.");
			if (u.FrameCountX.HasValue && u.FrameCountX < 1) throw new McpException("frameCountX must be >= 1.");
			if (u.FrameCountY.HasValue && u.FrameCountY < 1) throw new McpException("frameCountY must be >= 1.");
			if (u.FlipHorizontalProbability.HasValue && (u.FlipHorizontalProbability < 0 || u.FlipHorizontalProbability > 100))
				throw new McpException("flipHorizontalProbability must be in [0,100].");

			target.Mode.Value = t;
			if (t == UVType.Fixed)
			{
				if (u.Start != null) ApplyVec2(target.Fixed.Start, u.Start, "uv.start");
				if (u.Size != null) ApplyVec2(target.Fixed.Size, u.Size, "uv.size");
			}
			else if (t == UVType.Animation)
			{
				if (u.Start != null) ApplyVec2(target.Anim.Start, u.Start, "uv.start");
				if (u.Size != null) ApplyVec2(target.Anim.Size, u.Size, "uv.size");
				if (u.FrameLengthInfinite.HasValue) target.Anim.FrameLength.Infinite.Value = u.FrameLengthInfinite.Value;
				if (u.FrameLength.HasValue) { target.Anim.FrameLength.Infinite.Value = false; target.Anim.FrameLength.Value.Value = u.FrameLength.Value; }
				if (u.FrameCountX.HasValue) target.Anim.FrameCountX.Value = u.FrameCountX.Value;
				if (u.FrameCountY.HasValue) target.Anim.FrameCountY.Value = u.FrameCountY.Value;
				if (u.LoopType != null) target.Anim.LoopType.Value = Option<RendererCommonValues.LoopType>(u.LoopType);
				if (u.StartSheet != null) ApplyIntRange(target.Anim.StartSheet, u.StartSheet, "uv.startSheet", 0);
				if (u.Interpolation != null)
				{
					if (target.Interp == null) throw new McpException("Flipbook interpolation is only supported on the color slot.");
					target.Interp.Value = Option<RendererCommonValues.FlipbookInterpolationType>(u.Interpolation);
				}
			}
			else if (t == UVType.Scroll)
			{
				if (u.ScrollStart != null) ApplyVec2Range(target.Scroll.Start, u.ScrollStart, "uv.scrollStart");
				if (u.ScrollSize != null) ApplyVec2Range(target.Scroll.Size, u.ScrollSize, "uv.scrollSize");
				else if (target.Scroll.Size.X.Min == 0f && target.Scroll.Size.X.Max == 0f && target.Scroll.Size.Y.Min == 0f && target.Scroll.Size.Y.Max == 0f)
				{
					var autoSize = TryReadTextureSize(node, target.Slot);
					if (autoSize != null) ApplyVec2Range(target.Scroll.Size, new Vec2Range(autoSize), "uv.scrollSize");
				}
				if (u.ScrollSpeed != null) ApplyVec2Range(target.Scroll.Speed, u.ScrollSpeed, "uv.scrollSpeed");
			}
			if (u.FlipHorizontalProbability.HasValue)
			{
				if (target.Slot != "color") throw new McpException("flipHorizontalProbability is only supported on color.");
				node.RendererCommonValues.UVFlipHorizontalProbability.Value = u.FlipHorizontalProbability.Value;
			}
			if (u.TextureReferenceTarget != null)
			{
				if (target.Slot != "color") throw new McpException("textureReferenceTarget is only supported on color.");
				node.RendererCommonValues.UVTextureReferenceTarget.Value = Option<UVTextureReferenceTargetType>(u.TextureReferenceTarget);
			}
		}

		static void ApplyAdvancedSpec(Node node, AdvancedSpec a)
		{
			var rc = node.RendererCommonValues;
			var adv = node.AdvancedRendererCommonValuesValues;
			var parsedFadeIn = a.FadeInType == null ? (RendererCommonValues.FadeInMethod?)null : Option<RendererCommonValues.FadeInMethod>(a.FadeInType);
			var parsedFadeOut = a.FadeOutType == null ? (RendererCommonValues.FadeOutMethod?)null : Option<RendererCommonValues.FadeOutMethod>(a.FadeOutType);
			if (parsedFadeIn == RendererCommonValues.FadeInMethod.None && a.FadeInFrame.HasValue) throw new McpException("Cannot set fadeInFrame when fadeInType=None.");
			if (parsedFadeOut == RendererCommonValues.FadeOutMethod.None && a.FadeOutFrame.HasValue) throw new McpException("Cannot set fadeOutFrame when fadeOutType=None.");
			if (a.AlphaCutoffEnabled == false && (a.AlphaCutoffType != null || a.AlphaCutoffThreshold.HasValue)) throw new McpException("Cannot set alphaCutoff params when alphaCutoffEnabled=false.");
			if (a.FadeInFrame.HasValue && (!float.IsFinite(a.FadeInFrame.Value) || a.FadeInFrame < 0)) throw new McpException("fadeInFrame must be >= 0.");
			if (a.FadeOutFrame.HasValue && (!float.IsFinite(a.FadeOutFrame.Value) || a.FadeOutFrame < 0)) throw new McpException("fadeOutFrame must be >= 0.");
			if (a.UvDistortionIntensity.HasValue && (!float.IsFinite(a.UvDistortionIntensity.Value) || a.UvDistortionIntensity < -100 || a.UvDistortionIntensity > 100)) throw new McpException("uvDistortionIntensity must be in [-100,100].");
			if (a.BlendUvDistortionIntensity.HasValue && (!float.IsFinite(a.BlendUvDistortionIntensity.Value) || a.BlendUvDistortionIntensity < -100 || a.BlendUvDistortionIntensity > 100)) throw new McpException("blendUvDistortionIntensity must be in [-100,100].");
			if (a.AlphaCutoffThreshold.HasValue && (!float.IsFinite(a.AlphaCutoffThreshold.Value) || a.AlphaCutoffThreshold < 0 || a.AlphaCutoffThreshold > 1)) throw new McpException("alphaCutoffThreshold must be in [0,1].");
			if (a.EdgeThreshold.HasValue && (!float.IsFinite(a.EdgeThreshold.Value) || a.EdgeThreshold < 0 || a.EdgeThreshold > 1)) throw new McpException("edgeThreshold must be in [0,1].");
			if (a.EdgeColorScaling.HasValue && (!float.IsFinite(a.EdgeColorScaling.Value) || a.EdgeColorScaling < 0)) throw new McpException("edgeColorScaling must be >= 0.");
			if (a.FalloffPow.HasValue && (!float.IsFinite(a.FalloffPow.Value) || a.FalloffPow < 1 || a.FalloffPow > 100)) throw new McpException("falloffPow must be in [1,100].");
			if (a.SoftParticleDistance.HasValue && (!float.IsFinite(a.SoftParticleDistance.Value) || a.SoftParticleDistance < 0)) throw new McpException("softParticleDistance must be >= 0.");
			if (a.SoftParticleDistanceNear.HasValue && (!float.IsFinite(a.SoftParticleDistanceNear.Value) || a.SoftParticleDistanceNear < 0)) throw new McpException("softParticleDistanceNear must be >= 0.");
			if (a.SoftParticleDistanceNearOffset.HasValue && (!float.IsFinite(a.SoftParticleDistanceNearOffset.Value) || a.SoftParticleDistanceNearOffset < 0)) throw new McpException("softParticleDistanceNearOffset must be >= 0.");

			if (parsedFadeIn.HasValue) rc.FadeInType.Value = parsedFadeIn.Value;
			if (a.FadeInFrame.HasValue) { rc.FadeInType.Value = RendererCommonValues.FadeInMethod.Use; rc.FadeIn.Frame.Value = a.FadeInFrame.Value; }
			if (a.FadeInStartSpeed != null) rc.FadeIn.StartSpeed.Value = Option<EasingStart>(a.FadeInStartSpeed);
			if (a.FadeInEndSpeed != null) rc.FadeIn.EndSpeed.Value = Option<EasingEnd>(a.FadeInEndSpeed);
			if (parsedFadeOut.HasValue) rc.FadeOutType.Value = parsedFadeOut.Value;
			if (a.FadeOutFrame.HasValue) { if (rc.FadeOutType.Value == RendererCommonValues.FadeOutMethod.None) rc.FadeOutType.Value = RendererCommonValues.FadeOutMethod.WithinLifetime; rc.FadeOut.Frame.Value = a.FadeOutFrame.Value; }
			if (a.FadeOutStartSpeed != null) rc.FadeOut.StartSpeed.Value = Option<EasingStart>(a.FadeOutStartSpeed);
			if (a.FadeOutEndSpeed != null) rc.FadeOut.EndSpeed.Value = Option<EasingEnd>(a.FadeOutEndSpeed);
			if (a.ColorInheritType != null) rc.ColorInheritType.Value = Option<ParentEffectType>(a.ColorInheritType);
			if (a.UvDistortionIntensity.HasValue) adv.UVDistortionTextureParam.UVDistortionIntensity.Value = a.UvDistortionIntensity.Value;
			if (a.BlendType != null) adv.BlendTextureParams.BlendTextureParam.BlendType.Value = Option<AdvancedAlphaBlendType>(a.BlendType);
			if (a.BlendUvDistortionIntensity.HasValue) adv.BlendTextureParams.BlendUVDistortionTextureParam.UVDistortionIntensity.Value = a.BlendUvDistortionIntensity.Value;
			var ac = adv.AlphaCutoffParam;
			if (a.AlphaCutoffEnabled.HasValue) ac.Enabled.Value = a.AlphaCutoffEnabled.Value;
			if (a.AlphaCutoffType != null) { ac.Type.Value = Option<AlphaCutoffParameter.ParameterType>(a.AlphaCutoffType); ac.Enabled.Value = true; }
			if (a.AlphaCutoffThreshold.HasValue) { EnsureStatic(ac.Fixed.Threshold.IsDynamicEquationEnabled, "alphaCutoffThreshold"); ac.Fixed.Threshold.Value = a.AlphaCutoffThreshold.Value; ac.Enabled.Value = true; }
			if (a.EdgeThreshold.HasValue) ac.EdgeParam.EdgeThreshold.Value = a.EdgeThreshold.Value;
			if (a.EdgeColor != null) ApplyColorBytes(ac.EdgeParam.EdgeColor, a.EdgeColor, "edgeColor");
			if (a.EdgeColorScaling.HasValue) ac.EdgeParam.EdgeColorScaling.Value = a.EdgeColorScaling.Value;
			var fo = adv.FalloffParam;
			if (a.FalloffEnabled.HasValue) fo.Enabled.Value = a.FalloffEnabled.Value;
			if (a.FalloffBlendType != null) fo.ColorBlendType.Value = Option<FalloffParameter.BlendType>(a.FalloffBlendType);
			if (a.FalloffBeginColor != null) ApplyColorBytes(fo.BeginColor, a.FalloffBeginColor, "falloffBeginColor");
			if (a.FalloffEndColor != null) ApplyColorBytes(fo.EndColor, a.FalloffEndColor, "falloffEndColor");
			if (a.FalloffPow.HasValue) fo.Pow.Value = a.FalloffPow.Value;
			var sp = adv.SoftParticleParams;
			if (a.SoftParticleEnabled.HasValue) sp.Enabled.Value = a.SoftParticleEnabled.Value;
			if (a.SoftParticleDistance.HasValue) sp.Distance.Value = a.SoftParticleDistance.Value;
			if (a.SoftParticleDistanceNear.HasValue) sp.DistanceNear.Value = a.SoftParticleDistanceNear.Value;
			if (a.SoftParticleDistanceNearOffset.HasValue) sp.DistanceNearOffset.Value = a.SoftParticleDistanceNearOffset.Value;
		}

		static void ApplyColorSpec(Node node, ColorSpec col)
		{
			var slot = string.IsNullOrEmpty(col.Slot) ? "all" : col.Slot;
			var mode = string.IsNullOrEmpty(col.Mode) ? "Fixed" : col.Mode;
			var colorSpace = string.IsNullOrEmpty(col.ColorSpace) ? "RGBA" : col.ColorSpace;
			var slots = Colors(node.DrawingValues).Where(c => slot == "all" || c.Name == slot).ToArray();
			if (slots.Length == 0) throw new McpException($"Unknown color slot '{slot}'.");
			var type = Option<StandardColorType>(mode);
			if (type == StandardColorType.FCurve) throw new McpException("Use set_curve for color F-curves.");
			if (type == StandardColorType.Gradient)
			{
				if (col.Rgba != null || col.EndRgba != null) throw new McpException("Provide gradient (not rgba/endRgba) when mode is Gradient.");
				if (slots.Any(s => s.Standard == null)) throw new McpException("Gradient color is only supported on Sprite, Model and Track nodes.");
				var state = BuildGradientState(col.Gradient);
				foreach (var c in slots) { c.Mode.SetValue((int)StandardColorType.Gradient); c.Standard.Gradient.SetValue(state); }
				return;
			}
			if (col.Gradient != null) throw new McpException("gradient is only used when mode is Gradient.");
			var space = Option<ColorSpace>(colorSpace);
			int maxFirst = space == ColorSpace.HSVA ? 252 : 255;
			bool Valid(int[] values) => values?.Length == 4 && values[0] >= 0 && values[0] <= maxFirst && values.Skip(1).All(v => v >= 0 && v <= 255);
			if (!Valid(col.Rgba) || (type == StandardColorType.Fixed ? col.EndRgba != null : !Valid(col.EndRgba)))
				throw new McpException($"Color '{slot}' requires 4 integers in [0,{maxFirst}]/[0,255] and endRgba only for Easing or Random.");
			if (type == StandardColorType.Random && col.Rgba.Where((v, i) => v > col.EndRgba[i]).Any())
				throw new McpException("Each minimum color channel must be <= its maximum.");
			foreach (var c in slots)
			{
				c.Mode.SetValue((int)type);
				switch (type)
				{
					case StandardColorType.Fixed: c.Fixed.SetColorSpace(space, false, false); c.Fixed.SetValue(col.Rgba[0], col.Rgba[1], col.Rgba[2], col.Rgba[3]); break;
					case StandardColorType.Random: SetRange(c.Random, col.Rgba, col.EndRgba, space); break;
					case StandardColorType.Easing: SetRange(c.Easing.Start, col.Rgba, col.Rgba, space); SetRange(c.Easing.End, col.EndRgba, col.EndRgba, space); break;
				}
			}
		}

		static void ApplyDepthSpec(Node node, DepthSpec s)
		{
			var d = node.DepthValues;
			if (s.DepthOffset.HasValue && !float.IsFinite(s.DepthOffset.Value)) throw new McpException("depthOffset must be finite.");
			if (s.DepthClippingInfinite == true && s.DepthClipping.HasValue) throw new McpException("Cannot set both depthClippingInfinite=true and depthClipping.");
			if (s.DepthClipping.HasValue && s.DepthClipping < 16) throw new McpException("depthClipping must be >= 16.");
			if (s.SuppressionOfScalingByDepth.HasValue && (!float.IsFinite(s.SuppressionOfScalingByDepth.Value) || s.SuppressionOfScalingByDepth < 0 || s.SuppressionOfScalingByDepth > 1)) throw new McpException("suppressionOfScalingByDepth must be in [0,1].");
			if (s.DrawingPriority.HasValue && (s.DrawingPriority < -255 || s.DrawingPriority > 255)) throw new McpException("drawingPriority must be in [-255,255].");
			if (s.DepthOffset.HasValue) d.DepthOffset.Value = s.DepthOffset.Value;
			if (s.ScaleDependsOnDepthOffset.HasValue) d.IsScaleChangedDependingOnDepthOffset.Value = s.ScaleDependsOnDepthOffset.Value;
			if (s.DepthOffsetDependsOnScale.HasValue) d.IsDepthOffsetChangedDependingOnParticleScale.Value = s.DepthOffsetDependsOnScale.Value;
			if (s.ZSort != null) d.ZSort.Value = Option<ZSortType>(s.ZSort);
			if (s.DepthClippingInfinite.HasValue) d.DepthClipping.Infinite.Value = s.DepthClippingInfinite.Value;
			if (s.DepthClipping.HasValue) { d.DepthClipping.Infinite.Value = false; d.DepthClipping.Value.Value = s.DepthClipping.Value; }
			if (s.SuppressionOfScalingByDepth.HasValue) d.SuppressionOfScalingByDepth.Value = s.SuppressionOfScalingByDepth.Value;
			if (s.DrawingPriority.HasValue) d.DrawingPriority.Value = s.DrawingPriority.Value;
		}

		static void ApplyKillRuleSpec(Node node, KillRuleSpec s)
		{
			var k = node.KillRulesValues;
			var t = s.Type == null ? k.Type.Value : Option<KillRulesValues.KillType>(s.Type);
			if (t != KillRulesValues.KillType.Box && (s.BoxCenter != null || s.BoxSize != null || s.BoxKillInside.HasValue)) throw new McpException("killRule box fields require type=Box.");
			if (t != KillRulesValues.KillType.Height && (s.PlaneAxis != null || s.PlaneOffset.HasValue)) throw new McpException("killRule height fields require type=Height.");
			if (t != KillRulesValues.KillType.Sphere && (s.SphereCenter != null || s.SphereRadius.HasValue || s.SphereKillInside.HasValue)) throw new McpException("killRule sphere fields require type=Sphere.");
			if (s.BoxSize != null && (s.BoxSize.Length != 3 || s.BoxSize.Any(v => !float.IsFinite(v) || v < 0))) throw new McpException("boxSize must be 3 nonnegative finite numbers.");
			if (s.PlaneOffset.HasValue && !float.IsFinite(s.PlaneOffset.Value)) throw new McpException("planeOffset must be finite.");
			if (s.SphereRadius.HasValue && (!float.IsFinite(s.SphereRadius.Value) || s.SphereRadius < 0)) throw new McpException("sphereRadius must be >= 0.");
			k.Type.Value = t;
			if (s.ApplyScaleAndRotation.HasValue) k.IsScaleAndRotationApplied.Value = s.ApplyScaleAndRotation.Value;
			if (t == KillRulesValues.KillType.Box) { if (s.BoxCenter != null) ApplyVec3(k.BoxCenter, s.BoxCenter, "boxCenter"); if (s.BoxSize != null) ApplyVec3(k.BoxSize, s.BoxSize, "boxSize"); if (s.BoxKillInside.HasValue) k.BoxIsKillInside.Value = s.BoxKillInside.Value; }
			else if (t == KillRulesValues.KillType.Height) { if (s.PlaneAxis != null) k.PlaneAxis.Value = Option<PlaneAxisType>(s.PlaneAxis); if (s.PlaneOffset.HasValue) k.PlaneOffset.Value = s.PlaneOffset.Value; }
			else if (t == KillRulesValues.KillType.Sphere) { if (s.SphereCenter != null) ApplyVec3(k.SphereCenter, s.SphereCenter, "sphereCenter"); if (s.SphereRadius.HasValue) k.SphereRadius.Value = s.SphereRadius.Value; if (s.SphereKillInside.HasValue) k.SphereIsKillInside.Value = s.SphereKillInside.Value; }
		}

		static void ApplyCollisionSpec(Node node, CollisionSpec s)
		{
			var c = node.CollisionsValues;
			if (s.Height.HasValue && !float.IsFinite(s.Height.Value)) throw new McpException("collision.height must be finite.");
			if (s.GroundEnabled.HasValue) c.IsGroundCollisionEnabled.Value = s.GroundEnabled.Value;
			if (s.SceneEnabled.HasValue) c.IsSceneCollisionEnabled.Value = s.SceneEnabled.Value;
			if (s.Bounce != null) ApplyFloatRange(c.Bounce, s.Bounce, "bounce");
			if (s.Height.HasValue) c.Height.Value = s.Height.Value;
			if (s.Friction != null) ApplyFloatRange(c.Friction, s.Friction, "friction", 0f, 1f);
			if (s.CoordinateSystem != null) c.WorldCoordinateSyatem.Value = Option<WorldCoordinateSyatemType>(s.CoordinateSystem);
			if (s.LifetimeReduction != null) ApplyFloatRange(c.LifetimeReductionPerCollision, s.LifetimeReduction, "lifetimeReduction", 0f);
		}

		static void ApplySoundSpec(Node node, SoundSpec s)
		{
			var sv = node.SoundValues;
			if (s.Distance.HasValue && !float.IsFinite(s.Distance.Value)) throw new McpException("sound.distance must be finite.");
			string resolvedWave = null;
			if (!string.IsNullOrEmpty(s.WavePath))
			{
				resolvedWave = ResolvePath(s.WavePath, SoundExtensions);
				if (!File.Exists(resolvedWave)) throw new McpException($"Sound file not found: {resolvedWave}");
			}
			else if (s.WavePath != null) resolvedWave = string.Empty;
			if (s.Enabled.HasValue) sv.Type.Value = s.Enabled.Value ? SoundValues.ParamaterType.Use : SoundValues.ParamaterType.None;
			else if (resolvedWave != null && resolvedWave.Length > 0) sv.Type.Value = SoundValues.ParamaterType.Use;
			if (resolvedWave != null) sv.Sound.Wave.SetAbsolutePath(resolvedWave);
			if (s.Volume != null) ApplyFloatRange(sv.Sound.Volume, s.Volume, "volume", 0f, 1f);
			if (s.Pitch != null) ApplyFloatRange(sv.Sound.Pitch, s.Pitch, "pitch", -2f, 2f);
			if (s.PanType != null) sv.Sound.PanType.Value = Option<SoundValues.ParamaterPanType>(s.PanType);
			if (s.Pan != null) ApplyFloatRange(sv.Sound.Pan, s.Pan, "pan", -1f, 1f);
			if (s.Distance.HasValue) sv.Sound.Distance.Value = s.Distance.Value;
			if (s.Delay != null) ApplyIntRange(sv.Sound.Delay, s.Delay, "delay", 0);
		}
	}
}
