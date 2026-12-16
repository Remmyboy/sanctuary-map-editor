// preview.png: a 512x512 top-down render of the playable area (north up),
// lit like the game: each layer's measured colour, the map's sun (relief
// shading, no shadows), the template's light (Biome.Preview*), water, props
// and markers.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Sanctuary.MapFormat;

namespace Sanctuary.MapGen
{
	public static class Preview
	{
		public const int Size = 512;

		/// sunRA / sunDA: the map's sun, as the editor turns it (Quaternion.Euler(DA, RA, 0)).
		public static byte[] Render(Layout L, TerrainFields f, Surface s, List<PlacedProp> props, double sunRA, double sunDA, bool markers = true)
		{
			var H = f.H;
			var b = L.Biome;
			var rgb = new float[Size * Size * 3];
			double step = L.S / Size;
			float water = b.Water ? (float)Generator.WaterLevel : -999;
			// towards the sun: x east, y up, z north
			double el = Math.Max(5, Math.Min(85, sunDA)) * Math.PI / 180, az = (sunRA + 180) * Math.PI / 180;
			float lx = (float)(Math.Cos(el) * Math.Sin(az)), ly = (float)Math.Sin(el), lz = (float)(Math.Cos(el) * Math.Cos(az));
			var amb = b.PreviewAmbient; var sun = b.PreviewSun; var haze = b.PreviewHaze;
			Parallel.For(0, Size, py =>
			{
				double z = L.A + L.S - (py + 0.5) * step; // north at the top
				for (int px = 0; px < Size; px++)
				{
					double x = L.A + (px + 0.5) * step;
					var c = Col(b.PreviewColors[0] ?? new[] { 128, 128, 128 });
					for (int i = 1; i <= 8; i++)
					{
						var pc = b.PreviewColors[i];
						if (pc == null) continue;
						float w = s.Layers[i].Sample(x, z);
						if (w > 0) c = Lerp(c, Col(pc), w);
					}
					float h = H.Sample(x, z);
					if (h < water)
					{
						c = WaterAt(b.PreviewWater, water - h);
					}
					else
					{
						float tr = s.TintR.Sample(x, z) / 128f, tg = s.TintG.Sample(x, z) / 128f, tb = s.TintB.Sample(x, z) / 128f;
						// sunlight: 1 on flat ground, more facing the sun, less
						// facing away but never dark (no shadows: easier to read)
						float dx = H.Sample(x + 1, z) - H.Sample(x - 1, z);
						float dz = H.Sample(x, z + 1) - H.Sample(x, z - 1);
						float nx = -dx, ny = 2f, nz = -dz;
						float ndl = Math.Max(0, (nx * lx + ny * ly + nz * lz) / (float)Math.Sqrt(nx * nx + ny * ny + nz * nz));
						float lit = 0.5f + 0.5f * ndl / ly;
						c = (Lit(c.r, tr, amb[0], sun[0], haze[0], lit), Lit(c.g, tg, amb[1], sun[1], haze[1], lit), Lit(c.b, tb, amb[2], sun[2], haze[2], lit));
					}
					int o = (py * Size + px) * 3;
					rgb[o] = c.r; rgb[o + 1] = c.g; rgb[o + 2] = c.b;
				}
			});
			void Dot(double wx, double wz, double r, (float r, float g, float b) col, float alpha)
			{
				double cx = (wx - L.A) / step, cy = (L.A + L.S - wz) / step, rr = r / step;
				for (int py = (int)(cy - rr - 1); py <= cy + rr + 1; py++)
					for (int px = (int)(cx - rr - 1); px <= cx + rr + 1; px++)
					{
						if (px < 0 || py < 0 || px >= Size || py >= Size) continue;
						double d = Math.Sqrt((px + 0.5 - cx) * (px + 0.5 - cx) + (py + 0.5 - cy) * (py + 0.5 - cy));
						float a = alpha * Grid.Clamp01((float)(rr + 0.5 - d));
						if (a <= 0) continue;
						int o = (py * Size + px) * 3;
						rgb[o] += (col.r - rgb[o]) * a; rgb[o + 1] += (col.g - rgb[o + 1]) * a; rgb[o + 2] += (col.b - rgb[o + 2]) * a;
					}
			}
			foreach (var p in props)
				if (p.X >= L.A && p.X <= L.A + L.S && p.Z >= L.A && p.Z <= L.A + L.S)
					Dot(p.X, p.Z, p.Blueprint.Contains("/edb") ? 1.6 : 1.1, p.Blueprint.Contains("/edb") ? (30, 52, 26) : (110, 104, 96), 0.55f);
			if (markers)
			{
				// as the editor draws them on save (SanPreviewMarks)
				(double x, double y) Px(V2 p) => ((p.X - L.A) / step, (L.A + L.S - p.Z) / step);
				var spawnPx = L.Spawns.Select(Px).ToList();
				SanPreviewMarks.Alloys(rgb, Size, L.AllAlloys.Select(Px).ToList(), spawnPx);
				for (int i = 0; i < L.Spawns.Count; i++) { var q = Px(L.Spawns[i]); SanPreviewMarks.Badge(rgb, Size, q.x, q.y, i); }
			}
			var bytes = new byte[rgb.Length];
			for (int i = 0; i < rgb.Length; i++) bytes[i] = (byte)Math.Max(0, Math.Min(255, Math.Round(rgb[i])));
			return PngWriter.Encode(bytes, Size, Size);
		}

		public static void Write(string path, Layout L, TerrainFields f, Surface s, List<PlacedProp> props, double sunRA, double sunDA) =>
			File.WriteAllBytes(path, Render(L, f, s, props, sunRA, sunDA));

		/// One channel: the layers' colour x tint, lit in linear light, back to sRGB 0-255.
		static float Lit(float c, float tint, float amb, float sun, float haze, float lit) =>
			ToSrgb(ToLinear(c) * tint * (amb + sun * lit) + haze);

		static (float r, float g, float b) WaterAt(int[][] ramp, float depth)
		{
			float[] at = { 0.5f, 2, 4.5f, 9, 16 };
			if (depth <= at[0]) return Col(ramp[0]);
			for (int i = 1; i < at.Length; i++)
				if (depth <= at[i]) return Lerp(Col(ramp[i - 1]), Col(ramp[i]), (depth - at[i - 1]) / (at[i] - at[i - 1]));
			return Col(ramp[at.Length - 1]);
		}

		static float ToLinear(float c) { c /= 255f; return c <= 0.04045f ? c / 12.92f : (float)Math.Pow((c + 0.055f) / 1.055f, 2.4f); }
		static float ToSrgb(float l) { l = Math.Max(0, Math.Min(1, l)); return 255f * (l <= 0.0031308f ? l * 12.92f : 1.055f * (float)Math.Pow(l, 1 / 2.4f) - 0.055f); }

		static (float r, float g, float b) Col(int[] c) => (c[0], c[1], c[2]);
		static (float r, float g, float b) Lerp((float r, float g, float b) a, (float r, float g, float b) b, float t) =>
			(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t);
	}

	/// Map names from the seed: "<Adjective> <Landform>".
	public static class Names
	{
		static readonly string[] Adj = { "Ashen", "Sundered", "Hollow", "Iron", "Broken", "Silent", "Crimson", "Shattered", "Amber", "Frost", "Gilded", "Cinder", "Verdant", "Storm", "Twin", "Pale", "Sunken", "Riven", "Ember", "Obsidian" };
		static readonly string[] Noun = { "Reach", "Divide", "Basin", "Steppes", "Crossing", "Hollows", "Expanse", "Rift", "Bluffs", "Shelf", "Gorge", "Mesa", "Fork", "Terraces", "Vale", "Spires", "Ford", "Barrens", "Pass", "Crown" };

		public static string For(long seed, string variant = "")
		{
			var r = new Rng(seed, "name" + variant);
			return Adj[r.Int(Adj.Length)] + " " + Noun[r.Int(Noun.Length)];
		}
	}
}
