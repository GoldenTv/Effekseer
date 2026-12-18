using System;
using System.ComponentModel;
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
		public sealed record ProceduralModelMeshInfo(float[] AngleBeginEnd, int[] Divisions, float Rotate);
		public sealed record ProceduralModelRibbonInfo(string CrossSection, float Rotate, int Vertices,
			float[] RibbonScales, float[] RibbonAngles, float[] RibbonNoises, int Count);
		public sealed record ProceduralModelShapeInfo(string PrimitiveType, float Radius, float Radius2, float Depth,
			float DepthMin, float DepthMax, float[] Point1, float[] Point2, float[] Point3, float[] Point4, string AxisType);
		public sealed record ProceduralModelNoiseInfo(float[] TiltFreq, float[] TiltOffset, float[] TiltPower,
			float[] WaveFreq, float[] WaveOffset, float[] WavePower, float[] CurlFreq, float[] CurlOffset, float[] CurlPower);
		public sealed record ProceduralModelColorsInfo(int[] UpperLeft, int[] UpperCenter, int[] UpperRight,
			int[] MiddleLeft, int[] MiddleCenter, int[] MiddleRight,
			int[] LowerLeft, int[] LowerCenter, int[] LowerRight,
			float[] CenterPosition, float[] CenterArea);
		public sealed record ProceduralModelInfo(int Index, string Name, string Type,
			ProceduralModelMeshInfo Mesh, ProceduralModelRibbonInfo Ribbon, ProceduralModelShapeInfo Shape,
			ProceduralModelNoiseInfo ShapeNoise, ProceduralModelColorsInfo VertexColors,
			float[] ColorNoiseFreq, float[] ColorNoiseOffset, float[] ColorNoisePower,
			float[] UvPosition, float[] UvSize);
		public sealed record ProceduralModelList(ProceduralModelInfo[] Models);

		static ProceduralModelInfo ReadProceduralModel(ProceduralModelParameter p, int index) => new ProceduralModelInfo(
			index, p.Name.Value, p.Type.Value.ToString(),
			p.Type.Value == ProceduralModelType.Mesh
				? new ProceduralModelMeshInfo(ReadVec2(p.Mesh.AngleBeginEnd), [p.Mesh.Divisions.X.Value, p.Mesh.Divisions.Y.Value], p.Mesh.Rotate.Value)
				: null,
			p.Type.Value == ProceduralModelType.Ribbon
				? new ProceduralModelRibbonInfo(p.Ribbon.CrossSection.Value.ToString(), p.Ribbon.Rotate.Value, p.Ribbon.Vertices.Value,
					ReadVec2(p.Ribbon.RibbonScales), ReadVec2(p.Ribbon.RibbonAngles), ReadVec2(p.Ribbon.RibbonNoises), p.Ribbon.Count.Value)
				: null,
			new ProceduralModelShapeInfo(p.Shape.PrimitiveType.Value.ToString(), p.Shape.Radius.Value, p.Shape.Radius2.Value,
				p.Shape.Depth.Value, p.Shape.DepthMin.Value, p.Shape.DepthMax.Value,
				ReadVec2(p.Shape.Point1), ReadVec2(p.Shape.Point2), ReadVec2(p.Shape.Point3), ReadVec2(p.Shape.Point4),
				p.Shape.AxisType.Value.ToString()),
			new ProceduralModelNoiseInfo(
				ReadVec2(p.ShapeNoise.TiltNoiseFrequency), ReadVec2(p.ShapeNoise.TiltNoiseOffset), ReadVec2(p.ShapeNoise.TiltNoisePower),
				ReadVec3(p.ShapeNoise.WaveNoiseFrequency), ReadVec3(p.ShapeNoise.WaveNoiseOffset), ReadVec3(p.ShapeNoise.WaveNoisePower),
				ReadVec3(p.ShapeNoise.CurlNoiseFrequency), ReadVec3(p.ShapeNoise.CurlNoiseOffset), ReadVec3(p.ShapeNoise.CurlNoisePower)),
			new ProceduralModelColorsInfo(
				ReadColorBytes(p.VertexColor.ColorUpperLeft), ReadColorBytes(p.VertexColor.ColorUpperCenter), ReadColorBytes(p.VertexColor.ColorUpperRight),
				ReadColorBytes(p.VertexColor.ColorMiddleLeft), ReadColorBytes(p.VertexColor.ColorMiddleCenter), ReadColorBytes(p.VertexColor.ColorMiddleRight),
				ReadColorBytes(p.VertexColor.ColorLowerLeft), ReadColorBytes(p.VertexColor.ColorLowerCenter), ReadColorBytes(p.VertexColor.ColorLowerRight),
				ReadVec2(p.VertexColor.ColorCenterPosition), ReadVec2(p.VertexColor.ColorCenterArea)),
			ReadVec3(p.VertexColorNoise.NoiseFrequency), ReadVec3(p.VertexColorNoise.NoiseOffset), ReadVec3(p.VertexColorNoise.NoisePower),
			ReadVec2(p.UV.UVPosition), ReadVec2(p.UV.UVSize));

		static ProceduralModelList ReadProceduralModels() => new ProceduralModelList(
			Core.ProceduralModel.ProceduralModels.Values.Select((m, i) => ReadProceduralModel(m, i)).ToArray());

		[McpServerTool(Name = "get_procedural_models", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("List all effect-wide procedural 3D models (Mesh/Ribbon Sphere, Cone, Cylinder, Spline4) and their indices for Model renderer or Model spawn.")]
		public Task<ProceduralModelList> GetProceduralModels(CancellationToken cancellationToken)
		{
			return editor.InvokeAsync(ReadProceduralModels, cancellationToken);
		}

		[McpServerTool(Name = "set_procedural_model", OpenWorld = false, UseStructuredContent = true)]
		[Description("Add, update or delete a procedural 3D model in one undo step. Bind it to a node with set_renderer(renderer='Model', proceduralModelIndex=idx) or set_spawn(type='Model', proceduralModelIndex=idx).")]
		public Task<ProceduralModelList> SetProceduralModel(CancellationToken cancellationToken,
			[Description("Operation: add, update or delete.")] string action = "add",
			[Description("Zero-based index from get_procedural_models (required for update/delete).")] int? index = null,
			[Description("Model name.")] string name = null,
			[Description("Generation type: Mesh or Ribbon.")] string type = null,
			[Description("Mesh angle [beginDeg, endDeg] (type=Mesh).")] float[] angleBeginEnd = null,
			[Description("Mesh divisions [horizontal>=2, vertical>=2] (type=Mesh).")] int[] divisions = null,
			[Description("Twist/rotation degrees (Mesh or Ribbon).")] float? rotate = null,
			[Description("Ribbon cross-section (type=Ribbon): Plane, Cross or Point.")] string crossSection = null,
			[Description("Ribbon vertices >= 2 (type=Ribbon).")] int? vertices = null,
			[Description("Ribbon scales [start, end] (type=Ribbon).")] float[] ribbonScales = null,
			[Description("Ribbon angles [start, end] (type=Ribbon).")] float[] ribbonAngles = null,
			[Description("Ribbon noises [0..1, 0..1] (type=Ribbon).")] float[] ribbonNoises = null,
			[Description("Ribbon strand count >= 1 (type=Ribbon).")] int? ribbonCount = null,
			[Description("Primitive shape: Sphere, Cone, Cylinder or Spline4.")] string primitiveType = null,
			[Description("Shape radius (Sphere, Cone or Cylinder).")] float? radius = null,
			[Description("Cylinder second radius (Cylinder).")] float? radius2 = null,
			[Description("Shape depth/height (Cone or Cylinder).")] float? depth = null,
			[Description("Sphere depth min (Sphere).")] float? depthMin = null,
			[Description("Sphere depth max (Sphere).")] float? depthMax = null,
			[Description("Spline4 control point 1 [r, h].")] float[] point1 = null,
			[Description("Spline4 control point 2 [r, h].")] float[] point2 = null,
			[Description("Spline4 control point 3 [r, h].")] float[] point3 = null,
			[Description("Spline4 control point 4 [r, h].")] float[] point4 = null,
			[Description("Primitive axis: XAxis, YAxis or ZAxis.")] string axisType = null,
			[Description("Tilt noise frequency [u, v].")] float[] tiltNoiseFrequency = null,
			[Description("Tilt noise offset [u, v].")] float[] tiltNoiseOffset = null,
			[Description("Tilt noise power [u, v].")] float[] tiltNoisePower = null,
			[Description("Wave noise frequency [x, y, z].")] float[] waveNoiseFrequency = null,
			[Description("Wave noise offset [x, y, z].")] float[] waveNoiseOffset = null,
			[Description("Wave noise power [x, y, z].")] float[] waveNoisePower = null,
			[Description("Curl noise frequency [x, y, z].")] float[] curlNoiseFrequency = null,
			[Description("Curl noise offset [x, y, z].")] float[] curlNoiseOffset = null,
			[Description("Curl noise power [x, y, z].")] float[] curlNoisePower = null,
			[Description("Vertex color upper-left RGBA [r,g,b,a] 0-255.")] int[] colorUpperLeft = null,
			[Description("Vertex color upper-center RGBA [r,g,b,a] 0-255.")] int[] colorUpperCenter = null,
			[Description("Vertex color upper-right RGBA [r,g,b,a] 0-255.")] int[] colorUpperRight = null,
			[Description("Vertex color middle-left RGBA [r,g,b,a] 0-255.")] int[] colorMiddleLeft = null,
			[Description("Vertex color middle-center RGBA [r,g,b,a] 0-255.")] int[] colorMiddleCenter = null,
			[Description("Vertex color middle-right RGBA [r,g,b,a] 0-255.")] int[] colorMiddleRight = null,
			[Description("Vertex color lower-left RGBA [r,g,b,a] 0-255.")] int[] colorLowerLeft = null,
			[Description("Vertex color lower-center RGBA [r,g,b,a] 0-255.")] int[] colorLowerCenter = null,
			[Description("Vertex color lower-right RGBA [r,g,b,a] 0-255.")] int[] colorLowerRight = null,
			[Description("Vertex color center position [u, v] in [0, 1].")] float[] colorCenterPosition = null,
			[Description("Vertex color center area [u, v] in [0, 1].")] float[] colorCenterArea = null,
			[Description("UV position [u, v].")] float[] uvPosition = null,
			[Description("UV scale [u, v].")] float[] uvSize = null)
		{
			return editor.InvokeAsync(() =>
			{
				var act = (action ?? "add").ToLowerInvariant();
				if (act is not ("add" or "update" or "delete"))
					throw new McpException("action must be add, update or delete.");

				var collection = Core.ProceduralModel.ProceduralModels;
				if (act is "update" or "delete")
				{
					if (!index.HasValue || index < 0 || index >= collection.Values.Count)
						throw new McpException("Provide a valid procedural model index from get_procedural_models.");
				}
				if (divisions != null && (divisions.Length != 2 || divisions[0] < 2 || divisions[1] < 2 || divisions[0] > 256 || divisions[1] > 256))
					throw new McpException("divisions must be 2 integers in [2, 256].");
				if (vertices.HasValue && (vertices < 2 || vertices > 512))
					throw new McpException("vertices must be in [2, 512].");
				if (ribbonCount.HasValue && (ribbonCount < 1 || ribbonCount > 128))
					throw new McpException("ribbonCount must be in [1, 128].");
				static void CheckFin(float? v, string label)
				{
					if (v.HasValue && !float.IsFinite(v.Value)) throw new McpException($"{label} must be finite.");
				}
				CheckFin(rotate, "rotate");
				CheckFin(radius, "radius");
				CheckFin(radius2, "radius2");
				CheckFin(depth, "depth");
				CheckFin(depthMin, "depthMin");
				CheckFin(depthMax, "depthMax");

				Edit(() =>
				{
					if (act == "delete")
					{
						collection.Delete(collection.Values[index.Value]);
						return;
					}

					ProceduralModelParameter p;
					if (act == "add")
					{
						p = new ProceduralModelParameter();
						if (!collection.Add(p)) throw new McpException("Could not add procedural model.");
					}
					else
					{
						p = collection.Values[index.Value];
					}

					if (name != null)
					{
						ValidateName(name);
						p.Name.Value = name;
					}
					var genType = type == null ? p.Type.Value : Option<ProceduralModelType>(type);
					p.Type.Value = genType;

					if (genType == ProceduralModelType.Mesh)
					{
						if (angleBeginEnd != null) ApplyVec2(p.Mesh.AngleBeginEnd, angleBeginEnd, "angleBeginEnd");
						if (divisions != null) { p.Mesh.Divisions.X.Value = divisions[0]; p.Mesh.Divisions.Y.Value = divisions[1]; }
						if (rotate.HasValue) p.Mesh.Rotate.Value = rotate.Value;
					}
					else
					{
						if (crossSection != null) p.Ribbon.CrossSection.Value = Option<ProceduralModelCrossSectionType>(crossSection);
						if (rotate.HasValue) p.Ribbon.Rotate.Value = rotate.Value;
						if (vertices.HasValue) p.Ribbon.Vertices.Value = vertices.Value;
						if (ribbonScales != null) ApplyVec2(p.Ribbon.RibbonScales, ribbonScales, "ribbonScales");
						if (ribbonAngles != null) ApplyVec2(p.Ribbon.RibbonAngles, ribbonAngles, "ribbonAngles");
						if (ribbonNoises != null)
						{
							var rn = CheckVec(ribbonNoises, 2, "ribbonNoises");
							if (rn[0] < 0 || rn[0] > 1 || rn[1] < 0 || rn[1] > 1) throw new McpException("ribbonNoises values must be in [0,1].");
							p.Ribbon.RibbonNoises.X.Value = rn[0]; p.Ribbon.RibbonNoises.Y.Value = rn[1];
						}
						if (ribbonCount.HasValue) p.Ribbon.Count.Value = ribbonCount.Value;
					}

					if (primitiveType != null) p.Shape.PrimitiveType.Value = Option<ProceduralModelPrimitiveType>(primitiveType);
					if (radius.HasValue) p.Shape.Radius.Value = radius.Value;
					if (radius2.HasValue) p.Shape.Radius2.Value = radius2.Value;
					if (depth.HasValue) p.Shape.Depth.Value = depth.Value;
					if (depthMin.HasValue) p.Shape.DepthMin.Value = depthMin.Value;
					if (depthMax.HasValue) p.Shape.DepthMax.Value = depthMax.Value;
					if (point1 != null) ApplyVec2(p.Shape.Point1, point1, "point1");
					if (point2 != null) ApplyVec2(p.Shape.Point2, point2, "point2");
					if (point3 != null) ApplyVec2(p.Shape.Point3, point3, "point3");
					if (point4 != null) ApplyVec2(p.Shape.Point4, point4, "point4");
					if (axisType != null) p.Shape.AxisType.Value = Option<AxisType>(axisType);

					if (tiltNoiseFrequency != null) ApplyVec2(p.ShapeNoise.TiltNoiseFrequency, tiltNoiseFrequency, "tiltNoiseFrequency");
					if (tiltNoiseOffset != null) ApplyVec2(p.ShapeNoise.TiltNoiseOffset, tiltNoiseOffset, "tiltNoiseOffset");
					if (tiltNoisePower != null) ApplyVec2(p.ShapeNoise.TiltNoisePower, tiltNoisePower, "tiltNoisePower");
					if (waveNoiseFrequency != null) ApplyVec3(p.ShapeNoise.WaveNoiseFrequency, waveNoiseFrequency, "waveNoiseFrequency");
					if (waveNoiseOffset != null) ApplyVec3(p.ShapeNoise.WaveNoiseOffset, waveNoiseOffset, "waveNoiseOffset");
					if (waveNoisePower != null) ApplyVec3(p.ShapeNoise.WaveNoisePower, waveNoisePower, "waveNoisePower");
					if (curlNoiseFrequency != null) ApplyVec3(p.ShapeNoise.CurlNoiseFrequency, curlNoiseFrequency, "curlNoiseFrequency");
					if (curlNoiseOffset != null) ApplyVec3(p.ShapeNoise.CurlNoiseOffset, curlNoiseOffset, "curlNoiseOffset");
					if (curlNoisePower != null) ApplyVec3(p.ShapeNoise.CurlNoisePower, curlNoisePower, "curlNoisePower");

					if (colorUpperLeft != null) ApplyColorBytes(p.VertexColor.ColorUpperLeft, colorUpperLeft, "colorUpperLeft");
					if (colorUpperCenter != null) ApplyColorBytes(p.VertexColor.ColorUpperCenter, colorUpperCenter, "colorUpperCenter");
					if (colorUpperRight != null) ApplyColorBytes(p.VertexColor.ColorUpperRight, colorUpperRight, "colorUpperRight");
					if (colorMiddleLeft != null) ApplyColorBytes(p.VertexColor.ColorMiddleLeft, colorMiddleLeft, "colorMiddleLeft");
					if (colorMiddleCenter != null) ApplyColorBytes(p.VertexColor.ColorMiddleCenter, colorMiddleCenter, "colorMiddleCenter");
					if (colorMiddleRight != null) ApplyColorBytes(p.VertexColor.ColorMiddleRight, colorMiddleRight, "colorMiddleRight");
					if (colorLowerLeft != null) ApplyColorBytes(p.VertexColor.ColorLowerLeft, colorLowerLeft, "colorLowerLeft");
					if (colorLowerCenter != null) ApplyColorBytes(p.VertexColor.ColorLowerCenter, colorLowerCenter, "colorLowerCenter");
					if (colorLowerRight != null) ApplyColorBytes(p.VertexColor.ColorLowerRight, colorLowerRight, "colorLowerRight");
					if (colorCenterPosition != null) ApplyVec2(p.VertexColor.ColorCenterPosition, colorCenterPosition, "colorCenterPosition");
					if (colorCenterArea != null) ApplyVec2(p.VertexColor.ColorCenterArea, colorCenterArea, "colorCenterArea");

					if (uvPosition != null) ApplyVec2(p.UV.UVPosition, uvPosition, "uvPosition");
					if (uvSize != null) ApplyVec2(p.UV.UVSize, uvSize, "uvSize");
				});

				return ReadProceduralModels();
			}, cancellationToken);
		}
	}
}
