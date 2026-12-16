// The gameplay plan of a map, made before any terrain exists: spawns, base
// platforms and their ramps, resource sites, the lanes between them, and the
// landforms (river, crater, buttes, ridges) placed so they shape those lanes
// without blocking them. Everything is generated in the symmetry's
// fundamental domain and then copied to its images, so every player gets
// the same map.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Sanctuary.MapGen
{
	public sealed class Mesa
	{
		public V2 C; public double R; public double Top; public int Seed;
		/// Base platforms keep their tops flat; plateaus may erode a little.
		public bool IsBase;
		/// Which symmetry image this copy is (0 = the generated one).
		public int Img;
	}

	/// A rock outcrop: low and wide, sloped walls over a scree apron.
	public sealed class Butte { public V2 C; public double R, H, Aspect = 1, Angle; public int Seed, Img; }

	public sealed class Lane { public V2 A, B; public double Width; }

	public sealed class Site
	{
		public V2 C;
		/// Ground tier the site is pinned to, and the pinned radius.
		public int Tier; public double AnchorR = 22;
		public List<V2> Alloys = new List<V2>();
		public string Kind;
		public int Owner;
	}

	public sealed class River
	{
		public List<V2> Points = new List<V2>();
		/// Positions of fords along the river, in metres from its middle.
		public List<double> Fords = new List<double>();
		/// Half-length of the central crossing (0 = none).
		public double Centre;
		/// Index of the point at the centre of the map (rivers through the
		/// centre have it in the middle; spokes start there).
		public int Mid;
	}

	public sealed class Layout
	{
		public GenOptions Options;
		public Biome Biome;
		/// The template's sun height in degrees (its sunDA): the scenery rim is
		/// kept low enough that its shadow stays at the edge of play.
		public double SunElevation = 45;
		public Symmetry Sym;
		public MapStyle Style;
		public double T, S, A, Cx;
		public double Ground, MesaLift;

		public List<V2> Spawns = new List<V2>();
		public List<Mesa> Mesas = new List<Mesa>();
		public List<Butte> Buttes = new List<Butte>();
		public List<Site> Sites = new List<Site>();
		public List<River> Rivers = new List<River>();
		public V2? Lake; public double LakeR, CraterR;
		/// Lane segments (a, b): obstacles keep clear of them.
		public List<(V2 a, V2 b)> Lanes = new List<(V2, V2)>();
		/// The lane graph that cuts ramps (full map, after Expand).
		public List<Lane> LaneGraph = new List<Lane>();
		public TierField Tiers;
		/// Height of each tier above the one below it.
		public double[] Lifts;
		/// Water: share of the low ground under lakes, how strongly the sea
		/// reaches in from the edges (0 = none) and over how much of the map,
		/// and how strongly bases back onto water.
		public double WaterShare, Coast, CoastReach, Moat;
		/// Which play-area edges (W, E, S, N, before images) the sea comes in from.
		public bool[] CoastEdges = { true, true, true, true };
		public List<string> Notes = new List<string>();

		public IEnumerable<V2> AllAlloys => Sites.SelectMany(s => s.Alloys);

		Rng rng;

		public static Layout Plan(GenOptions o, Biome biome)
		{
			// A layout that leaves too few resource sites is re-rolled with a
			// derived seed, so every seed still produces a map.
			// If a chosen style or symmetry still won't fit (a crater on a
			// crowded small map), let the generator pick it instead rather
			// than fail, and say so in the notes.
			Exception last = null;
			var relaxed = new List<(GenOptions o, string why)> { (o, null) };
			if (o.Style.HasValue)
			{
				var r = o.Clone(); r.Style = null;
				relaxed.Add((r, $"{o.Style} didn't fit these settings, so the style was picked automatically"));
			}
			if (o.Symmetry.HasValue)
			{
				var r = o.Clone(); r.Style = null; r.Symmetry = null;
				relaxed.Add((r, o.Style.HasValue
					? $"{o.Style} with {o.Symmetry} symmetry didn't fit these settings, so both were picked automatically"
					: $"{o.Symmetry} symmetry didn't fit these settings, so it was picked automatically"));
			}
			foreach (var (opts, why) in relaxed)
				for (int attempt = 0; attempt < 12; attempt++)
				{
					var l = new Layout { Options = opts, Biome = biome };
					try
					{
						l.Build(attempt);
						if (why != null) l.Notes.Insert(0, "note: " + why);
						return l;
					}
					catch (LayoutException e) { last = e; }
				}
			throw new InvalidOperationException("no valid layout: " + last?.Message);
		}

		sealed class LayoutException : Exception { public LayoutException(string m) : base(m) { } }

		void Build(int attempt)
		{
			var o = Options;
			rng = new Rng(o.Seed + attempt * 7919L, "layout");
			// the terrain is twice the playable width, so the scenery rim has
			// room; from 2048 up the whole terrain is played on (8192 m is past
			// what the game ships)
			S = o.Playable; T = S >= 2048 ? S : 2 * S; A = (T - S) / 2; Cx = T / 2;
			double k = S / 512.0;
			int teams = o.TeamCount;
			var kinds = Sanctuary.MapGen.Symmetry.For(teams);
			var kind = o.Symmetry ?? PickSymmetry(kinds);
			Sym = new Symmetry(kind, T, teams);
			Style = o.Style ?? PickStyle();
			Ground = Biome.Ground;
			MesaLift = 15 * o.Relief;
			Notes.Add($"symmetry {Sym.Label}, style {Style}, {o.Players} players in {teams} teams, attempt {attempt}");

			PlaceSpawns(k);
			MakeTiers(k);
			PlaceBases(k);
			if (Style == MapStyle.Rift) PlanRivers(k);
			if (Style == MapStyle.Crater) PlanCrater(k);
			PlaceSites(k);
			Expand();
			BuildLanes(k);
			PlaceObstacles(k);
		}

		SymmetryKind PickSymmetry(SymmetryKind[] kinds)
		{
			// Point symmetry plays best for 1v1; mirrors add variety.
			double r = rng.Float();
			if (kinds.Length == 1) return kinds[0];
			if (kinds[0] == SymmetryKind.Quad) return r < 0.7 ? SymmetryKind.Quad : SymmetryKind.Rotate;
			return r < 0.55 ? SymmetryKind.Point2 : kinds[1 + rng.Int(kinds.Length - 1)];
		}

		MapStyle PickStyle()
		{
			// lakes and coasts are as likely as the rest; a frozen biome makes
			// their water ice
			var all = (MapStyle[])Enum.GetValues(typeof(MapStyle));
			return all[rng.Int(all.Length)];
		}

		static V2 Dir(double deg) => new V2(Math.Cos(deg * Math.PI / 180), Math.Sin(deg * Math.PI / 180));

		/// Distance from p to the edge of the playing area (negative outside):
		/// a square, or for turns by other angles, its inscribed disc.
		public double PlayEdge(V2 p)
		{
			if (Sym.Round) return RoundR - V2.Dist(p, new V2(Cx, Cx));
			return Math.Min(Math.Min(p.X - A, A + S - p.X), Math.Min(p.Z - A, A + S - p.Z));
		}

		public double PlayEdge(double x, double z) => PlayEdge(new V2(x, z));

		/// Radius of a round playing area: the square's inscribed circle, a
		/// little inside it when the square is the whole terrain (so the
		/// scenery rim still fits).
		public double RoundR => A > 0 ? S / 2 : 0.46 * S;

		/// Playable area in square metres.
		public double PlayArea => Sym.Round ? Math.PI * RoundR * RoundR : S * S;

		bool InPlay(V2 p, double margin) => PlayEdge(p) >= margin;

		// ------------------------------------------------------------ water plan
		public bool PlansWater => WaterShare > 0 || Coast > 0 || Moat > 0;

		/// How strongly the sea and the moats pull p under water (in field
		/// standard deviations); symmetric, since it is the max over images.
		public double WaterBias(V2 p)
		{
			double b = 0;
			if (Coast > 0)
				foreach (var q in Sym.Images(p))
				{
					double e = CoastEdge(q);
					b = Math.Max(b, e < 0 ? Coast + 2 : Coast * Grid.Smoothstep((float)(CoastReach * S), 0, (float)e));
				}
			if (Moat > 0)
			{
				double kk = Math.Sqrt(S / 512.0);
				var c = new V2(Cx, Cx);
				foreach (var m in Mesas.Where(mm => mm.IsBase))
					foreach (var bc in m.Img == 0 && Mesas.Count(mm => mm.IsBase) == domSpawns.Count ? Sym.Images(m.C) : new[] { m.C })
					{
						double d = V2.Dist(p, bc);
						if (d > m.R + 140 * kk || d < 1) continue;
						var dir = (p - bc) * (1 / d);
						var toC = (c - bc).Normalized;
						// a lake behind the base, a strand of low ground away from its cliff
						double ring = Grid.Smoothstep((float)m.R + 20, (float)m.R + 45, (float)d) * Grid.Smoothstep((float)(m.R + 150 * kk), (float)(m.R + 70), (float)d);
						double behind = Grid.Smoothstep(-0.05f, -0.65f, (float)V2.Dot(dir, toC));
						b = Math.Max(b, Moat * 1.5 * ring * behind);
					}
			}
			return b;
		}

		/// Distance from p to the coast-facing edges of the play area
		/// (negative outside); the sea comes in from these.
		public double CoastEdge(V2 p)
		{
			if (Sym.Round) return PlayEdge(p);
			double a0 = A, a1 = A + S, e = double.MaxValue;
			if (CoastEdges[0]) e = Math.Min(e, p.X - a0);
			if (CoastEdges[1]) e = Math.Min(e, a1 - p.X);
			if (CoastEdges[2]) e = Math.Min(e, p.Z - a0);
			if (CoastEdges[3]) e = Math.Min(e, a1 - p.Z);
			return e;
		}

		/// True if water is planned within r of p (checked at p and on a ring).
		readonly Dictionary<(double, double, double), bool> wetCache = new Dictionary<(double, double, double), bool>();

		bool WetNear(V2 p, double r)
		{
			if (!PlansWater) return false;
			// anchors added later only dry ground out, so a dry answer stays true
			if (wetCache.TryGetValue((p.X, p.Z, r), out bool dry) && dry) return false;
			bool wet = WetNearUncached(p, r);
			wetCache[(p.X, p.Z, r)] = !wet;
			return wet;
		}

		bool WetNearUncached(V2 p, double r)
		{
			double cut = double.IsNegativeInfinity(Tiers.WaterCut) ? Tiers.Cuts[0] - 2.2 * Tiers.Sd : Tiers.WaterCut;
			bool Wet(V2 q) => Tiers.Tier(q) == 0 && Tiers.Value(q) - WaterBias(q) * Tiers.Sd < cut;
			if (Wet(p)) return true;
			for (int i = 0; i < 12; i++)
				if (Wet(p + Dir(30 * i) * r) || Wet(p + Dir(30 * i + 15) * r * 0.55)) return true;
			return false;
		}

		// ------------------------------------------------------------ spawns
		double axis;
		readonly List<V2> domSpawns = new List<V2>();

		void PlaceSpawns(double k)
		{
			int perDomain = Options.Players / Sym.Order;
			switch (Sym.Kind)
			{
				case SymmetryKind.Point2: axis = rng.Chance(0.5) ? 225 : rng.Range(185, 265); break;
				case SymmetryKind.MirrorX: axis = 180 + rng.Range(-28, 28); break;
				case SymmetryKind.MirrorZ: axis = 270 + rng.Range(-28, 28); break;
				case SymmetryKind.Diagonal: axis = 315 + rng.Range(-18, 18); break;
				case SymmetryKind.Rotate: axis = 225 + rng.Range(-0.18, 0.18) * 360.0 / Sym.Order; break;
				default: axis = 225 + rng.Range(-12, 12); break;
			}
			// the closest two starts may be: a share of the room each player has
			MinGap = 0.6 * Math.Sqrt(PlayArea / Options.Players);
			if (perDomain == 1 || (perDomain == 2 && !Sym.Round))
			{
				// teammates sit on an arc, spaced just over the minimum apart
				double distF = Sym.Round ? 0.74 * RoundR / S : perDomain == 1 ? 0.41 : 0.40;
				double dist = distF * S;
				double spread0 = perDomain == 1 ? 0 : 2 * Math.Asin(0.155 / distF) * 180 / Math.PI;
				// keep starts off the edge (less on small maps, where 52 m is a
				// fifth of the width); on small maps the edge squeezes teammates
				// together, so widen the arc until they are far enough apart
				double edge = Math.Min(52, 0.16 * S);
				var placed = new List<V2>();
				for (double widen = 1; widen <= 2.01; widen += 0.1)
				{
					placed.Clear();
					double spread = spread0 * widen;
					for (int i = 0; i < perDomain && placed.Count == i; i++)
					{
						double a = axis + spread * (i - (perDomain - 1) / 2.0);
						var p = new V2(Cx, Cx) + Dir(a) * dist;
						if (!Sym.Round) p = new V2(Math.Max(A + edge, Math.Min(A + S - edge, p.X)), Math.Max(A + edge, Math.Min(A + S - edge, p.Z)));
						if (Sym.InDomain(p)) placed.Add(p);
					}
					if (placed.Count < perDomain) break;
					domSpawns.Clear(); domSpawns.AddRange(placed);
					if (perDomain == 1 || SpawnGap() >= MinGap) break;
				}
				if (domSpawns.Count < perDomain) throw new LayoutException("spawn outside its domain");
			}
			else
			{
				// larger teams: each seat goes as far as it can from every start
				// placed so far and their images, on the outer part of the map
				var cands = new List<V2>();
				for (int i = 0; i < 40000 && cands.Count < 3000; i++)
				{
					var p = new V2(rng.Range(A, A + S), rng.Range(A, A + S));
					if (!Sym.InDomain(p) || !InPlay(p, 0.08 * S + 20)) continue;
					if (V2.Dist(p, new V2(Cx, Cx)) < 0.2 * S) continue;
					cands.Add(p);
				}
				for (int i = 0; i < perDomain; i++)
				{
					V2? best = null; double bestScore = double.MinValue;
					foreach (var p in cands)
					{
						double d = Sym.Images(p).Skip(1).Select(q => V2.Dist(p, q)).DefaultIfEmpty(1e9).Min();
						foreach (var q in domSpawns) foreach (var qi in Sym.Images(q)) d = Math.Min(d, V2.Dist(p, qi));
						double score = Math.Min(d, 1.4 * MinGap) + 0.08 * V2.Dist(p, new V2(Cx, Cx)) + rng.Range(0, 0.05 * MinGap);
						if (score > bestScore) { bestScore = score; best = p; }
					}
					if (best == null) throw new LayoutException("no room for a start");
					domSpawns.Add(best.Value);
				}
			}
			double gap = SpawnGap();
			if (gap < MinGap) throw new LayoutException($"starts too close ({gap:0} m, want {MinGap:0})");
		}

		/// Closest distance between two starts, images included.
		double SpawnGap()
		{
			double g = double.MaxValue;
			foreach (var a in domSpawns)
				foreach (var b in domSpawns.SelectMany(q => Sym.Images(q)))
					if (V2.Dist(a, b) > 1e-6) g = Math.Min(g, V2.Dist(a, b));
			return g;
		}

		double MinGap;

		// ------------------------------------------------------------ bases
		void PlaceBases(double k)
		{
			double rb = Math.Max(40, Math.Min(84, 0.1 * S)) * (domSpawns.Count > 1 ? 0.85 : 1);
			// crowded maps get smaller base plateaus
			rb = Math.Max(30, Math.Min(rb, 0.36 * SpawnGap()));
			int i = 0;
			foreach (var s in domSpawns)
			{
				var outward = (s - new V2(Cx, Cx)).Normalized;
				var m = new Mesa { C = s + outward * (0.12 * rb), R = rb, Top = Ground + MesaLift, Seed = 100 + i, IsBase = true };
				Mesas.Add(m);
				// the base sits on a plateau; lanes cut its ramps later
				Tiers.Anchors.Add(new TierAnchor { C = m.C, R = rb, Soft = 45, Tier = 1 });
				var toC = (new V2(Cx, Cx) - m.C).Normalized;
				double side = rng.Chance(0.5) ? 1 : -1;
				var d2 = Rotate(toC, side * rng.Range(70, 95));
				if (!InPlay(m.C + d2 * (rb + 60), 20)) d2 = Rotate(toC, -side * rng.Range(70, 95));
				naturalDir.Add(d2);
				i++;
			}
		}

		readonly List<V2> naturalDir = new List<V2>();

		static V2 Rotate(V2 v, double deg)
		{
			double a = deg * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a);
			return new V2(v.X * c - v.Z * s, v.X * s + v.Z * c);
		}


		// ------------------------------------------------------------ river / crater
		double riverHalfInPlay;

		void PlanRivers(double k)
		{
			var c = new V2(Cx, Cx);
			var lines = new List<(V2 dir, bool meander)>();
			switch (Sym.Kind)
			{
				case SymmetryKind.Point2: lines.Add((Dir(axis + 90), true)); break;
				case SymmetryKind.MirrorX: lines.Add((new V2(0, 1), false)); break;
				case SymmetryKind.MirrorZ: lines.Add((new V2(1, 0), false)); break;
				case SymmetryKind.Diagonal: lines.Add((new V2(1, 1).Normalized, false)); break;
				case SymmetryKind.Rotate:
				{
					// one spoke per team, from the centre out between two starts
					var spoke = Dir(axis + 180.0 / Sym.Order);
					PlanSpoke(spoke, k);
					return;
				}
				default: lines.Add((new V2(1, 0), false)); lines.Add((new V2(0, 1), false)); break;
			}
			double amp1 = rng.Range(16, 30) * k, wl1 = rng.Range(280, 380) * k;
			double amp2 = rng.Range(5, 11) * k, wl2 = rng.Range(100, 140) * k;
			foreach (var (dir, meander) in lines)
			{
				var r = new River();
				var perp = dir.Perp;
				for (double t = -T; t <= T; t += 2)
				{
					double off = meander ? amp1 * Math.Sin(2 * Math.PI * t / wl1) + amp2 * Math.Sin(2 * Math.PI * t / wl2) : 0;
					r.Points.Add(c + dir * t + perp * off);
				}
				r.Mid = r.Points.Count / 2;
				riverHalfInPlay = S / 2 / Math.Max(Math.Abs(dir.X), Math.Abs(dir.Z));
				double f = rng.Range(0.52, 0.62);
				r.Fords.Add(-f * riverHalfInPlay); r.Fords.Add(f * riverHalfInPlay);
				if (S >= 1024) { r.Fords.Add(-0.86 * riverHalfInPlay); r.Fords.Add(0.86 * riverHalfInPlay); }
				r.Centre = 40 * Math.Sqrt(k);
				Rivers.Add(r);
			}
			Notes.Add($"river: {Rivers.Count} line(s), {Rivers[0].Fords.Count} fords + centre crossing");
		}

		void PlanSpoke(V2 dir, double k)
		{
			var c = new V2(Cx, Cx);
			var r = new River { Mid = 0 };
			var perp = dir.Perp;
			double amp = rng.Range(10, 22) * k, wl = rng.Range(200, 300) * k;
			for (double t = 0; t <= T; t += 2)
			{
				// straight where the spokes meet, winding further out
				double off = amp * Math.Sin(2 * Math.PI * t / wl) * Grid.Smoothstep(20, (float)(90 * Math.Sqrt(k)), (float)t);
				r.Points.Add(c + dir * t + perp * off);
			}
			double half = S / 2;
			r.Fords.Add(rng.Range(0.5, 0.62) * half);
			if (S >= 1024) r.Fords.Add(0.86 * half);
			r.Centre = 40 * Math.Sqrt(k);
			// every spoke exists from the start, so sites keep clear of all of them
			for (int i = 0; i < Sym.Order; i++)
				Rivers.Add(i == 0 ? r : new River { Points = r.Points.Select(p => Sym.Images(p)[i]).ToList(), Fords = r.Fords, Centre = r.Centre, Mid = 0 });
			Notes.Add($"river: {Sym.Order} spokes, {r.Fords.Count} fords each + centre crossing");
		}

		void PlanCrater(double k)
		{
			Lake = new V2(Cx, Cx);
			// the rim must leave a wide corridor between itself and every base
			double room = Mesas.Min(m => V2.Dist(m.C, Lake.Value) - m.R) - 30 - 50 * Math.Sqrt(k);
			CraterR = Math.Min(rng.Range(0.2, 0.25) * S, room);
			if (CraterR < 0.12 * S) throw new LayoutException("no room for the crater");
			LakeR = CraterR * rng.Range(0.42, 0.52);
			// passes through the rim: toward each spawn and between them
			foreach (var s in domSpawns)
			{
				var d = (s - Lake.Value).Normalized;
				CraterPasses.Add(d);
				CraterPasses.Add(Rotate(d, 180.0 / Sym.Order));
			}
		}

		public List<V2> CraterPasses = new List<V2>();

		public double RiverDistance(V2 p)
		{
			double best = double.MaxValue;
			foreach (var r in Rivers)
				for (int i = 0; i < r.Points.Count; i += 3)
				{
					double d = V2.Dist(p, r.Points[i]);
					if (d < best) best = d;
				}
			return best;
		}

		// ------------------------------------------------------------ resources
		void PlaceSites(double k)
		{
			// alloys follow the player count, like the shipped maps: about 20 a
			// player on a 1v1, fewer on crowded team maps, more where each
			// player has more room (a 16-player 2048 m map gets ~230)
			int P = Options.Players;
			double perPlayer = Math.Max(12, 20 - 0.6 * (P - 2)) * Math.Pow(PlayArea / P / 131072, 0.25);
			int total = (int)Math.Round(Options.Resources * P * perPlayer);
			int perDomain = Math.Max(10, total / Sym.Order);
			// sites spread over the domain, closer together when it is small
			double siteGap = Math.Min(0.1 * S, 0.8 * Math.Sqrt(PlayArea / Sym.Order / Math.Max(3, perDomain / 3.2)));
			int used = 0;
			int owner = 0;
			for (int si = 0; si < domSpawns.Count; si++)
			{
				var s = domSpawns[si];
				var site = new Site { C = s, Kind = "base", Owner = owner };
				double a0 = rng.Range(0, 90);
				for (int j = 0; j < 4; j++) site.Alloys.Add(s + Dir(a0 + 90 * j) * 15);
				var back = (s - new V2(Cx, Cx)).Normalized;
				// one alloy at the back of the base, but well inside the play area
				// (on small round maps the back faces the edge hills), and inside the
				// lobed plateau top, which can pull in to 0.68 R
				double ba = rng.Range(-40, 40);
				var bk = Mesas[si].C + Rotate(back, ba) * (Mesas[si].R * 0.5);
				foreach (double turn in new[] { 70.0, -70, 110, -110, 150, -150 })
				{
					if (InPlay(bk, 30)) break;
					bk = Mesas[si].C + Rotate(back, ba + turn) * (Mesas[si].R * 0.5);
				}
				site.Alloys.Add(bk);
				Sites.Add(site); used += site.Alloys.Count;

				// natural expansion on the low ground past the second ramp
				var nat = Mesas[si].C + naturalDir[si] * (Mesas[si].R + 58);
				if (InPlay(nat, 26) && Fits(nat, 26)) { AddCluster(nat, 4, "natural", owner, 0); used += 4; }
				owner++;
			}

			double spawnGap = double.MaxValue;
			foreach (var a in domSpawns) foreach (var b in Sym.Images(a).Skip(1).Concat(domSpawns.Where(q => !q.Equals(a)))) spawnGap = Math.Min(spawnGap, V2.Dist(a, b));
			// Further sites: sampled candidates, kept when they are clear of
			// everything placed so far, spread across the domain.
			var cands = new List<V2>();
			for (int i = 0; i < 1500 * Sym.Order && cands.Count < 1500; i++)
			{
				var p = new V2(rng.Range(A + 24, A + S - 24), rng.Range(A + 24, A + S - 24));
				if (Sym.InDomain(p) && InPlay(p, 24)) cands.Add(p);
			}
			int guard = 0;
			while (used < perDomain && guard++ < Math.Max(60, perDomain))
			{
				V2? best = null; double bestScore = double.MinValue;
				foreach (var p in cands)
				{
					if (!Fits(p, 24)) continue;
					double dOwn = domSpawns.Min(s => V2.Dist(s, p));
					if (dOwn < Math.Min(0.2 * S, 0.45 * spawnGap)) continue;
					double dSites = Sites.Min(st => V2.Dist(st.C, p));
					if (dSites < siteGap) continue;
					double score = Math.Min(dSites, 0.3 * S) + rng.Range(0, 0.1 * S) - Math.Abs(dOwn - 0.5 * S) * 0.25;
					if (score > bestScore) { bestScore = score; best = p; }
				}
				if (best == null) break;
				int n = Math.Min(perDomain - used, rng.Int(2, 5));
				if (n < 2) n = 2;
				int tier = Tiers.Tier(best.Value);
				bool plateau = tier < Tiers.Levels - 1 && rng.Chance(Style == MapStyle.Highlands ? 0.4 : 0.25) && Fits(best.Value, 40);
				AddCluster(best.Value, n, plateau ? "plateau" : "outpost", -1, plateau ? tier + 1 : tier, plateau ? 34 : 22);
				used += n;
			}

			// a contested ring in the middle for turned maps: one alloy per image
			if (Sym.Kind == SymmetryKind.Rotate && Style != MapStyle.Crater && !WetNear(new V2(Cx, Cx), 50 + 4 * Sym.Order))
			{
				var c = new V2(Cx, Cx);
				int tier = Tiers.Tier(c);
				var a = c + Dir(axis) * Math.Max(14, 4 * Sym.Order);
				var mid = new Site { C = a, Kind = "centre", Owner = -1, Tier = tier, AnchorR = 30 };
				mid.Alloys.Add(a);
				Tiers.Anchors.Add(new TierAnchor { C = c, R = 30 + 2 * Sym.Order, Soft = 24, Tier = tier });
				Sites.Add(mid); used += 1;
			}
			// a contested pair in the middle for point and quad symmetry
			if ((Sym.Kind == SymmetryKind.Point2 || Sym.Kind == SymmetryKind.Quad) && Style != MapStyle.Crater && !WetNear(new V2(Cx, Cx), 50))
			{
				var c = new V2(Cx, Cx);
				var d = Dir(axis);
				var mid = new Site { C = c + d * 14, Kind = "centre", Owner = -1, Tier = Tiers.Tier(c), AnchorR = 30 };
				Tiers.Anchors.Add(new TierAnchor { C = c, R = 30, Soft = 24, Tier = mid.Tier });
				mid.Alloys.Add(c + Rotate(d, 25) * 18);
				mid.Alloys.Add(c + Rotate(d, -25) * 18);
				if (mid.Alloys.All(a => Sym.InDomain(a))) { Sites.Add(mid); used += 2; }
			}
			if (used < perDomain * 0.55) throw new LayoutException($"only {used}/{perDomain} alloys fit");
			Notes.Add($"alloys per domain: {used} (target {perDomain}), sites {Sites.Count}");
		}

		void AddCluster(V2 c, int n, string kind, int owner, int tier, double anchorR = 22)
		{
			var site = new Site { C = c, Kind = kind, Owner = owner, Tier = tier, AnchorR = anchorR };
			Tiers.Anchors.Add(new TierAnchor { C = c, R = anchorR, Soft = 20, Tier = tier });
			double a0 = rng.Range(0, 360);
			for (int j = 0; j < n; j++)
			{
				double r = n == 1 ? 0 : rng.Range(8, 12);
				site.Alloys.Add(c + Dir(a0 + 360.0 / n * j + rng.Range(-15, 15)) * r);
			}
			Sites.Add(site);
		}

		/// True when a feature of radius r at p keeps clear of the river,
		/// crater, bases, other sites and its own mirror image.
		bool Fits(V2 p, double r)
		{
			if (!InPlay(p, Math.Min(r, 30))) return false;
			if (Sym.BoundaryDistance(p) < r + 8) return false;
			if (Rivers.Count > 0 && RiverDistance(p) < r + 44) return false;
			if (Lake.HasValue && V2.Dist(p, Lake.Value) < CraterR + r + 10) return false;
			foreach (var m in Mesas) if (V2.Dist(p, m.C) < m.R + r + 18) return false;
			foreach (var st in Sites) if (V2.Dist(p, st.C) < r + 30) return false;
			// resource sites keep off the planned water (else they would make
			// round islands)
			if (WetNear(p, r + 26)) return false;
			return true;
		}

		public static double SegDist(V2 p, V2 a, V2 b)
		{
			var d = b - a; double l2 = V2.Dot(d, d);
			double t = l2 > 0 ? Math.Max(0, Math.Min(1, V2.Dot(p - a, d) / l2)) : 0;
			return V2.Dist(p, a + d * t);
		}

		// ------------------------------------------------------------ tiers
		void MakeTiers(double k)
		{
			double[] shares = Style switch
			{
				MapStyle.Highlands => new[] { 0.42, 0.13 },
				MapStyle.Canyons => new[] { 0.66, 0.26 },
				MapStyle.Rift => new[] { 0.34 },
				MapStyle.Lakes => new[] { 0.36, 0.08 },
				MapStyle.Coast => new[] { 0.34, 0.06 },
				_ => new[] { 0.36 },
			};
			// water: lakes fill the lowest low ground; the sea reaches in from
			// the edges; ponds dot the highlands
			switch (Style)
			{
				case MapStyle.Lakes:
					WaterShare = rng.Range(0.16, 0.24);
					Moat = rng.Chance(0.75) ? rng.Range(0.8, 1.4) : 0;
					break;
				case MapStyle.Coast:
					WaterShare = rng.Range(0.03, 0.08);
					Coast = rng.Range(1.8, 2.6);
					CoastReach = rng.Range(0.2, 0.3);
					Moat = rng.Chance(0.4) ? rng.Range(0.5, 1) : 0;
					// the sea on every side, or on two opposite flanks
					if (!Sym.Round && Sym.Kind != SymmetryKind.Quad && Sym.Kind != SymmetryKind.Diagonal && rng.Chance(0.5))
					{
						bool we = rng.Chance(0.5);
						CoastEdges = new[] { we, we, !we, !we };
						CoastReach *= 1.25;
					}
					break;
				case MapStyle.Highlands: WaterShare = rng.Range(0.03, 0.06); break;
				case MapStyle.Canyons: WaterShare = rng.Chance(0.5) ? rng.Range(0.03, 0.06) : 0; break;
			}
			double scale = rng.Range(150, 210) * Math.Pow(k, 0.85);
			Tiers = TierField.Make((long)(rng.Next() >> 1), Sym, (int)T + 1, A, S, scale, shares, WaterShare, PlayEdge);
			Lifts = shares.Select((_, i) => (i == 0 ? 13.0 : 10.0) * Options.Relief * Math.Pow(k, 0.25)).ToArray();
			MesaLift = Lifts[0];
		}

		// ------------------------------------------------------------ lanes
		/// The lanes are a relative neighbourhood graph over spawns, sites,
		/// fords and the centre (an edge survives unless some third node is
		/// closer to both ends), plus each spawn's two nearest neighbours.
		/// The graph is symmetric because the nodes are. Lanes that would
		/// cross the river away from a ford or run through the crater lake
		/// are dropped.
		void BuildLanes(double k)
		{
			var nodes = new List<(V2 p, int kind)>(); // kind: 0 spawn, 1 site, 2 ford, 3 centre
			foreach (var s in Spawns) nodes.Add((s, 0));
			foreach (var st in Sites) if (st.Kind != "base") nodes.Add((st.C, 1));
			var fords = new List<V2>();
			foreach (var r in Rivers)
			{
				int mid = r.Mid;
				foreach (double t in r.Fords.Concat(r.Centre > 0 ? new[] { 0.0 } : new double[0]))
				{
					int i = mid + (int)Math.Round(t / 2);
					if (i < 0 || i >= r.Points.Count) continue;
					var p = r.Points[i];
					if (!InPlay(p, 10)) continue;
					fords.Add(p); nodes.Add((p, 2));
				}
			}
			var c = new V2(Cx, Cx);
			if (!Lake.HasValue && Rivers.Count == 0 && !nodes.Any(nd => V2.Dist(nd.p, c) < 50)) nodes.Add((c, 3));

			bool Blocked(V2 a, V2 b)
			{
				if (Lake.HasValue && SegDist(Lake.Value, a, b) < CraterR * 0.75) return true;
				if (Rivers.Count == 0) return false;
				double len = V2.Dist(a, b);
				for (double t = 0; t <= len; t += 4)
				{
					var p = a + (b - a) * (t / len);
					if (fords.Any(f => V2.Dist(f, p) < 46)) continue;
					if (RiverDistance(p) < 22) return true;
				}
				return false;
			}

			var edges = new HashSet<(int, int)>();
			for (int i = 0; i < nodes.Count; i++)
				for (int j = i + 1; j < nodes.Count; j++)
				{
					double dij = V2.Dist(nodes[i].p, nodes[j].p);
					if (dij > 0.55 * S) continue;
					bool rng = true;
					for (int m = 0; m < nodes.Count && rng; m++)
						if (m != i && m != j && Math.Max(V2.Dist(nodes[i].p, nodes[m].p), V2.Dist(nodes[j].p, nodes[m].p)) < dij - 1e-6) rng = false;
					if (rng) edges.Add((i, j));
				}
			for (int i = 0; i < nodes.Count; i++)
			{
				if (nodes[i].kind != 0) continue;
				foreach (int j in Enumerable.Range(0, nodes.Count).Where(j => nodes[j].kind != 0).OrderBy(j => V2.Dist(nodes[i].p, nodes[j].p)).Take(2))
					edges.Add(i < j ? (i, j) : (j, i));
			}
			foreach (var (i, j) in edges)
			{
				var a = nodes[i]; var b = nodes[j];
				if (Blocked(a.p, b.p)) continue;
				bool main = a.kind == 0 || b.kind == 0 || a.kind == 3 || b.kind == 3;
				LaneGraph.Add(new Lane { A = a.p, B = b.p, Width = (main ? 30 : 24) * Math.Max(0.85, Math.Min(1.15, k)) });
				Lanes.Add((a.p, b.p));
			}
			Notes.Add($"lanes: {LaneGraph.Count} over {nodes.Count} nodes");
		}

		// ------------------------------------------------------------ obstacles
		/// Rock outcrops on open ground, clear of lanes and sites; placed in
		/// the fundamental domain and copied to its images.
		void PlaceObstacles(double k)
		{
			int want = (int)Math.Round((Style == MapStyle.Highlands || Style == MapStyle.Canyons ? 1.5 : 3) * k * k);
			var dom = new List<Butte>();
			for (int tries = 0; dom.Count < want && tries < 900; tries++)
			{
				var p = new V2(rng.Range(A, A + S), rng.Range(A, A + S));
				if (!Sym.InDomain(p)) continue;
				double r = rng.Range(18, 32) * Math.Sqrt(k);
				if (!ClearOf(p, r, 18)) continue;
				if (dom.Any(b => V2.Dist(b.C, p) < b.R + r + 34)) continue;
				double bh = Math.Min(rng.Range(9, 20), 0.55 * r) * Options.Relief;
				dom.Add(new Butte { C = p, R = r, H = bh, Aspect = rng.Range(1, 1.8), Angle = rng.Range(0, Math.PI), Seed = 300 + dom.Count });
			}
			int n = Sym.Order;
			Buttes = dom.SelectMany(b => Enumerable.Range(0, n).Select(i => new Butte { C = Sym.Images(b.C)[i], R = b.R, H = b.H, Aspect = b.Aspect, Angle = b.Angle, Seed = b.Seed, Img = i })).ToList();
			Notes.Add($"outcrops per domain: {dom.Count}");
		}

		bool ClearOf(V2 p, double r, double laneClear)
		{
			if (!InPlay(p, -r * 0.5)) return false;
			if (Sym.BoundaryDistance(p) < r + 10) return false;
			foreach (var (a, b) in Lanes) if (SegDist(p, a, b) < r + laneClear) return false;
			foreach (var st in Sites) foreach (var al in st.Alloys) if (V2.Dist(p, al) < r + 22) return false;
			foreach (var m in Mesas) if (V2.Dist(p, m.C) < m.R + r + 16) return false;
			if (Rivers.Count > 0 && RiverDistance(p) < r + 34) return false;
			if (Lake.HasValue && Math.Abs(V2.Dist(p, Lake.Value) - CraterR) < r + 30) return false;
			if (Lake.HasValue && V2.Dist(p, Lake.Value) < CraterR) return false;
			return true;
		}

		// ------------------------------------------------------------ images
		void Expand()
		{
			int n = Sym.Order;
			V2 Im(V2 p, int i) => Sym.Images(p)[i];
			Spawns = new List<V2>();
			for (int i = 0; i < n; i++) foreach (var s in domSpawns) Spawns.Add(Im(s, i));
			Mesas = Mesas.SelectMany(m => Enumerable.Range(0, n).Select(i => new Mesa { C = Im(m.C, i), R = m.R, Top = m.Top, Seed = m.Seed, IsBase = m.IsBase, Img = i })).ToList();
			Sites = Sites.SelectMany(s => Enumerable.Range(0, n).Select(i => new Site
			{
				C = Im(s.C, i), Kind = s.Kind, Owner = s.Owner < 0 ? -1 : s.Owner + i * domSpawns.Count, Tier = s.Tier, AnchorR = s.AnchorR,
				Alloys = s.Alloys.Select(a => Im(a, i)).ToList(),
			})).ToList();
			foreach (var s in Sites) for (int j = 0; j < s.Alloys.Count; j++) s.Alloys[j] = new V2(Math.Round(s.Alloys[j].X), Math.Round(s.Alloys[j].Z));
			// a site on the symmetry line maps onto itself: keep one copy
			Sites = Sites.GroupBy(s => (Math.Round(s.C.X), Math.Round(s.C.Z))).Select(g => g.First()).ToList();
			var anchors = Tiers.Anchors.SelectMany(a => Enumerable.Range(0, n).Select(i => new TierAnchor { C = Im(a.C, i), R = a.R, Soft = a.Soft, Tier = a.Tier })).ToList();
			Tiers.Anchors.Clear(); Tiers.Anchors.AddRange(anchors);
			CraterPasses = CraterPasses.SelectMany(d => Enumerable.Range(0, n).Select(i => Im(d + new V2(Cx, Cx), i) - new V2(Cx, Cx))).ToList();

		}
	}
}
