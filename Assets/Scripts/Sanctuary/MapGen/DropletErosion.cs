// Droplet erosion on a small square field: rain runs downhill, picking up
// ground on steep ground and dropping it where it slows. Shared by the
// stamp maker (StampGen) and the editor's erosion brush and Weather action
// (SanctuaryWeather).
//
// With `conserve` on, no ground is lost: changes near the edge go to the
// cells that exist, and a droplet that stops or runs off drops what it
// carries where it is. The stamp maker keeps the original behaviour.
// No UnityEngine dependency: StampGen also runs in the dotnet CLI.
using System;

namespace Sanctuary.MapGen
{
	public static class DropletErosion
	{
		public sealed class Params
		{
			public float Inertia = 0.08f, Capacity = 4f, MinCapacity = 0.01f, Erode = 0.3f, Deposit = 0.3f, Evaporate = 0.02f, Gravity = 4f;
			public int Lifetime = 40;
		}

		/// Runs `drops` droplets on h (n x n, [z * n + x]). `start` (0..1,
		/// optional) is where droplets may start and how much they may take
		/// there.
		public static void Run(float[] h, int n, int drops, long seed, string stream, Params p, float[] start = null, bool conserve = false)
		{
			var rng = new Rng(seed, stream);
			for (int d = 0; d < drops; d++)
			{
				float x = (float)rng.Range(1, n - 2), z = (float)rng.Range(1, n - 2);
				float allow = 1;
				if (start != null)
				{
					allow = start[(int)z * n + (int)x];
					if (allow <= 0) continue;
				}
				float dx = 0, dz = 0, speed = 1, water = 1, sediment = 0;
				int xi = (int)x, zi = (int)z;
				float fx = x - xi, fz = z - zi;
				for (int life = 0; life < p.Lifetime; life++)
				{
					xi = (int)x; zi = (int)z;
					fx = x - xi; fz = z - zi;
					Gradient(h, n, xi, zi, fx, fz, out float gx, out float gz, out float height);
					dx = dx * p.Inertia - gx * (1 - p.Inertia);
					dz = dz * p.Inertia - gz * (1 - p.Inertia);
					float len = (float)Math.Sqrt(dx * dx + dz * dz);
					if (len < 1e-6f) break;
					dx /= len; dz /= len;
					float nx = x + dx, nz = z + dz;
					if (nx < 1 || nz < 1 || nx >= n - 2 || nz >= n - 2) break;
					Gradient(h, n, (int)nx, (int)nz, nx - (int)nx, nz - (int)nz, out _, out _, out float nh);
					float dh = nh - height;
					float cap = Math.Max(-dh * speed * water * p.Capacity, p.MinCapacity);
					if (sediment > cap || dh > 0)
					{
						float drop = dh > 0 ? Math.Min(dh, sediment) : (sediment - cap) * p.Deposit;
						sediment -= drop;
						Splat(h, n, xi, zi, fx, fz, drop, conserve);
					}
					else
					{
						float take = Math.Min((cap - sediment) * p.Erode, -dh) * allow;
						sediment += take;
						Splat(h, n, xi, zi, fx, fz, -take, conserve);
					}
					speed = (float)Math.Sqrt(Math.Max(0, speed * speed - dh * p.Gravity));
					water *= 1 - p.Evaporate;
					x = nx; z = nz;
				}
				// what it still carries comes down where it stopped
				if (conserve && sediment > 0) Splat(h, n, xi, zi, fx, fz, sediment, true);
			}
		}

		static void Gradient(float[] h, int n, int x, int z, float fx, float fz, out float gx, out float gz, out float height)
		{
			int c = z * n + x;
			float a = h[c], b = h[c + 1], cc = h[c + n], d = h[c + n + 1];
			gx = (b - a) * (1 - fz) + (d - cc) * fz;
			gz = (cc - a) * (1 - fx) + (d - b) * fx;
			height = a * (1 - fx) * (1 - fz) + b * fx * (1 - fz) + cc * (1 - fx) * fz + d * fx * fz;
		}

		// spread a change over the 3 x 3 cells around the drop, weighted by
		// distance; `conserve` shares it among the cells that exist
		static void Splat(float[] h, int n, int x, int z, float fx, float fz, float amount, bool conserve)
		{
			float total = 0;
			Span<float> w = stackalloc float[9];
			int k = 0;
			for (int oz = -1; oz <= 1; oz++)
				for (int ox = -1; ox <= 1; ox++, k++)
				{
					float ddx = ox - fx + 0.5f, ddz = oz - fz + 0.5f;
					float wt = Math.Max(0, 1.6f - (float)Math.Sqrt(ddx * ddx + ddz * ddz));
					int xx = x + ox, zz = z + oz;
					if (conserve && (xx < 0 || zz < 0 || xx >= n || zz >= n)) wt = 0;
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

		/// Thermal erosion: ground steeper than the talus angle slides to its
		/// lower neighbour (scree at the foot of cliffs). Each exchange moves
		/// the same amount out of one cell and into the other, so nothing is
		/// lost; `allow` (0..1) scales the exchange by the smaller of the two
		/// cells' values. `talus` is a height difference per cell.
		public static void Thermal(float[] h, int n, int iterations, float talus, float[] allow, float rate = 0.25f)
		{
			var delta = new float[h.Length];
			for (int it = 0; it < iterations; it++)
			{
				Array.Clear(delta, 0, delta.Length);
				for (int z = 0; z < n; z++)
					for (int x = 0; x < n; x++)
					{
						int i = z * n + x;
						// each pair once: east and north neighbours
						if (x + 1 < n) Pair(i, i + 1);
						if (z + 1 < n) Pair(i, i + n);
					}
				for (int i = 0; i < h.Length; i++) h[i] += delta[i];
			}

			void Pair(int a, int b)
			{
				float d = h[a] - h[b];
				float ex = Math.Abs(d) - talus;
				if (ex <= 0) return;
				float k = allow == null ? 1 : Math.Min(allow[a], allow[b]);
				if (k <= 0) return;
				float m = Math.Sign(d) * ex * rate * 0.25f * k;
				delta[a] -= m; delta[b] += m;
			}
		}
	}
}
