using System;
using System.ComponentModel;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Effekseer.Mcp
{
	internal sealed partial class EditorTools
	{
		static int ChannelIndex(string channel) => channel switch
		{
			"r" => 0, "g" => 1, "b" => 2, "a" => 3, "luma" => 4,
			_ => throw new McpException("Use a channel of r, g, b, a or luma.")
		};

		static float ChannelValue(byte[] pixels, int i, int channel) => channel == 4
			? 0.2126f * pixels[i] + 0.7152f * pixels[i + 1] + 0.0722f * pixels[i + 2] : pixels[i + channel];

		public sealed record TextureChannel(string Path, string Channel = "r", bool Invert = false);

		[McpServerTool(Name = "pack_texture_channels", Destructive = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Pack independent r, g, b, a or luma channels from equal-sized PNGs into one RGBA PNG. Each output accepts {path,channel,invert}. Unspecified RGB channels default to 0 and alpha to 255.")]
		public async Task<TextureOutput> PackTextureChannels(string path, CancellationToken cancellationToken, TextureChannel red = null,
			TextureChannel green = null, TextureChannel blue = null, TextureChannel alpha = null, bool overwrite = false)
		{
			TextureChannel[] inputs = [red, green, blue, alpha];
			var dest = await editor.InvokeAsync(() =>
			{
				for (int c = 0; c < 4; c++)
					if (inputs[c] is { } input) inputs[c] = input with { Path = ResolvePath(input.Path, ".png") };
				return ResolvePath(path, ".png");
			}, cancellationToken);
			Pixels output = null;
			foreach (var group in inputs.Select((input, c) => (input, c)).Where(p => p.input != null).GroupBy(p => p.input.Path))
			{
				var source = ReadPng(group.Key);
				if (output == null)
				{
					output = new(source.Width, source.Height, new byte[source.Data.Length]);
					for (int i = 3; i < output.Data.Length; i += 4) output.Data[i] = 255;
				}
				if (source.Width != output.Width || source.Height != output.Height) throw new McpException("Channel sizes must match.");
				foreach (var (input, c) in group)
				{
					cancellationToken.ThrowIfCancellationRequested();
					int index = ChannelIndex(input.Channel);
					for (int i = 0; i < output.Data.Length; i += 4)
					{
						var value = ChannelValue(source.Data, i, index);
						output.Data[i + c] = Byte(input.Invert ? 255 - value : value);
					}
				}
			}
			return SaveTexture(dest, overwrite, output ?? throw new McpException("Provide at least one source channel."));
		}

		static Vector4[] Ramp(GradientSpec gradient)
		{
			var state = BuildGradientState(gradient);
			var colors = state.ColorMarkers;
			var alphas = state.AlphaMarkers;
			var palette = new Vector4[256];
			static float Mix(float t, float a, float b) => b <= a ? 0 : Math.Clamp((t - a) / (b - a), 0, 1);
			int c = 0, a = 0;
			for (int i = 0; i < palette.Length; i++)
			{
				float t = i / 255f;
				while (c + 1 < colors.Length && t >= colors[c + 1].Position) c++;
				while (a + 1 < alphas.Length && t >= alphas[a + 1].Position) a++;
				var start = colors[c];
				var end = colors[Math.Min(c + 1, colors.Length - 1)];
				var first = alphas[a];
				var last = alphas[Math.Min(a + 1, alphas.Length - 1)];
				var rgb = Vector3.Lerp(new Vector3(start.ColorR, start.ColorG, start.ColorB) * start.Intensity,
					new Vector3(end.ColorR, end.ColorG, end.ColorB) * end.Intensity, Mix(t, start.Position, end.Position));
				var alpha = first.Alpha + (last.Alpha - first.Alpha) * Mix(t, first.Position, last.Position);
				palette[i] = new Vector4(Vector3.Min(Vector3.One, rgb), alpha) * 255;
			}
			return palette;
		}

		[McpServerTool(Name = "process_texture", Destructive = true, OpenWorld = false, UseStructuredContent = true)]
		[Description("Process a PNG. normal or flow converts a height channel to a tangent-space normal or curl vector. ramp maps a channel through gradient colorMarkers and alphaMarkers. warp samples with an RG displacement map (128 neutral, strength in pixels). wrap controls tile boundaries. flipY reverses the green vector component.")]
		public async Task<TextureOutput> ProcessTexture(string path, string source, string operation, CancellationToken cancellationToken,
			string channel = "luma", float strength = 4, bool wrap = true, bool flipY = false, GradientSpec gradient = null,
			string displacement = null, bool overwrite = false)
		{
			if (operation is not ("normal" or "flow" or "ramp" or "warp") || !(strength >= 0 && strength <= 4096)
				|| (operation == "warp") != (displacement != null) || (operation == "ramp") != (gradient != null))
				throw new McpException("Choose normal, flow, ramp with gradient, or warp with displacement. Use strength in [0,4096].");
			var dest = await editor.InvokeAsync(() =>
			{
				source = ResolvePath(source, ".png");
				if (displacement != null) displacement = ResolvePath(displacement, ".png");
				return ResolvePath(path, ".png");
			}, cancellationToken);
			var image = ReadPng(source);
			var (w, h, src) = image;
			var map = displacement == null ? null : ReadPng(displacement);
			if (map != null && (map.Width != w || map.Height != h)) throw new McpException("Displacement and source sizes must match.");
			var palette = gradient == null ? null : Ramp(gradient);
			var dst = new byte[src.Length];
			int component = ChannelIndex(channel);
			int Coord(int i, int length) => wrap ? (i % length + length) % length : Math.Clamp(i, 0, length - 1);
			int Pixel(int x, int y) => 4 * (Coord(y, h) * w + Coord(x, w));
			float Height(int x, int y) => ChannelValue(src, Pixel(x, y), component) / 255;
			// Filter straight-alpha input in premultiplied space to avoid fringes at cutouts.
			Vector4 Read(int x, int y)
			{
				int p = Pixel(x, y);
				float a = src[p + 3] / 255f;
				return new Vector4(src[p] * a, src[p + 1] * a, src[p + 2] * a, a);
			}
			for (int y = 0; y < h; y++)
			{
				cancellationToken.ThrowIfCancellationRequested();
				for (int x = 0; x < w; x++)
				{
					int p = 4 * (y * w + x);
					Vector4 color;
					if (map != null)
					{
						float u = x + Math.Max(-1, (map.Data[p] - 128) / 127f) * strength;
						float v = y + Math.Max(-1, (map.Data[p + 1] - 128) / 127f) * strength * (flipY ? -1 : 1);
						int l = (int)MathF.Floor(u), t = (int)MathF.Floor(v);
						var sample = Vector4.Lerp(Vector4.Lerp(Read(l, t), Read(l + 1, t), u - l),
							Vector4.Lerp(Read(l, t + 1), Read(l + 1, t + 1), u - l), v - t);
						color = sample.W > 0 ? new Vector4(sample.X / sample.W, sample.Y / sample.W, sample.Z / sample.W, sample.W * 255) : Vector4.Zero;
					}
					else if (palette != null) color = palette[Byte(ChannelValue(src, p, component))];
					else
					{
						float dx = (Height(x + 1, y) - Height(x - 1, y)) * strength * 0.5f;
						float dy = (Height(x, y + 1) - Height(x, y - 1)) * strength * 0.5f;
						var vector = operation == "normal" ? Vector3.Normalize(new(-dx, -dy, 1)) : new Vector3(dy, -dx, 0);
						if (flipY) vector.Y = -vector.Y;
						color = new Vector4((Vector3.Clamp(vector, -Vector3.One, Vector3.One) + Vector3.One) * 127.5f, 255);
					}
					dst[p] = Byte(color.X);
					dst[p + 1] = Byte(color.Y);
					dst[p + 2] = Byte(color.Z);
					dst[p + 3] = Byte(color.W);
				}
			}
			return SaveTexture(dest, overwrite, new(w, h, dst));
		}
	}
}
