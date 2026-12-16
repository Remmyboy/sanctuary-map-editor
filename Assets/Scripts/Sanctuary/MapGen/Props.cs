// Prop scattering: forests where the ground is gentle, lush and gathers
// water; rocks on scree slopes and at cliff feet; boulders along river
// banks. Candidates are drawn in the symmetry's fundamental domain, thinned
// to a minimum spacing, and each kept prop is copied to every image.
using System;
using System.Collections.Generic;

namespace Sanctuary.MapGen
{
	public sealed class PlacedProp
	{
		public string Blueprint;
		public double X, Y, Z, Yaw, Scale;
	}

	public static class Props
	{
		public static List<PlacedProp> Scatter(Layout L, TerrainFields f, Surface s, Action<string> log)
		{
			var H = f.H;
			int n = H.N;
			var sym = L.Sym;
			var b = L.Biome;
			var rng = new Rng(L.Options.Seed, "props");
			var outp = new List<PlacedProp>();
			double density = L.Options.Props;
			float water = b.Water ? (float)Generator.WaterLevel : -999f;
			var slope = s.Slope;

			// keep-out: bases, alloys, ramps, water
			var excl = new Grid(n);
			void Ring(V2 c, double r) => Terrain.Stamp(excl, c, r, (x, z, v) => (x - c.X) * (x - c.X) + (z - c.Z) * (z - c.Z) < r * r ? 1 : v);
			foreach (var sp in L.Spawns) Ring(sp, 44);
			foreach (var a in L.AllAlloys) Ring(a, 9);
			var forestN = new Noise(L.Options.Seed, "forest").FbmGrid(n, 1, 55, 4, 0.55f);
			sym.EnforceAverage(forestN);
			float c = (float)Math.Sqrt(sym.Order);

			float Excluded(int x, int z) =>
				excl[x, z] > 0 || f.RampMask[x, z] > 0.4f || H[x, z] < water + 1 || (f.WaterDist != null && f.WaterDist[x, z] > -3) ? 1 : 0;

			// density fields (0..1 acceptance per candidate)
			Func<int, int, float> tree = (x, z) =>
			{
				if (Excluded(x, z) > 0) return 0;
				float fn = Grid.Clamp01(forestN[x, z] * 0.7f * c + 0.5f);
				float d = Grid.Smoothstep(0.5f, 0.72f, fn) * Grid.Smoothstep(20, 10, slope[x, z]);
				d *= 1 + 0.6f * s.Wet[x, z];
				int shore = b.Role(LayerRole.Shore);
				if (shore > 0) d *= 1 - Grid.Smoothstep(0.5f, 1, s.Layers[shore][x, z]);
				float outside = f.Outside[x, z];
				d = Math.Max(d, Grid.Smoothstep(0, 60, outside) * Grid.Smoothstep(30, 18, slope[x, z]) * Grid.Smoothstep(0.35f, 0.6f, fn));
				// thinning out away from play: the scenery rim is kept low for
				// the sun (Terrain.ShadeReach), so slope alone no longer keeps
				// woods off it, and far scenery is rarely seen
				return Grid.Clamp01(d) * (float)b.TreeDensity * Grid.Smoothstep(130, 30, outside);
			};
			Func<int, int, float> rock = (x, z) =>
			{
				if (Excluded(x, z) > 0) return 0;
				float sl = slope[x, z];
				float d = Grid.Smoothstep(18, 30, sl) * Grid.Smoothstep(48, 36, sl) * 0.6f;
				if (f.RiverDist != null) d = Math.Max(d, Grid.Smoothstep(30, 8, Math.Abs(f.RiverDist[x, z] - 26)) * (f.Crossing[x, z] < 0.3f ? 0.25f : 0));
				return d * (float)b.RockDensity;
			};
			Func<int, int, float> small = (x, z) =>
			{
				if (Excluded(x, z) > 0) return 0;
				return Grid.Smoothstep(4, 14, slope[x, z]) * Grid.Smoothstep(30, 20, slope[x, z]) * 0.4f * Grid.Smoothstep(130, 30, f.Outside[x, z]);
			};

			double area = (double)n * n / 1e6;
			log("props");
			if (b.Trees != null)
				Scatter(L, H, tree, (int)(220000 * area * density), 3.2, r => r.Chance(0.72) || b.TreesAlt == null ? b.Trees : b.TreesAlt, rng, outp);
			if (b.Bushes != null)
				Scatter(L, H, (x, z) => Grid.Clamp01(tree(x, z) * 0.5f + small(x, z) * 0.3f), (int)(60000 * area * density), 2.5, r => b.Bushes, rng, outp);
			if (b.Rocks != null)
				Scatter(L, H, rock, (int)(90000 * area * density), 7.0, r => r.Chance(0.8) || b.Boulders == null ? b.Rocks : b.Boulders, rng, outp);
			if (b.Pebbles != null)
				Scatter(L, H, small, (int)(40000 * area * density), 5.0, r => b.Pebbles, rng, outp);
			return outp;
		}

		static void Scatter(Layout L, Grid H, Func<int, int, float> density, int tries, double minDist,
			Func<Rng, PropSet> pick, Rng rng, List<PlacedProp> outp)
		{
			var sym = L.Sym;
			int n = H.N;
			// density depends only on the cell: worked out for every cell in
			// parallel up front, then looked up in the (seeded, ordered) loop
			var dens = new float[n * n];
			System.Threading.Tasks.Parallel.For(0, n, zz => { for (int xx = 0; xx < n; xx++) dens[zz * n + xx] = density(xx, zz); });
			// spacing check on a flat grid of minDist cells (a linked list each)
			double cell = minDist;
			int gn = (int)((n - 1) / cell) + 2;
			var head = new int[gn * gn];
			Array.Fill(head, -1);
			var next = new List<int>(); var pts = new List<V2>();
			for (int t = 0; t < tries; t++)
			{
				double x = rng.Range(0, n - 1), z = rng.Range(0, n - 1);
				var p = new V2(x, z);
				if (!sym.InDomain(p)) continue;
				float d = dens[(int)Math.Round(z) * n + (int)Math.Round(x)];
				if (d <= 0 || rng.Float() >= d) continue;
				// keep clear of this prop's own images too
				if (sym.BoundaryDistance(p) < minDist / 2) continue;
				int gx = (int)(x / cell), gz = (int)(z / cell);
				bool ok = true;
				for (int i = -1; i <= 1 && ok; i++)
					for (int j = -1; j <= 1 && ok; j++)
					{
						int cx = gx + i, cz = gz + j;
						if (cx < 0 || cz < 0 || cx >= gn || cz >= gn) continue;
						for (int q = head[cz * gn + cx]; q >= 0; q = next[q])
							if (V2.Dist(p, pts[q]) < minDist) { ok = false; break; }
					}
				if (!ok) continue;
				pts.Add(p); next.Add(head[gz * gn + gx]); head[gz * gn + gx] = pts.Count - 1;
				var set = pick(rng);
				string bp = set.Blueprints[rng.Int(set.Blueprints.Length)];
				double yaw = rng.Range(0, 360), scale = rng.Range(set.ScaleMin, set.ScaleMax);
				var imgs = sym.Images(p);
				for (int k = 0; k < imgs.Length; k++)
				{
					if (imgs[k].X < 0 || imgs[k].Z < 0 || imgs[k].X > n - 1 || imgs[k].Z > n - 1) continue;
					double iy = sym.ImageYaw(k, yaw, out _);
					outp.Add(new PlacedProp { Blueprint = bp, X = imgs[k].X, Z = imgs[k].Z, Y = H.Sample(imgs[k].X, imgs[k].Z), Yaw = iy, Scale = scale });
				}
			}
		}
	}
}
