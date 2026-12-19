using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Effekseer.Data;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		public sealed record GpuResult(string Id, bool Enabled, int EmitCount, bool Infinite, int EmitPerFrame,
			FloatRange LifeTime, string EmitShape, string RenderShape, PropertyInfoResult[] Properties);

		[McpServerTool(Name = "set_gpu_particles", OpenWorld = false, UseStructuredContent = true)]
		[Description("Configure a node's GPU emitter in one undo step. Pass enabled=true to activate. " +
			"GPU rendering is independent of the regular renderer (use None for GPU only). " +
			"For advanced fields see get_property_schema with prefix='GpuParticles'. Use set_curve channels gpuColor.r/g/b/a for color keys.")]
		public Task<GpuResult> SetGpuParticles(string id, CancellationToken cancellationToken,
			bool? enabled = null,
			[Description("Finite emission count >= 1. Setting it also turns off infinite emission.")] int? emitCount = null,
			bool? infinite = null, int? emitPerFrame = null, float? emitOffset = null,
			[Description("Lifetime range {min,max} in frames.")] FloatRange lifeTime = null,
			[Description("Point, Line, Circle, Sphere or Model.")] string emitShape = null,
			[Description("Initial velocity direction [x,y,z].")] float[] direction = null,
			[Description("Spread angle in degrees [0,180].")] float? spread = null,
			FloatRange initialSpeed = null, FloatRange damping = null, float[] gravity = null,
			[Description("Sprite, Model or Trail.")] string renderShape = null,
			float? shapeSize = null, string blend = null, string colorTexture = null,
			[Description("Fixed [r,g,b,a] bytes, activates Fixed color.")] int[] rgba = null,
			[Description("More GPU properties, e.g. {'Force.Turbulence.Power':2,'RenderColor.FadeOut':8}. GpuParticles. prefix optional.")]
			Dictionary<string, JsonElement> properties = null)
		{
			return editor.InvokeAsync(() =>
			{
				var node = EffectNode(id);
				var gpu = node.GpuParticles;
				var patch = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
				void Add(string key, object value)
				{
					if (value == null) return;
					if (!key.StartsWith("GpuParticles.", StringComparison.OrdinalIgnoreCase)) key = "GpuParticles." + key;
					var element = value is JsonElement json ? json : JsonSerializer.SerializeToElement(value, propertyJson);
					if (!patch.TryAdd(key, element))
						throw new McpException($"Duplicate GPU property {key}.");
				}
				if (emitCount.HasValue && infinite == true)
					throw new McpException("Use either emitCount or infinite=true.");
				Add("Enabled", enabled);
				Add("Basic.EmitCount.Value", emitCount);
				Add("Basic.EmitCount.Infinite", infinite ?? (emitCount.HasValue ? false : (bool?)null));
				Add("Basic.EmitPerFrame", emitPerFrame);
				Add("Basic.EmitOffset", emitOffset);
				Add("Basic.LifeTime", lifeTime);
				Add("EmitShape.Shape", emitShape);
				Add("Velocity.Direction", direction);
				Add("Velocity.Spread", spread);
				Add("Velocity.InitialSpeed", initialSpeed);
				Add("Velocity.Damping", damping);
				Add("Force.Gravity", gravity);
				Add("RenderShape.Shape", renderShape);
				Add("RenderShape.ShapeSize", shapeSize);
				Add("RenderBasic.BlendType", blend);
				Add("RenderMaterial.ColorTexture.Path", colorTexture);
				if (rgba != null)
				{
					Add("RenderColor.ColorAll.Type", "Fixed");
					Add("RenderColor.ColorAll.Fixed", rgba);
				}
				if (properties != null)
					foreach (var (key, value) in properties) Add(key, value);
				PropertyInfoResult[] result = null;
				Edit(() =>
				{
					if (rgba != null) gpu.RenderColor.ColorAll.Fixed.SetColorSpace(ColorSpace.RGBA, false, false);
					result = ApplyProperties(node, patch);
				});
				return new GpuResult(id, gpu.Enabled.Value, gpu.Basic.EmitCount.Value.Value,
					gpu.Basic.EmitCount.Infinite.Value, gpu.Basic.EmitPerFrame.Value, ReadFloatRange(gpu.Basic.LifeTime),
					gpu.EmitShape.Shape.Value.ToString(), gpu.RenderShape.Shape.Value.ToString(), result);
			}, cancellationToken);
		}

		static void ValidateGpu(GpuParticlesValues gpu)
		{
			var shape = gpu.EmitShape;
			if (shape.Shape.Value == GpuParticlesValues.EmitShapeParams.ShapeType.Circle)
			{
				if (shape.CircleInner.Value > shape.CircleOuter.Value)
					throw new McpException("CircleInner must be <= CircleOuter.");
				if (ReadVec3(shape.CircleAxis).All(x => x == 0))
					throw new McpException("CircleAxis cannot be zero.");
			}
			if (ReadVec3(gpu.Velocity.Direction).All(x => x == 0))
				throw new McpException("Velocity.Direction cannot be zero.");
			if (gpu.Enabled.Value &&
				(shape.Shape.Value == GpuParticlesValues.EmitShapeParams.ShapeType.Model && string.IsNullOrEmpty(shape.ModelPath.AbsolutePath)
				|| gpu.RenderShape.Shape.Value == GpuParticlesValues.RenderShapeParams.ShapeType.Model && string.IsNullOrEmpty(gpu.RenderShape.ModelPath.AbsolutePath)))
				throw new McpException("Model requires EmitShape.ModelPath or RenderShape.ModelPath for the corresponding shape.");
		}

		public sealed record LodResult(float[] Distances, int EnabledMask, string Id, int? MatchingLods, string Behaviour);

		static void ValidateLodMask(int mask)
		{
			if (mask is < 0 or > 15) throw new McpException("matchingLods must be a four-bit mask in [0,15].");
		}

		static float[] ValidateLodDistances()
		{
			var l = Core.LodValues;
			bool[] enabled = [l.Lod1Enabled.Value, l.Lod2Enabled.Value, l.Lod3Enabled.Value];
			float[] distances = [l.Distance1.Value, l.Distance2.Value, l.Distance3.Value];
			var count = enabled.TakeWhile(x => x).Count();
			if (enabled.Skip(count).Any(x => x))
				throw new McpException("Enable consecutive LOD levels starting at level 1.");
			for (int i = 0; i < distances.Length; i++)
			{
				if (!float.IsFinite(distances[i]) || distances[i] < 0 ||
					i < count && distances[i] <= (i == 0 ? 0 : distances[i - 1]))
					throw new McpException("Enabled LOD distances must be positive and strictly increasing.");
			}
			return distances[..count];
		}

		[McpServerTool(Name = "set_lod", OpenWorld = false, UseStructuredContent = true)]
		[Description("Set effect-wide level-of-detail distances and/or a node's LOD policy together in one undo step. " +
			"Level 0 always starts at distance 0. Omitted settings stay unchanged.")]
		public Task<LodResult> SetLod(CancellationToken cancellationToken,
			[Description("Thresholds for levels 1-3, e.g. [10,25,50]. [] disables all optional levels.")] float[] distances = null,
			[Description("Non-root node ID, required for matchingLods and behaviour.")] string id = null,
			[Description("Bitmask 0-15. Bits 1,2,4,8 select LOD 0,1,2,3 respectively.")] int? matchingLods = null,
			[Description("Hide, DontSpawn or DontSpawnAndHide.")] string behaviour = null)
		{
			return editor.InvokeAsync(() =>
			{
				var node = id == null ? null : EffectNode(id).CommonValues.LodParameter;
				if (matchingLods.HasValue || behaviour != null)
				{
					if (node == null) throw new McpException("Provide a node id for a node LOD policy.");
					if (matchingLods.HasValue) ValidateLodMask(matchingLods.Value);
				}
				else if (distances == null) throw new McpException("Provide distances, matchingLods or behaviour.");
				var l = Core.LodValues;
				float[] active = null;
				Edit(() =>
				{
					if (distances != null)
					{
						if (distances.Length > 3) throw new McpException("At most three LOD thresholds are supported.");
						l.Lod1Enabled.Value = distances.Length >= 1;
						l.Lod2Enabled.Value = distances.Length >= 2;
						l.Lod3Enabled.Value = distances.Length >= 3;
						if (distances.Length >= 1) l.Distance1.Value = distances[0];
						if (distances.Length >= 2) l.Distance2.Value = distances[1];
						if (distances.Length >= 3) l.Distance3.Value = distances[2];
					}
					active = ValidateLodDistances();
					if (matchingLods.HasValue) node.MatchingLODs.Value = matchingLods.Value;
					if (behaviour != null) node.LodBehaviour.Value = Option<LODBehaviourType>(behaviour);
				});
				return new LodResult(active, l.GetEnabledLevelsBits(), id, node?.MatchingLODs.Value, node?.LodBehaviour.Value.ToString());
			}, cancellationToken);
		}
	}
}
