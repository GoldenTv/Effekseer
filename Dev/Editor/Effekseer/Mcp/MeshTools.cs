using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Vec2 = System.Numerics.Vector2;
using Vec3 = System.Numerics.Vector3;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		public sealed record MeshResult(string Path, long Bytes, string Kind, int Frames, int VerticesPerFrame, int TrianglesPerFrame);
		sealed record Geometry(Vec3[] Positions, int[][] Faces, Vec2[] UVs, int[][] Colors = null);

		[McpServerTool(Name = "generate_mesh", Destructive = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Write an .efkmodel with normals, tangents, UVs and vertex colors. kind: slash (XY), vortex (+Y helix), crystal (+Y, faceted) or custom. " +
			"Pass the returned path as rendererSettings.modelPath on a Model node. Does not edit nodes. Use Double culling for ribbons.")]
		public Task<MeshResult> GenerateMesh(string path, string kind, CancellationToken cancellationToken,
			[Description("Radius of the shape in effect units.")] float radius = 1,
			[Description("Width of slash or vortex band, less than radius.")] float width = 0.25f,
			[Description("Height of vortex or crystal.")] float height = 2,
			[Description("Slash sweep in (0,360] degrees.")] float arcDegrees = 160,
			[Description("Vortex revolutions in (0,16].")] float turns = 2,
			[Description("3-1024. Defaults to 6 crystal sides or 64 ribbon segments.")] int? segments = null,
			[Description("Custom mesh XYZ positions, one triple per vertex.")] float[][] vertices = null,
			[Description("Custom mesh zero-based triangle index triples.")] int[][] triangles = null,
			[Description("Custom UV pairs, one per vertex.")] float[][] uvs = null,
			[Description("Custom RGBA byte quadruples, one per vertex.")] int[][] colors = null,
			[Description("Optional additional frames of custom XYZ positions. Each must match the first frame's topology.")] float[][][] additionalFrames = null,
			bool overwrite = false)
		{
			return editor.InvokeAsync(() =>
			{
				string destination = ResolvePath(path, ".efkmodel");
				var shape = kind?.ToLowerInvariant();
				int n = segments ?? (shape == "crystal" ? 6 : 64);
				Geometry mesh;
				int frames = 1;
				if (shape == "custom")
				{
					if (vertices == null || vertices.Length is < 3 or > 65535 || triangles == null || triangles.Length is < 1 or > 131072)
						throw new McpException("Provide 3-65535 vertices and 1-131072 triangles.");
					frames += additionalFrames?.Length ?? 0;
					if (frames > 256 || (long)frames * (vertices.Length + triangles.Length) > 1000000)
						throw new McpException("Limit the model to 256 frames and 1000000 total vertices plus triangles.");
					if (triangles.Any(t => t?.Length != 3 || t.Any(i => i < 0 || i >= vertices.Length)))
						throw new McpException("Each triangle needs three zero-based vertex indices.");
					if (uvs != null && (uvs.Length != vertices.Length || uvs.Any(v => !Coordinates(v, 2))))
						throw new McpException("Provide one finite UV pair per vertex.");
					if (colors != null && (colors.Length != vertices.Length || colors.Any(v => v?.Length != 4 || v.Any(x => x < 0 || x > 255))))
						throw new McpException("Provide one RGBA array per vertex with four bytes in [0,255].");
					mesh = new(ReadPositions(vertices, vertices.Length), triangles,
						uvs?.Select(v => new Vec2(v[0], v[1])).ToArray() ?? new Vec2[vertices.Length], colors);
				}
				else
				{
					if (shape is not ("slash" or "vortex" or "crystal")) throw new McpException("Use slash, vortex, crystal or custom.");
					if (vertices != null || triangles != null || uvs != null || colors != null || additionalFrames != null)
						throw new McpException("Explicit geometry requires kind=custom.");
					if (n is < 3 or > 1024 || !(radius > 0 && radius <= 100000 && height > 0 && height <= 100000)
						|| (shape != "crystal" && !(width > 0 && width < radius)) || !(arcDegrees > 0 && arcDegrees <= 360 && turns > 0 && turns <= 16))
						throw new McpException("Check segments, positive dimensions, width < radius, sweep (0,360] and turns (0,16].");
					mesh = MakeShape(shape, n, radius, width, height, arcDegrees, turns);
				}
				var file = WriteFiles(destination, overwrite, temp =>
				{
					using var writer = new BinaryWriter(File.Create(temp));
					// Version 5: scale, legacy model count, animation frames, then geometry per frame.
					writer.Write(5);
					writer.Write(1f);
					writer.Write(1);
					writer.Write(frames);
					WriteGeometry(writer, mesh);
					foreach (var frame in additionalFrames ?? [])
					{
						cancellationToken.ThrowIfCancellationRequested();
						WriteGeometry(writer, mesh with { Positions = ReadPositions(frame, mesh.Positions.Length) });
					}
					cancellationToken.ThrowIfCancellationRequested();
				});
				return new MeshResult(file.Path, file.Bytes, shape, frames, mesh.Positions.Length, mesh.Faces.Length);
			}, cancellationToken, timeoutSeconds: 30);
		}

		static bool Coordinates(float[] v, int size) => v?.Length == size && v.All(x => MathF.Abs(x) <= 1000000);

		static Vec3[] ReadPositions(float[][] values, int count)
		{
			if (values?.Length != count || values.Any(v => !Coordinates(v, 3)))
				throw new McpException("Each frame needs the same number of finite XYZ triples (absolute coordinates <= 1000000).");
			return values.Select(v => new Vec3(v[0], v[1], v[2])).ToArray();
		}

		static Geometry MakeShape(string kind, int n, float radius, float width, float height, float arcDegrees, float turns)
		{
			var positions = new List<Vec3>();
			var faces = new List<int[]>();
			var uvs = new List<Vec2>();
			void Point(Vec3 position, float u, float v) { positions.Add(position); uvs.Add(new(u, v)); }
			if (kind == "crystal")
			{
				Vec3 Rim(int i)
				{
					float theta = MathF.Tau * (i % n) / n;
					return new(radius * MathF.Cos(theta), 0, radius * MathF.Sin(theta));
				}
				// Separate adjacent facets so lighting preserves the sharp ridges.
				for (int i = 0; i < n; i++)
				{
					int k = positions.Count;
					var a = Rim(i);
					var b = Rim(i + 1);
					var y = Vec3.UnitY * height;
					Point(a, 0, 1); Point(a + y * .68f, 0, .32f); Point(b + y * .68f, 1, .32f); Point(b, 1, 1);
					faces.Add([k, k + 1, k + 2]); faces.Add([k, k + 2, k + 3]);
					Point(a + y * .68f, 0, .32f); Point(y, .5f, 0); Point(b + y * .68f, 1, .32f);
					faces.Add([k + 4, k + 5, k + 6]);
					Point(a, 0, 1); Point(b, 1, 1); Point(Vec3.Zero, .5f, 0);
					faces.Add([k + 7, k + 8, k + 9]);
				}
			}
			else
			{
				for (int i = 0; i <= n; i++)
				{
					float u = i / (float)n;
					bool slash = kind == "slash";
					float angle = slash ? (u - .5f) * arcDegrees * MathF.PI / 180 : u * turns * MathF.Tau;
					float x = MathF.Cos(angle), z = MathF.Sin(angle);
					var dir = slash ? new Vec3(x, z, 0) : new Vec3(x, 0, z);
					var center = slash ? Vec3.Zero : Vec3.UnitY * (height * u);
					float w = slash ? width * (.015f + .985f * MathF.Sin(MathF.PI * u)) : width;
					Point(center + dir * (radius - w), u, 1);
					Point(center + dir * radius, u, 0);
					if (i == 0) continue;
					int k = 2 * i;
					faces.Add([k - 2, k - 1, k + 1]); faces.Add([k - 2, k + 1, k]);
				}
			}
			return new(positions.ToArray(), faces.ToArray(), uvs.ToArray());
		}

		static void WriteGeometry(BinaryWriter writer, Geometry mesh)
		{
			var (p, faces, uv, colors) = mesh;
			var normals = new Vec3[p.Length];
			var tangents = new Vec3[p.Length];
			var binormals = new Vec3[p.Length];
			foreach (var f in faces)
			{
				int a = f[0], b = f[1], c = f[2];
				var e = p[b] - p[a];
				var g = p[c] - p[a];
				var normal = Vec3.Cross(e, g);
				if (normal.LengthSquared() <= 1e-24f) throw new McpException("Degenerate triangle. Check positions and indices.");
				var s = uv[b] - uv[a];
				var t = uv[c] - uv[a];
				float determinant = s.X * t.Y - s.Y * t.X;
				float sign = MathF.Sign(determinant);
				foreach (int i in f)
				{
					normals[i] += normal;
					tangents[i] += sign * (e * t.Y - g * s.Y);
					binormals[i] += sign * (g * s.X - e * t.X);
				}
			}
			void Vector(Vec3 v) { writer.Write(v.X); writer.Write(v.Y); writer.Write(v.Z); }
			writer.Write(p.Length);
			for (int i = 0; i < p.Length; i++)
			{
				if (normals[i].LengthSquared() <= 1e-24f) throw new McpException($"Vertex {i} is unused or has cancelling face normals.");
				var n = Vec3.Normalize(normals[i]);
				var t = tangents[i] - n * Vec3.Dot(n, tangents[i]);
				if (t.LengthSquared() <= 1e-20f) t = Vec3.Cross(MathF.Abs(n.Y) < .95f ? Vec3.UnitY : Vec3.UnitX, n);
				t = Vec3.Normalize(t);
				var b = Vec3.Cross(n, t);
				if (Vec3.Dot(b, binormals[i]) < 0) b = -b;
				Vector(p[i]); Vector(n); Vector(b); Vector(t);
				writer.Write(uv[i].X); writer.Write(uv[i].Y);
				if (colors == null) writer.Write(uint.MaxValue);
				else foreach (int value in colors[i]) writer.Write((byte)value);
			}
			writer.Write(faces.Length);
			foreach (var f in faces) foreach (int index in f) writer.Write(index);
		}
	}
}
