// Spline terrain features (the Sculpt window's Splines tab): click points
// on the map, pick a kind, and the ground along the curve takes that shape.
//
// Not stamps along the curve (that gives a beaded, repeated look): every
// cell finds its signed distance to the curve (left of the direction of
// travel is positive) and how far along it lies, and a cross-section
// profile per kind turns that into a height:
// - Cliff: a steep step with a rounded foot and lip; the high side is
//   raised by Height out to Width from the edge, then eases back down;
// - Ridge: a crest Height tall and Width across;
// - Ramp: the band Width across is levelled to a line rising from the
//   ground at the first point to the ground at the last (the way up a
//   cliff, or between two levels);
// - Riverbed: a channel Height deep with a flat bottom and sloping banks;
// - Path: the band is levelled to the ground along the curve, smoothed.
// The distance is warped by noise (Roughness) so edges wander naturally.
// Each point has its own height scale, eased along the curve.
//
// It goes through the editor's symmetry the way stamps do: every image's
// cells ask where they are in the original and take the original's
// result. Regions (Cliff): face, top and foot can each get a texture layer,
// painted into the stratum masks with the same weights.
using System;
using System.Collections.Generic;
using Sanctuary.MapGen;
using UnityEngine;

namespace Sanctuary
{
	public enum SplineKind { Cliff, Ridge, Ramp, Riverbed, Path }

	[Serializable]
	public sealed class TerrainSpline
	{
		public SplineKind Kind = SplineKind.Cliff;
		public List<Vector2> Points = new List<Vector2>();
		/// Height scale per point (1 = Height).
		public List<float> Scales = new List<float>();
		public float Height = 40, Width = 60, Soft = 0.5f, Rough = 0.35f;
		/// Cliff: the high side is on the right of the direction of travel.
		public bool HighRight;
		public long Seed = 1;
		/// Texture layer per region (-1 = leave): face, top, foot.
		public int FaceLayer = -1, TopLayer = -1, FootLayer = -1;
		public float PaintStrength = 1;

		public TerrainSpline Clone()
		{
			var s = (TerrainSpline)MemberwiseClone();
			s.Points = new List<Vector2>(Points);
			s.Scales = new List<float>(Scales);
			return s;
		}

		public float ScaleAt(int i) => i < Scales.Count ? Scales[i] : 1f;
	}

	public static class SanctuarySplines
	{
		// ---- the curve ------------------------------------------------------

		/// The curve as a polyline about one metre a step (Catmull-Rom,
		/// centripetal, through every point), with the height scale eased
		/// along it.
		public static void Sample(TerrainSpline s, List<Vector2> pts, List<float> scales)
		{
			pts.Clear(); scales.Clear();
			int n = s.Points.Count;
			if (n == 0) return;
			if (n == 1) { pts.Add(s.Points[0]); scales.Add(s.ScaleAt(0)); return; }
			for (int i = 0; i < n - 1; i++)
			{
				Vector2 p0 = s.Points[Math.Max(0, i - 1)], p1 = s.Points[i], p2 = s.Points[i + 1], p3 = s.Points[Math.Min(n - 1, i + 2)];
				// ends: mirror the neighbour so the curve leaves straight
				if (i == 0) p0 = p1 - (p2 - p1);
				if (i + 2 >= n) p3 = p2 + (p2 - p1);
				float len = Vector2.Distance(p1, p2);
				int steps = Mathf.Clamp(Mathf.CeilToInt(len), 2, 4000);
				for (int k = 0; k < steps; k++)
				{
					float t = k / (float)steps;
					pts.Add(CatmullRom(p0, p1, p2, p3, t));
					float e = t * t * (3 - 2 * t);
					scales.Add(Mathf.Lerp(s.ScaleAt(i), s.ScaleAt(i + 1), e));
				}
			}
			pts.Add(s.Points[n - 1]);
			scales.Add(s.ScaleAt(n - 1));
		}

		// centripetal Catmull-Rom (no loops or cusps between close points)
		static Vector2 CatmullRom(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
		{
			float K(Vector2 a, Vector2 b) => Mathf.Max(1e-3f, Mathf.Sqrt(Vector2.Distance(a, b)));
			float t0 = 0, t1 = t0 + K(p0, p1), t2 = t1 + K(p1, p2), t3 = t2 + K(p2, p3);
			float u = Mathf.Lerp(t1, t2, t);
			Vector2 a1 = (t1 - u) / (t1 - t0) * p0 + (u - t0) / (t1 - t0) * p1;
			Vector2 a2 = (t2 - u) / (t2 - t1) * p1 + (u - t1) / (t2 - t1) * p2;
			Vector2 a3 = (t3 - u) / (t3 - t2) * p2 + (u - t2) / (t3 - t2) * p3;
			Vector2 b1 = (t2 - u) / (t2 - t0) * a1 + (u - t0) / (t2 - t0) * a2;
			Vector2 b2 = (t3 - u) / (t3 - t1) * a2 + (u - t1) / (t3 - t1) * a3;
			return (t2 - u) / (t2 - t1) * b1 + (u - t1) / (t2 - t1) * b2;
		}

		/// How far from the curve its shape reaches, in metres.
		public static float Reach(TerrainSpline s)
		{
			float w = Mathf.Max(4, s.Width);
			switch (s.Kind)
			{
				case SplineKind.Cliff: return w * (1.6f + s.Soft) + s.Height * 0.6f + 8;
				default: return w * (0.5f + 0.6f * s.Soft) + 8;
			}
		}

		// ---- the field ------------------------------------------------------

		/// What one spline does to the ground: for a point of the original,
		/// whether it is touched, the new height (metres) given the old, and
		/// its region weights.
		sealed class Field
		{
			public TerrainSpline S;
			public List<Vector2> P = new List<Vector2>();
			public List<float> Sc = new List<float>();
			public float[] Cum, Ground;
			public float Length, Reach;
			public Noise Warp;
			public Vector2 Min, Max;
			// segments in runs of Chunk, each with a bounding circle, so the
			// nearest-segment search skips runs that can't be closer
			const int Chunk = 8;
			// each run's bounding capsule: the line from its first to last point,
			// and how far any of its points strays from that line
			Vector2[] chunkA, chunkB;
			float[] chunkDev;
			float cap2;      // beyond this distance (squared) a point is untouched
			// the last answer, per thread: neighbouring cells share it. Only a
			// starting bound (from a real segment), so a stale one is harmless.
			[ThreadStatic] static int hint;
			// the edge's noise warp, worked out every WarpStep metres and blended
			// between (it varies over ~55 m, and noise per cell was most of the cost)
			const float WarpStep = 4f;
			float[,] warpGrid;

			public void Build(TerrainSpline s, float[,] h)
			{
				S = s;
				Sample(s, P, Sc);
				Reach = SanctuarySplines.Reach(s);
				Warp = new Noise(s.Seed, "spline");
				int n = P.Count;
				Cum = new float[n];
				for (int i = 1; i < n; i++) Cum[i] = Cum[i - 1] + Vector2.Distance(P[i - 1], P[i]);
				Length = n > 0 ? Cum[n - 1] : 0;
				// the ground along the curve, smoothed over ~Width (Path, Ramp)
				var raw = new float[n];
				for (int i = 0; i < n; i++) raw[i] = SanctuarySculpt.HeightAt(h, P[i].x, P[i].y);
				Ground = new float[n];
				int win = Mathf.Max(1, Mathf.RoundToInt(Mathf.Max(8, s.Width) * 0.75f));
				for (int i = 0; i < n; i++)
				{
					double sum = 0; int c = 0;
					for (int j = Math.Max(0, i - win); j <= Math.Min(n - 1, i + win); j++) { sum += raw[j]; c++; }
					Ground[i] = (float)(sum / c);
				}
				Min = new Vector2(float.MaxValue, float.MaxValue); Max = new Vector2(float.MinValue, float.MinValue);
				foreach (var p in P) { Min = Vector2.Min(Min, p); Max = Vector2.Max(Max, p); }
				Min -= Vector2.one * Reach; Max += Vector2.one * Reach;

				// Min/Max already stop a point further than Reach on either axis;
				// the noise warp can pull the edge in by up to ~30 m more
				cap2 = (Reach + 30) * (Reach + 30);
				int segs = Math.Max(0, n - 1), chunks = (segs + Chunk - 1) / Chunk;
				chunkA = new Vector2[chunks]; chunkB = new Vector2[chunks]; chunkDev = new float[chunks];
				for (int c = 0; c < chunks; c++)
				{
					int a = c * Chunk, b = Math.Min(n - 1, a + Chunk);
					float dev = 0;
					for (int i = a; i <= b; i++) dev = Mathf.Max(dev, Mathf.Sqrt(SegDist2(P[i], P[a], P[b])));
					chunkA[c] = P[a]; chunkB[c] = P[b]; chunkDev[c] = dev + 1e-3f;
				}

				float amp = s.Rough * Mathf.Min(Mathf.Max(4, s.Width), 60f) * 0.45f;
				int gw = Mathf.CeilToInt((Max.x - Min.x) / WarpStep) + 2, gh = Mathf.CeilToInt((Max.y - Min.y) / WarpStep) + 2;
				warpGrid = new float[gh, gw];
				if (amp > 0)
					for (int y = 0; y < gh; y++)
						for (int x = 0; x < gw; x++)
							warpGrid[y, x] = amp * Warp.Fbm(Min.x + x * WarpStep, Min.y + y * WarpStep, 55.0, 4, 0.55f);
			}

			float WarpAt(Vector2 q)
			{
				float fx = Mathf.Clamp((q.x - Min.x) / WarpStep, 0, warpGrid.GetLength(1) - 1.001f);
				float fy = Mathf.Clamp((q.y - Min.y) / WarpStep, 0, warpGrid.GetLength(0) - 1.001f);
				int ix = (int)fx, iy = (int)fy; float tx = fx - ix, ty = fy - iy;
				return Mathf.Lerp(Mathf.Lerp(warpGrid[iy, ix], warpGrid[iy, ix + 1], tx), Mathf.Lerp(warpGrid[iy + 1, ix], warpGrid[iy + 1, ix + 1], tx), ty);
			}

			static float SegDist2(Vector2 q, Vector2 a, Vector2 b)
			{
				Vector2 d = b - a; float l2 = d.sqrMagnitude;
				float t = l2 > 0 ? Mathf.Clamp01(Vector2.Dot(q - a, d) / l2) : 0;
				return (a + d * t - q).sqrMagnitude;
			}

			void TrySeg(int i, Vector2 q, ref float best, ref int seg, ref float frac)
			{
				Vector2 a = P[i], d = P[i + 1] - a;
				float l2 = d.sqrMagnitude;
				float t = l2 > 0 ? Mathf.Clamp01(Vector2.Dot(q - a, d) / l2) : 0;
				float dist = (a + d * t - q).sqrMagnitude;
				if (dist < best) { best = dist; seg = i; frac = t; }
			}

			/// Nearest point of the curve: signed distance (left +), distance
			/// along, past-the-end distance, segment index and fraction.
			public bool Nearest(Vector2 q, out float signed, out float along, out float past, out int seg, out float frac)
			{
				signed = along = past = frac = 0; seg = -1;
				if (P.Count < 2) return false;
				if (q.x < Min.x || q.y < Min.y || q.x > Max.x || q.y > Max.y) return false;
				int nseg = P.Count - 1;
				float best = cap2;
				// start from the last answer's neighbourhood: a tight bound to skip with
				if (hint >= 0)
					for (int i = Math.Max(0, hint - 2); i <= Math.Min(nseg - 1, hint + 2); i++) TrySeg(i, q, ref best, ref seg, ref frac);
				for (int c = 0; c < chunkA.Length; c++)
				{
					float lb = Mathf.Sqrt(SegDist2(q, chunkA[c], chunkB[c])) - chunkDev[c];
					if (lb > 0 && lb * lb >= best) continue;
					int a = c * Chunk, b = Math.Min(nseg, a + Chunk);
					for (int i = a; i < b; i++) TrySeg(i, q, ref best, ref seg, ref frac);
				}
				if (seg < 0) return false;
				hint = seg;
				Vector2 A = P[seg], D = P[seg + 1] - A;
				float L = D.magnitude;
				Vector2 dir = L > 0 ? D / L : Vector2.right;
				Vector2 rel = q - A;
				float cross = dir.x * rel.y - dir.y * rel.x; // + on the left
				along = Cum[seg] + frac * L;
				// past an end: the distance beyond it, the side from the end's direction
				float t0 = Vector2.Dot(rel, dir);
				if (seg == 0 && t0 < 0) past = -t0;
				else if (seg == P.Count - 2 && t0 > L) past = t0 - L;
				signed = cross;
				if (past == 0) signed = Mathf.Sign(cross) * Mathf.Sqrt(best);
				return true;
			}

			public float Lerp(float[] a, int seg, float frac) => Mathf.Lerp(a[seg], a[Math.Min(a.Length - 1, seg + 1)], frac);
			public float ScaleAt(int seg, float frac) => Mathf.Lerp(Sc[seg], Sc[Math.Min(Sc.Count - 1, seg + 1)], frac);

			/// The new height for point q of the original with ground `cur`
			/// (metres); `face`, `top`, `foot` are the region weights.
			public bool Eval(Vector2 q, float cur, out float next, out float face, out float top, out float foot)
			{
				next = cur; face = top = foot = 0;
				if (!Nearest(q, out float d, out float along, out float past, out int seg, out float frac)) return false;
				var s = S;
				float w = Mathf.Max(4, s.Width), soft = Mathf.Clamp(s.Soft, 0.02f, 1f);
				// wandering edge: warp the distance by noise, stronger for wider features
				float warp = WarpAt(q);
				float dw = d + warp;
				float ad = Mathf.Abs(dw);
				// fade out past the ends
				float endFade = 1 - Smooth(0, Mathf.Max(6, w * (0.35f + soft)), past);
				// and ease in over the first and last stretch, so ends taper
				float taper = Smooth(0, Mathf.Min(Length * 0.5f, w * 0.5f), Mathf.Min(along, Length - along));
				float ends = endFade * Mathf.Lerp(0.35f, 1, taper);
				if (ends <= 0) return false;
				float hgt = s.Height * ScaleAt(seg, frac);
				switch (s.Kind)
				{
					case SplineKind.Cliff:
					{
						float side = s.HighRight ? -dw : dw; // + towards the high side
						float faceW = Mathf.Max(3f, hgt * (0.18f + 0.5f * soft));
						// the step: rounded foot and lip, steep between
						float step = Smooth(-faceW * 0.5f, faceW * 0.5f, side);
						step = Mathf.Pow(step, 1 + 0.4f * (1 - soft)) ; // sharper lip than foot
						// the top runs out to Width, then eases back down
						float back = 1 - Smooth(w, w * (1.6f + soft), side);
						float k = step * back * ends;
						if (k <= 1e-5f && side < -faceW) { foot = FootWeight(side, faceW, w) * ends; return foot > 0; }
						next = cur + hgt * k;
						face = (1 - Mathf.Abs(2 * Smooth(-faceW * 0.7f, faceW * 0.7f, side) - 1)) * ends;
						top = Smooth(faceW * 0.4f, faceW * 1.2f, side) * back * ends;
						foot = FootWeight(side, faceW, w) * ends;
						return true;
					}
					case SplineKind.Ridge:
					{
						float x = ad / (w * 0.5f * (1 + soft));
						if (x >= 1) return false;
						float bell = 1 - Smooth(0, 1, x);
						float crest = Mathf.Pow(bell, 0.7f + 0.8f * (1 - soft));
						next = cur + hgt * crest * ends;
						face = Smooth(0.2f, 0.6f, x) * (1 - Smooth(0.7f, 1, x)) * ends;
						top = (1 - Smooth(0.1f, 0.3f, x)) * ends;
						return true;
					}
					case SplineKind.Riverbed:
					{
						float half = w * 0.5f, bank = Mathf.Max(3, half * (0.3f + soft));
						if (ad >= half + bank) return false;
						float depth = 1 - Smooth(half - bank * 0.5f, half + bank, ad);
						next = cur - hgt * depth * ends;
						foot = (1 - Smooth(half * 0.6f, half, ad)) * ends;  // the bed
						face = depth * (1 - foot) * ends;                    // the banks
						return true;
					}
					case SplineKind.Ramp:
					case SplineKind.Path:
					{
						float half = w * 0.5f, edge = Mathf.Max(3, half * soft);
						if (ad >= half + edge) return false;
						float a = (1 - Smooth(half - edge * 0.3f, half + edge, ad)) * ends;
						float target;
						if (s.Kind == SplineKind.Ramp)
						{
							float g0 = Ground[0], g1 = Ground[Ground.Length - 1];
							float t = Length > 0 ? Mathf.Clamp01(along / Length) : 0;
							target = Mathf.Lerp(g0, g1, t * t * (3 - 2 * t) * 0.15f + t * 0.85f);
						}
						else target = Lerp(Ground, seg, frac) + (ScaleAt(seg, frac) - 1) * s.Height;
						next = Mathf.Lerp(cur, target, a);
						top = a;
						return true;
					}
				}
				return false;
			}

			static float FootWeight(float side, float faceW, float w)
			{
				// a band below the face, Width/2 wide
				float x = -side - faceW * 0.3f;
				if (x < 0) return 0;
				return 1 - Smooth(w * 0.15f, w * 0.5f, x);
			}
		}

		static float Smooth(float e0, float e1, float x)
		{
			if (e1 == e0) return x < e0 ? 0 : 1;
			float t = Mathf.Clamp01((x - e0) / (e1 - e0));
			return t * t * (3 - 2 * t);
		}

		// ---- applying --------------------------------------------------------

		/// The cells one spline touches, at every image.
		public static RectInt Bounds(TerrainSpline s, List<SanctuarySculpt.Image> images)
		{
			if (s.Points.Count < 2) return new RectInt();
			var pts = new List<Vector2>(); var sc = new List<float>();
			Sample(s, pts, sc);
			Vector2 lo = new Vector2(float.MaxValue, float.MaxValue), hi = new Vector2(float.MinValue, float.MinValue);
			foreach (var p in pts) { lo = Vector2.Min(lo, p); hi = Vector2.Max(hi, p); }
			float r = Reach(s);
			lo -= Vector2.one * r; hi += Vector2.one * r;
			var all = new RectInt();
			foreach (var im in images) all = SanctuarySculpt.Union(all, SanctuarySculpt.ImageCells(im, lo, hi));
			return all;
		}

		/// Shapes the ground (MapScene.Heights) for one spline at every
		/// image, and paints its regions when asked. Every image takes the
		/// original's result: the change is computed from the ground of the
		/// original (as it was before this edit), so mirrored copies come out
		/// exact copies. Where copies overlap (a spline near a mirror line)
		/// their changes add up, the same from either side, so the map stays
		/// symmetric. Returns the cells changed.
		/// step > 1 is for the live preview: only every step-th cell is worked
		/// out and the ones between are filled in, about step² times faster.
		public static RectInt Apply(TerrainSpline s, List<SanctuarySculpt.Image> images, bool paint, int step = 1)
		{
			if (s.Points.Count < 2) return new RectInt();
			var h = MapScene.Heights;
			// every cell is read (below) before any is written (at the end),
			// so the map itself is the original ground: no copy needed
			var src = h;
			step = Mathf.Max(1, step);
			var f = new Field();
			f.Build(s, src);
			// read on the main thread: workers can't touch Unity's API
			float top = SanctuarySculpt.Top, cell = SanctuarySculpt.Cell, size = SanctuarySculpt.Size;
			Vector2 centre = SanctuarySculpt.Centre;
			int res = SanctuarySculpt.Res;
			var all = new RectInt();
			foreach (var im in images) all = SanctuarySculpt.Union(all, SanctuarySculpt.ImageCells(im, f.Min, f.Max));
			var acc = new float[all.height, all.width];
			foreach (var im in images)
			{
				var r = SanctuarySculpt.ImageCells(im, f.Min, f.Max);
				// on a coarse step, only cells on the step grid (counted from all's corner)
				int z0 = r.yMin + Mod(all.yMin - r.yMin, step), x0 = r.xMin + Mod(all.xMin - r.xMin, step);
				int rows = r.yMax > z0 ? (r.yMax - z0 + step - 1) / step : 0;
				// rows in parallel: within one image every cell is its own, and
				// the images take turns, so no two threads write the same cell
				System.Threading.Tasks.Parallel.For(0, rows, row =>
				{
					int z = z0 + row * step;
					for (int x = x0; x < r.xMax; x += step)
					{
						var q = centre + im.Back(new Vector2(x * cell, z * cell) - centre);
						// the original's own ground at q, so every image gets the same result
						float cur = HeightAt(src, q.x, q.y, size, top);
						if (!f.Eval(q, cur, out float next, out _, out _, out _)) continue;
						acc[z - all.yMin, x - all.xMin] += (next - cur) / top;
					}
				});
			}
			if (step > 1) FillBetween(acc, step);
			for (int z = 0; z < all.height; z++)
				for (int x = 0; x < all.width; x++)
					if (acc[z, x] != 0) h[all.yMin + z, all.xMin + x] = Mathf.Clamp01(src[all.yMin + z, all.xMin + x] + acc[z, x]);
			if (paint) PaintRegions(f, images);
			return all;
		}

		static int Mod(int a, int m) => ((a % m) + m) % m;

		/// SanctuarySculpt.HeightAt with the map's size and top passed in, for worker threads.
		static float HeightAt(float[,] h, float x, float z, float size, float top)
		{
			int res = h.GetLength(0);
			float c = size / (res - 1);
			float fx = Mathf.Clamp(x / c, 0, res - 1.001f), fz = Mathf.Clamp(z / c, 0, res - 1.001f);
			int ix = (int)fx, iz = (int)fz;
			float tx = fx - ix, tz = fz - iz;
			return Mathf.Lerp(Mathf.Lerp(h[iz, ix], h[iz, ix + 1], tx), Mathf.Lerp(h[iz + 1, ix], h[iz + 1, ix + 1], tx), tz) * top;
		}

		/// Fills the cells between the step grid's nodes by bilinear blending.
		static void FillBetween(float[,] a, int step)
		{
			int hgt = a.GetLength(0), wid = a.GetLength(1);
			int lastZ = (hgt - 1) / step * step, lastX = (wid - 1) / step * step;
			for (int z = 0; z < hgt; z++)
			{
				int za = Mathf.Min(z / step * step, lastZ), zb = Mathf.Min(za + step, lastZ);
				float tz = zb > za ? (z - za) / (float)(zb - za) : 0;
				for (int x = 0; x < wid; x++)
				{
					if (z % step == 0 && x % step == 0) continue;
					int xa = Mathf.Min(x / step * step, lastX), xb = Mathf.Min(xa + step, lastX);
					float tx = xb > xa ? (x - xa) / (float)(xb - xa) : 0;
					a[z, x] = Mathf.Lerp(Mathf.Lerp(a[za, xa], a[za, xb], tx), Mathf.Lerp(a[zb, xa], a[zb, xb], tx), tz);
				}
			}
		}

		/// Paints the spline's regions into the stratum masks. A layer's mask
		/// is an opacity over the layers below it, so painting layer L raises
		/// L and clears the layers above it by the same weight.
		static void PaintRegions(Field f, List<SanctuarySculpt.Image> images)
		{
			var s = f.S;
			if (s.FaceLayer < 0 && s.TopLayer < 0 && s.FootLayer < 0) return;
			var map = MapScene.Current.map;
			if (map.TexturemapTex == null || map.TexturemapTex2 == null) return;
			var texs = new[] { map.TexturemapTex, map.TexturemapTex2 };
			var px = new[] { texs[0].GetPixels(), texs[1].GetPixels() };
			int mw = texs[0].width, mh = texs[0].height;
			float size = SanctuarySculpt.Size;
			var src = MapScene.Heights;
			foreach (var im in images)
			{
				Vector2 lo = new Vector2(float.MaxValue, float.MaxValue), hi = new Vector2(float.MinValue, float.MinValue);
				foreach (var c in new[] { f.Min, f.Max, new Vector2(f.Min.x, f.Max.y), new Vector2(f.Max.x, f.Min.y) })
				{
					var p = SanctuarySculpt.ToImage(im, c);
					lo = Vector2.Min(lo, p); hi = Vector2.Max(hi, p);
				}
				int x0 = Mathf.Clamp(Mathf.FloorToInt(lo.x / size * mw), 0, mw - 1), x1 = Mathf.Clamp(Mathf.CeilToInt(hi.x / size * mw), 0, mw - 1);
				int y0 = Mathf.Clamp(Mathf.FloorToInt((size - hi.y) / size * mh), 0, mh - 1), y1 = Mathf.Clamp(Mathf.CeilToInt((size - lo.y) / size * mh), 0, mh - 1);
				for (int y = y0; y <= y1; y++)
					for (int x = x0; x <= x1; x++)
					{
						var p = new Vector2((x + 0.5f) / mw * size, size - (y + 0.5f) / mh * size);
						var q = SanctuarySculpt.FromImage(im, p);
						if (!f.Eval(q, 0, out _, out float face, out float topW, out float foot)) continue;
						int i = y * mw + x;
						// lower layers first, so the face (steepest) wins where they meet
						if (s.FootLayer >= 0) PaintLayer(px, i, s.FootLayer, foot * s.PaintStrength);
						if (s.TopLayer >= 0) PaintLayer(px, i, s.TopLayer, topW * s.PaintStrength);
						if (s.FaceLayer >= 0) PaintLayer(px, i, s.FaceLayer, face * s.PaintStrength);
					}
			}
			texs[0].SetPixels(px[0]); texs[0].Apply(false);
			texs[1].SetPixels(px[1]); texs[1].Apply(false);
		}

		/// Layer `layer` (0 = base) shown with weight w at mask pixel i.
		public static void PaintLayer(Color[][] px, int i, int layer, float w)
		{
			w = Mathf.Clamp01(w);
			if (w <= 0) return;
			for (int l = Math.Max(1, layer); l <= 8; l++)
			{
				ref var c = ref px[(l - 1) / 4][i];
				float target = l == layer ? 1 : 0;
				switch ((l - 1) % 4)
				{
					case 0: c.r = Mathf.Lerp(c.r, target, w); break;
					case 1: c.g = Mathf.Lerp(c.g, target, w); break;
					case 2: c.b = Mathf.Lerp(c.b, target, w); break;
					default: c.a = Mathf.Lerp(c.a, target, w); break;
				}
			}
		}
	}
}
