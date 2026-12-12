// tint_geometry: a tangent-space normal tint the game blends over the
// terrain's own normal (R east, G north, 128 flat; B is the terrain's alpha,
// so it is written 255). Shipped maps use it as a finer bake of the terrain's
// normals; here it is the heightmap's slope plus detail the 1 m heightmap
// cannot hold: striations on cliffs, rills on slopes, small bumps on flats,
// smoothed where water and sediment collect.
//
// The detail field is built on a grid as fine as the texture and averaged
// over the symmetry's images, so every player's ground looks the same.
using System;
using System.Threading.Tasks;
using Sanctuary.MapFormat;

namespace Sanctuary.MapGen
{
	public static class Detail
	{
		/// How strongly the heightmap's own slope is baked in (lands between There_Is_Time and the old generator).
		public static float BaseStrength = 0.6f;
		/// Scales all added detail.
		public static float DetailStrength = 1f;

		public static SanTga Bake(Layout L, Grid H, Surface s, int res, Action<string> log)
		{
			int T = (int)L.T, n = res + 1;
			double step = (double)T / res; // metres per texel
			var sym = L.Sym.Resized(res);
			long seed = L.Options.Seed;
			var nCliff = new Noise(seed, "d-cliff");
			var nRill = new Noise(seed, "d-rill");
			var nFlat = new Noise(seed, "d-flat");
			var nBig = new Noise(seed, "d-big");
			float comp = (float)Math.Sqrt(sym.Order);

			log("detail: field");
			var D = new Grid(n).Fill((i, j) =>
			{
				double x = i * step, z = j * step;
				float sl = s.Slope.Sample(x, z);
				float cliff = Grid.Smoothstep(26, 44, sl);
				float mid = Grid.Smoothstep(8, 22, sl) * (1 - cliff);
				float flat = 1 - Grid.Smoothstep(6, 14, sl);
				float wet = Grid.Clamp01(s.Wet.Sample(x, z));
				// cliffs: stretched ridged noise reads as vertical striations
				float d = cliff * 0.55f * (nCliff.Ridged(x, z, 5, 3) + 0.6f * nCliff.Ridged(x, z, 1.8, 2));
				d += mid * 0.22f * nRill.Fbm(x, z, 3.2, 3);
				d += flat * (0.07f * nFlat.Fbm(x, z, 1.6, 2) + 0.12f * nBig.Fbm(x, z, 7, 2));
				return d * (1 - 0.7f * wet);
			});
			sym.EnforceAverage(D);

			log("detail: normals");
			// heightmap slope (central differences on the 1 m grid), sampled
			// bilinearly so the bake has no cell facets
			int hn = H.N;
			var gx = new Grid(hn).Fill((x, z) => (H.At(x + 1, z) - H.At(x - 1, z)) * 0.5f);
			var gz = new Grid(hn).Fill((x, z) => (H.At(x, z + 1) - H.At(x, z - 1)) * 0.5f);
			var t = SanTga.Create(res, res);
			var px = t.Pixels;
			float ds = DetailStrength * comp, inv = (float)(1 / (2 * step));
			Parallel.For(0, res, j =>
			{
				for (int i = 0; i < res; i++)
				{
					double x = i * step, z = j * step;
					float dx = BaseStrength * gx.Sample(x, z) + ds * (D.At(i + 1, j) - D.At(i - 1, j)) * inv;
					float dz = BaseStrength * gz.Sample(x, z) + ds * (D.At(i, j + 1) - D.At(i, j - 1)) * inv;
					float len = (float)Math.Sqrt(dx * dx + dz * dz + 1);
					int o = (j * res + i) * 4; // BGRA, row 0 = south
					px[o + 2] = B(128 + 127 * (-dx / len)); // R: east
					px[o + 1] = B(128 + 127 * (-dz / len)); // G: north
					px[o + 0] = 255;                        // B: alpha (no holes)
					px[o + 3] = 255;
				}
			});
			return t;
		}

		static byte B(float v) => (byte)Math.Max(0, Math.Min(255, Math.Round(v)));
	}
}
