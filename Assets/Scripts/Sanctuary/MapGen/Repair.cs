// The safety net after sculpting: on the finished heightmap, anything a
// ground unit can't reach from the first spawn (an alloy, another spawn) gets
// a ramp cut along the cheapest route to it, where every unwalkable stretch
// on that route is replaced by an even slope long enough to stay walkable.
// Ramps are cut at every symmetry image, so the map stays fair.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Sanctuary.MapGen
{
	public static class Repair
	{
		public static int Run(Layout L, TerrainFields f, double water, bool hasWater, Action<string> log)
		{
			var H = f.H;
			int n = H.N, a0 = (int)L.A + 2, a1 = (int)(L.A + L.S) - 2;
			int cuts = 0;
			// routes cut towards each target: one still out of reach after a
			// few (its ground fails these stricter checks, the edge or a slope)
			// is left to the final checks rather than cut at forever
			// (counted per call: the generator calls again after re-levelling
			// the pads, which often opens the way)
			var tries = new Dictionary<int, int>();
			const int MaxTries = 3;
			int Tries(int i) => tries.TryGetValue(i, out int c) ? c : 0;
			int maxIter = Math.Min(80, 10 + (L.AllAlloys.Count() + L.Spawns.Count) / (3 * L.Sym.Order));
			for (int iter = 0; iter < maxIter; iter++)
			{
				var slope = H.SlopeDegrees(1);
				float limit = Validate.WalkableSlope - 3;
				bool In(int x, int z) => x >= 0 && z >= 0 && x < n && z < n && L.PlayEdge(x, z) >= 2;
				bool Wet(int x, int z) => hasWater && H[x, z] <= water + 0.5;
				bool Walk(int x, int z) => In(x, z) && !Wet(x, z) && slope[x, z] <= limit;

				int s0 = Idx(L.Spawns[0], n);
				// per-cell masks, built in parallel: 1 = inside, 2 = also dry,
				// 4 = also walkable
				var mask = new byte[n * n];
				System.Threading.Tasks.Parallel.For(0, n, z =>
				{
					for (int x = 0; x < n; x++)
					{
						if (!In(x, z)) continue;
						byte m = 1;
						if (!Wet(x, z)) { m |= 2; if (slope[x, z] <= limit) m |= 4; }
						mask[z * n + x] = m;
					}
				});
				// walkable reach from the spawn
				var reach = new bool[n * n];
				var stack = new int[1024]; int sp = 0;
				stack[sp++] = s0; reach[s0] = true;
				while (sp > 0)
				{
					int i = stack[--sp], x = i % n, z = i / n;
					for (int k = 0; k < 8; k++)
					{
						int xx = x + DX[k], zz = z + DZ[k];
						if ((uint)xx >= (uint)n || (uint)zz >= (uint)n) continue;
						int j = zz * n + xx;
						if (!reach[j] && (mask[j] & 4) != 0)
						{
							reach[j] = true;
							if (sp == stack.Length) Array.Resize(ref stack, sp * 2);
							stack[sp++] = j;
						}
					}
				}
				bool Reached(V2 p)
				{
					int cx = (int)Math.Round(p.X), cz = (int)Math.Round(p.Z);
					for (int dz = -2; dz <= 2; dz++) for (int dx = -2; dx <= 2; dx++) if (In(cx + dx, cz + dz) && reach[(cz + dz) * n + cx + dx]) return true;
					return false;
				}
				var targets = L.AllAlloys.Concat(L.Spawns.Skip(1)).Where(p => !Reached(p) && Tries(Idx(p, n)) < MaxTries).ToList();
				if (targets.Count == 0) { if (cuts > 0) log($"repair: {cuts} ramps cut"); return cuts; }

				// cheapest route out of the reached area where unwalkable ground
				// costs extra (water and the outside are closed): a search from
				// every cell on the reached area's edge at once, so it only
				// explores the unreached part, stopping once every target is settled.
				var dist = new float[n * n]; var prev = new int[n * n];
				Array.Fill(dist, float.MaxValue); Array.Fill(prev, -1);
				var isTarget = new bool[n * n];
				int left = 0;
				foreach (var p in targets) if (!isTarget[Idx(p, n)]) { isTarget[Idx(p, n)] = true; left++; }
				var heap = new PathFind.Heap(1 << 16);
				for (int z = 0; z < n; z++)
					for (int x = 0, i = z * n; x < n; x++, i++)
					{
						if (!reach[i]) continue;
						bool edge = false;
						for (int k = 0; k < 8 && !edge; k++)
						{
							int xx = x + DX[k], zz = z + DZ[k];
							edge = (uint)xx < (uint)n && (uint)zz < (uint)n && !reach[zz * n + xx] && (mask[zz * n + xx] & 2) != 0;
						}
						if (edge) { dist[i] = 0; heap.Push(0, i); }
					}
				while (heap.Count > 0 && left > 0)
				{
					heap.Pop(out float du, out int u);
					if (du > dist[u]) continue;
					if (isTarget[u]) left--;
					int x = u % n, z = u / n;
					for (int k = 0; k < 8; k++)
					{
						int xx = x + DX[k], zz = z + DZ[k];
						if ((uint)xx >= (uint)n || (uint)zz >= (uint)n) continue;
						int v = zz * n + xx;
						byte m = mask[v];
						if ((m & 2) == 0 || reach[v]) continue;
						float w = (k < 4 ? 1f : 1.4142f) * ((m & 4) != 0 ? 1f : 14f);
						float nd = du + w;
						if (nd < dist[v]) { dist[v] = nd; prev[v] = u; heap.Push(nd, v); }
					}
				}

				// the walkable ground nobody reaches yet, in separate patches
				var comp = new int[n * n];
				int comps = 0;
				for (int s0i = 0; s0i < comp.Length; s0i++)
				{
					if (comp[s0i] != 0 || reach[s0i] || (mask[s0i] & 4) == 0) continue;
					comps++;
					comp[s0i] = comps; sp = 0; stack[sp++] = s0i;
					while (sp > 0)
					{
						int i = stack[--sp], x = i % n, z = i / n;
						for (int k = 0; k < 8; k++)
						{
							int xx = x + DX[k], zz = z + DZ[k];
							if ((uint)xx >= (uint)n || (uint)zz >= (uint)n) continue;
							int j = zz * n + xx;
							if (comp[j] == 0 && !reach[j] && (mask[j] & 4) != 0)
							{
								comp[j] = comps;
								if (sp == stack.Length) Array.Resize(ref stack, sp * 2);
								stack[sp++] = j;
							}
						}
					}
				}
				int PatchOf(V2 p)
				{
					int cx = (int)Math.Round(p.X), cz = (int)Math.Round(p.Z);
					for (int dz = -2; dz <= 2; dz++) for (int dx = -2; dx <= 2; dx++)
						if (In(cx + dx, cz + dz) && comp[(cz + dz) * n + cx + dx] > 0) return comp[(cz + dz) * n + cx + dx];
					return -1 - Idx(p, n);
				}

				// one ramp route per unreachable patch, to its nearest target,
				// nearest patches first (a patch a route of this pass already
				// runs through, or an image of one, needs no route of its own)
				var linked = new HashSet<int>();
				var inPatch = targets.GroupBy(PatchOf).ToDictionary(g => g.Key, g => g.Select(p => Idx(p, n)).ToList());
				var ixs = new int[L.Sym.Order]; var izs = new int[L.Sym.Order];
				int routed = 0;
				foreach (var t in targets.OrderBy(p => dist[Idx(p, n)]))
				{
					int ti = Idx(t, n);
					if (prev[ti] < 0) continue;
					if (linked.Contains(PatchOf(t))) continue;
					var path = new List<int>();
					for (int c = ti; c >= 0; c = prev[c]) path.Add(c);
					path.Reverse();
					// a route through a patch an earlier route of this pass links
					// is cut only beyond it (the earlier route brings it in reach)
					int from = path.FindLastIndex(c => comp[c] > 0 && linked.Contains(comp[c]));
					if (from > 0) path.RemoveRange(0, from);
					// a try counts for every target in the patch: if this route
					// doesn't bring the patch in reach, none of them is closer
					foreach (int other in inPatch[PatchOf(t)]) tries[other] = Tries(other) + 1;
					linked.Add(PatchOf(t));
					foreach (int c in path)
					{
						L.Sym.IndexImages(n, c % n, c / n, ixs, izs);
						for (int k = 0; k < ixs.Length; k++) { int ci = comp[izs[k] * n + ixs[k]]; if (ci > 0) linked.Add(ci); }
					}
					foreach (var img in L.Sym.Images(t)) linked.Add(PatchOf(img));
					routed++;
					var pts = path.Select(c => new V2(c % n, c / n)).ToList();
					// unwalkable runs along the route
					int q = 0;
					while (q < pts.Count)
					{
						if (Walk((int)pts[q].X, (int)pts[q].Z)) { q++; continue; }
						int r0 = Math.Max(0, q - 1);
						while (q < pts.Count && !Walk((int)pts[q].X, (int)pts[q].Z)) q++;
						int r1 = Math.Min(pts.Count - 1, q);
						float h0 = H.Sample(pts[r0].X, pts[r0].Z), h1 = H.Sample(pts[r1].X, pts[r1].Z);
						double need = Math.Abs(h1 - h0) / Math.Tan(13 * Math.PI / 180) + 8;
						// lengthen the stretch along the route until it is long enough
						while (V2.Dist(pts[r0], pts[r1]) < need && (r0 > 0 || r1 < pts.Count - 1))
						{
							if (r0 > 0) r0--;
							if (r1 < pts.Count - 1 && V2.Dist(pts[r0], pts[r1]) < need) r1++;
						}
						var A = pts[r0]; var B = pts[r1];
						if (H.Sample(A.X, A.Z) > H.Sample(B.X, B.Z)) (A, B) = (B, A);
						var ia = L.Sym.Images(A); var ib = L.Sym.Images(B);
						for (int k = 0; k < ia.Length; k++) Cut(H, f, ia[k], ib[k], 22);
						cuts++;
					}
				}
				if (routed == 0) { log($"repair: no route at all to {targets[0]}"); return cuts; }
				L.Sym.EnforceAverage(H);
			}
			log($"repair: {cuts} ramps cut");
			return cuts;
		}

		static readonly int[] DX = { 1, -1, 0, 0, 1, 1, -1, -1 };
		static readonly int[] DZ = { 0, 0, 1, -1, 1, -1, 1, -1 };
		static int Idx(V2 p, int n) => (int)Math.Round(p.Z) * n + (int)Math.Round(p.X);

		/// An even slope from a (low) to b (high), blended out over its flanks.
		static void Cut(Grid H, TerrainFields f, V2 a, V2 b, double width)
		{
			float ha = H.Sample(a.X, a.Z), hb = H.Sample(b.X, b.Z);
			var d = b - a; double l2 = Math.Max(1, V2.Dot(d, d)), len = Math.Sqrt(l2);
			double hw = width / 2;
			Terrain.Stamp(H, a + d * 0.5, len / 2 + hw + 12 + Math.Abs(hb - ha), (x, z, h) =>
			{
				var p = new V2(x, z);
				double t = V2.Dot(p - a, d) / l2;
				float tt = Grid.Clamp01((float)t);
				float lat = (float)V2.Dist(p, a + d * tt);
				float R = ha + (hb - ha) * tt;
				float diff = Math.Abs(R - h);
				float along = Grid.Smoothstep(-0.25f, -0.02f, (float)t) * (1 - Grid.Smoothstep(1.02f, 1.25f, (float)t));
				float w = (1 - Grid.Smoothstep((float)hw - 3, (float)hw + 4 + 1.2f * diff, lat)) * along;
				if (w <= 0) return h;
				f.RampMask[x, z] = Math.Max(f.RampMask[x, z], (1 - Grid.Smoothstep((float)hw * 0.5f, (float)hw, lat)) * along);
				return h + (R - h) * w;
			});
		}
	}
}
