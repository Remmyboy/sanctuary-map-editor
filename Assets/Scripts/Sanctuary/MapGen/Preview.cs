// preview.png: a 512x512 top-down render of the playable area (north up),
// coloured by stratum layer with hillshade, water, props and markers.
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

		public static byte[] Render(Layout L, TerrainFields f, Surface s, List<PlacedProp> props, bool markers = true)
		{
			var H = f.H;
			var b = L.Biome;
			var rgb = new float[Size * Size * 3];
			double step = L.S / Size;
			float water = b.Water ? (float)Generator.WaterLevel : -999;
			Parallel.For(0, Size, py =>
			{
				double z = L.A + L.S - (py + 0.5) * step; // north at the top
				for (int px = 0; px < Size; px++)
				{
					double x = L.A + (px + 0.5) * step;
					var c = Col(b.PreviewColors[0]);
					for (int i = 1; i <= 8; i++)
					{
						var pc = b.PreviewColors[i];
						if (pc == null) continue;
						float w = s.Layers[i].Sample(x, z);
						if (w > 0) c = Lerp(c, Col(pc), w);
					}
					float tr = s.TintR.Sample(x, z) / 128f, tg = s.TintG.Sample(x, z) / 128f, tb = s.TintB.Sample(x, z) / 128f;
					c = (c.r * tr, c.g * tg, c.b * tb);
					// hillshade, light from the north-west
					float h = H.Sample(x, z);
					float dx = H.Sample(x + 1, z) - H.Sample(x - 1, z);
					float dz = H.Sample(x, z + 1) - H.Sample(x, z - 1);
					var nx = -dx; var ny = 2f; var nz = -dz;
					float nl = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
					float shade = Math.Max(0, (-0.55f * nx + 0.6f * ny + 0.55f * nz) / nl / 0.97f);
					shade = 0.35f + 0.75f * shade;
					c = (c.r * shade, c.g * shade, c.b * shade);
					if (h < water)
					{
						float depth = Grid.Clamp01((water - h) / 8f);
						var wc = Col(b.WaterColor);
						c = Lerp(c, wc, 0.45f + 0.5f * depth);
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

		public static void Write(string path, Layout L, TerrainFields f, Surface s, List<PlacedProp> props) =>
			File.WriteAllBytes(path, Render(L, f, s, props));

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
