using System;
using System.ComponentModel;
using System.IO;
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
		public sealed record DepthInfo(float DepthOffset, bool ScaleDependsOnDepthOffset, bool DepthOffsetDependsOnScale,
			string ZSort, int DepthClipping, bool DepthClippingInfinite, float SuppressionOfScalingByDepth, int DrawingPriority);

		public sealed record KillRuleInfo(string Type, bool ApplyScaleAndRotation, float[] BoxCenter, float[] BoxSize, bool? BoxKillInside,
			string PlaneAxis, float? PlaneOffset, float[] SphereCenter, float? SphereRadius, bool? SphereKillInside);

		public sealed record CollisionInfo(bool GroundEnabled, bool SceneEnabled, FloatRange Bounce, float Height,
			FloatRange Friction, string CoordinateSystem, FloatRange LifetimeReduction);

		public sealed record SoundInfo(string Type, string WavePath, FloatRange Volume, FloatRange Pitch,
			string PanType, FloatRange Pan, float Distance, IntRange Delay);

		public sealed record DynamicEquationInfo(int Index, string Name, string Code);
		public sealed record DynamicInfo(float[] Inputs, DynamicEquationInfo[] Equations);

		static DepthInfo ReadDepth(DepthValues d) => new DepthInfo(
			d.DepthOffset.Value, d.IsScaleChangedDependingOnDepthOffset.Value, d.IsDepthOffsetChangedDependingOnParticleScale.Value,
			d.ZSort.Value.ToString(), d.DepthClipping.Value.Value, d.DepthClipping.Infinite.Value,
			d.SuppressionOfScalingByDepth.Value, d.DrawingPriority.Value);

		static KillRuleInfo ReadKillRule(KillRulesValues k) => new KillRuleInfo(
			k.Type.Value.ToString(), k.IsScaleAndRotationApplied.Value,
			k.Type.Value == KillRulesValues.KillType.Box ? ReadVec3(k.BoxCenter) : null,
			k.Type.Value == KillRulesValues.KillType.Box ? ReadVec3(k.BoxSize) : null,
			k.Type.Value == KillRulesValues.KillType.Box ? k.BoxIsKillInside.Value : null,
			k.Type.Value == KillRulesValues.KillType.Height ? k.PlaneAxis.Value.ToString() : null,
			k.Type.Value == KillRulesValues.KillType.Height ? k.PlaneOffset.Value : null,
			k.Type.Value == KillRulesValues.KillType.Sphere ? ReadVec3(k.SphereCenter) : null,
			k.Type.Value == KillRulesValues.KillType.Sphere ? k.SphereRadius.Value : null,
			k.Type.Value == KillRulesValues.KillType.Sphere ? k.SphereIsKillInside.Value : null);

		static CollisionInfo ReadCollision(CollisionsValues c) => new CollisionInfo(
			c.IsGroundCollisionEnabled.Value, c.IsSceneCollisionEnabled.Value,
			ReadFloatRange(c.Bounce), c.Height.Value, ReadFloatRange(c.Friction),
			c.WorldCoordinateSyatem.Value.ToString(), ReadFloatRange(c.LifetimeReductionPerCollision));

		static SoundInfo ReadSound(SoundValues s) => new SoundInfo(
			s.Type.Value.ToString(), s.Sound.Wave.RelativePath, ReadFloatRange(s.Sound.Volume), ReadFloatRange(s.Sound.Pitch),
			s.Sound.PanType.Value.ToString(), ReadFloatRange(s.Sound.Pan), s.Sound.Distance.Value, ReadIntRange(s.Sound.Delay));

		static DynamicInfo ReadDynamic() => new DynamicInfo(
			Core.Dynamic.Inputs.Values.Select(i => i.Input.Value).ToArray(),
			Core.Dynamic.Equations.Values.Select((eq, idx) => new DynamicEquationInfo(idx, eq.Name.Value, eq.Code.Value)).ToArray());

		[McpServerTool(Name = "set_depth", OpenWorld = false, UseStructuredContent = true)]
		[Description("Update DepthValues (depth offset, z-sort, depth clipping, scaling suppression and drawing priority [-255,255]) in one undo step.")]
		public Task<DepthInfo> SetDepth(string id, CancellationToken cancellationToken,
			float? depthOffset = null, bool? scaleDependsOnDepthOffset = null, bool? depthOffsetDependsOnScale = null,
			string zSort = null, int? depthClipping = null, bool? depthClippingInfinite = null,
			float? suppressionOfScalingByDepth = null, int? drawingPriority = null)
		{
			return editor.InvokeAsync(() =>
			{
				var d = EffectNode(id).DepthValues;
				if (depthOffset.HasValue && !float.IsFinite(depthOffset.Value)) throw new McpException("depthOffset must be finite.");
				if (depthClipping.HasValue && depthClipping < 16) throw new McpException("depthClipping must be >= 16.");
				if (suppressionOfScalingByDepth.HasValue && (!float.IsFinite(suppressionOfScalingByDepth.Value) || suppressionOfScalingByDepth < 0 || suppressionOfScalingByDepth > 1))
					throw new McpException("suppressionOfScalingByDepth must be in [0,1].");
				if (drawingPriority.HasValue && (drawingPriority < -255 || drawingPriority > 255))
					throw new McpException("drawingPriority must be in [-255,255].");

				Edit(() =>
				{
					if (depthOffset.HasValue) d.DepthOffset.Value = depthOffset.Value;
					if (scaleDependsOnDepthOffset.HasValue) d.IsScaleChangedDependingOnDepthOffset.Value = scaleDependsOnDepthOffset.Value;
					if (depthOffsetDependsOnScale.HasValue) d.IsDepthOffsetChangedDependingOnParticleScale.Value = depthOffsetDependsOnScale.Value;
					if (zSort != null) d.ZSort.Value = Option<ZSortType>(zSort);
					if (depthClippingInfinite.HasValue) d.DepthClipping.Infinite.Value = depthClippingInfinite.Value;
					if (depthClipping.HasValue) { d.DepthClipping.Infinite.Value = false; d.DepthClipping.Value.Value = depthClipping.Value; }
					if (suppressionOfScalingByDepth.HasValue) d.SuppressionOfScalingByDepth.Value = suppressionOfScalingByDepth.Value;
					if (drawingPriority.HasValue) d.DrawingPriority.Value = drawingPriority.Value;
				});
				return ReadDepth(d);
			}, cancellationToken);
		}

		[McpServerTool(Name = "set_kill_rule", OpenWorld = false, UseStructuredContent = true)]
		[Description("Configure KillRulesValues (None, Box, Height or Sphere) in one undo step.")]
		public Task<KillRuleInfo> SetKillRule(string id, CancellationToken cancellationToken,
			string type = null, bool? applyScaleAndRotation = null,
			float[] boxCenter = null, float[] boxSize = null, bool? boxKillInside = null,
			string planeAxis = null, float? planeOffset = null,
			float[] sphereCenter = null, float? sphereRadius = null, bool? sphereKillInside = null)
		{
			return editor.InvokeAsync(() =>
			{
				var k = EffectNode(id).KillRulesValues;
				var t = type == null ? k.Type.Value : Option<KillRulesValues.KillType>(type);
				if (boxSize != null && (boxSize.Length != 3 || boxSize.Any(v => !float.IsFinite(v) || v < 0)))
					throw new McpException("boxSize must be 3 nonnegative finite numbers.");
				if (planeOffset.HasValue && !float.IsFinite(planeOffset.Value)) throw new McpException("planeOffset must be finite.");
				if (sphereRadius.HasValue && (!float.IsFinite(sphereRadius.Value) || sphereRadius < 0))
					throw new McpException("sphereRadius must be nonnegative and finite.");

				Edit(() =>
				{
					k.Type.Value = t;
					if (applyScaleAndRotation.HasValue) k.IsScaleAndRotationApplied.Value = applyScaleAndRotation.Value;
					if (t == KillRulesValues.KillType.Box)
					{
						if (boxCenter != null) ApplyVec3(k.BoxCenter, boxCenter, "boxCenter");
						if (boxSize != null) ApplyVec3(k.BoxSize, boxSize, "boxSize");
						if (boxKillInside.HasValue) k.BoxIsKillInside.Value = boxKillInside.Value;
					}
					else if (t == KillRulesValues.KillType.Height)
					{
						if (planeAxis != null) k.PlaneAxis.Value = Option<PlaneAxisType>(planeAxis);
						if (planeOffset.HasValue) k.PlaneOffset.Value = planeOffset.Value;
					}
					else if (t == KillRulesValues.KillType.Sphere)
					{
						if (sphereCenter != null) ApplyVec3(k.SphereCenter, sphereCenter, "sphereCenter");
						if (sphereRadius.HasValue) k.SphereRadius.Value = sphereRadius.Value;
						if (sphereKillInside.HasValue) k.SphereIsKillInside.Value = sphereKillInside.Value;
					}
				});
				return ReadKillRule(k);
			}, cancellationToken);
		}

		[McpServerTool(Name = "set_collision", OpenWorld = false, UseStructuredContent = true)]
		[Description("Configure CollisionsValues (ground/scene collision, bounce, height, friction, coordinateSystem, lifetimeReduction) in one undo step.")]
		public Task<CollisionInfo> SetCollision(string id, CancellationToken cancellationToken,
			bool? groundEnabled = null, bool? sceneEnabled = null, FloatRange bounce = null, float? height = null,
			FloatRange friction = null, string coordinateSystem = null, FloatRange lifetimeReduction = null)
		{
			return editor.InvokeAsync(() =>
			{
				var c = EffectNode(id).CollisionsValues;
				if (height.HasValue && !float.IsFinite(height.Value)) throw new McpException("height must be finite.");

				Edit(() =>
				{
					if (groundEnabled.HasValue) c.IsGroundCollisionEnabled.Value = groundEnabled.Value;
					if (sceneEnabled.HasValue) c.IsSceneCollisionEnabled.Value = sceneEnabled.Value;
					if (bounce != null) ApplyFloatRange(c.Bounce, bounce, "bounce");
					if (height.HasValue) c.Height.Value = height.Value;
					if (friction != null) ApplyFloatRange(c.Friction, friction, "friction", 0f, 1f);
					if (coordinateSystem != null) c.WorldCoordinateSyatem.Value = Option<WorldCoordinateSyatemType>(coordinateSystem);
					if (lifetimeReduction != null) ApplyFloatRange(c.LifetimeReductionPerCollision, lifetimeReduction, "lifetimeReduction", 0f);
				});
				return ReadCollision(c);
			}, cancellationToken);
		}

		[McpServerTool(Name = "set_sound", OpenWorld = false, UseStructuredContent = true)]
		[Description("Configure SoundValues (.wav wave path, volume [0,1], pitch [-2,2], panType Sound2D/Sound3D, pan [-1,1], distance and delay frames) in one undo step.")]
		public Task<SoundInfo> SetSound(string id, CancellationToken cancellationToken,
			bool? enabled = null, string wavePath = null, FloatRange volume = null, FloatRange pitch = null,
			string panType = null, FloatRange pan = null, float? distance = null, IntRange delay = null)
		{
			return editor.InvokeAsync(() =>
			{
				var s = EffectNode(id).SoundValues;
				if (distance.HasValue && !float.IsFinite(distance.Value)) throw new McpException("distance must be finite.");
				string resolvedWave = null;
				if (!string.IsNullOrEmpty(wavePath))
				{
					resolvedWave = ResolvePath(wavePath, SoundExtensions);
					if (!File.Exists(resolvedWave)) throw new McpException($"Sound file not found: {resolvedWave}");
				}
				else if (wavePath != null)
				{
					resolvedWave = string.Empty;
				}

				Edit(() =>
				{
					if (enabled.HasValue) s.Type.Value = enabled.Value ? SoundValues.ParamaterType.Use : SoundValues.ParamaterType.None;
					else if (resolvedWave != null && resolvedWave.Length > 0) s.Type.Value = SoundValues.ParamaterType.Use;
					if (resolvedWave != null) s.Sound.Wave.SetAbsolutePath(resolvedWave);
					if (volume != null) ApplyFloatRange(s.Sound.Volume, volume, "volume", 0f, 1f);
					if (pitch != null) ApplyFloatRange(s.Sound.Pitch, pitch, "pitch", -2f, 2f);
					if (panType != null) s.Sound.PanType.Value = Option<SoundValues.ParamaterPanType>(panType);
					if (pan != null) ApplyFloatRange(s.Sound.Pan, pan, "pan", -1f, 1f);
					if (distance.HasValue) s.Sound.Distance.Value = distance.Value;
					if (delay != null) ApplyIntRange(s.Sound.Delay, delay, "delay", 0);
				});
				return ReadSound(s);
			}, cancellationToken);
		}

		[McpServerTool(Name = "get_dynamic", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Read effect-wide dynamic inputs and dynamic equations (expressions).")]
		public Task<DynamicInfo> GetDynamic(CancellationToken cancellationToken)
		{
			return editor.InvokeAsync(ReadDynamic, cancellationToken);
		}

		[McpServerTool(Name = "set_dynamic", OpenWorld = false, UseStructuredContent = true)]
		[Description("Update dynamic input default values and/or add, update or delete a dynamic equation (action: none, add, update, delete).")]
		public Task<DynamicInfo> SetDynamic(CancellationToken cancellationToken, float[] inputs = null,
			string action = "none", int? equationIndex = null, string name = null, string code = null)
		{
			return editor.InvokeAsync(() =>
			{
				if (inputs != null && (inputs.Length > 64 || !inputs.All(float.IsFinite)))
					throw new McpException("inputs must contain at most 64 finite numbers.");
				var act = (action ?? "none").ToLowerInvariant();
				if (act is not ("none" or "add" or "update" or "delete"))
					throw new McpException("action must be none, add, update or delete.");

				Edit(() =>
				{
					if (inputs != null)
					{
						while (Core.Dynamic.Inputs.Values.Count < inputs.Length) Core.Dynamic.Inputs.Add(true);
						for (int i = 0; i < inputs.Length; i++) Core.Dynamic.Inputs.Values[i].Input.Value = inputs[i];
					}
					if (act == "add")
					{
						if (Core.Dynamic.Equations.Values.Count >= Core.Dynamic.Equations.ElementMax)
							throw new McpException($"Maximum of {Core.Dynamic.Equations.ElementMax} dynamic equations reached.");
						var eq = new DynamicEquation();
						eq.Name.Value = string.IsNullOrWhiteSpace(name) ? "New Expression" : name;
						eq.Code.Value = code ?? "@O.x = @In0\n@O.y = @In1";
						Core.Dynamic.Equations.Add(eq);
					}
					else if (act is "update" or "delete")
					{
						if (!equationIndex.HasValue || equationIndex < 0 || equationIndex >= Core.Dynamic.Equations.Values.Count)
							throw new McpException("Provide a valid equationIndex from get_dynamic.");
						var target = Core.Dynamic.Equations.Values[equationIndex.Value];
						if (act == "delete")
						{
							Core.Dynamic.Equations.Delete(target);
						}
						else
						{
							if (name != null) target.Name.Value = name;
							if (code != null) target.Code.Value = code;
						}
					}
				});
				return ReadDynamic();
			}, cancellationToken);
		}
	}
}
