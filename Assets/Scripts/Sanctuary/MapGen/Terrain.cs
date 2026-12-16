// Turns a Layout into heights. Cells are 1 m (terrain T m, grid T+1).
// Every stamp is applied at each symmetry image by the Layout (features are
// already expanded), and noise fields are made symmetric before use, so the
// result is symmetric up to float rounding; Generator enforces it exactly.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Sanctuary.MapGen
{
	public sealed class TerrainFields
	{
		public Grid H;
		/// 1 on ramps, base tops and alloy pads: erosion and props keep off.
		public Grid Protect;
		public Grid RampMask;
		/// Distance to the nearest river centreline (metres, capped), or null.
		public Grid RiverDist;
		/// 1 where a crossing (ford / centre) shapes the river.
		public Grid Crossing;
		/// Outside-the-playable-area distance (metres, 0 inside).
		public Grid Outside;
		/// Ground tier per cell (TierField.Bake), and distance to the nearest tier edge.
		public int[] Tier;
		public Grid TierEdge;
		/// Signed distance to each tier level's edge (index = level).
		public Grid[] TierDist;
		/// The routed lanes (debug output).
		public List<List<V2>> LanePaths;
		/// Lakes and sea (frozen in a biome without water), and the signed
		/// distance to their shores (positive over the water).
		public bool[] Water;
		public Grid WaterDist;
	}

	public static class Terrain
	{
		/// How far (metres) the scenery rim's shadow may reach into play.
		const float ShadeReach = 30;
		public static TerrainFields Sculpt(Layout L, Action<string> log)
		{
			int n = (int)L.T + 1;
			long seed = L.Options.Seed;
			var sym = L.Sym;
			double k = L.S / 512.0;
			float G = (float)L.Ground;
			var f = new TerrainFields { Protect = new Grid(n), RampMask = new Grid(n) };

			Grid Sym(Grid g) { sym.EnforceAverage(g); return g; }
			// Averaging an orbit of k noise samples shrinks amplitude by ~sqrt(k).
			float comp = (float)Math.Sqrt(sym.Order);

			log("noise");
			var nLow = Sym(new Noise(seed, "low").FbmGrid(n, 1, 260 * k, 3, 0.5f, 80));
			var nMid = Sym(new Noise(seed, "mid").FbmGrid(n, 1, 70, 4, 0.5f, 30));
			var nDet = Sym(new Noise(seed, "det").FbmGrid(n, 1, 14, 3));
			var nEdge = Sym(new Noise(seed, "edge").FbmGrid(n, 1, 22, 3));
			var nHill = Sym(new Noise(seed, "hill").FbmGrid(n, 1, 110 * Math.Sqrt(k), 3, 0.5f, 50));
			var nRim = new Noise(seed, "rim");
			float sunSlope = (float)Math.Tan(Math.Max(5, Math.Min(85, L.SunElevation)) * Math.PI / 180);

			// ---------------------------------------------------- base relief + scenery rim
			log("relief");
			double a0 = L.A, a1 = L.A + L.S;
			var outside = new Grid(n);
			var H = new Grid(n).Fill((x, z) =>
			{
				float h = G + comp * (4f * nLow[x, z] + 1.6f * nMid[x, z] + 0.35f * nDet[x, z]);
				h += Math.Max(0, comp * nHill[x, z]) * 5f * (float)L.Options.Relief;
				outside[x, z] = (float)Math.Max(0, -L.PlayEdge(x, z));
				return h;
			});
			// Rim noise is sampled at every image and averaged, keeping symmetry.
			var rim = new Grid(n).Fill((x, z) =>
			{
				var imgs = sym.Images(new V2(x, z));
				float r = 0, r2 = 0;
				foreach (var p in imgs) { r += nRim.Ridged(p.X, p.Z, 180 * k); r2 += nRim.Fbm(p.X + 500, p.Z, 90, 4); }
				r /= imgs.Length; r2 /= imgs.Length;
				return r * 2 - 0.6f + r2 * 0.8f;
			});
			// coasts run out to sea instead of up into the scenery hills
			if (L.Coast <= 0) H.Apply((x, z, h) =>
			{
				float e = -(float)L.PlayEdge(x, z);
				float w = Grid.Smoothstep(-24, 110, e + 12 * comp * nEdge[x, z]);
				float rh = w * (70 + 95 * Math.Max(0, rim[x, z]) + 40 * rim[x, z]) + Grid.Smoothstep(60, 260, e) * 60;
				// No higher than a slope whose shadow reaches ShadeReach metres
				// into play: with the low winter and desert suns the first rims
				// (250-340 m) shaded nearly the whole map. The sun's bearing is
				// picked later at random, so every side is kept low.
				float cap = Math.Max(0, e + ShadeReach) * sunSlope;
				return Math.Max(h, G + Math.Min(rh * (float)L.Options.Relief, cap));
			});

			// ---------------------------------------------------- tiers
			log("tiers");
			BuildTiers(L, H, f, nEdge, nMid, comp);
			foreach (var m in L.Mesas.Where(m => m.IsBase))
				Stamp(f.Protect, m.C, m.R, (x, z, v) => Math.Max(v, Grid.Smoothstep((float)m.R * 0.95f, (float)m.R * 0.7f, (float)V2.Dist(new V2(x, z), m.C))));

			// ---------------------------------------------------- lanes
			log("lanes");
			CutRamps(L, H, f, nEdge, nMid, comp, log);

			// ---------------------------------------------------- outcrops
			log("outcrops");
			L.Buttes.RemoveAll(bt => f.LanePaths.Any(path => path.Any(p => V2.Dist(p, bt.C) < bt.R * bt.Aspect + 24)));
			foreach (var b in L.Buttes)
			{
				var wob = Wobble(seed, b.Seed);
				var nb = new Noise(seed, "outcrop" + b.Seed);
				float Hb = (float)b.H, ww = Hb * 0.6f, sk = Hb * 1.1f, hs = Hb * 0.3f;
				Stamp(H, b.C, b.R * b.Aspect + sk + 12, (x, z, h) =>
				{
					var o = sym.ToDomainOffset(b.Img, new V2(x - b.C.X, z - b.C.Z));
					double d = Blob(sym, 0, (int)Math.Round(b.C.X + o.X), (int)Math.Round(b.C.Z + o.Z), b.C, b.R, 0.3, wob, b.Aspect, b.Angle)
						- 4 * comp * nEdge[x, z];
					float df = (float)d;
					if (df >= sk) return h;
					float ht;
					if (df > 0) ht = hs * (float)Math.Pow(1 - df / sk, 1.6);
					else
					{
						// sloped wall up to a gently domed, broken top
						float wall = Grid.Smoothstep(0, -ww, df);
						float top = Hb * (0.82f + 0.18f * Grid.Smoothstep(0, (float)b.R * 0.7f, -df)) + 1.5f * nb.Fbm(o.X, o.Z, 18, 3);
						ht = hs + (top - hs) * wall;
						ht += 2.2f * nb.Ridged(o.X, o.Z, 9, 3) * (1 - Math.Abs(wall * 2 - 1));
						if (L.Biome.Strata > 0 && wall > 0.05f && wall < 0.95f) ht = Math.Max(Terrace(ht, (float)L.Biome.Strata, 0.65f), ht - 2f);
					}
					return Math.Max(h, G + ht + 0.8f * comp * nMid[x, z]);
				});
			}

			// ---------------------------------------------------- lakes and sea
			if (f.Water != null)
			{
				log("water");
				CarveWater(L, H, f, nLow, nMid, nEdge, comp);
			}

			// ---------------------------------------------------- river canyon
			if (L.Rivers.Count > 0)
			{
				log("river");
				CarveRivers(L, H, f, nMid, nDet, nEdge, comp);
			}

			// ---------------------------------------------------- crater lake
			if (L.Lake.HasValue)
			{
				log("crater");
				var c = L.Lake.Value;
				bool wet = L.Biome.Water;
				float wl = (float)Generator.WaterLevel;
				float shelf = G - 5, bed = wet ? wl - 8 : G - 14;
				double passW = 30;
				Stamp(H, c, L.CraterR + 60, (x, z, h) =>
				{
					var p = new V2(x, z);
					double r = V2.Dist(p, c) + 6 * comp * nEdge[x, z];
					// rim ridge, cut by passes
					double ring = Math.Abs(r - L.CraterR);
					// an uneven lake inside a rim that wanders a little
					double rl = V2.Dist(p, c) + 16 * comp * nMid[x, z] + 6 * comp * nEdge[x, z];
					r += 10 * comp * nLow[x, z];
					ring = Math.Abs(r - L.CraterR);
					float rimH = Grid.Smoothstep(30, 6, (float)ring) * (float)(24 * L.Options.Relief) * (0.8f + 0.4f * comp * nMid[x, z]);
					if (L.Biome.Strata > 0 && rimH > 3) rimH = Math.Max(Terrace(rimH, (float)L.Biome.Strata, 0.7f), rimH - 2.5f);
					var dir = (p - c).Normalized;
					foreach (var q in L.CraterPasses)
					{
						double lat = Math.Abs(V2.Dot(dir, q.Perp)) * r;
						if (V2.Dot(dir, q) > 0) rimH *= Grid.Smoothstep((float)(passW * 0.5), (float)(passW * 1.3), (float)lat);
					}
					// inside: a walkable shelf, a beach, then the lake
					float inner = Grid.Smoothstep((float)L.CraterR - 4, (float)L.CraterR - 30, (float)r);
					float beachTop = shelf, beachEnd = wet ? wl - 1.5f : shelf - 4;
					float t = Grid.Clamp01((float)((L.LakeR + 28 - rl) / 28));
					float floor = beachTop + (beachEnd - beachTop) * t;
					if (rl < L.LakeR) floor = beachEnd + (bed - beachEnd) * Grid.Smoothstep((float)L.LakeR, (float)L.LakeR - 24, (float)rl);
					floor += 0.8f * comp * nMid[x, z];
					float outside = Math.Max(h, G + rimH);
					return outside * (1 - inner) + Math.Min(floor + rimH * 0.6f, outside) * inner;
				});
			}

			f.H = H;
			f.Outside = outside;
			return f;
		}

		/// Adds the tiers: each level's area rises by its lift behind a cliff
		/// whose foot spreads into a scree apron. Distances to each level's
		/// edge make the walls the same width everywhere; noise on the
		/// distance breaks the outline up.
		static void BuildTiers(Layout L, Grid H, TerrainFields f, Grid nEdge, Grid nMid, float comp)
		{
			int n = H.N;
			// rivers and the crater keep their surroundings low
			var low = new Grid(n);
			if (L.Rivers.Count > 0 || L.Lake.HasValue)
			{
				int step = 8, m = (n - 1) / step + 1;
				var coarse = new Grid(m);
				for (int z = 0; z < m; z++)
					for (int x = 0; x < m; x++)
					{
						var p = new V2(x * step, z * step);
						float v = 0;
						if (L.Rivers.Count > 0) v = Math.Max(v, Grid.Smoothstep(110, 70, (float)L.RiverDistance(p)));
						if (L.Lake.HasValue) v = Math.Max(v, Grid.Smoothstep((float)L.CraterR + 80, (float)L.CraterR + 40, (float)V2.Dist(p, L.Lake.Value)));
						coarse[x, z] = v;
					}
				low.Fill((x, z) => coarse.Sample(x / (double)step, z / (double)step));
			}
			double kk = L.S / 512.0;
			var tier = L.Tiers.Bake(L.Sym, low, 1800 * kk, 14 * Math.Sqrt(kk), 10 * Math.Sqrt(kk));
			f.Tier = tier;
			float strata = (float)L.Biome.Strata;
			PlanWater(L, f, n);
			f.TierDist = new Grid[L.Tiers.Levels];
			for (int level = 1; level < L.Tiers.Levels; level++)
			{
				var d = TierField.SignedDistance(tier, n, level);
				f.TierDist[level] = d;
				float lift = (float)L.Lifts[level - 1];
				float wall = 5 + 0.45f * lift, apron = 1.6f * lift;
				Parallel.For(0, n, z =>
				{
					for (int x = 0; x < n; x++)
					{
						float dd = d[x, z] + 4.5f * comp * nEdge[x, z];
						if (dd < -wall - apron - 2) continue;
						// wall: centred on the edge; apron: a low talus skirt
						float w = Grid.Smoothstep(-wall * 0.5f, wall * 0.5f, dd);
						float up = lift * w;
						if (strata > 0 && w > 0.04f && w < 0.96f) up = Math.Max(Terrace(up, strata, 0.7f), up - 2.2f);
						up += lift * 0.16f * Grid.Smoothstep(-wall * 0.5f - apron, -wall * 0.5f, dd) * (1 - w);
						// gentle crown on top, away from the rim
						up += 1.2f * Grid.Smoothstep(wall, wall + 40, dd) * (0.6f + 0.4f * comp * nMid[x, z]);
						H[x, z] += up;
					}
				});
				f.TierEdge = f.TierEdge ?? new Grid(n, 999);
				for (int i = 0; i < d.D.Length; i++) f.TierEdge.D[i] = Math.Min(f.TierEdge.D[i], Math.Abs(d.D[i]));
			}
		}

		/// Routes every lane across the tiers (Dijkstra on a 4 m grid, where
		/// climbing a cliff costs as much as a long detour unless a ramp is
		/// already there) and cuts a ramp, square to the cliff, wherever a
		/// route changes tier. Lanes are routed once per symmetry orbit and
		/// their ramps copied to every image, main lanes first so the others
		/// reuse their ramps.
		static void CutRamps(Layout L, Grid H, TerrainFields f, Grid nEdge, Grid nMid, float comp, Action<string> log)
		{
			int n = H.N; const int C = 4; int m = (n - 1) / C + 1;
			var sym = L.Sym;
			var ct = new int[m * m];
			var blocked = new bool[m * m];
			var nearEdge = new bool[m * m];
			var fords = new List<V2>();
			foreach (var r in L.Rivers)
			{
				int mid = r.Mid;
				foreach (double t in r.Fords.Concat(r.Centre > 0 ? new[] { 0.0 } : new double[0]))
				{
					int i = mid + (int)Math.Round(t / 2);
					if (i >= 0 && i < r.Points.Count) fords.Add(r.Points[i]);
				}
			}
			Parallel.For(0, m, j =>
			{
				for (int i = 0; i < m; i++)
				{
					int x = i * C, z = j * C;
					var p = new V2(x, z);
					ct[j * m + i] = f.Tier[z * n + x];
					bool b = L.PlayEdge(x, z) < 6;
					if (!b && f.Water != null && L.Biome.Water && f.Water[z * n + x]) b = true;
					if (!b && L.Rivers.Count > 0 && L.RiverDistance(p) < 24 && !fords.Any(q => V2.Dist(q, p) < 34)) b = true;
					if (!b && L.Lake.HasValue && V2.Dist(p, L.Lake.Value) < L.CraterR + 18) b = true;
					blocked[j * m + i] = b;
					nearEdge[j * m + i] = f.TierEdge != null && f.TierEdge[x, z] < 9;
				}
			});
			var rampAt = new bool[m * m];
			var ramps = new List<(V2 a, V2 b, double w)>();
			f.LanePaths = new List<List<V2>>();

			// one lane per orbit, main lanes first
			var done = new List<(V2, V2)>();
			bool Same(V2 a, V2 b, V2 c, V2 d) => (V2.Dist(a, c) < 2 && V2.Dist(b, d) < 2) || (V2.Dist(a, d) < 2 && V2.Dist(b, c) < 2);
			var lanes = L.LaneGraph.OrderByDescending(l => l.Width).ThenBy(l => V2.Dist(l.A, l.B)).ToList();
			int cut = 0;
			foreach (var lane in lanes)
			{
				var ia = sym.Images(lane.A); var ib = sym.Images(lane.B);
				bool seen = false;
				for (int k = 0; k < ia.Length && !seen; k++) seen = done.Any(d => Same(d.Item1, d.Item2, ia[k], ib[k]));
				if (seen) continue;
				done.Add((lane.A, lane.B));
				var path = Route(lane.A, lane.B, m, C, ct, blocked, nearEdge, rampAt);
				if (path == null) { log($"no route for a lane {lane.A} -> {lane.B}"); continue; }
				f.LanePaths.Add(path.Select(c => new V2(c % m * C, c / m * C)).ToList());
				if (Generator.Debug) log($"route {lane.A} -> {lane.B}: tiers " + string.Join("", path.Select(c => ct[c]).Where((t, i) => i == 0 || ct[path[i - 1]] != t)));
				// tier changes along the route; changes close together (a thin
				// band of one tier between two others) become one long ramp
				var xs = new List<(V2 p, int from, int to)>();
				for (int q = 1; q < path.Count; q++)
				{
					int c0 = path[q - 1], c1 = path[q];
					if (ct[c0] == ct[c1] || (rampAt[c0] && rampAt[c1])) continue;
					xs.Add((new V2((c0 % m + c1 % m) * C * 0.5, (c0 / m + c1 / m) * C * 0.5), ct[c0], ct[c1]));
				}
				double LenFor(int lo, int hi) { double l = 0; for (int t = lo; t < hi; t++) l += L.Lifts[t]; return Math.Max(30, l / Math.Tan(15 * Math.PI / 180)) + 8; }
				var groups = new List<(V2 p0, V2 p1, int from, int to)>();
				foreach (var x in xs)
				{
					if (groups.Count > 0)
					{
						var g = groups[groups.Count - 1];
						bool sameWay = Math.Sign(g.to - g.from) == Math.Sign(x.to - x.from) && g.to == x.from;
						var gd = f.TierDist[Math.Max(x.from, x.to)];
						var gx = new V2(gd.Sample(x.p.X + 3, x.p.Z) - gd.Sample(x.p.X - 3, x.p.Z), gd.Sample(x.p.X, x.p.Z + 3) - gd.Sample(x.p.X, x.p.Z - 3)).Normalized;
						var sep = x.p - g.p1;
						bool across = sep.Length < 3 || Math.Abs(V2.Dot(sep.Normalized, gx)) > 0.6;
						if (sameWay && across && V2.Dist(g.p1, x.p) < 0.5 * (LenFor(Math.Min(g.from, g.to), Math.Max(g.from, g.to)) + LenFor(Math.Min(x.from, x.to), Math.Max(x.from, x.to))))
						{
							groups[groups.Count - 1] = (g.p0, x.p, g.from, x.to);
							continue;
						}
					}
					groups.Add((x.p, x.p, x.from, x.to));
				}
				foreach (var gr in groups)
				{
					int lo = Math.Min(gr.from, gr.to), hi = Math.Max(gr.from, gr.to);
					var pLo = gr.to > gr.from ? gr.p0 : gr.p1;
					var pHi = gr.to > gr.from ? gr.p1 : gr.p0;
					var P = (pLo + pHi) * 0.5;
					// uphill, square to the cliffs it climbs
					V2 Grad(int level, V2 q)
					{
						var dg = f.TierDist[level];
						return new V2(dg.Sample(q.X + 3, q.Z) - dg.Sample(q.X - 3, q.Z), dg.Sample(q.X, q.Z + 3) - dg.Sample(q.X, q.Z - 3));
					}
					var dir = Grad(hi, pHi) + Grad(lo + 1, pLo);
					if (dir.Length < 0.5) dir = V2.Dist(pLo, pHi) > 4 ? pHi - pLo : new V2(0, 1);
					dir = dir.Normalized;
					// the ramp sits where it fits: as much of it on the high side as the
					// plateau has room for, the rest built out onto the low side
					double len = LenFor(lo, hi);
					double roomHi = Room(f, n, pHi, dir, hi, L), roomLo = Room(f, n, pLo, dir * -1, lo, L);
					double hiPart = Math.Max(4, Math.Min(len * 0.5, roomHi - 10));
					double loPart = Math.Max(len - hiPart, 12);
					if (loPart > roomLo - 6 && roomHi - 10 > hiPart) { double more = Math.Min(loPart - (roomLo - 6), roomHi - 10 - hiPart); hiPart += more; loPart -= more; }
					var A = pLo - dir * loPart; var B = pHi + dir * hiPart;
					var imA = sym.Images(A); var imB = sym.Images(B);
					for (int k = 0; k < imA.Length; k++)
					{
						var c = (imA[k] + imB[k]) * 0.5;
						if (ramps.Any(r => V2.Dist((r.a + r.b) * 0.5, c) < 14)) continue;
						ramps.Add((imA[k], imB[k], lane.Width));
						// the ramp's running surface counts as already crossed
						var ra = imA[k]; var rb = imB[k];
						int ci = (int)Math.Round(c.X / C), cj = (int)Math.Round(c.Z / C);
						int rr = (int)Math.Ceiling((len * 0.5 + lane.Width) / C);
						for (int dj = -rr; dj <= rr; dj++)
							for (int di = -rr; di <= rr; di++)
							{
								int x = ci + di, z = cj + dj;
								if (x < 0 || z < 0 || x >= m || z >= m) continue;
								if (Layout.SegDist(new V2(x * C, z * C), ra, rb) <= lane.Width * 0.4) rampAt[z * m + x] = true;
							}
						cut++;
					}
				}
			}
			log($"{cut} ramps over {done.Count} lane routes");
			foreach (var r in ramps) CarveRamp(H, f, r.a, r.b, r.w, nEdge, nMid, comp);
		}

		/// Where the lakes and sea go (from the tier field: the lowest low
		/// ground, pulled down near the coast and behind bases), then land
		/// bridges wherever water would cut a start or a resource site off
		/// from the others.
		static void PlanWater(Layout L, TerrainFields f, int n)
		{
			if (L.WaterShare <= 0 && L.Coast <= 0 && L.Moat <= 0) return;
			var sym = L.Sym;
			double kk = L.S / 512.0;
			Grid bias = null;
			if (L.Coast > 0 || L.Moat > 0)
			{
				// worked out on a coarse grid at every image (max), so it is symmetric
				int step = 4, m = (n - 1) / step + 1;
				var coarse = new Grid(m);
				Parallel.For(0, m, j =>
				{
					for (int i = 0; i < m; i++) coarse[i, j] = (float)L.WaterBias(new V2(i * step, j * step));
				});
				bias = new Grid(n).Fill((x, z) => coarse.Sample(x / (double)step, z / (double)step));
			}
			var water = L.Tiers.Water(sym, f.Tier, bias, 2500 * kk, 900 * kk, 12 * Math.Sqrt(kk), 9 * Math.Sqrt(kk));
			int bridges = Bridge(L, f, water, n);
			int cells = 0, inPlay = 0;
			for (int z = 0; z < n; z += 4)
				for (int x = 0; x < n; x += 4)
					if (L.PlayEdge(x, z) >= 0) { inPlay++; if (water[z * n + x]) cells++; }
			if (cells == 0) return;
			f.Water = water;
			var t = new int[water.Length];
			for (int i = 0; i < t.Length; i++) t[i] = water[i] ? 1 : 0;
			f.WaterDist = TierField.SignedDistance(t, n, 1);
			L.Notes.Add($"water: {100.0 * cells / inPlay:0}% of the play area{(bridges > 0 ? $", {bridges} land bridge(s)" : "")}");
		}

		/// Joins every start and resource site to the first start's land by
		/// the shortest crossing over water, raised as an isthmus 30-40 m wide
		/// at each symmetry image. Returns the number of bridges.
		static int Bridge(Layout L, TerrainFields f, bool[] water, int n)
		{
			const int C = 4;
			int m = (n - 1) / C + 1;
			var sym = L.Sym;
			var targets = L.Spawns.Concat(L.Sites.Select(st => st.C)).ToList();
			int made = 0;
			for (int iter = 0; iter < 24; iter++)
			{
				var land = new bool[m * m];
				for (int j = 0; j < m; j++)
					for (int i = 0; i < m; i++)
						land[j * m + i] = !water[j * C * n + i * C] && L.PlayEdge(i * C, j * C) >= 4;
				int Cell(V2 p) => Math.Max(0, Math.Min(m - 1, (int)Math.Round(p.Z / C))) * m + Math.Max(0, Math.Min(m - 1, (int)Math.Round(p.X / C)));
				// land reachable from the first start
				var main = new bool[m * m];
				var st = new Stack<int>();
				int s0 = Cell(L.Spawns[0]);
				main[s0] = true; st.Push(s0);
				while (st.Count > 0)
				{
					int u = st.Pop(), ux = u % m, uz = u / m;
					void Go(int v) { if (land[v] && !main[v]) { main[v] = true; st.Push(v); } }
					if (ux > 0) Go(u - 1); if (ux < m - 1) Go(u + 1);
					if (uz > 0) Go(u - m); if (uz < m - 1) Go(u + m);
				}
				var cut = targets.FirstOrDefault(p => !main[Cell(p)]);
				if (cut.X == 0 && cut.Z == 0) break;
				// cheapest way from the target to the main land: water costs, land is nearly free
				int goal = Cell(cut);
				var dist = new float[m * m]; var prev = new int[m * m];
				for (int i = 0; i < dist.Length; i++) { dist[i] = float.MaxValue; prev[i] = -1; }
				var heap = new MinHeap();
				dist[goal] = 0; heap.Push(goal, 0);
				int reached = -1;
				while (heap.Count > 0)
				{
					var (u, du) = heap.Pop();
					if (du > dist[u]) continue;
					if (main[u]) { reached = u; break; }
					int ux = u % m, uz = u / m;
					for (int dz = -1; dz <= 1; dz++)
						for (int dx = -1; dx <= 1; dx++)
						{
							if (dx == 0 && dz == 0) continue;
							int vx = ux + dx, vz = uz + dz;
							if (vx < 0 || vz < 0 || vx >= m || vz >= m) continue;
							int v = vz * m + vx;
							if (L.PlayEdge(vx * C, vz * C) < 30) continue;
							float w = (dx != 0 && dz != 0 ? 1.4142f : 1f) * (land[v] ? 0.15f : 1f);
							if (du + w < dist[v]) { dist[v] = du + w; prev[v] = u; heap.Push(v, du + w); }
						}
				}
				if (reached < 0) { L.Notes.Add($"water: no bridge to {cut}"); break; }
				// raise the crossing (and its images) out of the water: a causeway
				// that swells and narrows along its length and flares where it
				// meets the shore, like a spit or a shoal
				double baseHalf = 16 + 6 * Math.Sqrt(L.S / 512.0);
				var path = new List<int>();
				for (int c = reached; c >= 0; c = prev[c]) path.Add(c);
				var wobble = new Noise(L.Options.Seed, "bridge" + made);
				for (int pi = 0; pi < path.Count; pi++)
				{
					int c = path[pi];
					if (land[c]) continue;
					int toShore = int.MaxValue;
					for (int pj = 0; pj < path.Count; pj++) if (land[path[pj]]) toShore = Math.Min(toShore, Math.Abs(pj - pi));
					double flare = 1 + 0.9 * Math.Max(0, 1 - toShore * C / 30.0);
					double half = baseHalf * (0.8 + 0.45 * (wobble.Fbm(pi * C, 0, 60, 2) + 0.5)) * flare;
					int rr = (int)Math.Ceiling(half);
					foreach (var q in sym.Images(new V2(c % m * C, c / m * C)))
					{
						int qx = (int)Math.Round(q.X), qz = (int)Math.Round(q.Z);
						for (int dz = -rr; dz <= rr; dz++)
							for (int dx = -rr; dx <= rr; dx++)
							{
								int x = qx + dx, z = qz + dz;
								if (x < 0 || z < 0 || x >= n || z >= n || dx * dx + dz * dz > half * half) continue;
								water[z * n + x] = false;
							}
					}
				}
				made++;
			}
			return made;
		}

		/// Lake and sea beds, and the shores around them: a shelving bed
		/// that deepens away from the shore, and beaches that rise to the
		/// ground, wide in places and short and rocky in others. Only low
		/// ground is shaped, so where a plateau meets the water its cliff
		/// drops straight in. Without water (frozen biomes) the beds are flat
		/// ice a few metres below the ground.
		static void CarveWater(Layout L, Grid H, TerrainFields f, Grid nLow, Grid nMid, Grid nEdge, float comp)
		{
			int n = H.N;
			bool wet = L.Biome.Water;
			float wl = (float)Generator.WaterLevel, G = (float)L.Ground;
			float kk = (float)Math.Sqrt(L.S / 512.0);
			var held = L.Tiers.Held;
			float top = wet ? wl + 0.6f : G - 3.2f;
			Parallel.For(0, n, z =>
			{
				for (int x = 0; x < n; x++)
				{
					int i = z * n + x;
					float wd = f.WaterDist.D[i] + 3 * comp * nEdge.D[i];
					if (wd > 0)
					{
						float bed = wet
							? wl - 0.7f - 2.3f * Grid.Smoothstep(0, 10, wd) - 6.5f * Grid.Smoothstep(10, 80 * kk, wd) + 0.8f * comp * nMid.D[i]
							: G - 3.2f + 0.15f * comp * nMid.D[i];
						H.D[i] = Math.Min(H.D[i], bed);
						continue;
					}
					if (f.Tier[i] != 0) continue;
					float e = -wd;
					// beach width: long sandy shelves in places, short banks in others;
					// never across an anchored site or base
					float W = (40 + 60 * Grid.Clamp01(0.5f + 0.9f * comp * nLow.D[i])) * kk * (1 - 0.6f * held.D[i]);
					if (e >= W) continue;
					// a flat strand at the water, then a long rise (slope at most ~18
					// degrees on the long shores; the short ones read as rocky banks)
					float u = Grid.Clamp01(e / W);
					float t = u < 0.12f ? 0.04f * u / 0.12f : 0.04f + 0.96f * Grid.Smoothstep(0.12f, 1, u);
					float target = top + (H.D[i] - top) * t;
					H.D[i] = Math.Min(H.D[i], target);
				}
			});
		}

		/// How far (metres) from p along dir the ground stays on `tier`.
		static double Room(TerrainFields f, int n, V2 p, V2 dir, int tier, Layout L)
		{
			for (double d = 4; d < 160; d += 2)
			{
				var q = p + dir * d;
				int x = (int)Math.Round(q.X), z = (int)Math.Round(q.Z);
				if (x < 0 || z < 0 || x >= n || z >= n || L.PlayEdge(x, z) < 0) return d;
				if (f.Tier[z * n + x] != tier) return d;
				if (f.Water != null && f.Water[z * n + x]) return d;
			}
			return 160;
		}

		/// Dijkstra from a to b over the coarse grid; null if unreachable.
		static List<int> Route(V2 a, V2 b, int m, int C, int[] ct, bool[] blocked, bool[] nearEdge, bool[] rampAt)
		{
			int Cell(V2 p) => Math.Max(0, Math.Min(m - 1, (int)Math.Round(p.Z / C))) * m + Math.Max(0, Math.Min(m - 1, (int)Math.Round(p.X / C)));
			int s = Cell(a), goal = Cell(b);
			var dist = new float[m * m]; var prev = new int[m * m];
			for (int i = 0; i < dist.Length; i++) { dist[i] = float.MaxValue; prev[i] = -1; }
			var heap = new MinHeap();
			dist[s] = 0; heap.Push(s, 0);
			const float Climb = 18;
			while (heap.Count > 0)
			{
				var (u, du) = heap.Pop();
				if (du > dist[u]) continue;
				if (u == goal) break;
				int ux = u % m, uz = u / m;
				for (int dz = -1; dz <= 1; dz++)
					for (int dx = -1; dx <= 1; dx++)
					{
						if (dx == 0 && dz == 0) continue;
						int vx = ux + dx, vz = uz + dz;
						if (vx < 0 || vz < 0 || vx >= m || vz >= m) continue;
						int v = vz * m + vx;
						if (blocked[v] && v != goal) continue;
						float w = dx != 0 && dz != 0 ? 1.4142f : 1f;
						if (ct[v] != ct[u] && !(rampAt[v] && rampAt[u])) w += Climb * Math.Abs(ct[v] - ct[u]);
						// keep off cliff feet and tops, except on a ramp
						else if (nearEdge[v] && !rampAt[v]) w += 3;
						float nd = du + w;
						if (nd < dist[v]) { dist[v] = nd; prev[v] = u; heap.Push(v, nd); }
					}
			}
			if (prev[goal] < 0 && goal != s) return null;
			var path = new List<int>();
			for (int c = goal; c >= 0; c = prev[c]) path.Add(c);
			path.Reverse();
			return path;
		}

		sealed class MinHeap
		{
			readonly List<(int id, float k)> h = new List<(int, float)>();
			public int Count => h.Count;
			public void Push(int id, float k)
			{
				h.Add((id, k));
				int i = h.Count - 1;
				while (i > 0) { int p = (i - 1) / 2; if (h[p].k <= h[i].k) break; (h[p], h[i]) = (h[i], h[p]); i = p; }
			}
			public (int, float) Pop()
			{
				var top = h[0];
				h[0] = h[h.Count - 1]; h.RemoveAt(h.Count - 1);
				int i = 0;
				while (true)
				{
					int l = 2 * i + 1, r = l + 1, s = i;
					if (l < h.Count && h[l].k < h[s].k) s = l;
					if (r < h.Count && h[r].k < h[s].k) s = r;
					if (s == i) break;
					(h[s], h[i]) = (h[i], h[s]); i = s;
				}
				return top;
			}
		}

		/// A ramp from a (low end) to b (high end): the ground between rises
		/// evenly from the height at a to the height at b, blending out past
		/// both ends and down flanks that widen with the height difference.
		static void CarveRamp(Grid H, TerrainFields f, V2 a, V2 b, double width, Grid nEdge, Grid nMid, float comp)
		{
			float Avg(V2 c) { float s = 0; int k = 0; for (int dz = -5; dz <= 5; dz += 5) for (int dx = -5; dx <= 5; dx += 5) { s += H.Sample(c.X + dx, c.Z + dz); k++; } return s / k; }
			float ha = Avg(a), hb = Avg(b);
			var d = b - a; double l2 = V2.Dot(d, d), len = Math.Sqrt(l2);
			double hw = width / 2;
			double reach = hw + 10 + 1.4 * Math.Abs(hb - ha);
			Stamp(H, a + d * 0.5, len / 2 + reach, (x, z, h) =>
			{
				var p = new V2(x, z);
				double t = V2.Dot(p - a, d) / l2;
				var q = a + d * Math.Max(0, Math.Min(1, t));
				float lat = (float)V2.Dist(p, q) + 6 * comp * nEdge[x, z];
				float tt = Grid.Clamp01((float)t);
				// a fan: wide where it spills onto the low ground, narrower at the top
				float hwt = (float)hw * (1.3f - 0.4f * tt);
				// eased so it meets the ground at both ends without a kink
				float e = tt * tt * (3 - 2 * tt);
				float R = ha + (hb - ha) * (0.35f * e + 0.65f * tt) + 0.7f * comp * nMid[x, z];
				float diff = Math.Abs(R - h);
				float along = Grid.Smoothstep(-0.4f, -0.05f, (float)t) * (1 - Grid.Smoothstep(1.02f, 1.25f, (float)t));
				float w = (1 - Grid.Smoothstep(hwt - 4, hwt + 5 + 1.2f * diff, lat)) * along;
				if (w <= 0) return h;
				float run = (1 - Grid.Smoothstep(hwt * 0.5f, hwt, lat)) * along;
				f.RampMask[x, z] = Math.Max(f.RampMask[x, z], run);
				f.Protect[x, z] = Math.Max(f.Protect[x, z], w);
				return h + (R - h) * w;
			});
		}

		static float Lerp(float[] a, float t)
		{
			int i = Math.Max(0, Math.Min(a.Length - 2, (int)t));
			float fr = Grid.Clamp01(t - i);
			return a[i] + (a[i + 1] - a[i]) * fr;
		}

		static void CarveRivers(Layout L, Grid H, TerrainFields f, Grid nMid, Grid nDet, Grid nEdge, float comp)
		{
			int n = H.N;
			float G = (float)L.Ground;
			bool water = L.Biome.Water;
			// beds sit below the water line when there is water; a dry
			// ravine otherwise (frozen or arid), walled by cliffs
			float bedLevel = water ? 11f : G - 12;
			float fordLevel = water ? 22.4f : G - 9;
			var dist = new Grid(n, 9999);
			var along = new Grid(n);
			var crossing = new Grid(n);
			double reach = 140;
			var rw = new Noise(L.Options.Seed, "riverwidth");
			foreach (var r in L.Rivers)
			{
				int mid = r.Mid;
				// width varies along the river, the same at +t and -t so every symmetry keeps it
				Func<float, float> Wf = t => 1 + 0.42f * rw.Fbm(Math.Abs(t), 0.5, 110, 2) * 1.6f;
				for (int i = 0; i + 1 < r.Points.Count; i++)
				{
					var a = r.Points[i]; var b = r.Points[i + 1];
					int x0 = Math.Max(0, (int)(Math.Min(a.X, b.X) - reach)), x1 = Math.Min(n - 1, (int)(Math.Max(a.X, b.X) + reach));
					int z0 = Math.Max(0, (int)(Math.Min(a.Z, b.Z) - reach)), z1 = Math.Min(n - 1, (int)(Math.Max(a.Z, b.Z) + reach));
					if (x0 > x1 || z0 > z1) continue;
					var d = b - a; double l2 = V2.Dot(d, d);
					double tBase = (i - mid) * 2.0;
					int ii = i;
					Parallel.For(z0, z1 + 1, z =>
					{
						for (int x = x0; x <= x1; x++)
						{
							var p = new V2(x, z);
							double t = Math.Max(0, Math.Min(1, V2.Dot(p - a, d) / l2));
							double dd = V2.Dist(p, a + d * t);
							int idx = z * n + x;
							if (dd < dist.D[idx]) { dist.D[idx] = (float)dd; along.D[idx] = (float)(tBase + t * 2); }
						}
					});
				}
				// each river's crossings use its own along-coordinate
				for (int idx = 0; idx < n * n; idx++)
				{
					if (dist.D[idx] > reach) continue;
					int x = idx % n, z = idx / n;
					float wf = Math.Max(0.65f, Math.Min(1.5f, Wf(along.D[idx])));
					float dn = (dist.D[idx] + 7 * comp * nEdge[x, z] + 3 * comp * nDet[x, z]) / wf;
					float tpos = along.D[idx] + 12 * comp * nEdge[x, z];
					float canyon = bedLevel + 1.5f * comp * nMid[x, z] + (G + 4 - bedLevel) * Grid.Smoothstep(13, 24, dn) + Grid.Smoothstep(24, 60, dn) * 200;
					float floor = canyon;
					float cross = 0;
					// fords and the centre crossing: wobbly oval shoals with gravel bars,
					// rising to the banks on every side
					float blob = 0.28f * comp * nMid[x, z] + 0.08f * nDet[x, z];
					foreach (var t0 in r.Fords)
					{
						float dt = Math.Abs(tpos - (float)t0);
						float e = (float)Math.Sqrt((dn / 27f) * (dn / 27f) + (dt / 19f) * (dt / 19f)) + blob;
						float top = fordLevel + 0.7f * comp * nMid[x, z] + 0.35f * nDet[x, z];
						float v = top + 26f * Math.Max(0, e - 1) + Grid.Smoothstep(80, 120, dn) * 400;
						floor = Math.Min(Math.Max(floor, top - 4 * Math.Max(0, e - 1)), v);
						cross = Math.Max(cross, Grid.Smoothstep(1.6f, 0.9f, e));
					}
					if (r.Centre > 0)
					{
						float at = Math.Abs(tpos);
						float rc = (float)V2.Dist(new V2(x, z), new V2(L.Cx, L.Cx));
						float isl = 3.5f * Grid.Smoothstep(44, 8, rc);
						float e = (float)Math.Sqrt((dn / 30f) * (dn / 30f) + (at / ((float)r.Centre + 2)) * (at / ((float)r.Centre + 2))) + blob;
						float top = fordLevel + 0.4f + isl + 0.7f * comp * nMid[x, z] + 0.35f * nDet[x, z];
						float v = top + 26f * Math.Max(0, e - 1) + Grid.Smoothstep(80, 120, dn) * 400;
						floor = Math.Min(Math.Max(floor, top - 4 * Math.Max(0, e - 1)), v);
						cross = Math.Max(cross, Grid.Smoothstep(1.6f, 0.9f, e));
					}
					float h = Math.Min(H.D[idx], floor);
					// stepped canyon walls away from the crossings
					if (dn > 11 && dn < 30 && cross < 0.2f && L.Biome.Strata > 0) h = Math.Max(Terrace(h, 5f, 0.7f), h - 2f);
					H.D[idx] = h;
					crossing.D[idx] = Math.Max(crossing.D[idx], cross);
				}
			}
			f.RiverDist = dist;
			f.Crossing = crossing;
		}

		// ---------------------------------------------------- helpers

		/// Applies fn to every cell within `radius` of c.
		public static void Stamp(Grid g, V2 c, double radius, Func<int, int, float, float> fn)
		{
			int n = g.N;
			int x0 = Math.Max(0, (int)(c.X - radius)), x1 = Math.Min(n - 1, (int)Math.Ceiling(c.X + radius));
			int z0 = Math.Max(0, (int)(c.Z - radius)), z1 = Math.Min(n - 1, (int)Math.Ceiling(c.Z + radius));
			if (x0 > x1 || z0 > z1) return;
			Parallel.For(z0, z1 + 1, z =>
			{
				for (int x = x0; x <= x1; x++) g.D[z * n + x] = fn(x, z, g.D[z * n + x]);
			});
		}

		/// Harmonics that wobble a circle into a natural outline.
		public static double[] Wobble(long seed, int featureSeed)
		{
			var r = new Rng(seed, "wobble" + featureSeed);
			var w = new double[10];
			for (int i = 0; i < 10; i += 2) { w[i] = r.Range(-1, 1); w[i + 1] = r.Range(0, 2 * Math.PI); }
			return w;
		}

		/// Signed distance-ish to a wobbled circle (negative inside). The
		/// offset is taken back into the generated copy's frame, so every
		/// symmetry image gets the same outline turned or mirrored with it.
		public static double Blob(Symmetry sym, int img, int x, int z, V2 c, double radius, double wobble, double[] w, double aspect = 1, double angle = 0)
		{
			var o = sym.ToDomainOffset(img, new V2(x - c.X, z - c.Z));
			if (aspect != 1)
			{
				double ca = Math.Cos(angle), sa = Math.Sin(angle);
				o = new V2((o.X * ca + o.Z * sa) / aspect, -o.X * sa + o.Z * ca);
			}
			double d = o.Length;
			double ang = Math.Atan2(o.Z, o.X);
			double s = 0;
			for (int k = 0; k < 5; k++) s += w[2 * k] * Math.Cos((k + 2) * ang + w[2 * k + 1]) / (k + 2);
			return d - radius * (1 + wobble * s);
		}

		static float Hyp(float a, float b) => (float)Math.Sqrt(a * a + b * b);

		public static float Terrace(float h, float step, float sharp)
		{
			float k = h / step;
			float fl = (float)Math.Floor(k);
			float fr = k - fl;
			fr = fr < sharp ? fr / sharp * 0.25f : 0.25f + (fr - sharp) / (1 - sharp) * 0.75f;
			return (fl + fr) * step;
		}
	}
}
