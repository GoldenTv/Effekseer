using System;
using System.Collections.Generic;
using System.ComponentModel;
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
		public sealed record BindingInfo(string Path, bool Range, bool Enabled, int? EquationIndex, int? MaxEquationIndex);
		public sealed record CoreSchema(string Id, Dictionary<string, int> PropertyCounts, string[] CurveChannels,
			BindingInfo[] DynamicBindings, string[] ShaderTypes, ShaderType Shader, ShaderGraph Graph);
		public sealed record PerformanceStats(float Frame, bool Playing, bool Paused, int Nodes, int Instances, int SquareCapacity,
			int LodMask, int DrawCalls, int Vertices, int CpuMicroseconds, int? GpuMicroseconds);

		record Binding(string Path, Value.Boolean Enabled, Value.DynamicEquationReference First, Value.DynamicEquationReference Max = null)
		{
			public BindingInfo Read() => new(Path, Max != null, Enabled.Value, First.Index >= 0 ? First.Index : null,
				Max?.Index >= 0 ? Max.Index : null);
		}

		static IEnumerable<Binding> Bindings(Node node, IEnumerable<PropertyBinding> fields)
		{
			var count = node.CommonValues.MaxGeneration;
			if (count.CanSelectDynamicEquation)
				yield return new("CommonValues.MaxGeneration", count.IsDynamicEquationEnabled, count.DynamicEquation);
			foreach (var field in fields)
			{
				Binding binding = field.Target switch
				{
					Value.Float f when f.CanSelectDynamicEquation => new(field.Path, f.IsDynamicEquationEnabled, f.DynamicEquation),
					Value.Vector3D v when v.CanSelectDynamicEquation => new(field.Path, v.IsDynamicEquationEnabled, v.DynamicEquation),
					Value.Vector4D v when v.CanSelectDynamicEquation => new(field.Path, v.IsDynamicEquationEnabled, v.DynamicEquation),
					Value.FloatWithRandom f when f.CanSelectDynamicEquation => new(field.Path, f.IsDynamicEquationEnabled, f.DynamicEquationMin, f.DynamicEquationMax),
					Value.IntWithRandom i when i.CanSelectDynamicEquation => new(field.Path, i.IsDynamicEquationEnabled, i.DynamicEquationMin, i.DynamicEquationMax),
					Value.Vector3DWithRandom v when v.CanSelectDynamicEquation => new(field.Path, v.IsDynamicEquationEnabled, v.DynamicEquationMin, v.DynamicEquationMax),
					_ => null
				};
				if (binding != null) yield return binding;
			}
		}

		[McpServerTool(Name = "get_core_schema", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Discover property groups, dynamic equation targets and curve channels for a node id. Omit id for globals. Lists native shader types. Pass shaderType for pins and parameters, graphId to inspect a draft. Use get_property_schema for individual fields.")]
		public Task<CoreSchema> GetCoreSchema(CancellationToken cancellationToken, string id = null, string graphId = null, string shaderType = null)
		{
			return editor.InvokeAsync(() =>
			{
				var target = id == null ? Core.Root : Find(id).Node;
				var fields = PropertyBindings(target).ToArray();
				var types = shaderTypes.Value;
				ShaderType shader = null;
				if (shaderType != null && !types.TryGetValue(shaderType, out shader))
					throw new McpException("Unknown shaderType. Omit shaderType to list supported names.");
				return new CoreSchema(Id(target), fields.GroupBy(p => p.Path.Split('.')[0]).ToDictionary(g => g.Key, g => g.Count()),
					target is Node n ? Curves(n).Select(c => c.Name).ToArray() : [],
					target is Node node ? Bindings(node, fields).Select(b => b.Read()).ToArray() : [],
					types.Keys.ToArray(), shader, graphId == null ? null : Graph(graphId));
			}, cancellationToken);
		}

		static DynamicEquation CheckedEquation(int? index)
		{
			var values = Core.Dynamic.Equations.Values;
			if (!index.HasValue || index < 0 || index >= values.Count)
				throw new McpException("Provide a valid zero-based equation index from get_dynamic.");
			var equation = values[index.Value];
			if (new InternalScript.Compiler().Compile(equation.Code.Value).Bytecode == null)
				throw new McpException($"Equation {index} failed to compile. Correct its code using set_dynamic.");
			return equation;
		}

		[McpServerTool(Name = "set_dynamic_binding", OpenWorld = false, UseStructuredContent = true)]
		[Description("Bind a compiled equation from set_dynamic to a node path from get_core_schema. Range fields use equationIndex for both ends unless maxEquationIndex is set. Pass clear=true alone with id and path to unbind. Select the corresponding property mode separately.")]
		public Task<BindingInfo> SetDynamicBinding(string id, string path, CancellationToken cancellationToken,
			int? equationIndex = null, int? maxEquationIndex = null, bool clear = false)
		{
			return editor.InvokeAsync(() =>
			{
				var node = EffectNode(id);
				var binding = Bindings(node, PropertyBindings(node)).FirstOrDefault(b => b.Path.Equals(path, StringComparison.OrdinalIgnoreCase))
					?? throw new McpException("Unknown equation target. See get_core_schema dynamicBindings.");
				if (clear && (equationIndex.HasValue || maxEquationIndex.HasValue) || maxEquationIndex.HasValue && binding.Max == null)
					throw new McpException("Use clear alone. maxEquationIndex applies only to ranges.");
				var first = clear ? null : CheckedEquation(equationIndex);
				var max = maxEquationIndex.HasValue ? CheckedEquation(maxEquationIndex) : first;
				Edit(() =>
				{
					binding.First.SetValue(first);
					binding.Max?.SetValue(max);
					binding.Enabled.Value = !clear;
				});
				return binding.Read();
			}, cancellationToken);
		}

		[McpServerTool(Name = "get_performance_stats", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Read live viewer stats and last viewport draw counters without resetting them. Seek or play first. GPU time is absent if unavailable. Timings in microseconds.")]
		public Task<PerformanceStats> GetPerformanceStats(CancellationToken cancellationToken)
		{
			return editor.InvokeAsync(ReadPerformance, cancellationToken);
		}

		static PerformanceStats ReadPerformance()
		{
			var viewer = GUI.Manager.Viewer;
			var renderer = viewer?.EffectRenderer ?? throw new McpException("The preview viewer is not ready.");
			var gpu = renderer.GetGpuTime();
			return new PerformanceStats(viewer.Current, viewer.IsPlaying && !viewer.IsPaused, viewer.IsPaused,
				Walk(Core.Root).Count(e => e.Node is Node),
				renderer.GetInstanceCount(), renderer.GetSquareMaxCount(), renderer.GetCurrentLOD(), viewer.LastDrawCalls,
				viewer.LastVertexCount, renderer.GetCpuTime(), gpu > 0 ? gpu : null);
		}
	}
}
