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
using Filter = Effekseer.Data.RendererCommonValues.FilterType;
using Wrap = Effekseer.Data.RendererCommonValues.WrapType;
using Material = Effekseer.Data.RendererCommonValues.MaterialType;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		record TextureSlot(string Name, Value.PathForImage Path, Value.Enum<Filter> Filter = null,
			Value.Enum<Wrap> Wrap = null, Value.Boolean Enabled = null, Value.Boolean ParentEnabled = null);
		public sealed record TextureInfo(string Slot, string Path, string Filter, string Wrap, bool Enabled);
		public sealed record UniformInfo(string Key, string Name, float[] Values, GradientSpec Gradient = null);
		public sealed record MaterialInfo(string Type, string Path, string Blend, float Emissive, float Distortion,
			bool ZWrite, bool ZTest, UniformInfo[] Uniforms);

		static string InputKey(MaterialFileParameter.ValueStatus input) =>
			string.IsNullOrEmpty(input.Key.UniformName) ? input.Key.Name : input.Key.UniformName;

		static IEnumerable<MaterialFileParameter.ValueStatus> MaterialInputs(RendererCommonValues common)
		{
			return common.MaterialFile.GetValueStatus().Where(input => common.Material.Value == Material.File && input.IsShown);
		}

		static IEnumerable<TextureSlot> Textures(Node node)
		{
			var common = node.RendererCommonValues;
			if (common.Material.Value == Material.File)
			{
				foreach (var input in MaterialInputs(common))
				{
					if (input.Value is Value.PathForImage path)
						yield return new TextureSlot("material." + InputKey(input), path);
				}
				yield break;
			}

			yield return new TextureSlot("color", common.ColorTexture, common.Filter, common.Wrap);
			if (common.Material.Value == Material.Lighting)
				yield return new TextureSlot("normal", common.NormalTexture, common.Filter2, common.Wrap2);

			var advanced = node.AdvancedRendererCommonValuesValues;
			var alpha = advanced.AlphaTextureParam;
			yield return new TextureSlot("alpha", alpha.Texture, alpha.Filter, alpha.Wrap, alpha.Enabled);
			var distortion = advanced.UVDistortionTextureParam;
			yield return new TextureSlot("uvDistortion", distortion.Texture, distortion.Filter, distortion.Wrap, distortion.Enabled);
			var blend = advanced.BlendTextureParams;
			var baseLayer = blend.BlendTextureParam;
			yield return new TextureSlot("blend", baseLayer.Texture, baseLayer.Filter, baseLayer.Wrap, blend.Enabled);
			var blendAlpha = blend.BlendAlphaTextureParam;
			yield return new TextureSlot("blendAlpha", blendAlpha.Texture, blendAlpha.Filter, blendAlpha.Wrap,
				blend.EnableBlendAlphaTexture, blend.Enabled);
			var blendUv = blend.BlendUVDistortionTextureParam;
			yield return new TextureSlot("blendUvDistortion", blendUv.Texture, blendUv.Filter, blendUv.Wrap,
				blend.EnableBlendUVDistortionTexture, blend.Enabled);
		}

		static TextureInfo ReadTexture(TextureSlot slot) => new TextureInfo(slot.Name, slot.Path.RelativePath,
			slot.Filter?.Value.ToString(), slot.Wrap?.Value.ToString(), (slot.Enabled?.Value ?? true) && (slot.ParentEnabled?.Value ?? true));

		[McpServerTool(Name = "set_texture", OpenWorld = false, UseStructuredContent = true)]
		[Description("Set an existing PNG, DDS or TGA by absolute or effect-relative path. Empty path clears it. Omit path to change only filter or wrap. Use get_appearance for available slots and custom shader textures.")]
		public Task<TextureInfo> SetTexture(
			[Description("Target node ID from list_nodes.")] string id,
			CancellationToken cancellationToken,
			[Description("Texture slot: color, normal (Lighting only), alpha, uvDistortion, blend, blendAlpha, blendUvDistortion, or material.<key>.")] string slot = "color",
			[Description("Absolute or effect-relative .png/.dds/.tga path, or empty string to clear.")] string path = null,
			[Description("Sampling filter: Linear or Nearest.")] string filter = null,
			[Description("Texture wrap: Repeat, Clamp or Mirror.")] string wrap = null)
		{
			return editor.InvokeAsync(() =>
			{
				var texture = Textures(EffectNode(id)).SingleOrDefault(t => t.Name == slot)
					?? throw new McpException("Unavailable texture slot. Inspect get_appearance. Normal maps require Lighting.");
				if (path == null && filter == null && wrap == null) throw new McpException("Provide a texture path, filter or wrap.");
				if (texture.Filter == null && (filter != null || wrap != null)) throw new McpException("The material file controls sampling.");
				var newFilter = filter == null ? texture.Filter?.Value : Option<Filter>(filter);
				var newWrap = wrap == null ? texture.Wrap?.Value : Option<Wrap>(wrap);
				if (!string.IsNullOrEmpty(path))
				{
					path = ResolvePath(path, ".png", ".dds", ".tga");
					var image = new Utils.TextureInformation();
					if (!image.Load(path) || image.Width < 1 || image.Height < 1)
						throw new McpException("The texture is missing or unreadable.");
				}

				Edit(() =>
				{
					if (path != null)
					{
						texture.Path.SetAbsolutePath(path);
						if (texture.Enabled != null) texture.Enabled.Value = path.Length > 0;
						if (texture.ParentEnabled != null && path.Length > 0) texture.ParentEnabled.Value = true;
					}
					if (newFilter.HasValue) texture.Filter.Value = newFilter.Value;
					if (newWrap.HasValue) texture.Wrap.Value = newWrap.Value;
				});
				return ReadTexture(texture);
			}, cancellationToken);
		}

		static Value.Float[] Components(object value) => value switch
		{
			Value.Float scalar => [scalar],
			Value.Vector2D v => [v.X, v.Y],
			Value.Vector3D v => [v.X, v.Y, v.Z],
			Value.Vector4D v => [v.X, v.Y, v.Z, v.W],
			_ => [],
		};

		static MaterialInfo ReadMaterial(RendererCommonValues common)
		{
			var uniforms = MaterialInputs(common)
				.Select(input => input.Value is Value.Gradient grad
					? new UniformInfo(InputKey(input), input.Name, [], ReadGradient(grad))
					: new UniformInfo(InputKey(input), input.Name, Components(input.Value).Select(v => v.Value).ToArray()))
				.Where(input => input.Values.Length > 0 || input.Gradient != null).ToArray();
			return new MaterialInfo(common.Material.Value.ToString(), common.MaterialFile.Path.RelativePath,
				common.AlphaBlend.Value.ToString(), common.EmissiveScaling.Value, common.DistortionIntensity.Value,
				common.ZWrite.Value, common.ZTest.Value, uniforms);
		}

		[McpServerTool(Name = "set_material", OpenWorld = false, UseStructuredContent = true)]
		[Description("Configure material type, alpha blend mode, emissive scaling, distortion, zWrite and zTest (Basic Render Settings). A path implies type=File.")]
		public Task<MaterialInfo> SetMaterial(
			[Description("Target node ID from list_nodes.")] string id,
			CancellationToken cancellationToken,
			[Description("Material type: Default, Lighting, BackDistortion or File (.efkmat).")] string type = null,
			[Description("Absolute or effect-relative .efkmat path (implies type=File).")] string path = null,
			[Description("Alpha blend mode: Opacity, Blend, Add, Sub or Mul.")] string blend = null,
			[Description("Emissive scaling >= 0 (Default or Lighting only).")] float? emissive = null,
			[Description("Distortion intensity (BackDistortion only).")] float? distortion = null,
			[Description("Write depth buffer.")] bool? zWrite = null,
			[Description("Perform depth test.")] bool? zTest = null)
		{
			return editor.InvokeAsync(() =>
			{
				var common = EffectNode(id).RendererCommonValues;
				var material = type == null ? common.Material.Value : Option<Material>(type);
				var alpha = blend == null ? common.AlphaBlend.Value : Option<AlphaBlendType>(blend);
				if (path != null && type == null) material = Material.File;
				if (path != null && material != Material.File) throw new McpException("Only File materials accept a path.");
				if (emissive.HasValue && (material is not (Material.Default or Material.Lighting) || emissive < 0 || !float.IsFinite(emissive.Value)))
					throw new McpException("Emissive must be nonnegative and requires Default or Lighting.");
				if (distortion.HasValue && (material != Material.BackDistortion || !float.IsFinite(distortion.Value)))
					throw new McpException("Distortion intensity requires BackDistortion and a finite number.");
				if (material == Material.File && (type != null || path != null))
				{
					path = ResolvePath(path ?? common.MaterialFile.Path.AbsolutePath, ".efkmat");
					if (!new Utils.MaterialInformation().Load(path)) throw new McpException("Missing or incompatible .efkmat file.");
				}

				Edit(() =>
				{
					if (path != null) common.MaterialFile.Path.SetAbsolutePath(path);
					common.Material.Value = material;
					common.AlphaBlend.Value = alpha;
					if (emissive.HasValue) common.EmissiveScaling.Value = emissive.Value;
					if (distortion.HasValue) common.DistortionIntensity.Value = distortion.Value;
					if (zWrite.HasValue) common.ZWrite.Value = zWrite.Value;
					if (zTest.HasValue) common.ZTest.Value = zTest.Value;
				});
				return ReadMaterial(common);
			}, cancellationToken);
		}

		[McpServerTool(Name = "set_material_parameter", OpenWorld = false, UseStructuredContent = true)]
		[Description("Update one exposed numeric or gradient .efkmat uniform. Pass values (1–4 floats matching get_appearance) for numeric uniforms, or gradient for gradient uniforms.")]
		public Task<MaterialInfo> SetMaterialParameter(
			[Description("Target node ID from list_nodes.")] string id,
			[Description("Uniform key from get_appearance material.uniforms.")] string key,
			CancellationToken cancellationToken,
			[Description("1 to 4 finite floats matching the uniform dimension.")] float[] values = null,
			[Description("Gradient object {colorMarkers:[{position,r,g,b,intensity}], alphaMarkers:[{position,alpha}]}.")] GradientSpec gradient = null)
		{
			return editor.InvokeAsync(() =>
			{
				var common = EffectNode(id).RendererCommonValues;
				var input = MaterialInputs(common).SingleOrDefault(item => InputKey(item) == key && (Components(item.Value).Length > 0 || item.Value is Value.Gradient))
					?? throw new McpException("Unknown uniform. Inspect get_appearance for the active material.");
				if (input.Value is Value.Gradient targetGradient)
				{
					if (values != null || gradient == null) throw new McpException("Provide gradient (not values) for a gradient uniform.");
					var state = BuildGradientState(gradient);
					Edit(() => targetGradient.SetValue(state));
					return ReadMaterial(common);
				}
				if (gradient != null) throw new McpException("Provide values (not gradient) for a numeric uniform.");
				var components = Components(input.Value);
				if (values?.Length != components.Length || !values.All(float.IsFinite))
					throw new McpException($"Provide {components.Length} finite components.");
				Edit(() =>
				{
					for (int i = 0; i < values.Length; i++) components[i].Value = values[i];
				});
				return ReadMaterial(common);
			}, cancellationToken);
		}
	}
}
