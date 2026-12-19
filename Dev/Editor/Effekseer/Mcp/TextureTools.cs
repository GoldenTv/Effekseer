using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		[DllImport("Viewer", CallingConvention = CallingConvention.Cdecl)]
		static extern IntPtr McpPng(byte[] input, int length, ref int width, ref int height, out int size, int encode);

		static byte[] ConvertPng(byte[] input, ref int w, ref int h, bool encode)
		{
			var p = McpPng(input, input.Length, ref w, ref h, out int size, encode ? 1 : 0);
			if (p == IntPtr.Zero || size <= 0) throw new McpException("Cannot process PNG. Maximum dimensions are 4096 x 4096.");
			var bytes = new byte[size];
			Marshal.Copy(p, bytes, 0, size);
			return bytes;
		}

		static CallToolResult PngResult(byte[] bytes) => new() { Content = [ImageContentBlock.FromBytes(bytes, "image/png")] };

		record Pixels(int Width, int Height, byte[] Data)
		{
			public byte[] Png()
			{
				int w = Width, h = Height;
				return ConvertPng(Data, ref w, ref h, true);
			}
		}

		static Pixels ReadPng(string path)
		{
			var file = new FileInfo(path);
			if (!file.Exists || file.Length is <= 0 or > 83886080) throw new McpException("Expected a local PNG up to 80 MiB.");
			return DecodePng(File.ReadAllBytes(path));
		}

		static Pixels DecodePng(byte[] bytes)
		{
			int w = 0, h = 0;
			var pixels = ConvertPng(bytes, ref w, ref h, false);
			return new Pixels(w, h, pixels);
		}

		public sealed record TextureOutput(string Path, long Bytes, int Width, int Height, int Frames, int Columns, int Rows);

		static TextureOutput SaveTexture(string path, bool overwrite, Pixels image, int frames = 1, int columns = 1)
		{
			var file = WriteFiles(path, overwrite, tmp => File.WriteAllBytes(tmp, image.Png()));
			return new(file.Path, file.Bytes, image.Width, image.Height, frames, columns, (frames + columns - 1) / columns);
		}

		static void CheckSize(int width, int height)
		{
			if (width is < 1 or > 4096 || height is < 1 or > 4096)
				throw new McpException("Use PNG dimensions in [1,4096].");
		}

		static byte Byte(float x) => (byte)Math.Clamp((int)MathF.Round(x), 0, 255);
		static float Smooth(float x) => x * x * (3 - 2 * x);

		// Wrap lattice coordinates at each octave so the image repeats in both axes.
		static float Noise(float u, float v, int cells, int seed, bool cellular)
		{
			float x = u * cells, y = v * cells;
			int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
			float Hash(int dx, int dy, int salt = 0)
			{
				uint a = (uint)((ix + dx + cells) % cells), b = (uint)((iy + dy + cells) % cells);
				uint h = unchecked(a * 0x9e3779b9u ^ b * 0x85ebca6bu ^ (uint)(seed + salt));
				h ^= h >> 16;
				h = unchecked(h * 0x7feb352du);
				h ^= h >> 15;
				h = unchecked(h * 0x846ca68bu);
				return (h ^ h >> 16) / (float)uint.MaxValue;
			}
			if (cellular)
			{
				float d = 1;
				for (int j = -1; j <= 1; j++)
					for (int i = -1; i <= 1; i++)
					{
						float dx = ix + i + Hash(i, j) - x, dy = iy + j + Hash(i, j, 71) - y;
						d = MathF.Min(d, dx * dx + dy * dy);
					}
				return MathF.Sqrt(d);
			}
			float a = Smooth(x - ix), b = Smooth(y - iy);
			return (1 - b) * ((1 - a) * Hash(0, 0) + a * Hash(1, 0)) + b * ((1 - a) * Hash(0, 1) + a * Hash(1, 1));
		}

		static Pixels Pattern(string kind, int w, int h, int[] rgba, float radius, float thickness, float rotation, float power)
		{
			CheckSize(w, h);
			rgba ??= [255, 255, 255, 255];
			if (rgba.Length != 4 || rgba.Any(c => c is < 0 or > 255) || !(radius > 0 && radius <= 2)
				|| !(thickness > 0 && thickness <= 2) || !(power > 0 && power <= 32) || !float.IsFinite(rotation))
				throw new McpException("Use RGBA bytes, radius/thickness in (0,2], power in (0,32] and finite degrees.");
			var data = new byte[w * h * 4];
			var (sin, cos) = MathF.SinCos(rotation * (MathF.PI / 180));
			for (int j = 0; j < h; j++)
				for (int i = 0; i < w; i++)
				{
					float u = (2 * i + 1f) / w - 1, v = (2 * j + 1f) / h - 1;
					float x = cos * u + sin * v, y = cos * v - sin * u;
					float d = MathF.Sqrt(x * x + y * y);
					float mask = kind switch
					{
						"solid" => 1,
						"glow" => 1 - d / radius,
						"disc" => (radius - d) / thickness,
						"ring" => 1 - MathF.Abs(d - radius) / thickness,
						"slash" => (1 - MathF.Abs(d - radius) / thickness) * Math.Clamp(-y / radius, 0, 1),
						"spark" => 1 - MathF.Abs(x) / radius - MathF.Abs(y) / thickness,
						"star" => 1 - d / radius - MathF.Abs(x * y) / (thickness * thickness),
						"gradient" => 0.5f + x * 0.5f,
						_ => throw new McpException("Use solid, glow, disc, ring, slash, spark, star or gradient.")
					};
					int k = 4 * (j * w + i);
					for (int c = 0; c < 3; c++) data[k + c] = (byte)rgba[c];
					data[k + 3] = Byte(rgba[3] * MathF.Pow(Math.Clamp(mask, 0, 1), power));
				}
			return new(w, h, data);
		}

		[McpServerTool(Name = "generate_texture", Destructive = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Generate a straight-alpha RGBA PNG. kind: solid, glow, disc, ring, slash, spark, star or gradient. " +
			"Radius and thickness are fractions of half the image, rotation in degrees, power controls alpha falloff.")]
		public async Task<TextureOutput> GenerateTexture(string path, CancellationToken cancellationToken, string kind = "glow",
			int width = 256, int height = 256, int[] rgba = null, float radius = 0.8f, float thickness = 0.12f,
			float rotation = 0, float power = 1.5f, bool overwrite = false)
		{
			var dest = await editor.InvokeAsync(() => ResolvePath(path, ".png"), cancellationToken);
			return SaveTexture(dest, overwrite, Pattern(kind, width, height, rgba, radius, thickness, rotation, power));
		}

		[McpServerTool(Name = "generate_noise", Destructive = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Create tileable seeded grayscale noise PNG. kind: value, ridged or cellular. Use alpha=true for a white alpha mask.")]
		public async Task<TextureOutput> GenerateNoise(string path, CancellationToken cancellationToken, int width = 256, int height = 256,
			string kind = "value", int seed = 42, int cells = 6, int octaves = 4, float persistence = 0.5f, bool alpha = false, bool overwrite = false)
		{
			var dest = await editor.InvokeAsync(() => ResolvePath(path, ".png"), cancellationToken);
			CheckSize(width, height);
			if (kind is not ("value" or "ridged" or "cellular") || cells is < 1 or > 256 || octaves is < 1 or > 8
				|| !(persistence >= 0 && persistence <= 1)) throw new McpException("Use value/ridged/cellular, cells 1-256, octaves 1-8, persistence 0-1.");
			var data = new byte[width * height * 4];
			for (int y = 0; y < height; y++)
			{
				cancellationToken.ThrowIfCancellationRequested();
				for (int x = 0; x < width; x++)
				{
					float sum = 0, weight = 1, total = 0;
					for (int k = 0; k < octaves; k++)
					{
						float n = Noise((x + 0.5f) / width, (y + 0.5f) / height, cells << k, seed + k, kind == "cellular");
						sum += weight * (kind == "ridged" ? 1 - MathF.Abs(2 * n - 1) : n);
						total += weight;
						weight *= persistence;
					}
					var b = Byte(255 * sum / total);
					int p = (y * width + x) * 4;
					data[p] = data[p + 1] = data[p + 2] = alpha ? (byte)255 : b;
					data[p + 3] = alpha ? b : (byte)255;
				}
			}
			return SaveTexture(dest, overwrite, new(width, height, data));
		}

		[McpServerTool(Name = "generate_flipbook", Destructive = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Pack equal-sized PNG sources in order, or animate a generate_texture kind from startRadius to endRadius and rotate by degrees. Row-major PNG, unused cells transparent.")]
		public async Task<TextureOutput> GenerateFlipbook(string path, CancellationToken cancellationToken,
			string[] sources = null, int? columns = null, int frames = 16, int frameSize = 128, string kind = "ring",
			int[] rgba = null, float startRadius = 0.08f, float endRadius = 0.92f, float thickness = 0.075f,
			float degrees = 0, bool fadeOut = true, bool overwrite = false)
		{
			frames = sources?.Length ?? frames;
			int cols = columns ?? Math.Min(4, frames);
			if (frames is < 1 or > 256 || cols < 1 || cols > frames)
				throw new McpException("Use 1-256 frames and 1 to frame count columns.");
			var dest = await editor.InvokeAsync(() =>
			{
				if (sources != null) sources = sources.Select(s => ResolvePath(s, ".png")).ToArray();
				return ResolvePath(path, ".png");
			}, cancellationToken);
			CheckSize(frameSize, frameSize);
			Pixels sheet = null;
			for (int i = 0; i < frames; i++)
			{
				cancellationToken.ThrowIfCancellationRequested();
				float t = i / (float)Math.Max(frames - 1, 1);
				var frame = sources != null ? ReadPng(sources[i]) : Pattern(kind, frameSize, frameSize, rgba,
					startRadius + (endRadius - startRadius) * t, thickness, degrees * t, 1);
				int w = frame.Width * cols, h = frame.Height * ((frames + cols - 1) / cols);
				CheckSize(w, h);
				sheet ??= new(w, h, new byte[w * h * 4]);
				if (sheet.Width != w || sheet.Height != h) throw new McpException("All frames must have equal dimensions.");
				if (sources == null && fadeOut)
					for (int j = 3; j < frame.Data.Length; j += 4) frame.Data[j] = Byte(frame.Data[j] * (1 - t * t));
				for (int row = 0; row < frame.Height; row++)
					Buffer.BlockCopy(frame.Data, row * frame.Width * 4, sheet.Data,
						((i / cols * frame.Height + row) * w + i % cols * frame.Width) * 4, frame.Width * 4);
			}
			return SaveTexture(dest, overwrite, sheet, frames, cols);
		}

		public sealed record TextureLayer(string Path, string Mode = "over", float Opacity = 1);

		[McpServerTool(Name = "compose_textures", Destructive = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Combine 1-32 equal-size PNG layers bottom first. Modes: over, add, multiply, screen, mask (red times alpha). Layer opacity 0-1.")]
		public async Task<TextureOutput> ComposeTextures(string path, TextureLayer[] layers, CancellationToken cancellationToken, bool overwrite = false)
		{
			if (layers == null || layers.Length is < 1 or > 32 || layers.Any(l => l == null || !(l.Opacity >= 0 && l.Opacity <= 1)
				|| l.Mode is not ("over" or "add" or "multiply" or "screen" or "mask"))) throw new McpException("Invalid layers, mode or opacity.");
			var dest = await editor.InvokeAsync(() =>
			{
				layers = layers.Select(l => l with { Path = ResolvePath(l.Path, ".png") }).ToArray();
				return ResolvePath(path, ".png");
			}, cancellationToken);
			Pixels canvas = null;
			foreach (var layer in layers)
			{
				cancellationToken.ThrowIfCancellationRequested();
				var src = ReadPng(layer.Path);
				canvas ??= new(src.Width, src.Height, new byte[src.Data.Length]);
				if (src.Width != canvas.Width || src.Height != canvas.Height) throw new McpException("Layer sizes must match.");
				var dst = canvas.Data;
				for (int i = 0; i < dst.Length; i += 4)
				{
					float a = layer.Opacity * src.Data[i + 3] / 255, b = dst[i + 3] / 255f;
					if (layer.Mode == "mask")
					{
						dst[i + 3] = Byte(dst[i + 3] * (1 - layer.Opacity + a * src.Data[i] / 255));
						continue;
					}
					float alpha = a + b * (1 - a);
					if (alpha == 0) continue;
					for (int j = i; j < i + 3; j++)
					{
						float s = src.Data[j], d = dst[j];
						float mixed = layer.Mode switch
						{
							"add" => MathF.Min(255, s + d),
							"multiply" => s * d / 255,
							"screen" => s + d - s * d / 255,
							_ => s
						};
						dst[j] = Byte((a * ((1 - b) * s + b * mixed) + b * (1 - a) * d) / alpha);
					}
					dst[i + 3] = Byte(255 * alpha);
				}
			}
			return SaveTexture(dest, overwrite, canvas);
		}

		[McpServerTool(Name = "preview_texture", ReadOnly = true, OpenWorld = false)]
		[Description("Return a PNG as an MCP image. channel: rgba, r, g, b or a. Single channels display as opaque grayscale.")]
		public async Task<CallToolResult> PreviewTexture(string path, CancellationToken cancellationToken, string channel = "rgba")
		{
			var file = await editor.InvokeAsync(() => ResolvePath(path, ".png"), cancellationToken);
			var image = ReadPng(file);
			if (channel != "rgba")
			{
				var c = channel switch { "r" => 0, "g" => 1, "b" => 2, "a" => 3, _ => throw new McpException("Use rgba, r, g, b or a.") };
				var data = image.Data;
				for (int i = 0; i < data.Length; i += 4)
				{
					data[i] = data[i + 1] = data[i + 2] = data[i + c];
					data[i + 3] = 255;
				}
			}
			return PngResult(image.Png());
		}
	}
}
