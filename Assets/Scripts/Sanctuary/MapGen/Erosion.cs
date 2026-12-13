// Droplet hydraulic erosion plus a thermal (talus) pass. Erosion is what
// turns stamped shapes into believable terrain: gullies on cliffs, sediment
// fans at their feet, softened ridgelines.
//
// Symmetry: droplets start only in the fundamental domain, and every height
// change a droplet makes is applied at all symmetry images of that cell.
// A symmetric field therefore stays exactly symmetric, as if each image had
// its own droplet, with no averaging blur.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Sanctuary.MapGen
{
	public static class Erosion
	{
		public sealed class Settings
		{
			public int Droplets;
			public int Lifetime = 40;
			public float Inertia = 0.06f;
			public float Capacity = 5f;
			public float MinCapacity = 0.02f;
			public float ErodeSpeed = 0.28f;
			public float DepositSpeed = 0.25f;
			public float Evaporate = 0.015f;
			public float Gravity = 4f;
			public int Radius = 3;
			public float MaxStep = 1.2f;
		}

		/// Erodes h in place. `protect` (0..1) scales erosion and deposit
		/// down where gameplay needs exact shapes (ramps, pads, base tops).
		/// Returns the net deposition per cell (positive = sediment laid down).
		///
		/// Droplets run in parallel, deterministically: each belongs to the
		/// tile it starts in, and tiles run in fixed waves where no two
		/// tiles of a wave can touch the same cells (their own or any
		/// symmetry image's). Within a tile droplets keep their seeded order,
		/// so a seed gives the same terrain on any number of cores.
		public static Grid Hydraulic(Grid h, Grid protect, Symmetry sym, long seed, Settings s, Action<float> progress = null)
		{
			int n = h.N;
			var dep = new Grid(n);
			var rng = new Rng(seed, "erosion");
			int k = sym.Order;

			// precomputed erosion brush
			int R = s.Radius;
			int bn = 0;
			var bx = new int[(2 * R + 1) * (2 * R + 1)];
			var bz = new int[bx.Length];
			var bw = new float[bx.Length];
			float wsum = 0;
			for (int dz = -R; dz <= R; dz++)
				for (int dx = -R; dx <= R; dx++)
				{
					float d = (float)Math.Sqrt(dx * dx + dz * dz);
					if (d > R) continue;
					bx[bn] = dx; bz[bn] = dz; bw[bn] = 1 - d / R; wsum += bw[bn]; bn++;
				}
			for (int i = 0; i < bn; i++) bw[i] /= wsum;

			float[] H = h.D;
			float[] P = protect?.D;

			// droplet starts, in seeded order, grouped by tile. A droplet moves
			// one cell a step, so it stays within `reach` of its start.
			int reach = s.Lifetime + R + 3;
			int TS = Math.Max(2 * reach + 8, 96);
			int tn = (n + TS - 1) / TS, tiles = tn * tn;
			var starts = new List<float>[tiles];
			for (int d = 0; d < s.Droplets; d++)
			{
				float px = (float)rng.Range(R + 1, n - R - 2), pz = (float)rng.Range(R + 1, n - R - 2);
				if (!sym.InDomain(new V2(px, pz))) continue;
				int t = (int)pz / TS * tn + (int)px / TS;
				(starts[t] ?? (starts[t] = new List<float>())).Add(px);
				starts[t].Add(pz);
			}

			// each tile's footprint: the tiles its droplets can change, at
			// every image, as a bitset; then greedy waves in tile order
			int words = (tiles + 63) / 64;
			var waves = new List<List<int>>();
			var waveUnion = new List<ulong[]>();
			{
				var xs = new int[k]; var zs = new int[k];
				for (int t = 0; t < tiles; t++)
				{
					if (starts[t] == null) continue;
					var fp = new ulong[words];
					int x0 = Math.Max(0, t % tn * TS - reach), x1 = Math.Min(n - 1, (t % tn + 1) * TS + reach);
					int z0 = Math.Max(0, t / tn * TS - reach), z1 = Math.Min(n - 1, (t / tn + 1) * TS + reach);
					int[] cx = { x0, x1, x0, x1 }, cz = { z0, z0, z1, z1 };
					var lox = new int[k]; var hix = new int[k]; var loz = new int[k]; var hiz = new int[k];
					for (int i = 0; i < k; i++) { lox[i] = loz[i] = int.MaxValue; hix[i] = hiz[i] = int.MinValue; }
					for (int c = 0; c < 4; c++)
					{
						sym.IndexImages(n, cx[c], cz[c], xs, zs);
						for (int i = 0; i < k; i++)
						{
							lox[i] = Math.Min(lox[i], xs[i]); hix[i] = Math.Max(hix[i], xs[i]);
							loz[i] = Math.Min(loz[i], zs[i]); hiz[i] = Math.Max(hiz[i], zs[i]);
						}
					}
					for (int i = 0; i < k; i++)
					{
						int tx0 = Math.Max(0, (lox[i] - 2) / TS), tx1 = Math.Min(tn - 1, (hix[i] + 2) / TS);
						int tz0 = Math.Max(0, (loz[i] - 2) / TS), tz1 = Math.Min(tn - 1, (hiz[i] + 2) / TS);
						for (int tz = tz0; tz <= tz1; tz++)
							for (int tx = tx0; tx <= tx1; tx++) { int b = tz * tn + tx; fp[b >> 6] |= 1UL << (b & 63); }
					}
					int w = 0;
					for (; w < waves.Count; w++)
					{
						var u = waveUnion[w]; bool clash = false;
						for (int q = 0; q < words && !clash; q++) clash = (u[q] & fp[q]) != 0;
						if (!clash) break;
					}
					if (w == waves.Count) { waves.Add(new List<int>()); waveUnion.Add(new ulong[words]); }
					waves[w].Add(t);
					for (int q = 0; q < words; q++) waveUnion[w][q] |= fp[q];
				}
			}

			float HeightGrad(float px, float pz, out float gx, out float gz)
			{
				int x = (int)px, z = (int)pz;
				float u = px - x, v = pz - z;
				int i = z * n + x;
				float h00 = H[i], h10 = H[i + 1], h01 = H[i + n], h11 = H[i + n + 1];
				gx = (h10 - h00) * (1 - v) + (h11 - h01) * v;
				gz = (h01 - h00) * (1 - u) + (h11 - h10) * u;
				return h00 * (1 - u) * (1 - v) + h10 * u * (1 - v) + h01 * (1 - u) * v + h11 * u * v;
			}

			void RunTile(int t)
			{
				var xs = new int[k]; var zs = new int[k];
				void Change(int x, int z, float delta)
				{
					// apply at x,z and all its images
					sym.IndexImages(n, x, z, xs, zs);
					for (int i = 0; i < k; i++)
					{
						// images that coincide (on a mirror line) get the change once
						bool dup = false;
						for (int j = 0; j < i; j++) if (xs[j] == xs[i] && zs[j] == zs[i]) { dup = true; break; }
						if (dup) continue;
						int idx = zs[i] * n + xs[i];
						H[idx] += delta;
						dep.D[idx] += delta;
					}
				}
				var st = starts[t];
				for (int q = 0; q < st.Count; q += 2)
				{
					float px = st[q], pz = st[q + 1];
					float dirx = 0, dirz = 0, speed = 1, water = 1, sediment = 0;
					for (int life = 0; life < s.Lifetime; life++)
					{
						int nx = (int)px, nz = (int)pz;
						float ox = px - nx, oz = pz - nz;
						float hOld = HeightGrad(px, pz, out float gx, out float gz);
						dirx = dirx * s.Inertia - gx * (1 - s.Inertia);
						dirz = dirz * s.Inertia - gz * (1 - s.Inertia);
						float len = (float)Math.Sqrt(dirx * dirx + dirz * dirz);
						if (len < 1e-6f) break;
						dirx /= len; dirz /= len;
						px += dirx; pz += dirz;
						if (px < R + 1 || pz < R + 1 || px >= n - R - 2 || pz >= n - R - 2) break;
						float hNew = HeightGrad(px, pz, out _, out _);
						float dh = hNew - hOld;
						float prot = P == null ? 0 : P[nz * n + nx];
						float cap = Math.Max(-dh * speed * water * s.Capacity, s.MinCapacity);
						if (sediment > cap || dh > 0)
						{
							float amt = dh > 0 ? Math.Min(dh, sediment) : (sediment - cap) * s.DepositSpeed;
							amt *= 1 - prot;
							sediment -= amt;
							Change(nx, nz, amt * (1 - ox) * (1 - oz));
							Change(nx + 1, nz, amt * ox * (1 - oz));
							Change(nx, nz + 1, amt * (1 - ox) * oz);
							Change(nx + 1, nz + 1, amt * ox * oz);
						}
						else
						{
							float amt = Math.Min((cap - sediment) * s.ErodeSpeed, Math.Min(-dh, s.MaxStep));
							amt *= 1 - prot;
							for (int b = 0; b < bn; b++)
							{
								int ex = nx + bx[b], ez = nz + bz[b];
								int idx = ez * n + ex;
								float w = amt * bw[b];
								float take = H[idx] < w ? H[idx] : w;
								Change(ex, ez, -take);
								sediment += take;
							}
						}
						speed = (float)Math.Sqrt(Math.Max(0, speed * speed + dh * -s.Gravity));
						water *= 1 - s.Evaporate;
					}
				}
			}

			for (int w = 0; w < waves.Count; w++)
			{
				progress?.Invoke((float)w / waves.Count);
				Parallel.ForEach(waves[w], RunTile);
			}
			progress?.Invoke(1);
			return dep;
		}

		/// Moves material downhill where the local slope exceeds the talus
		/// angle. Jacobi-style (double buffered) so it keeps symmetry.
		public static void Thermal(Grid h, Grid protect, int iterations, float talusDeg, float rate = 0.4f)
		{
			int n = h.N;
			float talus = (float)Math.Tan(talusDeg * Math.PI / 180);
			var next = new float[n * n];
			for (int it = 0; it < iterations; it++)
			{
				var H = h.D;
				Parallel.For(1, n - 1, z =>
				{
					for (int x = 1; x < n - 1; x++)
					{
						int i = z * n + x;
						float c = H[i];
						float delta = 0;
						// exchange with 4 neighbours, symmetric in both directions
						delta += Flow(H[i - 1], c, talus, rate);
						delta += Flow(H[i + 1], c, talus, rate);
						delta += Flow(H[i - n], c, talus, rate);
						delta += Flow(H[i + n], c, talus, rate);
						float p = protect == null ? 0 : protect.D[i];
						next[i] = c + delta * (1 - p);
					}
				});
				for (int z = 1; z < n - 1; z++) Array.Copy(next, z * n + 1, H, z * n + 1, n - 2);
			}
		}

		// material moving into the cell from a neighbour (negative = out)
		static float Flow(float nb, float c, float talus, float rate)
		{
			float d = nb - c;
			float excess = Math.Abs(d) - talus;
			if (excess <= 0) return 0;
			return Math.Sign(d) * excess * rate * 0.25f;
		}
	}
}
