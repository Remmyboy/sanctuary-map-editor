// Stratum masks and tint colours from the finished terrain. Each layer's
// mask is an opacity over the layers below it (layer 0 shows where all are
// 0). The rules read slope, height, curvature, water flow and erosion
// deposits, the same signals the shipped maps' painting follows.
using System;
using System.Threading.Tasks;

namespace Sanctuary.MapGen
{
	public sealed class Surface
	{
		/// Index 1..8 used; 0 unused (the base layer has no mask).
		public Grid[] Layers = new Grid[9];
		public Grid TintR, TintG, TintB;
		public Grid Slope, Curv, Flow, Wet;
	}

	public static class Paint
	{
		public static Surface Run(Layout L, TerrainFields f, Grid deposit, Action<string> log)
		{
			var H = f.H;
			int n = H.N;
			var sym = L.Sym;
			long seed = L.Options.Seed;
			float water = L.Biome.Water ? (float)Generator.WaterLevel : -999f;
			float G = (float)L.Ground;
			var b = L.Biome;

			log("analysis");
			var slope = H.SlopeDegrees(1);
			var blur6 = H.Blur(6);
			var curv = new Grid(n).Fill((x, z) => H[x, z] - blur6[x, z]);
			var flow = FlowAccumulation(H.Blur(2), sym);
			var dep = deposit ?? new Grid(n);
			var depS = dep.Blur(2);

			float nc0 = (float)Math.Sqrt(sym.Order);
			Grid N(string s, double scale, int oct = 4) { var g = new Noise(seed, s).FbmGrid(n, 1, scale, oct, 0.55f); sym.EnforceAverage(g); return g.Apply((x, z, v) => Grid.Clamp01(v * 0.7f * nc0 + 0.5f)); }
			var na = N("pa", 60); var nb = N("pb", 35); var nc = N("pc", 120, 3); var nf = N("pf", 8, 2);

			var cliffs = slope.Clone().Apply((x, z, s) => s > 30 ? 1 : 0).Blur(7);
			var wet = new Grid(n).Fill((x, z) =>
			{
				float w = water > -100 ? Grid.Smoothstep(water + 7, water + 1, H[x, z]) : 0;
				float fl = Grid.Smoothstep(5.5f, 8.5f, (float)Math.Log(1 + flow[x, z]));
				return Math.Max(w, fl * 0.6f * Grid.Smoothstep(16, 6, slope[x, z]));
			});

			log("layers");
			var s = new Surface { Slope = slope, Curv = curv, Flow = flow, Wet = wet };
			for (int i = 1; i <= 8; i++) s.Layers[i] = new Grid(n);
			void Set(LayerRole role, Func<int, int, float> fn)
			{
				int li = b.Role(role);
				if (li < 1) return;
				var g = s.Layers[li];
				g.Fill((x, z) => Grid.Clamp01(Math.Max(g[x, z], fn(x, z))));
			}
			bool frozen = !L.Biome.Water;
			float lowRef = water > -100 ? water : G - 6;
			Grid ramp = f.RampMask;
			// tier: 0 low ground, 1+ plateau tops (blurred so changes are soft);
			// rim: just inside a plateau's edge, where the cliff top weathers
			var tierF = new Grid(n);
			if (f.Tier != null) tierF.Fill((x, z) => Math.Min(1, f.Tier[z * n + x]));
			tierF = tierF.Blur(5);
			var rim = new Grid(n);
			if (f.TierEdge != null) rim.Fill((x, z) => tierF[x, z] > 0.5f ? Grid.Smoothstep(9, 2, f.TierEdge[x, z]) : 0);

			Set(LayerRole.Ground2, (x, z) => Grid.Smoothstep(14, 6, slope[x, z]) * Grid.Smoothstep(0.35f, 0.6f, na[x, z] + 0.25f - 0.45f * tierF[x, z]) * (1 - wet[x, z]) * (1 - 0.15f * ramp[x, z]));
			Set(LayerRole.SlopeMid, (x, z) => Grid.Smoothstep(9, 18, slope[x, z]) * Grid.Smoothstep(34, 26, slope[x, z]) * (0.6f + 0.4f * nb[x, z]));
			Set(LayerRole.Shore, (x, z) =>
			{
				float low = Grid.Smoothstep(lowRef + 6, lowRef + 2, H[x, z] + 3 * (nf[x, z] - 0.5f));
				// beaches: the gentle strand around lakes and the sea
				if (!frozen && f.WaterDist != null)
					low = Math.Max(low, Grid.Smoothstep(-26, -6, f.WaterDist[x, z] + 10 * (na[x, z] - 0.5f)) * Grid.Smoothstep(water + 9, water + 4, H[x, z]) * Grid.Smoothstep(22, 12, slope[x, z]));
				float riverBank = f.RiverDist == null ? 0 : Grid.Smoothstep(26, 12, f.RiverDist[x, z]) * Grid.Smoothstep(20, 8, slope[x, z]) * 0.5f;
				float sed = Grid.Smoothstep(0.4f, 1.6f, depS[x, z]) * Grid.Smoothstep(14, 4, slope[x, z]) * 0.55f;
				// frozen lakes: ice over the whole bed
				float ice = frozen && f.WaterDist != null ? Grid.Smoothstep(-3, 2, f.WaterDist[x, z] + 2 * (nf[x, z] - 0.5f)) : 0;
				return Math.Max(Math.Max(Math.Max(low, riverBank), sed), ice);
			});
			Set(LayerRole.Cliff, (x, z) => Grid.Smoothstep(30, 42, slope[x, z]));
			Set(LayerRole.Patch, (x, z) => Grid.Smoothstep(0.55f - 0.2f * tierF[x, z], 0.75f - 0.2f * tierF[x, z], nc[x, z] + 0.15f * (nf[x, z] - 0.5f)) * Grid.Smoothstep(16, 8, slope[x, z]) * Grid.Smoothstep(G - 2, G + 6, H[x, z]) * (0.7f + 0.3f * nf[x, z]));
			Set(LayerRole.Wet, (x, z) => Math.Max(water > -100 ? Grid.Smoothstep(water + 3.5f, water + 0.5f, H[x, z]) * (0.75f + 0.25f * nf[x, z]) : 0, wet[x, z] * 0.7f));
			Set(LayerRole.Fine, (x, z) => Grid.Smoothstep(0.62f - 0.14f * tierF[x, z], 0.8f - 0.14f * tierF[x, z], nb[x, z]) * Grid.Smoothstep(12, 5, slope[x, z]) * (1 - wet[x, z]));
			Set(LayerRole.Strata, (x, z) =>
			{
				float face = Grid.Smoothstep(22, 34, slope[x, z]) * (0.55f + 0.45f * nf[x, z]);
				float ledge = Grid.Smoothstep(1.2f, 3f, curv[x, z]) * Grid.Smoothstep(10, 20, slope[x, z]);
				float apron = Grid.Smoothstep(0.04f, 0.22f, cliffs[x, z]) * Grid.Smoothstep(0.3f, 0.65f, na[x, z] + 0.25f * nf[x, z]) * (1 - wet[x, z]);
				float lip = rim[x, z] * (0.5f + 0.5f * nf[x, z]) * (1 - ramp[x, z]);
				return Math.Max(Math.Max(face + ledge, 0.85f * apron), 0.8f * lip);
			});
			// talus aprons push lush ground back
			int g2 = b.Role(LayerRole.Ground2);
			if (g2 > 0 && b.Role(LayerRole.Strata) > 0)
				s.Layers[g2].Apply((x, z, v) => v * (1 - 0.6f * Grid.Smoothstep(0.04f, 0.22f, cliffs[x, z]) * Grid.Smoothstep(0.3f, 0.65f, na[x, z])));
			for (int i = 1; i <= 8; i++) sym.EnforceAverage(s.Layers[i]);

			log("tint");
			var tn = new Noise(seed, "tint").FbmGrid(n, 1, 150, 3); sym.EnforceAverage(tn);
			var tn2 = new Noise(seed, "tint2").FbmGrid(n, 1, 45, 3); sym.EnforceAverage(tn2);
			float c = (float)Math.Sqrt(sym.Order);
			s.TintR = new Grid(n); s.TintG = new Grid(n); s.TintB = new Grid(n);
			Parallel.For(0, n, z =>
			{
				for (int x = 0; x < n; x++)
				{
					float ao = Grid.Clamp01(-curv[x, z] / 6f);
					float deep = Grid.Smoothstep(G, lowRef - 4, H[x, z]);
					float t1 = c * tn[x, z], t2 = c * tn2[x, z];
					float warm = Grid.Smoothstep(40, 60, H[x, z]) * (H[x, z] < 70 ? 1 : 0);
					s.TintR[x, z] = 129 + 9 * t1 + 4 * t2 - 22 * ao - 14 * deep + 6 * warm;
					s.TintG[x, z] = 127 + 3 * t1 + 5 * t2 - 22 * ao - 12 * deep;
					s.TintB[x, z] = 127 - 7 * t1 + 2 * t2 - 20 * ao - 8 * deep;
				}
			});
			return s;
		}

		/// D8 flow accumulation (cells draining through each cell), made
		/// symmetric by averaging; used for wet ground and forests. Each cell
		/// drains to its steepest strictly lower neighbour, so the drainage
		/// is a forest; it is summed from the leaves in (cells whose donors
		/// are all done), which gives the same whole-number counts as a
		/// highest-first sweep without sorting every cell.
		public static Grid FlowAccumulation(Grid h, Symmetry sym)
		{
			int n = h.N;
			var D = h.D;
			var to = new int[n * n];
			Parallel.For(0, n, z =>
			{
				for (int x = 0; x < n; x++)
				{
					int i = z * n + x;
					float best = 0; int t = -1;
					for (int dz = -1; dz <= 1; dz++)
						for (int dx = -1; dx <= 1; dx++)
						{
							if (dx == 0 && dz == 0) continue;
							int xx = x + dx, zz = z + dz;
							if (xx < 0 || zz < 0 || xx >= n || zz >= n) continue;
							float drop = (D[i] - D[zz * n + xx]) / (dx != 0 && dz != 0 ? 1.4142f : 1f);
							if (drop > best) { best = drop; t = zz * n + xx; }
						}
					to[i] = t;
				}
			});
			var donors = new int[n * n];
			for (int i = 0; i < to.Length; i++) if (to[i] >= 0) donors[to[i]]++;
			var acc = new Grid(n, 1);
			var queue = new int[n * n];
			int head = 0, tail = 0;
			for (int i = 0; i < to.Length; i++) if (donors[i] == 0) queue[tail++] = i;
			while (head < tail)
			{
				int i = queue[head++], t = to[i];
				if (t < 0) continue;
				acc.D[t] += acc.D[i];
				if (--donors[t] == 0) queue[tail++] = t;
			}
			sym.EnforceAverage(acc);
			return acc;
		}
	}
}
