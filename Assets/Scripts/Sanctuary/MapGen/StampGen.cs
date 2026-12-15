// Terrain stamps made from a recipe: a shape (hill, ridge, cliff, crater...)
// roughened with the generator's noise, optionally terraced and eroded.
// The editor's built-in stamps are these recipes at fixed seeds, so nothing
// is shipped as image files; the Sculpt window's New stamp tab makes more.
//
// A stamp is n x n heights in [-1, 1] (most are 0..1; craters, valleys and
// canyons dig below zero). Index [j * n + i]: i runs west to east, j south to
// north. The editor fades every stamp out towards its circle's edge, so a
// recipe only has to keep its shape inside the unit circle.
using System;

namespace Sanctuary.MapGen
{
	public enum StampKind { Hill, Mountain, Ridge, Plateau, Mesa, Cliff, Ramp, Crater, Valley, Canyon, Volcano, Dunes, Rocks }

	public sealed class StampRecipe
	{
		public StampKind Kind = StampKind.Hill;
		public long Seed = 1;
		/// Noise on top of the shape, 0..1.
		public float Roughness = 0.35f;
		/// Water erosion, 0..1 (gullies down the slopes).
		public float Erosion = 0.3f;
		/// Flat steps up the slopes; 0 for none.
		public int Terraces;
		/// Steeper edges and crisper crests, 0..1.
		public float Sharpness = 0.5f;
		/// Stretch along west-east, 0..1 (0 round, 1 long and thin).
		public float Stretch;

		public StampRecipe Clone() => (StampRecipe)MemberwiseClone();
	}

	public static class StampGen
	{
		public const int DefaultSize = 256;

		public static float[] Make(StampRecipe r, int n = DefaultSize)
		{
			var noise = new Noise(r.Seed, "stamp");
			var warp = new Noise(r.Seed, "stamp-warp");
			var rng = new Rng(r.Seed, "stamp-shape");
			float sharp = Clamp01(r.Sharpness), rough = Clamp01(r.Roughness);
			double aspect = 1 + 2.2 * Clamp01(r.Stretch);
			double turn = rng.Range(-0.25, 0.25); // a little variety in heading
			double ct = Math.Cos(turn), st = Math.Sin(turn);
			// noise works in "pixels" of a 256 stamp, whatever n is
			double px = 128.0;
			var h = new float[n * n];

			for (int j = 0; j < n; j++)
				for (int i = 0; i < n; i++)
				{
					double u0 = (i + 0.5) / n * 2 - 1, v0 = (j + 0.5) / n * 2 - 1;
					double u = u0 * ct - v0 * st, v = u0 * st + v0 * ct;
					double wx = u * px, wz = v * px;
					// domain warp: wobbly outlines rather than perfect circles
					double du = warp.Fbm(wx, wz, 70, 3) * 0.18, dv = warp.Fbm(wx + 400, wz - 250, 70, 3) * 0.18;
					double uw = u + du, vw = v + dv;
					double r0 = Math.Sqrt(uw * uw / (aspect * aspect) + vw * vw);
					float fbm = noise.Fbm(wx, wz, 45, 5);
					float ridged = noise.Ridged(wx, wz, 60, 5);
					h[j * n + i] = Shape(r.Kind, uw, vw, r0, aspect, sharp, rough, fbm, ridged, noise, wx, wz);
				}

			if (r.Terraces > 0) Terrace(h, r.Terraces, sharp);
			if (r.Erosion > 0.01f) Erode(h, n, r.Erosion, r.Seed);
			Normalise(h);
			return h;
		}

		static float Shape(StampKind k, double u, double v, double r, double aspect, float sharp, float rough,
			float fbm, float ridged, Noise noise, double wx, double wz)
		{
			// a smooth dome: 1 at the centre, 0 from `edge` out
			float Dome(double rr, double edge) => rr >= edge ? 0f : (float)(0.5 + 0.5 * Math.Cos(Math.PI * rr / edge));
			float Step(double e0, double e1, double x) => Grid.Smoothstep((float)e0, (float)e1, (float)x);
			float edgeW = 0.03f + 0.16f * (1 - sharp);

			switch (k)
			{
				case StampKind.Hill:
				{
					float d = Dome(r, 0.9);
					return d + rough * 0.22f * fbm * d;
				}
				case StampKind.Mountain:
				{
					float d = Dome(r, 0.92);
					float peak = (float)Math.Pow(d, 1.9 - sharp);
					return peak * (0.75f + 0.25f * rough) + rough * 0.45f * ridged * d * d + rough * 0.1f * fbm * d;
				}
				case StampKind.Ridge:
				{
					// a crest along west-east: across falls off fast, along slowly
					double across = Math.Abs(v + 0.12 * fbm) / 0.3, along = Math.Abs(u) / 0.88;
					float d = Dome(Math.Sqrt(across * across + along * along * along * along), 1);
					float crest = (float)Math.Pow(d, 1.6 - sharp);
					return crest * (0.8f + 0.35f * rough * ridged) + 0.08f * rough * fbm * d;
				}
				case StampKind.Plateau:
				case StampKind.Mesa:
				{
					double top = k == StampKind.Mesa ? 0.5 : 0.58;
					float t = 1 - Step(top - edgeW, top + edgeW, r);
					return t * (1 + 0.06f * rough * fbm) + 0.12f * rough * ridged * t * (1 - t) * 4;
				}
				case StampKind.Cliff:
				{
					// low ground west, high ground east; a ragged face between
					double face = u + 0.18 * rough * fbm + 0.06 * rough * ridged;
					float t = Step(-edgeW * 0.8, edgeW * 0.8, face);
					return t * (1 + 0.05f * rough * fbm) + 0.1f * rough * ridged * t * (1 - t) * 4;
				}
				case StampKind.Ramp:
				{
					// a slope rising west to east between flat ends
					float t = Step(-0.55, 0.55, u);
					return t + 0.03f * rough * fbm;
				}
				case StampKind.Crater:
				{
					float rim = (float)Math.Exp(-Math.Pow((r - 0.55) / (0.09 + 0.08 * (1 - sharp)), 2));
					float bowl = 1 - Step(0.2, 0.55, r);
					return rim * (0.8f + 0.3f * rough * ridged) - 0.75f * bowl + 0.05f * rough * fbm;
				}
				case StampKind.Valley:
				{
					double across = Math.Abs(v + 0.15 * fbm) / 0.42, along = Math.Abs(u) / 0.9;
					float d = Dome(Math.Sqrt(across * across + along * along * along * along), 1);
					return -(float)Math.Pow(d, 1.2) * (0.9f + 0.15f * rough * fbm);
				}
				case StampKind.Canyon:
				{
					double across = Math.Abs(v + 0.2 * fbm * (0.5 + rough));
					double along = Math.Abs(u) / 0.9;
					float walls = 1 - Step(0.1, 0.1 + edgeW * 1.4, across);
					float ends = 1 - Step(0.6, 1.0, along);
					return -walls * ends * (0.95f + 0.1f * rough * ridged);
				}
				case StampKind.Volcano:
				{
					float cone = (float)Math.Max(0, 1 - r / 0.9);
					cone = (float)Math.Pow(cone, 1.25 - 0.4 * sharp);
					float vent = (float)Math.Exp(-Math.Pow(r / (0.12 + 0.05 * (1 - sharp)), 2));
					return cone * (1 + 0.15f * rough * ridged) - 0.55f * vent;
				}
				case StampKind.Dunes:
				{
					double phase = u * 9 + 1.6 * noise.Fbm(wx, wz, 60, 3);
					float wave = (float)Math.Pow(0.5 + 0.5 * Math.Sin(phase), 1.5 + 2 * sharp);
					return wave * Dome(r, 0.95) * (0.8f + 0.3f * rough * fbm);
				}
				case StampKind.Rocks:
				{
					float spikes = Math.Max(0, ridged - (0.6f - 0.2f * rough)) * 2.6f;
					return (float)Math.Pow(spikes, 1.2 - 0.5 * sharp) * Dome(r, 0.92) + 0.15f * Dome(r, 0.7);
				}
			}
			return 0;
		}

		/// Flat steps with steep risers on the rising part of the stamp.
		static void Terrace(float[] h, int steps, float sharp)
		{
			float exp = 1 + 5 * sharp;
			for (int i = 0; i < h.Length; i++)
			{
				float v = h[i];
				if (v <= 0) continue;
				float f = v * steps, fl = (float)Math.Floor(f), t = f - fl;
				h[i] = (fl + (float)Math.Pow(t, exp)) / steps;
			}
		}

		/// Droplet erosion: rain runs downhill, picking up ground on steep
		/// ground and dropping it where it slows. Heights are scaled to tens
		/// of metres over the stamp while it runs, so the slopes mean something.
		static void Erode(float[] h, int n, float amount, long seed)
		{
			const float Scale = 60f;
			for (int i = 0; i < h.Length; i++) h[i] *= Scale;
			var rng = new Rng(seed, "stamp-erosion");
			int drops = (int)(amount * n * n * 0.8);
			const float inertia = 0.08f, capacityK = 4f, minCap = 0.01f, erodeK = 0.3f, depositK = 0.3f, evaporate = 0.02f, gravity = 4f;
			for (int d = 0; d < drops; d++)
			{
				float x = (float)rng.Range(1, n - 2), z = (float)rng.Range(1, n - 2);
				float dx = 0, dz = 0, speed = 1, water = 1, sediment = 0;
				for (int life = 0; life < 40; life++)
				{
					int xi = (int)x, zi = (int)z;
					float fx = x - xi, fz = z - zi;
					Gradient(h, n, xi, zi, fx, fz, out float gx, out float gz, out float height);
					dx = dx * inertia - gx * (1 - inertia);
					dz = dz * inertia - gz * (1 - inertia);
					float len = (float)Math.Sqrt(dx * dx + dz * dz);
					if (len < 1e-6f) break;
					dx /= len; dz /= len;
					float nx = x + dx, nz = z + dz;
					if (nx < 1 || nz < 1 || nx >= n - 2 || nz >= n - 2) break;
					Gradient(h, n, (int)nx, (int)nz, nx - (int)nx, nz - (int)nz, out _, out _, out float nh);
					float dh = nh - height;
					float cap = Math.Max(-dh * speed * water * capacityK, minCap);
					if (sediment > cap || dh > 0)
					{
						float drop = dh > 0 ? Math.Min(dh, sediment) : (sediment - cap) * depositK;
						sediment -= drop;
						Splat(h, n, xi, zi, fx, fz, drop);
					}
					else
					{
						float take = Math.Min((cap - sediment) * erodeK, -dh);
						sediment += take;
						Splat(h, n, xi, zi, fx, fz, -take);
					}
					speed = (float)Math.Sqrt(Math.Max(0, speed * speed - dh * gravity));
					water *= 1 - evaporate;
					x = nx; z = nz;
				}
			}
			// settle loose ground so the gullies don't leave single-cell spikes
			var tmp = new float[h.Length];
			for (int it = 0; it < 2; it++)
			{
				Array.Copy(h, tmp, h.Length);
				for (int j = 1; j < n - 1; j++)
					for (int i = 1; i < n - 1; i++)
					{
						int c = j * n + i;
						float avg = (tmp[c - 1] + tmp[c + 1] + tmp[c - n] + tmp[c + n]) * 0.25f;
						h[c] = tmp[c] * 0.7f + avg * 0.3f;
					}
			}
			for (int i = 0; i < h.Length; i++) h[i] /= Scale;
		}

		static void Gradient(float[] h, int n, int x, int z, float fx, float fz, out float gx, out float gz, out float height)
		{
			int c = z * n + x;
			float a = h[c], b = h[c + 1], cc = h[c + n], d = h[c + n + 1];
			gx = (b - a) * (1 - fz) + (d - cc) * fz;
			gz = (cc - a) * (1 - fx) + (d - b) * fx;
			height = a * (1 - fx) * (1 - fz) + b * fx * (1 - fz) + cc * (1 - fx) * fz + d * fx * fz;
		}

		// spread a change over the 3 x 3 cells around the drop, weighted by distance
		static void Splat(float[] h, int n, int x, int z, float fx, float fz, float amount)
		{
			float total = 0;
			Span<float> w = stackalloc float[9];
			int k = 0;
			for (int oz = -1; oz <= 1; oz++)
				for (int ox = -1; ox <= 1; ox++, k++)
				{
					float ddx = ox - fx + 0.5f, ddz = oz - fz + 0.5f;
					float wt = Math.Max(0, 1.6f - (float)Math.Sqrt(ddx * ddx + ddz * ddz));
					w[k] = wt; total += wt;
				}
			if (total <= 0) return;
			k = 0;
			for (int oz = -1; oz <= 1; oz++)
				for (int ox = -1; ox <= 1; ox++, k++)
				{
					int xx = x + ox, zz = z + oz;
					if (xx < 0 || zz < 0 || xx >= n || zz >= n) continue;
					h[zz * n + xx] += amount * w[k] / total;
				}
		}

		/// Scales so the largest |height| is 1.
		public static void Normalise(float[] h)
		{
			float m = 0;
			foreach (var v in h) m = Math.Max(m, Math.Abs(v));
			if (m < 1e-6f) return;
			for (int i = 0; i < h.Length; i++) h[i] /= m;
		}

		static float Clamp01(float v) => v < 0 ? 0 : v > 1 ? 1 : v;
	}
}
