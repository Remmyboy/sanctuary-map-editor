// Deterministic randomness for the generator. System.Random is avoided so a
// seed gives the same map in the Unity editor and the dotnet CLI.
using System;

namespace Sanctuary.MapGen
{
	/// SplitMix64: tiny, fast, identical on every runtime.
	public sealed class Rng
	{
		ulong s;
		public Rng(ulong seed) { s = seed; }
		public Rng(long seed, string stream) { s = (ulong)seed ^ Hash(stream); Next(); }

		public static ulong Hash(string text)
		{
			ulong h = 1469598103934665603UL;
			foreach (char c in text) { h ^= c; h *= 1099511628211UL; }
			return h;
		}

		public ulong Next()
		{
			ulong z = (s += 0x9E3779B97F4A7C15UL);
			z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
			z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
			return z ^ (z >> 31);
		}

		/// [0, 1)
		public double Float() => (Next() >> 11) * (1.0 / (1UL << 53));
		public double Range(double a, double b) => a + (b - a) * Float();
		public int Int(int maxExclusive) => (int)(Float() * maxExclusive);
		public int Int(int min, int maxExclusive) => min + Int(maxExclusive - min);
		public bool Chance(double p) => Float() < p;
		public T Pick<T>(T[] items) => items[Int(items.Length)];

		public double Normal(double mean, double sd)
		{
			double u = 1 - Float(), v = Float();
			return mean + sd * Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * v);
		}
	}

	/// 2D gradient noise (Perlin) with a seeded permutation, plus fractal
	/// helpers. Output is roughly in [-1, 1].
	public sealed class Noise
	{
		readonly int[] perm = new int[512];
		static readonly float[] gx = new float[16], gz = new float[16];

		static Noise()
		{
			for (int i = 0; i < 16; i++)
			{
				double a = 2 * Math.PI * i / 16;
				gx[i] = (float)Math.Cos(a); gz[i] = (float)Math.Sin(a);
			}
		}

		public Noise(long seed, string stream)
		{
			var r = new Rng(seed, stream);
			var p = new int[256];
			for (int i = 0; i < 256; i++) p[i] = i;
			for (int i = 255; i > 0; i--) { int j = r.Int(i + 1); int t = p[i]; p[i] = p[j]; p[j] = t; }
			for (int i = 0; i < 512; i++) perm[i] = p[i & 255];
		}

		static float Fade(float t) => t * t * t * (t * (t * 6 - 15) + 10);

		float Grad(int h, float x, float z) { h &= 15; return gx[h] * x + gz[h] * z; }

		public float Perlin(double x, double z)
		{
			int xi = (int)Math.Floor(x), zi = (int)Math.Floor(z);
			float xf = (float)(x - xi), zf = (float)(z - zi);
			xi &= 255; zi &= 255;
			int aa = perm[perm[xi] + zi], ab = perm[perm[xi] + zi + 1];
			int ba = perm[perm[xi + 1] + zi], bb = perm[perm[xi + 1] + zi + 1];
			float u = Fade(xf), v = Fade(zf);
			float x1 = Grid.Lerp(Grad(aa, xf, zf), Grad(ba, xf - 1, zf), u);
			float x2 = Grid.Lerp(Grad(ab, xf, zf - 1), Grad(bb, xf - 1, zf - 1), u);
			return Grid.Lerp(x1, x2, v) * 1.41f;
		}

		/// Fractal noise; `scale` is the feature size of the first octave in metres.
		public float Fbm(double x, double z, double scale, int octaves = 4, float persistence = 0.5f, double lacunarity = 2)
		{
			float sum = 0, amp = 1, norm = 0;
			double f = 1 / scale;
			for (int o = 0; o < octaves; o++)
			{
				sum += amp * Perlin(x * f + o * 31.7, z * f - o * 17.3);
				norm += amp; amp *= persistence; f *= lacunarity;
			}
			return sum / norm;
		}

		/// Ridged multifractal in [0, 1]: sharp crests, for mountains.
		public float Ridged(double x, double z, double scale, int octaves = 5)
		{
			float sum = 0, amp = 0.5f, weight = 1, norm = 0;
			double f = 1 / scale;
			for (int o = 0; o < octaves; o++)
			{
				float n = 1 - Math.Abs(Perlin(x * f + o * 11.1, z * f + o * 7.7));
				n *= n * weight;
				weight = Grid.Clamp01(n * 2);
				sum += n * amp; norm += amp; amp *= 0.5f; f *= 2;
			}
			return sum / norm;
		}

		/// Fills a grid of fbm noise over metres (cell size `cell`), warped by a
		/// second noise field for less grid-like shapes.
		public Grid FbmGrid(int n, double cell, double scale, int octaves = 4, float persistence = 0.5f, double warp = 0)
		{
			var g = new Grid(n);
			return g.Fill((x, z) =>
			{
				double px = x * cell, pz = z * cell;
				if (warp > 0)
				{
					double wx = Perlin(px / (scale * 1.7) + 91.3, pz / (scale * 1.7) - 12.1);
					double wz = Perlin(px / (scale * 1.7) - 41.9, pz / (scale * 1.7) + 63.5);
					px += wx * warp; pz += wz * warp;
				}
				return Fbm(px, pz, scale, octaves, persistence);
			});
		}

		public Grid RidgedGrid(int n, double cell, double scale, int octaves = 5)
		{
			var g = new Grid(n);
			return g.Fill((x, z) => Ridged(x * cell, z * cell, scale, octaves));
		}
	}
}
