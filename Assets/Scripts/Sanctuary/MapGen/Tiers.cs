// Ground levels: the land is low ground (tier 0) with plateaus (tier 1) and
// high plateaus (tier 2) on it, walled by cliffs. Where the tiers fall comes
// from a smooth symmetric noise field cut at quantiles, so outlines are
// natural and every map's share of high ground is the same; anchors then pin
// bases and resource sites to a chosen tier, and lanes (Lanes.cs) cut ramps
// wherever they cross a cliff. This replaces stamping round mesas.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Sanctuary.MapGen
{
	public sealed class TierAnchor
	{
		public V2 C; public double R, Soft; public int Tier;
	}

	public sealed class TierField
	{
		/// The raw field (symmetric, roughly unit variance inside the play area).
		public Grid F;
		/// Field value where tier i+1 starts.
		public double[] Cuts;
		public int Levels => Cuts.Length + 1;
		public readonly List<TierAnchor> Anchors = new List<TierAnchor>();
		readonly double sd;

		/// Field value below which low ground is under water (-inf: no lakes).
		public double WaterCut = double.NegativeInfinity;
		/// The field with anchors applied (set by Bake).
		public Grid Anchored;
		/// 0..1 per cell: how firmly an anchor holds it (set by Bake).
		public Grid Held;
		public double Sd => sd;
		/// Small symmetric noise that lobes the round outlines anchors would
		/// otherwise give (a base plateau is a blob, not a disc).
		public Grid Wob;

		public TierField(Grid f, double[] cuts, double sd) { F = f; Cuts = cuts; this.sd = sd; }

		/// Builds a field with `shares[i]` of the play area at tier >= i+1,
		/// and the lowest `waterShare` of it under water.
		public static TierField Make(long seed, Symmetry sym, int n, double a0, double s, double scale, double[] shares,
			double waterShare = 0, Func<double, double, double> playEdge = null)
		{
			var noise = new Noise(seed, "tiers");
			var f = noise.FbmGrid(n, 1, scale, 3, 0.42f, scale * 0.3);
			sym.EnforceAverage(f);
			var vals = new List<float>();
			for (int z = (int)a0; z <= a0 + s; z += 4)
				for (int x = (int)a0; x <= a0 + s; x += 4)
					if (playEdge == null || playEdge(x, z) >= 0) vals.Add(f[x, z]);
			vals.Sort();
			double mean = vals.Average(), sdv = Math.Sqrt(vals.Average(v => (v - mean) * (v - mean)));
			double Q(double q) => vals[(int)Math.Max(0, Math.Min(vals.Count - 1, q * vals.Count))];
			var cuts = shares.Select(sh => Q(1 - sh)).ToArray();
			var t = new TierField(f, cuts, Math.Max(1e-4, sdv));
			if (waterShare > 0) t.WaterCut = Q(waterShare);
			t.Wob = new Noise(seed, "anchor-wobble").FbmGrid(n, 1, 34, 2, 0.5f, 12);
			sym.EnforceAverage(t.Wob);
			float c = (float)Math.Sqrt(sym.Order);
			t.Wob.Apply((x, z, v) => v * c);
			return t;
		}

		/// A field value well inside tier t.
		public double Centre(int t)
		{
			double lo = t == 0 ? double.NegativeInfinity : Cuts[t - 1], hi = t >= Cuts.Length ? double.PositiveInfinity : Cuts[t];
			double m = 0.45 * sd;
			if (double.IsNegativeInfinity(lo)) return hi - m;
			if (double.IsPositiveInfinity(hi)) return lo + m;
			return 0.5 * (lo + hi);
		}

		public double Value(V2 p) => Value(F.Sample(p.X, p.Z), p);

		/// Distance to an anchor, stretched by the wobble noise.
		double AnchorDist(V2 p, TierAnchor a) => V2.Dist(p, a.C) + (Wob == null ? 0 : 0.32 * a.R * Wob.Sample(p.X, p.Z));

		double Value(double v, V2 p)
		{
			foreach (var a in Anchors)
			{
				double d = AnchorDist(p, a);
				if (d >= a.R + a.Soft) continue;
				double w = Grid.Smoothstep((float)(a.R + a.Soft), (float)a.R, (float)d);
				v += (Centre(a.Tier) - v) * w;
			}
			return v;
		}

		public int Tier(V2 p) => TierOf(Value(p));

		int TierOf(double v)
		{
			int t = 0;
			while (t < Cuts.Length && v >= Cuts[t]) t++;
			return t;
		}

		/// The tier of every cell, anchors applied, made exactly symmetric,
		/// with specks and pinholes smaller than minArea merged away.
		/// `low` (0..1 per cell, optional) pulls cells down to tier 0.
		public int[] Bake(Symmetry sym, Grid low, double minArea, double openR = 14, double closeR = 10)
		{
			int n = F.N;
			var g = new Grid(n);
			var held = new Grid(n);
			// an anchor only reaches rows within R + Soft of it, stretched by
			// the most the wobble can pull it in; each row checks only those
			// (in the same order, so the sums are unchanged)
			double wobMin = Wob == null ? 0 : Math.Min(0, Wob.Min());
			var reachZ = Anchors.Select(a => a.R + a.Soft - 0.32 * a.R * wobMin + 1).ToArray();
			Parallel.For(0, n, z =>
			{
				var near = new List<TierAnchor>();
				for (int ai = 0; ai < Anchors.Count; ai++)
					if (Math.Abs(Anchors[ai].C.Z - z) < reachZ[ai]) near.Add(Anchors[ai]);
				for (int x = 0; x < n; x++)
				{
					var p = new V2(x, z);
					double v = F[x, z];
					float w = 0;
					foreach (var a in near)
					{
						double d = AnchorDist(p, a);
						if (d >= a.R + a.Soft) continue;
						double aw = Grid.Smoothstep((float)(a.R + a.Soft), (float)a.R, (float)d);
						v += (Centre(a.Tier) - v) * aw;
						w = Math.Max(w, (float)aw);
					}
					if (low != null && low[x, z] > 0) v += (Centre(0) - v) * low[x, z];
					g[x, z] = (float)v;
					held[x, z] = w;
				}
			});
			sym.EnforceAverage(g);
			sym.EnforceAverage(held);
			Anchored = g; Held = held;
			var t = new int[n * n];
			for (int i = 0; i < t.Length; i++) t[i] = TierOf(g.D[i]);
			// open (drop necks and slivers) then close (fill slots), level by level,
			// keeping each level inside the one below
			for (int level = 1; level <= Cuts.Length; level++)
			{
				var mask = new bool[t.Length];
				for (int i = 0; i < t.Length; i++) mask[i] = t[i] >= level;
				mask = Morph(Morph(mask, n, openR, false), n, openR, true);
				mask = Morph(Morph(mask, n, closeR, true), n, closeR, false);
				for (int i = 0; i < t.Length; i++)
				{
					bool below = level == 1 || t[i] >= level - 1;
					if (mask[i] && below) t[i] = Math.Max(t[i], level);
					else if (!mask[i] && t[i] >= level) t[i] = level - 1;
				}
			}
			for (int level = Cuts.Length; level >= 1; level--) Despeckle(t, n, level, (int)minArea);
			return t;
		}

		/// Lakes and sea: low ground (tier 0) whose field value, less `bias`
		/// (the sea's pull near the edges, moats behind bases), falls under
		/// WaterCut, away from anchored sites. Outlines are opened and closed
		/// like the tiers'; lakes under minLake cells dry up and islands under
		/// minIsle cells flood.
		public bool[] Water(Symmetry sym, int[] tier, Grid bias, double minLake, double minIsle, double openR, double closeR)
		{
			int n = F.N;
			var w = new bool[n * n];
			if (double.IsNegativeInfinity(WaterCut) && bias == null) return w;
			double cut = double.IsNegativeInfinity(WaterCut) ? Cuts[0] - 2.2 * sd : WaterCut;
			var v = new Grid(n);
			Parallel.For(0, n, z =>
			{
				for (int x = 0; x < n; x++)
				{
					int i = z * n + x;
					float b = bias == null ? 0 : bias.D[i];
					v.D[i] = Anchored.D[i] - (float)(b * sd) * (1 - Held.D[i]);
				}
			});
			sym.EnforceAverage(v);
			for (int i = 0; i < w.Length; i++) w[i] = tier[i] == 0 && v.D[i] < cut && Held.D[i] < 0.5f;
			w = Morph(Morph(w, n, openR, false), n, openR, true);
			w = Morph(Morph(w, n, closeR, true), n, closeR, false);
			var t = new int[w.Length];
			for (int i = 0; i < t.Length; i++) t[i] = w[i] ? 1 : 0;
			Despeckle(t, n, 1, (int)minLake, (int)minIsle);
			for (int i = 0; i < w.Length; i++) w[i] = t[i] == 1 && tier[i] == 0 && Held.D[i] < 0.5f;
			return w;
		}

		/// Flips connected pieces of (tier >= level) or (tier < level) smaller
		/// than minCells to the other side.
		static void Despeckle(int[] t, int n, int level, int minCells, int minBelow = -1)
		{
			if (minBelow < 0) minBelow = minCells;
			var seen = new bool[t.Length];
			var stack = new Stack<int>();
			var comp = new List<int>();
			for (int s = 0; s < t.Length; s++)
			{
				if (seen[s]) continue;
				bool up = t[s] >= level;
				comp.Clear(); stack.Push(s); seen[s] = true;
				while (stack.Count > 0)
				{
					int i = stack.Pop(); comp.Add(i);
					int x = i % n, z = i / n;
					void Try(int j) { if (!seen[j] && (t[j] >= level) == up) { seen[j] = true; stack.Push(j); } }
					if (x > 0) Try(i - 1); if (x < n - 1) Try(i + 1);
					if (z > 0) Try(i - n); if (z < n - 1) Try(i + n);
				}
				if (comp.Count >= (up ? minCells : minBelow)) continue;
				foreach (int i in comp) t[i] = up ? level - 1 : Math.Max(t[i], level);
			}
		}

		/// Dilates (grow) or erodes the mask by r metres.
		public static bool[] Morph(bool[] mask, int n, double r, bool grow)
		{
			// growing: cells within r of the mask; eroding: cells farther than r
			// from outside (compared squared: no square roots needed)
			var d = EdtSq(mask, n, grow);
			double r2 = r * r;
			var o = new bool[mask.Length];
			Parallel.For(0, n, y =>
			{
				for (int i = y * n, e = i + n; i < e; i++) o[i] = grow ? (mask[i] || d[i] <= r2) : (mask[i] && d[i] > r2);
			});
			return o;
		}

		/// Signed distance (metres) to the edge of (tier >= level): positive
		/// inside, negative outside.
		public static Grid SignedDistance(int[] t, int n, int level)
		{
			var inside = new bool[t.Length];
			for (int i = 0; i < t.Length; i++) inside[i] = t[i] >= level;
			var dOut = Edt(inside, n, true);   // distance from outside cells to the region
			var dIn = Edt(inside, n, false);   // distance from inside cells to the outside
			var g = new Grid(n);
			for (int i = 0; i < t.Length; i++) g.D[i] = inside[i] ? (float)dIn[i] - 0.5f : -(float)dOut[i] + 0.5f;
			return g;
		}

		/// Exact Euclidean distance to the nearest cell where mask == target
		/// (Felzenszwalb and Huttenlocher's two-pass transform).
		public static double[] Edt(bool[] mask, int n, bool target)
		{
			var d = EdtSq(mask, n, target);
			Parallel.For(0, n, y => { for (int i = y * n, e = i + n; i < e; i++) d[i] = Math.Sqrt(d[i]); });
			return d;
		}

		/// The squared distance. For a mask the first (column) pass is just
		/// the distance along the column to the nearest target cell, found
		/// with a sweep down and one up that run along whole rows (cache
		/// friendly); the second pass is the parabola envelope along rows.
		static double[] EdtSq(bool[] mask, int n, bool target)
		{
			const double Inf = 1e20;
			var d = new double[n * n];
			const int Band = 64;
			Parallel.For(0, (n + Band - 1) / Band, b =>
			{
				int x0 = b * Band, x1 = Math.Min(n, x0 + Band);
				var run = new int[x1 - x0];
				const int Far = int.MaxValue / 4;
				for (int k = 0; k < run.Length; k++) run[k] = Far;
				for (int y = 0; y < n; y++)
					for (int x = x0, k = 0; x < x1; x++, k++)
					{
						int i = y * n + x;
						run[k] = mask[i] == target ? 0 : (run[k] >= Far ? Far : run[k] + 1);
						d[i] = run[k];
					}
				for (int k = 0; k < run.Length; k++) run[k] = Far;
				for (int y = n - 1; y >= 0; y--)
					for (int x = x0, k = 0; x < x1; x++, k++)
					{
						int i = y * n + x;
						run[k] = mask[i] == target ? 0 : (run[k] >= Far ? Far : run[k] + 1);
						double c = Math.Min(d[i], run[k]);
						d[i] = c >= Far ? Inf : c * c;
					}
			});
			Parallel.For(0, n, y =>
			{
				var f = new double[n]; var o = new double[n];
				var v = new int[n]; var zz = new double[n + 1];
				Array.Copy(d, y * n, f, 0, n);
				Dt1(f, o, v, zz, n);
				Array.Copy(o, 0, d, y * n, n);
			});
			return d;
		}

		static void Dt1(double[] f, double[] d, int[] v, double[] z, int n)
		{
			int k = 0;
			v[0] = 0; z[0] = double.NegativeInfinity; z[1] = double.PositiveInfinity;
			for (int q = 1; q < n; q++)
			{
				double s = ((f[q] + (double)q * q) - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
				while (s <= z[k])
				{
					k--;
					s = ((f[q] + (double)q * q) - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
				}
				k++; v[k] = q; z[k] = s; z[k + 1] = double.PositiveInfinity;
			}
			k = 0;
			for (int q = 0; q < n; q++)
			{
				while (z[k + 1] < q) k++;
				int p = v[k];
				d[q] = (q - p) * (double)(q - p) + f[p];
			}
		}
	}
}
