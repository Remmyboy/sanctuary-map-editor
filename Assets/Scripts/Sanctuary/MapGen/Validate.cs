// Gameplay checks run on every generated map before it is written:
// can every player walk to every other player and to every alloy; are the
// walking distances to resources fair; is the terrain exactly symmetric;
// are alloys on flat dry ground.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Sanctuary.MapGen
{
	public sealed class Report
	{
		public List<string> Errors = new List<string>();
		public List<string> Info = new List<string>();
		public bool Ok => Errors.Count == 0;
		public override string ToString() =>
			string.Join("\n", Errors.Select(e => "ERROR " + e).Concat(Info.Select(i => "  " + i)));
	}

	public static class Validate
	{
		/// Steepest slope (degrees) the checks treat as walkable. Kept below
		/// what the game allows, so a map that passes plays with margin.
		public static float WalkableSlope = 22f;

		public static Report Run(Layout L, Grid H, Grid slope, double waterLevel, bool hasWater)
		{
			var rep = new Report();
			int n = H.N;
			int a0 = (int)L.A, a1 = (int)(L.A + L.S);
			bool Walk(int x, int z) =>
				x >= a0 && x <= a1 && z >= a0 && z <= a1 && L.PlayEdge(x, z) >= 0 && slope[x, z] <= WalkableSlope && (!hasWater || H[x, z] > waterLevel + 0.3);

			// symmetry: exact for mirrors and quarter turns; other turns are
			// checked by sampling, over the playing area, on gentle ground (a
			// sample between vertices on a cliff face differs by the cliff's
			// steepness, not by any unfairness)
			var xs = new int[L.Sym.Order]; var zs = new int[L.Sym.Order];
			float worst = 0;
			for (int z = 0; z < n; z += 3)
				for (int x = 0; x < n; x += 3)
				{
					if (L.Sym.Round)
					{
						if (L.PlayEdge(x, z) < 0 || slope[x, z] > WalkableSlope) continue;
						foreach (var q in L.Sym.Images(new V2(x, z)))
							if (slope.Sample(q.X, q.Z) <= WalkableSlope) worst = Math.Max(worst, Math.Abs(H[x, z] - H.Sample(q.X, q.Z)));
						continue;
					}
					L.Sym.IndexImages(n, x, z, xs, zs);
					for (int i = 1; i < L.Sym.Order; i++) worst = Math.Max(worst, Math.Abs(H[x, z] - H[xs[i], zs[i]]));
				}
			float tol = L.Sym.Round ? 0.35f : 0.01f;
			if (worst > tol) rep.Errors.Add($"terrain not symmetric (max diff {worst:0.###} m)");

			// walking distances (8-neighbour, metres): everywhere from spawn 1.
			// If spawn 1 reaches every other spawn, they all share its walkable
			// area, so the other spawns only need their nearest alloys and
			// their searches stop there; otherwise every search runs in full.
			int Idx(V2 p) => (int)Math.Round(p.Z) * n + (int)Math.Round(p.X);
			var walkMask = WalkMask(n, Walk);
			var alloys = L.AllAlloys.ToList();
			var alloyCells = new int[n * n];
			foreach (var a in alloys) alloyCells[Idx(a)]++;
			var dists = new float[L.Spawns.Count][];
			var nearest = new List<float>[L.Spawns.Count];
			dists[0] = PathFind.Distances(n, Idx(L.Spawns[0]), walkMask);
			bool shared = walkMask[Idx(L.Spawns[0])] != 0 && L.Spawns.All(sp => !float.IsInfinity(dists[0][Idx(sp)]));
			System.Threading.Tasks.Parallel.For(1, L.Spawns.Count, i =>
			{
				if (shared) nearest[i] = new List<float>();
				dists[i] = PathFind.Distances(n, Idx(L.Spawns[i]), walkMask, shared ? alloyCells : null, 12, nearest[i]);
			});
			for (int i = 0; i < L.Spawns.Count; i++)
				for (int j = i + 1; j < L.Spawns.Count && (i == 0 || !shared); j++)
				{
					float d = dists[i][Idx(L.Spawns[j])];
					if (float.IsInfinity(d)) rep.Errors.Add($"spawn {i + 1} cannot walk to spawn {j + 1}");
					else if (i == 0) rep.Info.Add($"walk spawn 1 -> {j + 1}: {d:0} m (straight {V2.Dist(L.Spawns[i], L.Spawns[j]):0} m)");
				}
			int unreachable = 0;
			foreach (var a in alloys)
			{
				if (float.IsInfinity(dists[0][Idx(a)])) unreachable++;
				int ax = (int)Math.Round(a.X), az = (int)Math.Round(a.Z);
				if (slope[ax, az] > 4) rep.Errors.Add($"alloy at {a} on a {slope[ax, az]:0}° slope");
				if (hasWater && H[ax, az] < waterLevel + 1) rep.Errors.Add($"alloy at {a} is under water");
			}
			if (unreachable > 0) rep.Errors.Add($"{unreachable} alloys cannot be walked to");

			// fairness: each spawn's sum of walking distance to its nearest
			// alloys (the ones it would take first) should match
			var shares = new List<float>();
			for (int i = 0; i < L.Spawns.Count; i++)
			{
				var near = nearest[i] ?? alloys.Select(a => dists[i][Idx(a)]).Where(d => !float.IsInfinity(d)).OrderBy(d => d).Take(12).ToList();
				shares.Add(near.Count == 0 ? 0 : near.Sum());
			}
			if (shares.Count > 1)
			{
				// Players in the same seat on each team (images of one another)
				// must match; teammates in different seats (front, back) may
				// differ, as on any team map.
				int order = L.Sym.Order, per = Math.Max(1, shares.Count / order);
				float spread = 0;
				for (int j = 0; j < per; j++)
				{
					var g = Enumerable.Range(0, order).Select(i => shares[i * per + j]).ToList();
					spread = Math.Max(spread, (g.Max() - g.Min()) / Math.Max(1, g.Average()));
				}
				rep.Info.Add($"resource fairness spread {spread * 100:0.0}% (walk to nearest 12 alloys)");
				// walking distances are measured on the grid, whose 8 directions
				// favour some headings by a few percent: turned maps get that much slack
				float allow = L.Sym.Round ? 0.065f : 0.03f;
				if (spread > allow) rep.Errors.Add($"unfair resources: {spread * 100:0.0}% spread between opposing players");
				if (per > 1)
				{
					var seats = Enumerable.Range(0, per).Select(j => shares[j]).ToList();
					rep.Info.Add($"team seats differ by {(seats.Max() - seats.Min()) / Math.Max(1, seats.Average()) * 100:0}% (front and back positions)");
				}
			}

			int walk = 0, tot = 0;
			for (int z = a0; z <= a1; z += 2) for (int x = a0; x <= a1; x += 2) if (L.PlayEdge(x, z) >= 0) { tot++; if (walkMask[z * n + x] != 0) walk++; }
			rep.Info.Add($"walkable {100.0 * walk / tot:0}% of the playable area, {alloys.Count} alloys, {L.Spawns.Count} spawns");
			return rep;
		}

		/// Debug image of the playable area: walkable (grey), blocked (red),
		/// reachable from spawn 1 (green tint), alloys and spawns marked.
		public static byte[] WalkImage(Layout L, Grid H, Grid slope, double waterLevel, bool hasWater)
		{
			int n = H.N, a0 = (int)L.A, a1 = (int)(L.A + L.S), S = a1 - a0 + 1;
			bool Walk(int x, int z) =>
				x >= a0 && x <= a1 && z >= a0 && z <= a1 && L.PlayEdge(x, z) >= 0 && slope[x, z] <= WalkableSlope && (!hasWater || H[x, z] > waterLevel + 0.3);
			var d = PathFind.Distances(n, (int)Math.Round(L.Spawns[0].Z) * n + (int)Math.Round(L.Spawns[0].X), WalkMask(n, Walk));
			var rgb = new byte[S * S * 3];
			for (int py = 0; py < S; py++)
				for (int px = 0; px < S; px++)
				{
					int x = a0 + px, z = a1 - py, o = (py * S + px) * 3;
					byte g = (byte)Math.Min(255, 60 + H[x, z] * 1.5f);
					if (!Walk(x, z)) { rgb[o] = 200; rgb[o + 1] = 40; rgb[o + 2] = 40; }
					else if (!float.IsInfinity(d[z * n + x])) { rgb[o] = (byte)(g / 2); rgb[o + 1] = g; rgb[o + 2] = (byte)(g / 2); }
					else { rgb[o] = g; rgb[o + 1] = g; rgb[o + 2] = g; }
				}
			void Mark(V2 p, byte r, byte gg, byte bb)
			{
				for (int dy = -3; dy <= 3; dy++) for (int dx = -3; dx <= 3; dx++)
				{
					int px = (int)p.X - a0 + dx, py = a1 - (int)p.Z + dy;
					if (px < 0 || py < 0 || px >= S || py >= S) continue;
					int o = (py * S + px) * 3; rgb[o] = r; rgb[o + 1] = gg; rgb[o + 2] = bb;
				}
			}
			foreach (var al in L.AllAlloys) Mark(al, 0, 220, 255);
			foreach (var sp in L.Spawns) Mark(sp, 255, 255, 0);
			return PngWriter.Encode(rgb, S, S);
		}

		static byte[] WalkMask(int n, Func<int, int, bool> walk)
		{
			var m = new byte[n * n];
			System.Threading.Tasks.Parallel.For(0, n, z =>
			{
				for (int x = 0; x < n; x++) if (walk(x, z)) m[z * n + x] = 1;
			});
			return m;
		}
	}
}
