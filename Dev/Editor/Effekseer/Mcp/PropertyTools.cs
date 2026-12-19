using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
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
		public sealed record PropertyInfoResult(string Path, string Type, object Value, bool Writable,
			object Min = null, object Max = null, string[] Options = null, string ColorSpace = null);
		public sealed record PropertyPage(string Id, string[] Groups, int Total, int? NextOffset, PropertyInfoResult[] Properties);
		public sealed record PropertyResult(string Id, PropertyInfoResult[] Properties);

		[McpServerTool(Name = "get_property_schema", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Discover Core property paths, current values, writable status, limits and enum names for set_properties. " +
			"Pass a node id, or omit id for effect-wide Global, Culling, EffectBehavior and LodValues. Includes inactive modes. " +
			"Use prefix='GpuParticles' for all GPU settings, or search='CustomData'. Follow nextOffset for more.")]
		public Task<PropertyPage> GetPropertySchema(CancellationToken cancellationToken, string id = null,
			string prefix = null, string search = null, int offset = 0, int limit = 100)
		{
			return editor.InvokeAsync(() =>
			{
				if (offset < 0 || limit is < 1 or > 256)
					throw new McpException("Use offset >= 0 and limit in [1,256].");
				var target = id == null ? Core.Root : Find(id).Node;
				var all = PropertyBindings(target).OrderBy(p => p.Path, StringComparer.Ordinal).ToArray();
				var groups = all.Select(p => p.Path.Split('.')[0]).Distinct().ToArray();
				var matches = all.Where(p => p.Path.StartsWith(prefix ?? "", StringComparison.OrdinalIgnoreCase)
					&& p.Path.Contains(search ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
				var page = matches.Skip(offset).Take(limit).Select(ReadProperty).ToArray();
				return new PropertyPage(Id(target), groups, matches.Length,
					offset + page.Length < matches.Length ? offset + page.Length : null, page);
			}, cancellationToken);
		}

		[McpServerTool(Name = "set_properties", OpenWorld = false, UseStructuredContent = true)]
		[Description("Set 1-256 Core values in one undo step. Use get_property_schema for case-insensitive dotted paths. " +
			"Omit id or use rootId for effect-wide properties. Example node properties: " +
			"{'CommonValues.Life':{'min':20,'max':50},'LocationValues.Fixed.Location':[1,2,3]}. " +
			"Use enum names, arrays for vectors/colors, {min,max} or a constant for ranges. Set mode selectors explicitly.")]
		public Task<PropertyResult> SetProperties(Dictionary<string, JsonElement> properties, CancellationToken cancellationToken,
			string id = null)
		{
			return editor.InvokeAsync(() =>
			{
				var target = id == null ? Core.Root : Find(id).Node;
				PropertyInfoResult[] result = null;
				Edit(() => result = ApplyProperties(target, properties));
				return new PropertyResult(Id(target), result);
			}, cancellationToken);
		}

		// Only inspect Core-owned data groups. Never evaluate caller-supplied member chains,
		// follow object references or invoke arbitrary setters on the editor.
		static readonly Dictionary<Type, PropertyInfo[]> propertyGroups = new();

		static PropertyInfo[] GroupMembers(Type type)
		{
			if (!propertyGroups.TryGetValue(type, out var members))
			{
				members = type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
					.Where(p => (type != typeof(Node) || p.DeclaringType == typeof(Node))
						&& p.GetMethod?.IsDefined(typeof(CompilerGeneratedAttribute), false) == true
						&& p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<IOAttribute>()?.Export != false
						&& p.PropertyType.IsClass && p.PropertyType.Assembly == typeof(Node).Assembly)
					.ToArray();
				propertyGroups.Add(type, members);
			}
			return members;
		}

		record PropertyBinding(string Path, object Target, bool Locked = false)
		{
			public (int Min, int Max) IntBounds(Value.Int i) => Path switch
			{
				"CommonValues.LodParameter.MatchingLODs" => (0, 15),
				"EffectBehavior.CountX" or "EffectBehavior.CountY" or "EffectBehavior.CountZ" => (1, PreviewCapacity),
				_ => (i.Min, i.Max),
			};

			public float FloatMin(Value.Float f) => Path.StartsWith("LodValues.Distance", StringComparison.Ordinal)
				|| Path == "Culling.Sphere.Radius" ? 0 : f.RangeMin;
		}

		// The viewer's 16-bit sprite buffer holds 65000 / 4 instances.
		const int PreviewCapacity = 65000 / 4;

		static IEnumerable<PropertyBinding> PropertyBindings(NodeBase target)
		{
			if (target is Node node)
			{
				yield return new PropertyBinding("Name", node.Name);
				yield return new PropertyBinding("IsRendered", node.IsRendered);
				foreach (var p in BindGroup(node, "", 0)) yield return p;
			}
			else
			{
				foreach (var p in BindGroup(Core.Global, "Global.", 0)) yield return p;
				foreach (var p in BindGroup(Core.Culling, "Culling.", 0)) yield return p;
				foreach (var p in BindGroup(Core.EffectBehavior, "EffectBehavior.", 0)) yield return p;
				foreach (var p in BindGroup(Core.LodValues, "LodValues.", 0)) yield return p;
			}
		}

		static IEnumerable<PropertyBinding> BindGroup(object group, string prefix, int depth)
		{
			if (depth > 12) yield break;
			foreach (var member in GroupMembers(group.GetType()))
			{
				var path = prefix + member.Name;
				var value = member.GetValue(group);
				switch (value)
				{
					case null or NodeBase or ProceduralModelReference: break;
					case Value.IntWithInifinite count:
						yield return new(path + ".Value", count.Value, count.IsDynamicEquationEnabled.Value);
						yield return new(path + ".Infinite", count.Infinite, count.IsDynamicEquationEnabled.Value);
						break;
					case Value.Float f: yield return new(path, f, f.IsDynamicEquationEnabled.Value || path == "LodValues.Distance0"); break;
					case Value.IntWithRandom i: yield return new(path, i, i.IsDynamicEquationEnabled.Value); break;
					case Value.FloatWithRandom f: yield return new(path, f, f.IsDynamicEquationEnabled.Value); break;
					case Value.Vector3D v: yield return new(path, v, v.IsDynamicEquationEnabled.Value); break;
					case Value.Vector4D v: yield return new(path, v, v.IsDynamicEquationEnabled.Value); break;
					case Value.Vector3DWithRandom v: yield return new(path, v, v.IsDynamicEquationEnabled.Value); break;
					case Value.Boolean or Value.Int or Value.EnumBase or Value.Color or Value.ColorWithRandom
						or Value.Vector2D or Value.Vector2DWithRandom or Value.Int2 or Value.Gradient
						or Value.PathForImage or Value.PathForModel or Value.PathForSound or Value.PathForCurve:
						yield return new(path, value, path == "LodValues.Lod0Enabled");
						break;
					default:
						if (value.GetType().Namespace is "Effekseer.Data" or "Effekseer.Data.Group")
							foreach (var p in BindGroup(value, path + ".", depth + 1)) yield return p;
						break;
				}
			}
		}

		static PropertyInfoResult ReadProperty(PropertyBinding p)
		{
			PropertyInfoResult Field(string type, object current, object min = null, object max = null,
				string[] options = null, string space = null) =>
				new(p.Path, type, current, !p.Locked, min, max, options, space);
			switch (p.Target)
			{
				case Value.String s: return Field("string", s.Value);
				case Value.Boolean b: return Field("bool", b.Value);
				case Value.Int i:
					var bounds = p.IntBounds(i);
					return Field("int", i.Value, bounds.Min, bounds.Max);
				case Value.Int2 pair: return Field("int2", new[] { pair.X.Value, pair.Y.Value }, new[] { pair.X.Min, pair.Y.Min }, new[] { pair.X.Max, pair.Y.Max });
				case Value.Float f: return Field("float", f.Value, p.FloatMin(f), f.RangeMax);
				case Value.EnumBase e: return Field("enum", Enum.GetName(e.GetEnumType(), e.GetValueAsInt()), options: Enum.GetNames(e.GetEnumType()));
				case Value.IntWithRandom i: return Field("intRange", ReadIntRange(i), i.ValueMin, i.ValueMax);
				case Value.FloatWithRandom f: return Field("floatRange", ReadFloatRange(f), f.ValueMin, f.ValueMax);
				case Value.Vector2D or Value.Vector3D or Value.Vector4D:
					var v = Components(p.Target);
					return Field($"float{v.Length}", v.Select(c => c.Value).ToArray(),
						v.Select(c => c.RangeMin).ToArray(), v.Select(c => c.RangeMax).ToArray());
				case Value.Vector2DWithRandom r: return Field("float2Range", ReadVec2Range(r),
					new[] { r.X.ValueMin, r.Y.ValueMin }, new[] { r.X.ValueMax, r.Y.ValueMax });
				case Value.Vector3DWithRandom r: return Field("float3Range", ReadVec3Range(r),
					new[] { r.X.ValueMin, r.Y.ValueMin, r.Z.ValueMin }, new[] { r.X.ValueMax, r.Y.ValueMax, r.Z.ValueMax });
				case Value.Color c: return Field("color", new[] { c.R.Value, c.G.Value, c.B.Value, c.A.Value }, 0, 255, space: c.ColorSpace.ToString());
				case Value.ColorWithRandom c:
					var range = Range(c);
					return Field("colorRange", new { min = range.Min, max = range.Max }, 0, 255, space: range.Space);
				case Value.Gradient g: return Field("gradient", ReadGradient(g));
				case Value.Path file: return Field(file.GetType().Name, file.RelativePath);
				default: throw new McpException($"Unsupported property {p.Path}.");
			}
		}

		static PropertyInfoResult[] ApplyProperties(NodeBase node, Dictionary<string, JsonElement> properties)
		{
			if (properties == null || properties.Count is < 1 or > 256)
				throw new McpException("Provide 1-256 entries in properties.");
			var fields = PropertyBindings(node).ToDictionary(p => p.Path, StringComparer.OrdinalIgnoreCase);
			var changed = new List<PropertyBinding>();
			foreach (var (key, value) in properties)
			{
				if (!fields.Remove(key, out var field))
					throw new McpException($"Unknown or duplicate property '{key}'. Check get_property_schema.");
				if (field.Locked)
					throw new McpException($"{key} is read-only or driven by a dynamic equation.");
				try
				{
					WriteProperty(field, value);
				}
				catch (JsonException)
				{
					throw new McpException($"Invalid {ReadProperty(field).Type} for {key}.");
				}
				changed.Add(field);
			}
			if (node is Node child)
			{
				if (changed.Any(p => p.Path.StartsWith("GpuParticles.", StringComparison.Ordinal)))
					ValidateGpu(child.GpuParticles);
			}
			else
			{
				if (changed.Any(p => p.Path.StartsWith("LodValues.", StringComparison.Ordinal)))
					ValidateLodDistances();
				var effect = Core.EffectBehavior;
				if (changed.Any(p => p.Path.StartsWith("EffectBehavior.Count", StringComparison.Ordinal))
					&& (long)effect.CountX.Value * effect.CountY.Value > PreviewCapacity / effect.CountZ.Value)
					throw new McpException($"Preview instance count exceeds {PreviewCapacity}.");
			}
			return changed.Select(ReadProperty).ToArray();
		}

		static readonly JsonSerializerOptions propertyJson = new(JsonSerializerDefaults.Web)
		{
			DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
			NumberHandling = JsonNumberHandling.Strict,
			UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
		};

		static (JsonElement Min, JsonElement Max) RangeEnds(JsonElement value, string path)
		{
			if (value.ValueKind != JsonValueKind.Object) return (value, value);
			if (!value.TryGetProperty("min", out var min) || value.EnumerateObject().Any(p => p.Name is not ("min" or "max")))
				throw new McpException($"{path} expects a constant or {{min,max}}.");
			return (min, value.TryGetProperty("max", out var max) ? max : min);
		}

		static void WriteProperty(PropertyBinding field, JsonElement value)
		{
			var path = field.Path;
			McpException Invalid() => new McpException($"Invalid value for {path}. Check get_property_schema for type and limits.");
			if (value.ValueKind == JsonValueKind.Null) throw Invalid();
			void SetInt(Value.Int i, int n)
			{
				var bounds = field.IntBounds(i);
				if (n < bounds.Min || n > bounds.Max) throw Invalid();
				i.Value = n;
			}
			void SetFloat(Value.Float f, float n)
			{
				EnsureStatic(f.IsDynamicEquationEnabled, path);
				if (!float.IsFinite(n) || n < field.FloatMin(f) || n > f.RangeMax) throw Invalid();
				f.Value = n;
			}
			void SetRangeComponent(Value.FloatWithRandom f, float a, float b)
			{
				if (!float.IsFinite(a + b)) throw Invalid();
				ApplyFloatRange(f, new(a, b), path, f.ValueMin, f.ValueMax);
			}
			int[] Channels(JsonElement json, ColorSpace space)
			{
				var c = json.Deserialize<int[]>();
				if (c?.Length != 4 || c.Any(x => x is < 0 or > 255) || space == ColorSpace.HSVA && c[0] > 252)
					throw Invalid();
				return c;
			}

			switch (field.Target)
			{
				case Value.String name:
					var text = value.Deserialize<string>();
					ValidateName(text);
					name.Value = text;
					break;
				case Value.Boolean flag: flag.Value = value.Deserialize<bool>(); break;
				case Value.Int i: SetInt(i, value.Deserialize<int>()); break;
				case Value.Int2 pair:
					var xy = value.Deserialize<int[]>();
					if (xy.Length != 2) throw Invalid();
					SetInt(pair.X, xy[0]);
					SetInt(pair.Y, xy[1]);
					break;
				case Value.Float f: SetFloat(f, value.Deserialize<float>()); break;
				case Value.EnumBase e:
					var option = value.Deserialize<string>();
					var type = e.GetEnumType();
					if (!Enum.GetNames(type).Contains(option, StringComparer.OrdinalIgnoreCase)) throw Invalid();
					e.SetValue((int)Enum.Parse(type, option, true));
					break;
				case Value.IntWithRandom i:
				{
					var (min, max) = RangeEnds(value, path);
					var a = min.Deserialize<int>();
					var b = max.Deserialize<int>();
					if ((long)a + b is < int.MinValue or > int.MaxValue) throw Invalid();
					ApplyIntRange(i, new(a, b), path, i.ValueMin, i.ValueMax);
					break;
				}
				case Value.FloatWithRandom f:
				{
					var (min, max) = RangeEnds(value, path);
					SetRangeComponent(f, min.Deserialize<float>(), max.Deserialize<float>());
					break;
				}
				case Value.Vector2D or Value.Vector3D or Value.Vector4D:
					var components = Components(field.Target);
					var vector = CheckVec(value.Deserialize<float[]>(), components.Length, path);
					for (var k = 0; k < components.Length; k++) SetFloat(components[k], vector[k]);
					break;
				case Value.Vector2DWithRandom or Value.Vector3DWithRandom:
				{
					Value.FloatWithRandom[] axes = field.Target switch
					{
						Value.Vector3DWithRandom v => [v.X, v.Y, v.Z],
						Value.Vector2DWithRandom v => [v.X, v.Y],
						_ => throw Invalid(),
					};
					var (min, max) = RangeEnds(value, path);
					var a = CheckVec(min.Deserialize<float[]>(), axes.Length, path);
					var b = CheckVec(max.Deserialize<float[]>(), axes.Length, path);
					for (var k = 0; k < axes.Length; k++) SetRangeComponent(axes[k], a[k], b[k]);
					break;
				}
				case Value.Color c:
					var rgba = Channels(value, c.ColorSpace);
					c.SetValue(rgba[0], rgba[1], rgba[2], rgba[3]);
					break;
				case Value.ColorWithRandom c:
				{
					var (min, max) = RangeEnds(value, path);
					var a = Channels(min, c.ColorSpace);
					var b = Channels(max, c.ColorSpace);
					if (a.Where((x, i) => x > b[i]).Any()) throw Invalid();
					SetRange(c, a, b, c.ColorSpace);
					break;
				}
				case Value.Gradient g:
					var state = BuildGradientState(value.Deserialize<GradientSpec>(propertyJson));
					if (!g.GetValue().Equals(state)) g.SetValue(state);
					break;
				case Value.Path file:
					var asset = value.Deserialize<string>();
					if (asset.Length > 0)
					{
						string[] extensions = file switch
						{
							Value.PathForImage => [".png", ".dds", ".tga"],
							Value.PathForModel => ModelExtensions,
							Value.PathForSound => [".wav"],
							Value.PathForCurve => CurveExtensions,
							_ => throw Invalid(),
						};
						asset = ResolvePath(asset, extensions);
						if (!File.Exists(asset)) throw new McpException($"Missing file for {path}.");
						if (file is Value.PathForImage)
						{
							var image = new Utils.TextureInformation();
							if (!image.Load(asset) || image.Width < 1 || image.Height < 1) throw Invalid();
						}
					}
					file.SetAbsolutePath(asset);
					break;
				default: throw Invalid();
			}
		}
	}
}
