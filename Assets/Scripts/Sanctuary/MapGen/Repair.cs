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
			int maxIter = Math.Min(80, 10 + (L.AllAlloys.Count() + L.Spawns.Count) / (3 * L.Sym.Order));
			for (int iter = 0; iter < maxIter; iter++)
			{
				var slope = H.SlopeDegrees(1);
				float limit = Validate.WalkableSlope - 3;
				bool In(int x, int z) => x >= 0 && z >= 0 && x < n && z < n && L.PlayEdge(x, z) >= 2;
				bool Wet(int x, int z) => hasWater && H[x, z] <= water + 0.5;
				bool Walk(int x, int z) => In(x, z) && !Wet(x, z) && slope[x, z] <= limit;

				int s0 = Idx(L.Spawns[0], n);
				// walkable reach from the spawn
				var reach = new bool[n * n];
				var stack = new Stack<int>(); stack.Push(s0); reach[s0] = true;
				while (stack.Count > 0)
				{
					int i = stack.Pop(), x = i % n, z = i / n;
					for (int k = 0; k < 8; k++)
					{
						int xx = x + DX[k], zz = z + DZ[k];
						if (!In(xx, zz)) continue;
						int j = zz * n + xx;
						if (!reach[j] && Walk(xx, zz)) { reach[j] = true; stack.Push(j); }
					}
				}
				bool Reached(V2 p)
				{
					int cx = (int)Math.Round(p.X), cz = (int)Math.Round(p.Z);
					for (int dz = -2; dz <= 2; dz++) for (int dx = -2; dx <= 2; dx++) if (In(cx + dx, cz + dz) && reach[(cz + dz) * n + cx + dx]) return true;
					return false;
				}
				var targets = L.AllAlloys.Concat(L.Spawns.Skip(1)).Where(p => !Reached(p)).ToList();
				if (targets.Count == 0) { if (cuts > 0) log($"repair: {cuts} ramps cut"); return cuts; }

				// cheapest route where unwalkable ground costs extra (water and the
				// outside are closed)
				var dist = new float[n * n]; var prev = new int[n * n];
				for (int i = 0; i < dist.Length; i++) { dist[i] = float.MaxValue; prev[i] = -1; }
				var heap = new SortedSet<(float d, int i)>();
				dist[s0] = 0; heap.Add((0, s0));
				while (heap.Count > 0)
				{
					var (du, u) = heap.Min; heap.Remove(heap.Min);
					int x = u % n, z = u / n;
					for (int k = 0; k < 8; k++)
					{
						int xx = x + DX[k], zz = z + DZ[k];
						if (!In(xx, zz) || Wet(xx, zz)) continue;
						int v = zz * n + xx;
						float w = (k < 4 ? 1f : 1.4142f) * (slope[xx, zz] <= limit ? 1f : 14f);
						float nd = du + w;
						if (nd < dist[v])
						{
							if (dist[v] != float.MaxValue) heap.Remove((dist[v], v));
							dist[v] = nd; prev[v] = u; heap.Add((nd, v));
						}
					}
				}

				// one target per pass from each unreachable patch: the nearest
				var t = targets.OrderBy(p => dist[Idx(p, n)]).First();
				int ti = Idx(t, n);
				if (prev[ti] < 0) { log($"repair: no route at all to {t}"); return cuts; }
				var path = new List<int>();
				for (int c = ti; c >= 0; c = prev[c]) path.Add(c);
				path.Reverse();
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
