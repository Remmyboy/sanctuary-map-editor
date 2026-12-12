// The marks drawn on a map's preview.png, shared by the generator and the
// editor's save so both match the developers' own previews:
//   spawn  a disc in the slot colour with a dark rim, a soft shadow and the
//          slot number (white on dark colours, dark on light ones)
//   alloy  a small cyan dot with a dark edge (the shipped previews have
//          none; mappers asked to see the spots). Spots too close to draw
//          apart are packed into a tidy cluster round their middle, and dots
//          are kept off each other and off the badges.
// Everything is drawn with analytic coverage, so edges are smooth at any size.
// Buffers are RGB floats 0-255, row 0 at the top (north).
using System;
using System.Collections.Generic;

namespace Sanctuary.MapFormat
{
	public static class SanPreviewMarks
	{
		/// Badge colours by slot, read off the developers' previews at their
		/// spawn positions (Tools~/sample-badges.ps1 on The Forge, Two Step
		/// Shuffle and White Desert; brightest sample of each).
		public static readonly (float r, float g, float b)[] SlotColor =
		{
			(76, 150, 118),  // 1 green
			(167, 22, 22),   // 2 red
			(244, 228, 165), // 3 cream
			(47, 91, 146),   // 4 blue
			(248, 168, 0),   // 5 orange
			(73, 124, 170),  // 6 light blue
			(178, 168, 178), // 7 lilac
			(196, 196, 196), // 8 grey-white
		};

		/// Badge radius as a share of the preview's width (about 22 px across
		/// on a 400 px preview, as on the shipped ones).
		public const double BadgeShare = 0.029;

		public static void Badge(float[] rgb, int res, double cx, double cy, int slot)
		{
			double r = Math.Max(6, res * BadgeShare);
			var c = SlotColor[slot % SlotColor.Length];
			double rim = Math.Max(1.1, r * 0.11);
			// shadow, a little below and right
			Disc(rgb, res, cx + r * 0.08, cy + r * 0.14, r + rim + r * 0.12, (0, 0, 0), 0.4f, r * 0.25);
			Disc(rgb, res, cx, cy, r + rim, (c.r * 0.28f, c.g * 0.28f, c.b * 0.28f), 1f);
			Disc(rgb, res, cx, cy, r, c, 1f);

			bool light = 0.299 * c.r + 0.587 * c.g + 0.114 * c.b > 185; // cream and white take dark digits, as on the shipped previews
			var ink = light ? (32f, 30f, 34f) : (250f, 250f, 250f);
			Number(rgb, res, cx, cy, r, (slot + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), ink);
		}

		/// Draws every alloy spot as a dot, none overlapping another or a
		/// badge. Points are pixel positions; badges are the spawn positions.
		public static void Alloys(float[] rgb, int res, IList<(double x, double y)> spots, IList<(double x, double y)> badges)
		{
			if (spots.Count == 0) return;
			double r = Math.Max(2.2, res * 0.0066), edge = Math.Max(1, r * 0.35);
			double pitch = 2 * (r + edge) + 1; // centre to centre, with a pixel between
			int n = spots.Count;

			// clusters: spots whose dots would touch
			var root = new int[n];
			for (int i = 0; i < n; i++) root[i] = i;
			int Find(int i) { while (root[i] != i) i = root[i] = root[root[i]]; return i; }
			for (int i = 0; i < n; i++)
				for (int j = i + 1; j < n; j++)
					if (Dist(spots[i], spots[j]) < pitch) root[Find(i)] = Find(j);
			var groups = new Dictionary<int, List<int>>();
			for (int i = 0; i < n; i++)
			{
				if (!groups.TryGetValue(Find(i), out var g)) groups[Find(i)] = g = new List<int>();
				g.Add(i);
			}

			// each cluster packed on a hex grid round its middle, nearest cells
			// first, each spot taking the free cell nearest its own direction
			var pos = new (double x, double y)[n];
			foreach (var g in groups.Values)
			{
				double mx = 0, my = 0;
				foreach (int i in g) { mx += spots[i].x; my += spots[i].y; }
				mx /= g.Count; my /= g.Count;
				if (g.Count == 1) { pos[g[0]] = (mx, my); continue; }
				var cells = new List<(double x, double y)>();
				int ring = 1 + (int)Math.Ceiling(Math.Sqrt(g.Count));
				for (int q = -ring; q <= ring; q++)
					for (int rr = -ring; rr <= ring; rr++)
						cells.Add(((q + rr * 0.5) * pitch, rr * pitch * 0.8660254));
				cells.Sort((a, b) => (a.x * a.x + a.y * a.y).CompareTo(b.x * b.x + b.y * b.y));
				// a 2- or 3-dot cluster sits centred, not one dot in the middle
				double ox = 0, oy = 0;
				var take = cells.GetRange(0, g.Count);
				foreach (var c in take) { ox += c.x; oy += c.y; }
				ox /= g.Count; oy /= g.Count;
				var free = new List<(double x, double y)>();
				foreach (var c in take) free.Add((c.x - ox, c.y - oy));
				foreach (int i in g)
				{
					double ax = spots[i].x - mx, ay = spots[i].y - my;
					int best = 0; double bd = double.MaxValue;
					for (int k = 0; k < free.Count; k++)
					{
						double d = (free[k].x - ax) * (free[k].x - ax) + (free[k].y - ay) * (free[k].y - ay);
						if (d < bd) { bd = d; best = k; }
					}
					pos[i] = (mx + free[best].x, my + free[best].y);
					free.RemoveAt(best);
				}
			}

			// nudge apart whatever still touches (neighbouring clusters, badges)
			double badgeR = Math.Max(6, res * BadgeShare) * 1.11 + 1.5;
			for (int pass = 0; pass < 40; pass++)
			{
				bool moved = false;
				for (int i = 0; i < n; i++)
				{
					for (int j = i + 1; j < n; j++)
					{
						double d = Dist(pos[i], pos[j]);
						if (d >= pitch - 0.01) continue;
						double ux, uy;
						if (d < 1e-6) { ux = 1; uy = 0; } else { ux = (pos[j].x - pos[i].x) / d; uy = (pos[j].y - pos[i].y) / d; }
						double push = (pitch - d) / 2;
						pos[i] = (pos[i].x - ux * push, pos[i].y - uy * push);
						pos[j] = (pos[j].x + ux * push, pos[j].y + uy * push);
						moved = true;
					}
					foreach (var b in badges)
					{
						double need = badgeR + r + edge + 0.5, d = Dist(pos[i], b);
						if (d >= need) continue;
						double ux, uy;
						if (d < 1e-6) { ux = 0; uy = 1; } else { ux = (pos[i].x - b.x) / d; uy = (pos[i].y - b.y) / d; }
						pos[i] = (b.x + ux * need, b.y + uy * need);
						moved = true;
					}
				}
				if (!moved) break;
			}

			foreach (var p in pos) Disc(rgb, res, p.x + r * 0.2, p.y + r * 0.35, r + edge + 0.4, (0, 0, 0), 0.3f, r * 0.35);
			foreach (var p in pos)
			{
				Disc(rgb, res, p.x, p.y, r + edge, (12, 28, 36), 0.95f);
				Disc(rgb, res, p.x, p.y, r, (120, 230, 255), 1f);
			}
		}

		static double Dist((double x, double y) a, (double x, double y) b) =>
			Math.Sqrt((a.x - b.x) * (a.x - b.x) + (a.y - b.y) * (a.y - b.y));

		// ------------------------------------------------------------ shapes

		static void Blend(float[] rgb, int res, int x, int y, (float r, float g, float b) col, float a)
		{
			if (a <= 0 || x < 0 || y < 0 || x >= res || y >= res) return;
			if (a > 1) a = 1;
			int o = (y * res + x) * 3;
			rgb[o] += (col.r - rgb[o]) * a; rgb[o + 1] += (col.g - rgb[o + 1]) * a; rgb[o + 2] += (col.b - rgb[o + 2]) * a;
		}

		static float Cover(double inside, double soft) =>
			(float)(soft > 0 ? Math.Max(0, Math.Min(1, (inside + soft) / (2 * soft))) : Math.Max(0, Math.Min(1, inside + 0.5)));

		static void Disc(float[] rgb, int res, double cx, double cy, double r, (float r, float g, float b) col, float alpha, double soft = 0)
		{
			int pad = (int)Math.Ceiling(r + soft + 1);
			for (int y = (int)cy - pad; y <= (int)cy + pad; y++)
				for (int x = (int)cx - pad; x <= (int)cx + pad; x++)
				{
					double dx = x + 0.5 - cx, dy = y + 0.5 - cy;
					Blend(rgb, res, x, y, col, alpha * Cover(r - Math.Sqrt(dx * dx + dy * dy), soft));
				}
		}

		// ------------------------------------------------------------ digits

		/// Strokes of each digit in a 0.6 x 1 box, y down.
		static readonly List<(double x, double y)[]>[] Glyphs = BuildGlyphs();

		static (double, double)[] Arc(double cx, double cy, double rx, double ry, double a0, double a1, int n = 14)
		{
			var p = new (double, double)[n + 1];
			for (int i = 0; i <= n; i++)
			{
				double a = (a0 + (a1 - a0) * i / n) * Math.PI / 180;
				p[i] = (cx + rx * Math.Cos(a), cy + ry * Math.Sin(a));
			}
			return p;
		}

		static (double, double)[] Cat(params (double, double)[][] parts)
		{
			var l = new List<(double, double)>();
			foreach (var p in parts) l.AddRange(p);
			return l.ToArray();
		}

		static (double, double)[] P(params double[] v)
		{
			var p = new (double, double)[v.Length / 2];
			for (int i = 0; i < p.Length; i++) p[i] = (v[2 * i], v[2 * i + 1]);
			return p;
		}

		static List<(double x, double y)[]>[] BuildGlyphs()
		{
			var g = new List<(double, double)[]>[10];
			for (int i = 0; i < 10; i++) g[i] = new List<(double, double)[]>();
			g[0].Add(Arc(0.3, 0.5, 0.29, 0.5, 0, 360, 28));
			g[1].Add(P(0.08, 0.22, 0.36, 0.0, 0.36, 1.0));
			g[2].Add(Cat(Arc(0.3, 0.28, 0.28, 0.28, 195, 360), Arc(0.3, 0.28, 0.28, 0.28, 0, 40, 4), P(0.0, 1.0, 0.62, 1.0)));
			g[3].Add(Cat(Arc(0.3, 0.25, 0.26, 0.25, 200, 450), Arc(0.3, 0.73, 0.3, 0.27, 270, 520)));
			g[4].Add(P(0.46, 1.0, 0.46, 0.0, 0.0, 0.68, 0.64, 0.68));
			g[5].Add(Cat(P(0.56, 0.0, 0.1, 0.0, 0.05, 0.44), Arc(0.3, 0.67, 0.3, 0.33, 235, 495)));
			g[6].Add(Cat(Arc(0.6, 0.46, 0.58, 0.46, 235, 180, 8), Arc(0.31, 0.69, 0.29, 0.31, 180, 540, 28)));
			g[7].Add(P(0.0, 0.0, 0.62, 0.0, 0.22, 1.0));
			g[8].Add(Arc(0.3, 0.24, 0.24, 0.24, 0, 360, 24));
			g[8].Add(Arc(0.3, 0.72, 0.3, 0.28, 0, 360, 26));
			g[9].Add(Cat(Arc(0.29, 0.31, 0.29, 0.31, 0, 360, 28), Arc(0.0, 0.54, 0.58, 0.46, 0, 55, 8)));
			return g;
		}

		static double SegDist(double px, double py, (double x, double y) a, (double x, double y) b)
		{
			double vx = b.x - a.x, vy = b.y - a.y, wx = px - a.x, wy = py - a.y;
			double l = vx * vx + vy * vy;
			double t = l > 0 ? Math.Max(0, Math.Min(1, (wx * vx + wy * vy) / l)) : 0;
			double dx = wx - t * vx, dy = wy - t * vy;
			return Math.Sqrt(dx * dx + dy * dy);
		}

		static void Number(float[] rgb, int res, double cx, double cy, double r, string text, (float r, float g, float b) ink)
		{
			// glyph height and stroke scale with the badge; two digits squeeze
			double h = r * (text.Length > 1 ? 0.95 : 1.12);
			double w = h * 0.6, gap = h * 0.16;
			double stroke = Math.Max(1.05, h * 0.17);
			double total = text.Length * w + (text.Length - 1) * gap;
			double x0 = cx - total / 2, y0 = cy - h / 2;
			int pad = (int)Math.Ceiling(stroke + 1);
			for (int y = (int)(y0 - pad); y <= (int)(y0 + h + pad); y++)
				for (int x = (int)(x0 - pad); x <= (int)(x0 + total + pad); x++)
				{
					double best = double.MaxValue;
					for (int k = 0; k < text.Length; k++)
					{
						double gx = x0 + k * (w + gap);
						foreach (var line in Glyphs[text[k] - '0'])
							for (int i = 0; i + 1 < line.Length; i++)
							{
								var a = (gx + line[i].x * h, y0 + line[i].y * h);
								var b = (gx + line[i + 1].x * h, y0 + line[i + 1].y * h);
								best = Math.Min(best, SegDist(x + 0.5, y + 0.5, a, b));
							}
					}
					Blend(rgb, res, x, y, ink, Cover(stroke / 2 - best, 0));
				}
		}
	}
}
