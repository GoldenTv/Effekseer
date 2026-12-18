using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Effekseer.Data;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Value = Effekseer.Data.Value;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		public sealed record FloatRange(float Min, float? Max = null);
		public sealed record IntRange(int Min, int? Max = null);
		public sealed record Vec3Range(float[] Min, float[] Max = null);
		public sealed record Vec2Range(float[] Min, float[] Max = null);

		public sealed record CommonInfo(IntRange Life, int MaxGeneration, bool InfiniteGeneration, string GenerationTiming,
			FloatRange GenerationTime, FloatRange GenerationTimeOffset, string ToStartGeneration, string ToStopGeneration,
			string Trigger, IntRange TriggerCount, string LocationEffectType, string RotationEffectType, string ScaleEffectType,
			FloatRange MaxFollowSpeed, FloatRange SteeringSpeed, bool RemoveWhenLifeIsExtinct, bool RemoveWhenParentIsRemoved,
			bool RemoveWhenAllChildrenAreRemoved, string TriggerToRemove);

		public sealed record EasingInfo(string Type, string StartSpeed, string EndSpeed, bool MiddleEnabled,
			Vec3Range StartVec, Vec3Range MiddleVec, Vec3Range EndVec, FloatRange StartScalar, FloatRange MiddleScalar, FloatRange EndScalar);

		public sealed record MotionInfo(string Property, string Mode, float[] Fixed, Vec3Range VecA, Vec3Range VecB, Vec3Range VecC,
			FloatRange ScalarA, FloatRange ScalarB, FloatRange ScalarC, EasingInfo Easing, string CurvePath, float? CurveScale,
			float? MoveSpeed, string LoopType, string VelocityAxis);

		public sealed record SpawnInfo(string Type, bool EffectsRotation, Vec3Range PointLocation, FloatRange Radius,
			FloatRange RotationX, FloatRange RotationY, string AxisDirection, int? Division, FloatRange AngleStart,
			FloatRange AngleEnd, FloatRange AngleNoise, Vec3Range LineStart, Vec3Range LineEnd, FloatRange LineNoise,
			string SubType, string ModelReference, string ModelPath, int? ProceduralModelIndex, int? ExternalModelIndex, string Coordinate);

		public sealed record FalloffInfo(string Type, float Power, float MinDistance, float MaxDistance,
			float? TubeRadiusPower, float? TubeMinRadius, float? TubeMaxRadius,
			float? ConeAnglePower, float? ConeMinAngle, float? ConeMaxAngle);

		public sealed record ForceFieldInfo(int Slot, string Type, float Power, float[] Position, float[] Rotation,
			bool? Gravitation, string VortexType, string TurbulenceType, int? Seed, float? FieldScale, int? Octave,
			float[] Gravity, float? AttractiveControl, float? AttractiveMinRange, float? AttractiveMaxRange, FalloffInfo Falloff);

		public sealed record NodeProperties(string Id, CommonInfo Common, MotionInfo Location, MotionInfo Rotation,
			MotionInfo Scale, SpawnInfo Spawn, ForceFieldInfo[] ForceFields, RendererInfo Renderer,
			UvInfo[] Uvs, AdvancedRendererInfo Advanced, DepthInfo Depth, KillRuleInfo KillRule,
			CollisionInfo Collision, SoundInfo Sound);

		static readonly string[] ModelExtensions = [".efkmodel", ".fbx", ".mqo", ".gltf", ".glb", ".obj", ".geo", ".bgeo"];
		static readonly string[] CurveExtensions = [".efkcurve", ".fbx"];
		static readonly string[] SoundExtensions = [".wav"];

		static (float Min, float Max) CheckFloatRange(FloatRange range, string label, float minAllowed = float.NegativeInfinity, float maxAllowed = float.PositiveInfinity)
		{
			var max = range.Max ?? range.Min;
			if (!float.IsFinite(range.Min) || !float.IsFinite(max) || range.Min > max || range.Min < minAllowed || max > maxAllowed)
				throw new McpException($"Invalid {label} range.");
			return (range.Min, max);
		}

		static (int Min, int Max) CheckIntRange(IntRange range, string label, int minAllowed = int.MinValue, int maxAllowed = int.MaxValue)
		{
			var max = range.Max ?? range.Min;
			if (range.Min > max || range.Min < minAllowed || max > maxAllowed)
				throw new McpException($"Invalid {label} range.");
			return (range.Min, max);
		}

		static (float[] Min, float[] Max) CheckVec3Range(Vec3Range range, string label)
		{
			if (range?.Min == null || range.Min.Length != 3 || !range.Min.All(float.IsFinite))
				throw new McpException($"{label}.min must be 3 finite numbers.");
			var max = range.Max ?? range.Min;
			if (max.Length != 3 || !max.All(float.IsFinite) || range.Min.Where((v, i) => v > max[i]).Any())
				throw new McpException($"{label}.max must be 3 finite numbers >= min.");
			return (range.Min, max);
		}

		static (float[] Min, float[] Max) CheckVec2Range(Vec2Range range, string label)
		{
			if (range?.Min == null || range.Min.Length != 2 || !range.Min.All(float.IsFinite))
				throw new McpException($"{label}.min must be 2 finite numbers.");
			var max = range.Max ?? range.Min;
			if (max.Length != 2 || !max.All(float.IsFinite) || range.Min.Where((v, i) => v > max[i]).Any())
				throw new McpException($"{label}.max must be 2 finite numbers >= min.");
			return (range.Min, max);
		}

		static float[] CheckVec(float[] v, int len, string label)
		{
			if (v == null || v.Length != len || !v.All(float.IsFinite))
				throw new McpException($"{label} must be {len} finite numbers.");
			return v;
		}

		static void EnsureStatic(Value.Boolean isDynamic, string label)
		{
			if (isDynamic != null && isDynamic.Value)
				throw new McpException($"{label} is driven by a dynamic equation.");
		}

		static void ApplyFloatRange(Value.FloatWithRandom target, FloatRange range, string label, float minAllowed = float.NegativeInfinity, float maxAllowed = float.PositiveInfinity)
		{
			EnsureStatic(target.IsDynamicEquationEnabled, label);
			var (min, max) = CheckFloatRange(range, label, minAllowed, maxAllowed);
			target.Min = min;
			target.Max = max;
		}

		static void ApplyIntRange(Value.IntWithRandom target, IntRange range, string label, int minAllowed = int.MinValue, int maxAllowed = int.MaxValue)
		{
			EnsureStatic(target.IsDynamicEquationEnabled, label);
			var (min, max) = CheckIntRange(range, label, minAllowed, maxAllowed);
			target.Min = min;
			target.Max = max;
		}

		static void ApplyVec3Range(Value.Vector3DWithRandom target, Vec3Range range, string label)
		{
			EnsureStatic(target.IsDynamicEquationEnabled, label);
			var (min, max) = CheckVec3Range(range, label);
			target.X.Min = min[0]; target.X.Max = max[0];
			target.Y.Min = min[1]; target.Y.Max = max[1];
			target.Z.Min = min[2]; target.Z.Max = max[2];
		}

		static void ApplyVec2Range(Value.Vector2DWithRandom target, Vec2Range range, string label)
		{
			var (min, max) = CheckVec2Range(range, label);
			target.X.Min = min[0]; target.X.Max = max[0];
			target.Y.Min = min[1]; target.Y.Max = max[1];
		}

		static void ApplyVec3(Value.Vector3D target, float[] values, string label)
		{
			EnsureStatic(target.IsDynamicEquationEnabled, label);
			var v = CheckVec(values, 3, label);
			target.X.Value = v[0]; target.Y.Value = v[1]; target.Z.Value = v[2];
		}

		static void ApplyVec2(Value.Vector2D target, float[] values, string label)
		{
			var v = CheckVec(values, 2, label);
			target.X.Value = v[0]; target.Y.Value = v[1];
		}

		static FloatRange ReadFloatRange(Value.FloatWithRandom v) => new FloatRange(v.Min, v.Max);
		static IntRange ReadIntRange(Value.IntWithRandom v) => new IntRange(v.Min, v.Max);
		static Vec3Range ReadVec3Range(Value.Vector3DWithRandom v) => new Vec3Range([v.X.Min, v.Y.Min, v.Z.Min], [v.X.Max, v.Y.Max, v.Z.Max]);
		static Vec2Range ReadVec2Range(Value.Vector2DWithRandom v) => new Vec2Range([v.X.Min, v.Y.Min], [v.X.Max, v.Y.Max]);
		static float[] ReadVec3(Value.Vector3D v) => [v.X.Value, v.Y.Value, v.Z.Value];
		static float[] ReadVec2(Value.Vector2D v) => [v.X.Value, v.Y.Value];

		static void ApplyVector3DEasing(Vector3DEasingParamater target, Vec3Range start, Vec3Range middle, Vec3Range end,
			bool? middleEnabled, string easingType, string startSpeed, string endSpeed)
		{
			if (start != null) ApplyVec3Range(target.Start, start, "start");
			if (middle != null) { ApplyVec3Range(target.Middle, middle, "middle"); target.IsMiddleEnabled.Value = true; }
			if (middleEnabled.HasValue) target.IsMiddleEnabled.Value = middleEnabled.Value;
			if (end != null) ApplyVec3Range(target.End, end, "end");
			if (easingType != null) target.Type.Value = Option<EasingType>(easingType);
			if (startSpeed != null) target.StartSpeed.Value = Option<EasingStart>(startSpeed);
			if (endSpeed != null) target.EndSpeed.Value = Option<EasingEnd>(endSpeed);
		}

		static void ApplyFloatEasing(FloatEasingParamater target, FloatRange start, FloatRange middle, FloatRange end,
			bool? middleEnabled, string easingType, string startSpeed, string endSpeed, float minAllowed = float.NegativeInfinity, float maxAllowed = float.PositiveInfinity)
		{
			if (start != null) ApplyFloatRange(target.Start, start, "start", minAllowed, maxAllowed);
			if (middle != null) { ApplyFloatRange(target.Middle, middle, "middle", minAllowed, maxAllowed); target.IsMiddleEnabled.Value = true; }
			if (middleEnabled.HasValue) target.IsMiddleEnabled.Value = middleEnabled.Value;
			if (end != null) ApplyFloatRange(target.End, end, "end", minAllowed, maxAllowed);
			if (easingType != null) target.Type.Value = Option<EasingType>(easingType);
			if (startSpeed != null) target.StartSpeed.Value = Option<EasingStart>(startSpeed);
			if (endSpeed != null) target.EndSpeed.Value = Option<EasingEnd>(endSpeed);
		}

		static EasingInfo ReadEasing(Vector3DEasingParamater e) => new EasingInfo(e.Type.Value.ToString(), e.StartSpeed.Value.ToString(),
			e.EndSpeed.Value.ToString(), e.IsMiddleEnabled.Value, ReadVec3Range(e.Start), ReadVec3Range(e.Middle), ReadVec3Range(e.End), null, null, null);

		static EasingInfo ReadEasing(FloatEasingParamater e) => new EasingInfo(e.Type.Value.ToString(), e.StartSpeed.Value.ToString(),
			e.EndSpeed.Value.ToString(), e.IsMiddleEnabled.Value, null, null, null, ReadFloatRange(e.Start), ReadFloatRange(e.Middle), ReadFloatRange(e.End));

		static CommonInfo ReadCommon(CommonValues c) => new CommonInfo(
			ReadIntRange(c.Life), c.MaxGeneration.Value.Value, c.MaxGeneration.Infinite.Value, c.Generation.Timing.Value.ToString(),
			ReadFloatRange(c.Generation.GenerationTime), ReadFloatRange(c.Generation.GenerationTimeOffset),
			c.Generation.ToStartGeneration.Value.ToString(), c.Generation.ToStopGeneration.Value.ToString(),
			c.Generation.Trigger.Value.ToString(), ReadIntRange(c.Generation.TriggerCount),
			c.LocationEffectType.Value.ToString(), c.RotationEffectType.Value.ToString(), c.ScaleEffectType.Value.ToString(),
			ReadFloatRange(c.SteeringBehaviorParam.MaxFollowSpeed), ReadFloatRange(c.SteeringBehaviorParam.SteeringSpeed),
			c.Removal.WhenLifeIsExtinct.Value, c.Removal.WhenParentIsRemoved.Value, c.Removal.WhenAllChildrenAreRemoved.Value,
			c.Removal.TriggerToRemove.Value.ToString());

		static MotionInfo ReadLocation(LocationValues loc) => loc.Type.Value switch
		{
			LocationValues.ParamaterType.Fixed => new MotionInfo("location", "Fixed", ReadVec3(loc.Fixed.Location), null, null, null, null, null, null, null, null, null, null, null, null),
			LocationValues.ParamaterType.PVA => new MotionInfo("location", "PVA", null, ReadVec3Range(loc.PVA.Location), ReadVec3Range(loc.PVA.Velocity), ReadVec3Range(loc.PVA.Acceleration), null, null, null, null, null, null, null, null, null),
			LocationValues.ParamaterType.Easing => new MotionInfo("location", "Easing", null, null, null, null, null, null, null, ReadEasing(loc.Easing), null, null, null, null, null),
			LocationValues.ParamaterType.NurbsCurve => new MotionInfo("location", "NurbsCurve", null, null, null, null, null, null, null, null,
				loc.NurbsCurve.FilePath.RelativePath, loc.NurbsCurve.Scale.Value, loc.NurbsCurve.MoveSpeed.Value, loc.NurbsCurve.LoopType.Value.ToString(), null),
			LocationValues.ParamaterType.ViewOffset => new MotionInfo("location", "ViewOffset", null, null, null, null, ReadFloatRange(loc.ViewOffset.Distance), null, null, null, null, null, null, null, null),
			_ => new MotionInfo("location", loc.Type.Value.ToString(), null, null, null, null, null, null, null, null, null, null, null, null, null),
		};

		static MotionInfo ReadRotation(RotationValues rot) => rot.Type.Value switch
		{
			RotationValues.ParamaterType.Fixed => new MotionInfo("rotation", "Fixed", ReadVec3(rot.Fixed.Rotation), null, null, null, null, null, null, null, null, null, null, null, null),
			RotationValues.ParamaterType.PVA => new MotionInfo("rotation", "PVA", null, ReadVec3Range(rot.PVA.Rotation), ReadVec3Range(rot.PVA.Velocity), ReadVec3Range(rot.PVA.Acceleration), null, null, null, null, null, null, null, null, null),
			RotationValues.ParamaterType.Easing => new MotionInfo("rotation", "Easing", null, null, null, null, null, null, null, ReadEasing(rot.Easing), null, null, null, null, null),
			RotationValues.ParamaterType.AxisPVA => new MotionInfo("rotation", "AxisPVA", null, ReadVec3Range(rot.AxisPVA.Axis), null, null,
				ReadFloatRange(rot.AxisPVA.Rotation), ReadFloatRange(rot.AxisPVA.Velocity), ReadFloatRange(rot.AxisPVA.Acceleration), null, null, null, null, null, null),
			RotationValues.ParamaterType.AxisEasing => new MotionInfo("rotation", "AxisEasing", null, ReadVec3Range(rot.AxisEasing.Axis), null, null, null, null, null, ReadEasing(rot.AxisEasing.Easing), null, null, null, null, null),
			RotationValues.ParamaterType.RotateToVelocity => new MotionInfo("rotation", "RotateToVelocity", null, null, null, null, null, null, null, null, null, null, null, null, rot.Velocity.Axis.Value.ToString()),
			_ => new MotionInfo("rotation", rot.Type.Value.ToString(), null, null, null, null, null, null, null, null, null, null, null, null, null),
		};

		static MotionInfo ReadScale(ScaleValues scale) => scale.Type.Value switch
		{
			ScaleValues.ParamaterType.Fixed => new MotionInfo("scale", "Fixed", ReadVec3(scale.Fixed.Scale), null, null, null, null, null, null, null, null, null, null, null, null),
			ScaleValues.ParamaterType.PVA => new MotionInfo("scale", "PVA", null, ReadVec3Range(scale.PVA.Scale), ReadVec3Range(scale.PVA.Velocity), ReadVec3Range(scale.PVA.Acceleration), null, null, null, null, null, null, null, null, null),
			ScaleValues.ParamaterType.Easing => new MotionInfo("scale", "Easing", null, null, null, null, null, null, null, ReadEasing(scale.Easing), null, null, null, null, null),
			ScaleValues.ParamaterType.SinglePVA => new MotionInfo("scale", "SinglePVA", null, null, null, null,
				ReadFloatRange(scale.SinglePVA.Scale), ReadFloatRange(scale.SinglePVA.Velocity), ReadFloatRange(scale.SinglePVA.Acceleration), null, null, null, null, null, null),
			ScaleValues.ParamaterType.SingleEasing => new MotionInfo("scale", "SingleEasing", null, null, null, null, null, null, null, ReadEasing(scale.SingleEasing), null, null, null, null, null),
			_ => new MotionInfo("scale", scale.Type.Value.ToString(), null, null, null, null, null, null, null, null, null, null, null, null, null),
		};

		static SpawnInfo ReadSpawn(GenerationLocationValues s) => s.Type.Value switch
		{
			GenerationLocationValues.ParameterType.Point => new SpawnInfo("Point", s.EffectsRotation.Value, ReadVec3Range(s.Point.Location),
				null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null),
			GenerationLocationValues.ParameterType.Sphere => new SpawnInfo("Sphere", s.EffectsRotation.Value, null,
				ReadFloatRange(s.Sphere.Radius), ReadFloatRange(s.Sphere.RotationX), ReadFloatRange(s.Sphere.RotationY),
				null, null, null, null, null, null, null, null, null, null, null, null, null, null),
			GenerationLocationValues.ParameterType.Circle => new SpawnInfo("Circle", s.EffectsRotation.Value, null,
				ReadFloatRange(s.Circle.Radius), null, null, s.Circle.AxisDirection.Value.ToString(), s.Circle.Division.Value,
				ReadFloatRange(s.Circle.AngleStart), ReadFloatRange(s.Circle.AngleEnd), ReadFloatRange(s.Circle.AngleNoize),
				null, null, null, s.Circle.Type.Value.ToString(), null, null, null, null, null),
			GenerationLocationValues.ParameterType.Line => new SpawnInfo("Line", s.EffectsRotation.Value, null,
				null, null, null, null, s.Line.Division.Value, null, null, null,
				ReadVec3Range(s.Line.PositionStart), ReadVec3Range(s.Line.PositionEnd), ReadFloatRange(s.Line.PositionNoize),
				s.Line.Type.Value.ToString(), null, null, null, null, null),
			GenerationLocationValues.ParameterType.Model => new SpawnInfo("Model", s.EffectsRotation.Value, null,
				null, null, null, null, null, null, null, null, null, null, null, s.Model.Type.Value.ToString(),
				s.Model.ModelReference.Value.ToString(), s.Model.Model.RelativePath,
				s.Model.ModelReference.Value == ModelReferenceType.ProceduralModel ? s.Model.Reference.Index : null,
				s.Model.ExternalModelIndex.Value, s.Model.Coordinate.Value.ToString()),
			_ => new SpawnInfo(s.Type.Value.ToString(), s.EffectsRotation.Value, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null),
		};

		static LocalForceField ForceFieldSlot(Node node, int slot) => slot switch
		{
			1 => node.LocationAbsValues.LocalForceField1,
			2 => node.LocationAbsValues.LocalForceField2,
			3 => node.LocationAbsValues.LocalForceField3,
			4 => node.LocationAbsValues.LocalForceField4,
			_ => throw new McpException("Force field slot must be between 1 and 4."),
		};

		static ForceFieldInfo ReadForceField(Node node, int slot)
		{
			var ff = ForceFieldSlot(node, slot);
			var fo = ff.Falloff;
			var falloff = new FalloffInfo(fo.Type.Value.ToString(), fo.Power.Value, fo.MinDistance.Value, fo.MaxDistance.Value,
				fo.Type.Value == ForceFieldFalloffType.Tube ? fo.Tube.RadiusPower.Value : null,
				fo.Type.Value == ForceFieldFalloffType.Tube ? fo.Tube.MinRadius.Value : null,
				fo.Type.Value == ForceFieldFalloffType.Tube ? fo.Tube.MaxRadius.Value : null,
				fo.Type.Value == ForceFieldFalloffType.Cone ? fo.Cone.AnglePower.Value : null,
				fo.Type.Value == ForceFieldFalloffType.Cone ? fo.Cone.MinAngle.Value : null,
				fo.Type.Value == ForceFieldFalloffType.Cone ? fo.Cone.MaxAngle.Value : null);
			return new ForceFieldInfo(slot, ff.Type.Value.ToString(), ff.Power.Value, ReadVec3(ff.Position), ReadVec3(ff.Rotation),
				ff.Type.Value == LocalForceFieldType.Force ? ff.Force.Gravitation.Value : null,
				ff.Type.Value == LocalForceFieldType.Vortex ? ff.Vortex.VortexType.Value.ToString() : null,
				ff.Type.Value == LocalForceFieldType.Turbulence ? ff.Turbulence.TurbulenceType.Value.ToString() : null,
				ff.Type.Value == LocalForceFieldType.Turbulence ? ff.Turbulence.Seed.Value : null,
				ff.Type.Value == LocalForceFieldType.Turbulence ? ff.Turbulence.FieldScale.Value : null,
				ff.Type.Value == LocalForceFieldType.Turbulence ? ff.Turbulence.Octave.Value : null,
				ff.Type.Value == LocalForceFieldType.Gravity ? ReadVec3(ff.Gravity.Gravity) : null,
				ff.Type.Value == LocalForceFieldType.AttractiveForce ? ff.AttractiveForce.Control.Value : null,
				ff.Type.Value == LocalForceFieldType.AttractiveForce ? ff.AttractiveForce.MinRange.Value : null,
				ff.Type.Value == LocalForceFieldType.AttractiveForce ? ff.AttractiveForce.MaxRange.Value : null,
				falloff);
		}

		[McpServerTool(Name = "get_node_properties", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Inspect all structured node modules: common, location, rotation, scale, spawn, forceFields, renderer, uvs, advanced, depth, killRule, collision and sound.")]
		public Task<NodeProperties> GetNodeProperties(string id, CancellationToken cancellationToken)
		{
			return editor.InvokeAsync(() =>
			{
				var node = EffectNode(id);
				return new NodeProperties(id, ReadCommon(node.CommonValues), ReadLocation(node.LocationValues),
					ReadRotation(node.RotationValues), ReadScale(node.ScalingValues), ReadSpawn(node.GenerationLocationValues),
					new[] { 1, 2, 3, 4 }.Select(s => ReadForceField(node, s)).ToArray(),
					ReadRenderer(node), ReadUvs(node), ReadAdvanced(node),
					ReadDepth(node.DepthValues), ReadKillRule(node.KillRulesValues),
					ReadCollision(node.CollisionsValues), ReadSound(node.SoundValues));
			}, cancellationToken);
		}

		[McpServerTool(Name = "set_common", OpenWorld = false, UseStructuredContent = true)]
		[Description("Update CommonValues (Basic Settings) in one undo step. IntRange/FloatRange use {min, max?} (omit max for a fixed value).")]
		public Task<CommonInfo> SetCommon(
			[Description("Target node ID from list_nodes.")] string id,
			CancellationToken cancellationToken,
			[Description("Particle lifetime in frames IntRange {min, max?} >= 1.")] IntRange life = null,
			[Description("Finite generation count >= 1. Cannot combine with infiniteGeneration=true.")] int? maxGeneration = null,
			[Description("Spawn indefinitely. Cannot combine with maxGeneration.")] bool? infiniteGeneration = null,
			[Description("Generation timing: Continuous or Trigger.")] string generationTiming = null,
			[Description("Frames between spawns FloatRange {min, max?} >= 0.00001.")] FloatRange generationTime = null,
			[Description("Initial spawn delay FloatRange {min, max?}.")] FloatRange generationTimeOffset = null,
			[Description("Start trigger: None, Trigger0..Trigger3, ParentRemoved or ParentCollided.")] string toStartGeneration = null,
			[Description("Stop trigger: None, Trigger0..Trigger3, ParentRemoved or ParentCollided.")] string toStopGeneration = null,
			[Description("Spawn trigger: None, Trigger0..Trigger3, ParentRemoved or ParentCollided.")] string trigger = null,
			[Description("Spawn count per trigger IntRange {min, max?} >= 0.")] IntRange triggerCount = null,
			[Description("Location inheritance: NotBind, NotBind_Root, WhenCreating, Already, NotBind_FollowParent or WhenCreating_FollowParent.")] string locationEffectType = null,
			[Description("Rotation inheritance: NotBind, NotBind_Root, WhenCreating or Already.")] string rotationEffectType = null,
			[Description("Scale inheritance: NotBind, NotBind_Root, WhenCreating or Already.")] string scaleEffectType = null,
			[Description("Steering max follow speed FloatRange {min, max?} >= 0.")] FloatRange maxFollowSpeed = null,
			[Description("Steering speed FloatRange {min, max?} in [0, 100].")] FloatRange steeringSpeed = null,
			[Description("Remove particle when lifetime expires.")] bool? removeWhenLifeIsExtinct = null,
			[Description("Remove particle when parent is removed.")] bool? removeWhenParentIsRemoved = null,
			[Description("Remove particle when all children are removed.")] bool? removeWhenAllChildrenAreRemoved = null,
			[Description("Removal trigger: None, Trigger0..Trigger3, ParentRemoved or ParentCollided.")] string triggerToRemove = null)
		{
			return editor.InvokeAsync(() =>
			{
				var c = EffectNode(id).CommonValues;
				if (infiniteGeneration == true && maxGeneration.HasValue)
					throw new McpException("Cannot set both infiniteGeneration=true and maxGeneration.");
				if (maxGeneration.HasValue && maxGeneration.Value < 1) throw new McpException("maxGeneration must be >= 1.");
				var timing = generationTiming == null ? (CommonValues.GenerationTimingType?)null : Option<CommonValues.GenerationTimingType>(generationTiming);
				var startTrig = toStartGeneration == null ? (TriggerType?)null : Option<TriggerType>(toStartGeneration);
				var stopTrig = toStopGeneration == null ? (TriggerType?)null : Option<TriggerType>(toStopGeneration);
				var spawnTrig = trigger == null ? (TriggerType?)null : Option<TriggerType>(trigger);
				var removeTrig = triggerToRemove == null ? (TriggerType?)null : Option<TriggerType>(triggerToRemove);
				var locEff = locationEffectType == null ? (TranslationParentEffectType?)null : Option<TranslationParentEffectType>(locationEffectType);
				var rotEff = rotationEffectType == null ? (ParentEffectType?)null : Option<ParentEffectType>(rotationEffectType);
				var scaleEff = scaleEffectType == null ? (ParentEffectType?)null : Option<ParentEffectType>(scaleEffectType);

				Edit(() =>
				{
					if (life != null) ApplyIntRange(c.Life, life, "life", 1, int.MaxValue / 2);
					if (infiniteGeneration.HasValue)
					{
						EnsureStatic(c.MaxGeneration.IsDynamicEquationEnabled, "maxGeneration");
						c.MaxGeneration.Infinite.Value = infiniteGeneration.Value;
					}
					if (maxGeneration.HasValue)
					{
						EnsureStatic(c.MaxGeneration.IsDynamicEquationEnabled, "maxGeneration");
						c.MaxGeneration.Infinite.Value = false;
						c.MaxGeneration.Value.Value = maxGeneration.Value;
					}
					if (timing.HasValue) c.Generation.Timing.Value = timing.Value;
					if (generationTime != null) ApplyFloatRange(c.Generation.GenerationTime, generationTime, "generationTime", 0.00001f);
					if (generationTimeOffset != null) ApplyFloatRange(c.Generation.GenerationTimeOffset, generationTimeOffset, "generationTimeOffset");
					if (startTrig.HasValue) c.Generation.ToStartGeneration.Value = startTrig.Value;
					if (stopTrig.HasValue) c.Generation.ToStopGeneration.Value = stopTrig.Value;
					if (spawnTrig.HasValue) c.Generation.Trigger.Value = spawnTrig.Value;
					if (triggerCount != null) ApplyIntRange(c.Generation.TriggerCount, triggerCount, "triggerCount", 0);
					if (locEff.HasValue) c.LocationEffectType.Value = locEff.Value;
					if (rotEff.HasValue) c.RotationEffectType.Value = rotEff.Value;
					if (scaleEff.HasValue) c.ScaleEffectType.Value = scaleEff.Value;
					if (maxFollowSpeed != null) ApplyFloatRange(c.SteeringBehaviorParam.MaxFollowSpeed, maxFollowSpeed, "maxFollowSpeed", 0f);
					if (steeringSpeed != null) ApplyFloatRange(c.SteeringBehaviorParam.SteeringSpeed, steeringSpeed, "steeringSpeed", 0f, 100f);
					if (removeWhenLifeIsExtinct.HasValue) c.Removal.WhenLifeIsExtinct.Value = removeWhenLifeIsExtinct.Value;
					if (removeWhenParentIsRemoved.HasValue) c.Removal.WhenParentIsRemoved.Value = removeWhenParentIsRemoved.Value;
					if (removeWhenAllChildrenAreRemoved.HasValue) c.Removal.WhenAllChildrenAreRemoved.Value = removeWhenAllChildrenAreRemoved.Value;
					if (removeTrig.HasValue) c.Removal.TriggerToRemove.Value = removeTrig.Value;
				});
				return ReadCommon(c);
			}, cancellationToken);
		}

		[McpServerTool(Name = "set_motion", OpenWorld = false, UseStructuredContent = true)]
		[Description("Set location, rotation or scale mode and parameters in one undo step. " +
			"Vec3Range is {min:[x,y,z], max?:[x,y,z]}; FloatRange is {min, max?}. " +
			"location modes: Fixed, PVA, Easing, LocationFCurve, NurbsCurve, ViewOffset. " +
			"rotation modes: Fixed, PVA, Easing, AxisPVA, AxisEasing, RotationFCurve, RotateToViewpoint, RotateToVelocity. " +
			"scale modes: Fixed, PVA, Easing, SinglePVA, SingleEasing, FCurve, SingleFCurve.")]
		public Task<MotionInfo> SetMotion(
			[Description("Target node ID from list_nodes.")] string id,
			[Description("Transform property: location, rotation or scale.")] string property,
			CancellationToken cancellationToken,
			[Description("Motion mode (see tool description). Omit to keep current mode.")] string mode = null,
			[Description("Fixed [x,y,z] (mode=Fixed).")] float[] fixedValue = null,
			[Description("PVA initial Vec3Range {min:[x,y,z], max?:[x,y,z]} (mode=PVA).")] Vec3Range initial = null,
			[Description("PVA velocity Vec3Range {min:[x,y,z], max?:[x,y,z]} (mode=PVA).")] Vec3Range velocity = null,
			[Description("PVA acceleration Vec3Range {min:[x,y,z], max?:[x,y,z]} (mode=PVA).")] Vec3Range acceleration = null,
			[Description("Easing start Vec3Range {min:[x,y,z], max?:[x,y,z]} (mode=Easing).")] Vec3Range start = null,
			[Description("Easing middle Vec3Range {min:[x,y,z], max?:[x,y,z]} (mode=Easing).")] Vec3Range middle = null,
			[Description("Easing end Vec3Range {min:[x,y,z], max?:[x,y,z]} (mode=Easing).")] Vec3Range end = null,
			[Description("Scalar initial FloatRange {min, max?} (AxisPVA, SinglePVA, or ViewOffset distance >= 0).")] FloatRange scalarInitial = null,
			[Description("Scalar velocity FloatRange {min, max?} (AxisPVA or SinglePVA).")] FloatRange scalarVelocity = null,
			[Description("Scalar acceleration FloatRange {min, max?} (AxisPVA or SinglePVA).")] FloatRange scalarAcceleration = null,
			[Description("Scalar easing start FloatRange {min, max?} (AxisEasing or SingleEasing).")] FloatRange scalarStart = null,
			[Description("Scalar easing middle FloatRange {min, max?} (AxisEasing or SingleEasing).")] FloatRange scalarMiddle = null,
			[Description("Scalar easing end FloatRange {min, max?} (AxisEasing or SingleEasing).")] FloatRange scalarEnd = null,
			[Description("Rotation axis Vec3Range {min:[x,y,z], max?:[x,y,z]} (AxisPVA or AxisEasing).")] Vec3Range axis = null,
			[Description("Enable easing middle point (Easing, AxisEasing or SingleEasing).")] bool? middleEnabled = null,
			[Description("EasingType: LeftRightSpeed, Linear, EaseIn/Out/InOut + Quadratic|Cubic|Quartic|Quintic|Back|Bounce.")] string easingType = null,
			[Description("LeftRightSpeed start speed: StartSlowly3, StartSlowly2, StartSlowly1, Start, StartRapidly1, StartRapidly2, StartRapidly3.")] string startSpeed = null,
			[Description("LeftRightSpeed end speed: EndSlowly3, EndSlowly2, EndSlowly1, End, EndRapidly1, EndRapidly2, EndRapidly3.")] string endSpeed = null,
			[Description("NURBS curve file path (.efkcurve/.fbx), or empty string to clear (location NurbsCurve).")] string curvePath = null,
			[Description("NURBS curve scale (location NurbsCurve).")] float? curveScale = null,
			[Description("NURBS move speed >= 0 (location NurbsCurve).")] float? moveSpeed = null,
			[Description("NURBS loop mode: Repeat or Stop (location NurbsCurve).")] string loopType = null,
			[Description("Velocity alignment axis (rotation RotateToVelocity): XPositive, XNegative, YPositive, YNegative, ZPositive or ZNegative.")] string velocityAxis = null)
		{
			return editor.InvokeAsync(() =>
			{
				var node = EffectNode(id);
				var prop = property?.ToLowerInvariant();
				if (prop is not ("location" or "rotation" or "scale"))
					throw new McpException("property must be location, rotation or scale.");

				string resolvedCurve = null;
				if (!string.IsNullOrEmpty(curvePath))
				{
					resolvedCurve = ResolvePath(curvePath, CurveExtensions);
					if (!File.Exists(resolvedCurve)) throw new McpException($"Curve file not found: {resolvedCurve}");
				}
				else if (curvePath != null)
				{
					resolvedCurve = string.Empty;
				}
				if (moveSpeed.HasValue && (!float.IsFinite(moveSpeed.Value) || moveSpeed.Value < 0))
					throw new McpException("moveSpeed must be nonnegative and finite.");
				if (curveScale.HasValue && !float.IsFinite(curveScale.Value))
					throw new McpException("curveScale must be finite.");

				bool hasVecPva = initial != null || velocity != null || acceleration != null;
				bool hasVecEase = start != null || middle != null || end != null;
				bool hasScalarVelAcc = scalarVelocity != null || scalarAcceleration != null;
				bool hasScalarEase = scalarStart != null || scalarMiddle != null || scalarEnd != null;
				bool hasEaseMeta = middleEnabled.HasValue || easingType != null || startSpeed != null || endSpeed != null;
				bool hasNurbs = resolvedCurve != null || curveScale.HasValue || moveSpeed.HasValue || loopType != null;

				MotionInfo result = null;
				Edit(() =>
				{
					if (prop == "location")
					{
						var loc = node.LocationValues;
						var t = mode == null ? loc.Type.Value : Option<LocationValues.ParamaterType>(mode);
						if (fixedValue != null && t != LocationValues.ParamaterType.Fixed)
							throw new McpException("fixedValue requires location mode=Fixed.");
						if (hasVecPva && t != LocationValues.ParamaterType.PVA)
							throw new McpException("initial/velocity/acceleration require location mode=PVA.");
						if ((hasVecEase || hasEaseMeta) && t != LocationValues.ParamaterType.Easing)
							throw new McpException("Easing parameters require location mode=Easing.");
						if (hasNurbs && t != LocationValues.ParamaterType.NurbsCurve)
							throw new McpException("curvePath/curveScale/moveSpeed/loopType require location mode=NurbsCurve.");
						if (scalarInitial != null && t != LocationValues.ParamaterType.ViewOffset)
							throw new McpException("scalarInitial requires location mode=ViewOffset.");
						if (hasScalarVelAcc || hasScalarEase || axis != null || velocityAxis != null)
							throw new McpException("scalarVelocity/scalarAcceleration/scalarStart..End/axis/velocityAxis are not valid for location.");
						loc.Type.Value = t;
						switch (t)
						{
							case LocationValues.ParamaterType.Fixed:
								if (fixedValue != null) ApplyVec3(loc.Fixed.Location, fixedValue, "fixedValue");
								break;
							case LocationValues.ParamaterType.PVA:
								if (initial != null) ApplyVec3Range(loc.PVA.Location, initial, "initial");
								if (velocity != null) ApplyVec3Range(loc.PVA.Velocity, velocity, "velocity");
								if (acceleration != null) ApplyVec3Range(loc.PVA.Acceleration, acceleration, "acceleration");
								break;
							case LocationValues.ParamaterType.Easing:
								ApplyVector3DEasing(loc.Easing, start, middle, end, middleEnabled, easingType, startSpeed, endSpeed);
								break;
							case LocationValues.ParamaterType.NurbsCurve:
								if (resolvedCurve != null) loc.NurbsCurve.FilePath.SetAbsolutePath(resolvedCurve);
								if (curveScale.HasValue) loc.NurbsCurve.Scale.Value = curveScale.Value;
								if (moveSpeed.HasValue) loc.NurbsCurve.MoveSpeed.Value = moveSpeed.Value;
								if (loopType != null) loc.NurbsCurve.LoopType.Value = Option<LocationValues.NurbsCurveParameter.NurbsLoopType>(loopType);
								break;
							case LocationValues.ParamaterType.ViewOffset:
								if (scalarInitial != null) ApplyFloatRange(loc.ViewOffset.Distance, scalarInitial, "scalarInitial", 0f);
								break;
						}
						result = ReadLocation(loc);
					}
					else if (prop == "rotation")
					{
						var rot = node.RotationValues;
						var t = mode == null ? rot.Type.Value : Option<RotationValues.ParamaterType>(mode);
						if (fixedValue != null && t != RotationValues.ParamaterType.Fixed)
							throw new McpException("fixedValue requires rotation mode=Fixed.");
						if (hasVecPva && t != RotationValues.ParamaterType.PVA)
							throw new McpException("initial/velocity/acceleration require rotation mode=PVA.");
						if (hasVecEase && t != RotationValues.ParamaterType.Easing)
							throw new McpException("start/middle/end require rotation mode=Easing.");
						if ((scalarInitial != null || hasScalarVelAcc) && t != RotationValues.ParamaterType.AxisPVA)
							throw new McpException("scalarInitial/scalarVelocity/scalarAcceleration require rotation mode=AxisPVA.");
						if (hasScalarEase && t != RotationValues.ParamaterType.AxisEasing)
							throw new McpException("scalarStart/scalarMiddle/scalarEnd require rotation mode=AxisEasing.");
						if (axis != null && t is not (RotationValues.ParamaterType.AxisPVA or RotationValues.ParamaterType.AxisEasing))
							throw new McpException("axis requires rotation mode=AxisPVA or AxisEasing.");
						if (hasEaseMeta && t is not (RotationValues.ParamaterType.Easing or RotationValues.ParamaterType.AxisEasing))
							throw new McpException("Easing parameters require rotation mode=Easing or AxisEasing.");
						if (velocityAxis != null && t != RotationValues.ParamaterType.RotateToVelocity)
							throw new McpException("velocityAxis requires rotation mode=RotateToVelocity.");
						if (hasNurbs)
							throw new McpException("NURBS curve parameters are only valid for location.");
						rot.Type.Value = t;
						switch (t)
						{
							case RotationValues.ParamaterType.Fixed:
								if (fixedValue != null) ApplyVec3(rot.Fixed.Rotation, fixedValue, "fixedValue");
								break;
							case RotationValues.ParamaterType.PVA:
								if (initial != null) ApplyVec3Range(rot.PVA.Rotation, initial, "initial");
								if (velocity != null) ApplyVec3Range(rot.PVA.Velocity, velocity, "velocity");
								if (acceleration != null) ApplyVec3Range(rot.PVA.Acceleration, acceleration, "acceleration");
								break;
							case RotationValues.ParamaterType.Easing:
								ApplyVector3DEasing(rot.Easing, start, middle, end, middleEnabled, easingType, startSpeed, endSpeed);
								break;
							case RotationValues.ParamaterType.AxisPVA:
								if (axis != null) ApplyVec3Range(rot.AxisPVA.Axis, axis, "axis");
								if (scalarInitial != null) ApplyFloatRange(rot.AxisPVA.Rotation, scalarInitial, "scalarInitial");
								if (scalarVelocity != null) ApplyFloatRange(rot.AxisPVA.Velocity, scalarVelocity, "scalarVelocity");
								if (scalarAcceleration != null) ApplyFloatRange(rot.AxisPVA.Acceleration, scalarAcceleration, "scalarAcceleration");
								break;
							case RotationValues.ParamaterType.AxisEasing:
								if (axis != null) ApplyVec3Range(rot.AxisEasing.Axis, axis, "axis");
								ApplyFloatEasing(rot.AxisEasing.Easing, scalarStart, scalarMiddle, scalarEnd, middleEnabled, easingType, startSpeed, endSpeed);
								break;
							case RotationValues.ParamaterType.RotateToVelocity:
								if (velocityAxis != null) rot.Velocity.Axis.Value = Option<PlaneAxisType>(velocityAxis);
								break;
						}
						result = ReadRotation(rot);
					}
					else
					{
						var scale = node.ScalingValues;
						var t = mode == null ? scale.Type.Value : Option<ScaleValues.ParamaterType>(mode);
						if (fixedValue != null && t != ScaleValues.ParamaterType.Fixed)
							throw new McpException("fixedValue requires scale mode=Fixed.");
						if (hasVecPva && t != ScaleValues.ParamaterType.PVA)
							throw new McpException("initial/velocity/acceleration require scale mode=PVA.");
						if (hasVecEase && t != ScaleValues.ParamaterType.Easing)
							throw new McpException("start/middle/end require scale mode=Easing.");
						if ((scalarInitial != null || hasScalarVelAcc) && t != ScaleValues.ParamaterType.SinglePVA)
							throw new McpException("scalarInitial/scalarVelocity/scalarAcceleration require scale mode=SinglePVA.");
						if (hasScalarEase && t != ScaleValues.ParamaterType.SingleEasing)
							throw new McpException("scalarStart/scalarMiddle/scalarEnd require scale mode=SingleEasing.");
						if (hasEaseMeta && t is not (ScaleValues.ParamaterType.Easing or ScaleValues.ParamaterType.SingleEasing))
							throw new McpException("Easing parameters require scale mode=Easing or SingleEasing.");
						if (axis != null || velocityAxis != null || hasNurbs)
							throw new McpException("axis, velocityAxis and NURBS curve parameters are not valid for scale.");
						scale.Type.Value = t;
						switch (t)
						{
							case ScaleValues.ParamaterType.Fixed:
								if (fixedValue != null) ApplyVec3(scale.Fixed.Scale, fixedValue, "fixedValue");
								break;
							case ScaleValues.ParamaterType.PVA:
								if (initial != null) ApplyVec3Range(scale.PVA.Scale, initial, "initial");
								if (velocity != null) ApplyVec3Range(scale.PVA.Velocity, velocity, "velocity");
								if (acceleration != null) ApplyVec3Range(scale.PVA.Acceleration, acceleration, "acceleration");
								break;
							case ScaleValues.ParamaterType.Easing:
								ApplyVector3DEasing(scale.Easing, start, middle, end, middleEnabled, easingType, startSpeed, endSpeed);
								break;
							case ScaleValues.ParamaterType.SinglePVA:
								if (scalarInitial != null) ApplyFloatRange(scale.SinglePVA.Scale, scalarInitial, "scalarInitial");
								if (scalarVelocity != null) ApplyFloatRange(scale.SinglePVA.Velocity, scalarVelocity, "scalarVelocity");
								if (scalarAcceleration != null) ApplyFloatRange(scale.SinglePVA.Acceleration, scalarAcceleration, "scalarAcceleration");
								break;
							case ScaleValues.ParamaterType.SingleEasing:
								ApplyFloatEasing(scale.SingleEasing, scalarStart, scalarMiddle, scalarEnd, middleEnabled, easingType, startSpeed, endSpeed);
								break;
						}
						result = ReadScale(scale);
					}
				});
				return result;
			}, cancellationToken);
		}

		[McpServerTool(Name = "set_spawn", OpenWorld = false, UseStructuredContent = true)]
		[Description("Configure GenerationLocationValues (Spawning Method): Point, Sphere, Circle, Line or Model. " +
			"Vec3Range is {min:[x,y,z], max?:[x,y,z]}; FloatRange is {min, max?}.")]
		public Task<SpawnInfo> SetSpawn(
			[Description("Target node ID from list_nodes.")] string id,
			CancellationToken cancellationToken,
			[Description("Spawn shape: Point, Sphere, Circle, Line or Model.")] string type = null,
			[Description("Align spawned particle rotation to shape normal/tangent.")] bool? effectsRotation = null,
			[Description("Point spawn location Vec3Range (Point only).")] Vec3Range pointLocation = null,
			[Description("Radius FloatRange (Sphere >= 0, or Circle).")] FloatRange radius = null,
			[Description("Sphere X angle FloatRange in degrees (Sphere only).")] FloatRange rotationX = null,
			[Description("Sphere Y angle FloatRange in degrees (Sphere only).")] FloatRange rotationY = null,
			[Description("Circle axis (Circle only): XAxis, YAxis or ZAxis.")] string axisDirection = null,
			[Description("Vertex division count >= 1 (Circle or Line).")] int? division = null,
			[Description("Circle angle start FloatRange in degrees (Circle only).")] FloatRange angleStart = null,
			[Description("Circle angle end FloatRange in degrees (Circle only).")] FloatRange angleEnd = null,
			[Description("Circle angle noise FloatRange in degrees (Circle only).")] FloatRange angleNoise = null,
			[Description("Line start Vec3Range (Line only).")] Vec3Range lineStart = null,
			[Description("Line end Vec3Range (Line only).")] Vec3Range lineEnd = null,
			[Description("Line position noise FloatRange (Line only).")] FloatRange lineNoise = null,
			[Description("Spawn distribution subType: Circle(Random/Order/ReverseOrder), Line(Random/Order), Model(Random/Vertex/RandomVertex/Face/RandomFace).")] string subType = null,
			[Description("Model source (Model only): File, ProceduralModel or ExternalModel.")] string modelReference = null,
			[Description("Model file path (Model only), or empty string to clear.")] string modelPath = null,
			[Description("Procedural model index from get_procedural_models (Model only).")] int? proceduralModelIndex = null,
			[Description("External model slot index (Model only).")] int? externalModelIndex = null,
			[Description("Model coordinate space (Model only): Local or World.")] string coordinate = null)
		{
			return editor.InvokeAsync(() =>
			{
				var s = EffectNode(id).GenerationLocationValues;
				var t = type == null ? s.Type.Value : Option<GenerationLocationValues.ParameterType>(type);
				if (pointLocation != null && t != GenerationLocationValues.ParameterType.Point)
					throw new McpException("pointLocation requires type=Point.");
				if ((rotationX != null || rotationY != null) && t != GenerationLocationValues.ParameterType.Sphere)
					throw new McpException("rotationX and rotationY require type=Sphere.");
				if (radius != null && t is not (GenerationLocationValues.ParameterType.Sphere or GenerationLocationValues.ParameterType.Circle))
					throw new McpException("radius requires type=Sphere or type=Circle.");
				if ((axisDirection != null || angleStart != null || angleEnd != null || angleNoise != null) && t != GenerationLocationValues.ParameterType.Circle)
					throw new McpException("axisDirection/angleStart/angleEnd/angleNoise require type=Circle.");
				if (division.HasValue && t is not (GenerationLocationValues.ParameterType.Circle or GenerationLocationValues.ParameterType.Line))
					throw new McpException("division requires type=Circle or type=Line.");
				if ((lineStart != null || lineEnd != null || lineNoise != null) && t != GenerationLocationValues.ParameterType.Line)
					throw new McpException("lineStart/lineEnd/lineNoise require type=Line.");
				if ((modelReference != null || modelPath != null || proceduralModelIndex.HasValue || externalModelIndex.HasValue || coordinate != null) && t != GenerationLocationValues.ParameterType.Model)
					throw new McpException("modelReference/modelPath/proceduralModelIndex/externalModelIndex/coordinate require type=Model.");
				if (subType != null && t is not (GenerationLocationValues.ParameterType.Circle or GenerationLocationValues.ParameterType.Line or GenerationLocationValues.ParameterType.Model))
					throw new McpException("subType requires type=Circle, Line or Model.");
				if (division.HasValue && division.Value < 1) throw new McpException("division must be >= 1.");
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
					s.Type.Value = t;
					if (effectsRotation.HasValue) s.EffectsRotation.Value = effectsRotation.Value;
					switch (t)
					{
						case GenerationLocationValues.ParameterType.Point:
							if (pointLocation != null) ApplyVec3Range(s.Point.Location, pointLocation, "pointLocation");
							break;
						case GenerationLocationValues.ParameterType.Sphere:
							if (radius != null) ApplyFloatRange(s.Sphere.Radius, radius, "radius", 0f);
							if (rotationX != null) ApplyFloatRange(s.Sphere.RotationX, rotationX, "rotationX");
							if (rotationY != null) ApplyFloatRange(s.Sphere.RotationY, rotationY, "rotationY");
							break;
						case GenerationLocationValues.ParameterType.Circle:
							if (axisDirection != null) s.Circle.AxisDirection.Value = Option<AxisType>(axisDirection);
							if (division.HasValue) s.Circle.Division.Value = division.Value;
							if (radius != null) ApplyFloatRange(s.Circle.Radius, radius, "radius");
							if (angleStart != null) ApplyFloatRange(s.Circle.AngleStart, angleStart, "angleStart");
							if (angleEnd != null) ApplyFloatRange(s.Circle.AngleEnd, angleEnd, "angleEnd");
							if (angleNoise != null) ApplyFloatRange(s.Circle.AngleNoize, angleNoise, "angleNoise");
							if (subType != null) s.Circle.Type.Value = Option<GenerationLocationValues.CircleType>(subType);
							break;
						case GenerationLocationValues.ParameterType.Line:
							if (division.HasValue) s.Line.Division.Value = division.Value;
							if (lineStart != null) ApplyVec3Range(s.Line.PositionStart, lineStart, "lineStart");
							if (lineEnd != null) ApplyVec3Range(s.Line.PositionEnd, lineEnd, "lineEnd");
							if (lineNoise != null) ApplyFloatRange(s.Line.PositionNoize, lineNoise, "lineNoise");
							if (subType != null) s.Line.Type.Value = Option<GenerationLocationValues.LineType>(subType);
							break;
						case GenerationLocationValues.ParameterType.Model:
							if (modelReference != null) s.Model.ModelReference.Value = Option<ModelReferenceType>(modelReference);
							else if (proceduralModelIndex.HasValue) s.Model.ModelReference.Value = ModelReferenceType.ProceduralModel;
							if (resolvedModel != null) s.Model.Model.SetAbsolutePath(resolvedModel);
							if (proceduralModelIndex.HasValue) s.Model.Reference.SetValueWithIndex(proceduralModelIndex.Value);
							if (externalModelIndex.HasValue) s.Model.ExternalModelIndex.Value = externalModelIndex.Value;
							if (coordinate != null) s.Model.Coordinate.Value = Option<GenerationLocationValues.ModelCoordinateType>(coordinate);
							if (subType != null) s.Model.Type.Value = Option<GenerationLocationValues.ModelType>(subType);
							break;
					}
				});
				return ReadSpawn(s);
			}, cancellationToken);
		}

		[McpServerTool(Name = "set_force_field", OpenWorld = false, UseStructuredContent = true)]
		[Description("Configure one LocalForceField slot (1–4) and optional falloff in one undo step.")]
		public Task<ForceFieldInfo> SetForceField(
			[Description("Target node ID from list_nodes.")] string id,
			[Description("Force field slot integer 1–4.")] int slot,
			CancellationToken cancellationToken,
			[Description("Field type: None, Force, Wind, Vortex, Turbulence, Drag, Gravity or AttractiveForce.")] string type = null,
			[Description("Force strength.")] float? power = null,
			[Description("Field position [x,y,z].")] float[] position = null,
			[Description("Field rotation [x,y,z] degrees.")] float[] rotation = null,
			[Description("Inverse-square falloff (Force only).")] bool? gravitation = null,
			[Description("Vortex mode (Vortex only): ConstantAngle or ConstantSpeed.")] string vortexType = null,
			[Description("Turbulence mode (Turbulence only): Simple or Complicated.")] string turbulenceType = null,
			[Description("Turbulence noise seed >= 0 (Turbulence only).")] int? seed = null,
			[Description("Turbulence field scale >= 0 (Turbulence only).")] float? fieldScale = null,
			[Description("Turbulence octaves 1–10 (Turbulence only).")] int? octave = null,
			[Description("Gravity vector [x,y,z] (Gravity only).")] float[] gravity = null,
			[Description("Attractive force control (AttractiveForce only).")] float? attractiveControl = null,
			[Description("Attractive force min range in [0, 1000] <= maxRange (AttractiveForce only).")] float? attractiveMinRange = null,
			[Description("Attractive force max range in [0, 1000] >= minRange (AttractiveForce only).")] float? attractiveMaxRange = null,
			[Description("Falloff shape: None, Sphere, Tube or Cone.")] string falloffType = null,
			[Description("Falloff exponent (falloffType != None).")] float? falloffPower = null,
			[Description("Falloff min distance >= 0 <= maxDistance.")] float? falloffMinDistance = null,
			[Description("Falloff max distance >= 0 >= minDistance.")] float? falloffMaxDistance = null,
			[Description("Tube radial falloff power (falloffType=Tube).")] float? tubeRadiusPower = null,
			[Description("Tube min radius >= 0 <= tubeMaxRadius (falloffType=Tube).")] float? tubeMinRadius = null,
			[Description("Tube max radius >= 0 >= tubeMinRadius (falloffType=Tube).")] float? tubeMaxRadius = null,
			[Description("Cone angular falloff power (falloffType=Cone).")] float? coneAnglePower = null,
			[Description("Cone min angle >= 0 <= coneMaxAngle (falloffType=Cone).")] float? coneMinAngle = null,
			[Description("Cone max angle >= 0 >= coneMinAngle (falloffType=Cone).")] float? coneMaxAngle = null)
		{
			return editor.InvokeAsync(() =>
			{
				var node = EffectNode(id);
				var ff = ForceFieldSlot(node, slot);
				var t = type == null ? ff.Type.Value : Option<LocalForceFieldType>(type);
				var foType = falloffType == null ? ff.Falloff.Type.Value : Option<ForceFieldFalloffType>(falloffType);
				if (gravitation.HasValue && t != LocalForceFieldType.Force) throw new McpException("gravitation requires type=Force.");
				if (vortexType != null && t != LocalForceFieldType.Vortex) throw new McpException("vortexType requires type=Vortex.");
				if ((turbulenceType != null || seed.HasValue || fieldScale.HasValue || octave.HasValue) && t != LocalForceFieldType.Turbulence)
					throw new McpException("turbulenceType/seed/fieldScale/octave require type=Turbulence.");
				if (gravity != null && t != LocalForceFieldType.Gravity) throw new McpException("gravity requires type=Gravity.");
				if ((attractiveControl.HasValue || attractiveMinRange.HasValue || attractiveMaxRange.HasValue) && t != LocalForceFieldType.AttractiveForce)
					throw new McpException("attractiveControl/MinRange/MaxRange require type=AttractiveForce.");
				if ((falloffPower.HasValue || falloffMinDistance.HasValue || falloffMaxDistance.HasValue) && foType == ForceFieldFalloffType.None)
					throw new McpException("falloffPower/MinDistance/MaxDistance require falloffType != None.");
				if ((tubeRadiusPower.HasValue || tubeMinRadius.HasValue || tubeMaxRadius.HasValue) && foType != ForceFieldFalloffType.Tube)
					throw new McpException("tubeRadiusPower/MinRadius/MaxRadius require falloffType=Tube.");
				if ((coneAnglePower.HasValue || coneMinAngle.HasValue || coneMaxAngle.HasValue) && foType != ForceFieldFalloffType.Cone)
					throw new McpException("coneAnglePower/MinAngle/MaxAngle require falloffType=Cone.");

				if (power.HasValue && !float.IsFinite(power.Value)) throw new McpException("power must be finite.");
				if (seed.HasValue && seed.Value < 0) throw new McpException("seed must be >= 0.");
				if (fieldScale.HasValue && (!float.IsFinite(fieldScale.Value) || fieldScale.Value < 0)) throw new McpException("fieldScale must be >= 0.");
				if (octave.HasValue && (octave < 1 || octave > 10)) throw new McpException("octave must be between 1 and 10.");
				if (attractiveControl.HasValue && !float.IsFinite(attractiveControl.Value)) throw new McpException("attractiveControl must be finite.");
				if (attractiveMinRange.HasValue && (!float.IsFinite(attractiveMinRange.Value) || attractiveMinRange < 0 || attractiveMinRange > 1000))
					throw new McpException("attractiveMinRange must be in [0,1000].");
				if (attractiveMaxRange.HasValue && (!float.IsFinite(attractiveMaxRange.Value) || attractiveMaxRange < 0 || attractiveMaxRange > 1000))
					throw new McpException("attractiveMaxRange must be in [0,1000].");
				if ((attractiveMinRange.HasValue || attractiveMaxRange.HasValue) &&
					(attractiveMinRange ?? ff.AttractiveForce.MinRange.Value) > (attractiveMaxRange ?? ff.AttractiveForce.MaxRange.Value))
					throw new McpException("attractiveMinRange must be <= attractiveMaxRange.");

				static void CheckFinite(float? val, string name)
				{
					if (val.HasValue && !float.IsFinite(val.Value)) throw new McpException($"{name} must be finite.");
				}
				static void CheckNonNeg(float? val, string name)
				{
					if (val.HasValue && (!float.IsFinite(val.Value) || val.Value < 0)) throw new McpException($"{name} must be nonnegative and finite.");
				}
				CheckFinite(falloffPower, "falloffPower");
				CheckNonNeg(falloffMinDistance, "falloffMinDistance");
				CheckNonNeg(falloffMaxDistance, "falloffMaxDistance");
				if ((falloffMinDistance.HasValue || falloffMaxDistance.HasValue) &&
					(falloffMinDistance ?? ff.Falloff.MinDistance.Value) > (falloffMaxDistance ?? ff.Falloff.MaxDistance.Value))
					throw new McpException("falloffMinDistance must be <= falloffMaxDistance.");
				CheckFinite(tubeRadiusPower, "tubeRadiusPower");
				CheckNonNeg(tubeMinRadius, "tubeMinRadius");
				CheckNonNeg(tubeMaxRadius, "tubeMaxRadius");
				if ((tubeMinRadius.HasValue || tubeMaxRadius.HasValue) &&
					(tubeMinRadius ?? ff.Falloff.Tube.MinRadius.Value) > (tubeMaxRadius ?? ff.Falloff.Tube.MaxRadius.Value))
					throw new McpException("tubeMinRadius must be <= tubeMaxRadius.");
				CheckFinite(coneAnglePower, "coneAnglePower");
				CheckNonNeg(coneMinAngle, "coneMinAngle");
				CheckNonNeg(coneMaxAngle, "coneMaxAngle");
				if ((coneMinAngle.HasValue || coneMaxAngle.HasValue) &&
					(coneMinAngle ?? ff.Falloff.Cone.MinAngle.Value) > (coneMaxAngle ?? ff.Falloff.Cone.MaxAngle.Value))
					throw new McpException("coneMinAngle must be <= coneMaxAngle.");

				Edit(() =>
				{
					ff.Type.Value = t;
					if (power.HasValue) ff.Power.Value = power.Value;
					if (position != null) ApplyVec3(ff.Position, position, "position");
					if (rotation != null) ApplyVec3(ff.Rotation, rotation, "rotation");
					switch (t)
					{
						case LocalForceFieldType.Force:
							if (gravitation.HasValue) ff.Force.Gravitation.Value = gravitation.Value;
							break;
						case LocalForceFieldType.Vortex:
							if (vortexType != null) ff.Vortex.VortexType.Value = Option<ForceFieldVortexType>(vortexType);
							break;
						case LocalForceFieldType.Turbulence:
							if (turbulenceType != null) ff.Turbulence.TurbulenceType.Value = Option<ForceFieldTurbulenceType>(turbulenceType);
							if (seed.HasValue) ff.Turbulence.Seed.Value = seed.Value;
							if (fieldScale.HasValue) ff.Turbulence.FieldScale.Value = fieldScale.Value;
							if (octave.HasValue) ff.Turbulence.Octave.Value = octave.Value;
							break;
						case LocalForceFieldType.Gravity:
							if (gravity != null) ApplyVec3(ff.Gravity.Gravity, gravity, "gravity");
							break;
						case LocalForceFieldType.AttractiveForce:
							if (attractiveControl.HasValue) ff.AttractiveForce.Control.Value = attractiveControl.Value;
							if (attractiveMinRange.HasValue) ff.AttractiveForce.MinRange.Value = attractiveMinRange.Value;
							if (attractiveMaxRange.HasValue) ff.AttractiveForce.MaxRange.Value = attractiveMaxRange.Value;
							break;
					}
					var fo = ff.Falloff;
					fo.Type.Value = foType;
					if (falloffPower.HasValue) fo.Power.Value = falloffPower.Value;
					if (falloffMinDistance.HasValue) fo.MinDistance.Value = falloffMinDistance.Value;
					if (falloffMaxDistance.HasValue) fo.MaxDistance.Value = falloffMaxDistance.Value;
					if (tubeRadiusPower.HasValue) fo.Tube.RadiusPower.Value = tubeRadiusPower.Value;
					if (tubeMinRadius.HasValue) fo.Tube.MinRadius.Value = tubeMinRadius.Value;
					if (tubeMaxRadius.HasValue) fo.Tube.MaxRadius.Value = tubeMaxRadius.Value;
					if (coneAnglePower.HasValue) fo.Cone.AnglePower.Value = coneAnglePower.Value;
					if (coneMinAngle.HasValue) fo.Cone.MinAngle.Value = coneMinAngle.Value;
					if (coneMaxAngle.HasValue) fo.Cone.MaxAngle.Value = coneMaxAngle.Value;
				});
				return ReadForceField(node, slot);
			}, cancellationToken);
		}
	}
}
