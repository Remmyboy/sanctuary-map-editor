// A square float field over the terrain, one sample per heightmap vertex.
// Indexed [x, z] with z = 0 at the south edge (Unity's row order); the
// heightmap file stores north first, and the writer flips it.
// No UnityEngine dependency: the generator also runs in the dotnet CLI.
using System;
using System.Threading.Tasks;

namespace Sanctuary.MapGen
{
	public sealed class Grid
	{
		public readonly int N;
		public readonly float[] D;

		public Grid(int n, float fill = 0)
		{
			N = n;
			D = new float[n * n];
			if (fill != 0) Array.Fill(D, fill);
		}

		public float this[int x, int z]
		{
			get => D[z * N + x];
			set => D[z * N + x] = value;
		}

		public Grid Clone()
		{
			var g = new Grid(N);
			Array.Copy(D, g.D, D.Length);
			return g;
		}

		public float At(int x, int z)
		{
			if (x < 0) x = 0; else if (x >= N) x = N - 1;
			if (z < 0) z = 0; else if (z >= N) z = N - 1;
			return D[z * N + x];
		}

		/// Bilinear sample at a position in cells.
		public float Sample(double x, double z)
		{
			if (x < 0) x = 0; else if (x > N - 1) x = N - 1;
			if (z < 0) z = 0; else if (z > N - 1) z = N - 1;
			int x0 = (int)x, z0 = (int)z;
			int x1 = Math.Min(x0 + 1, N - 1), z1 = Math.Min(z0 + 1, N - 1);
			float fx = (float)(x - x0), fz = (float)(z - z0);
			float a = D[z0 * N + x0] + (D[z0 * N + x1] - D[z0 * N + x0]) * fx;
			float b = D[z1 * N + x0] + (D[z1 * N + x1] - D[z1 * N + x0]) * fx;
			return a + (b - a) * fz;
		}

		/// Fills every cell from f(x, z), rows in parallel.
		public Grid Fill(Func<int, int, float> f)
		{
			Parallel.For(0, N, z =>
			{
				int o = z * N;
				for (int x = 0; x < N; x++) D[o + x] = f(x, z);
			});
			return this;
		}

		/// Replaces every cell with f(x, z, old), rows in parallel.
		public Grid Apply(Func<int, int, float, float> f)
		{
			Parallel.For(0, N, z =>
			{
				int o = z * N;
				for (int x = 0; x < N; x++) D[o + x] = f(x, z, D[o + x]);
			});
			return this;
		}

		public float Min() { float m = float.MaxValue; foreach (var v in D) if (v < m) m = v; return m; }
		public float Max() { float m = float.MinValue; foreach (var v in D) if (v > m) m = v; return m; }

		/// Separable gaussian blur (clamped edges).
		public Grid Blur(double sigma)
		{
			if (sigma <= 0) return Clone();
			int r = Math.Max(1, (int)Math.Ceiling(sigma * 3));
			var k = new float[2 * r + 1];
			double sum = 0;
			for (int i = -r; i <= r; i++) { k[i + r] = (float)Math.Exp(-i * i / (2 * sigma * sigma)); sum += k[i + r]; }
			for (int i = 0; i < k.Length; i++) k[i] /= (float)sum;
			var tmp = new Grid(N);
			var outp = new Grid(N);
			int n = N;
			var src = D; var t = tmp.D; var o = outp.D;
			Parallel.For(0, n, z =>
			{
				int row = z * n;
				for (int x = 0; x < n; x++)
				{
					float acc = 0;
					for (int i = -r; i <= r; i++)
					{
						int xx = x + i; if (xx < 0) xx = 0; else if (xx >= n) xx = n - 1;
						acc += src[row + xx] * k[i + r];
					}
					t[row + x] = acc;
				}
			});
			Parallel.For(0, n, z =>
			{
				for (int x = 0; x < n; x++)
				{
					float acc = 0;
					for (int i = -r; i <= r; i++)
					{
						int zz = z + i; if (zz < 0) zz = 0; else if (zz >= n) zz = n - 1;
						acc += t[zz * n + x] * k[i + r];
					}
					o[z * n + x] = acc;
				}
			});
			return outp;
		}

		/// Slope in degrees, for cells `cell` metres apart.
		public Grid SlopeDegrees(double cell)
		{
			var s = new Grid(N);
			int n = N;
			Parallel.For(0, n, z =>
			{
				for (int x = 0; x < n; x++)
				{
					double gx = (At(x + 1, z) - At(x - 1, z)) / ((x > 0 && x < n - 1 ? 2 : 1) * cell);
					double gz = (At(x, z + 1) - At(x, z - 1)) / ((z > 0 && z < n - 1 ? 2 : 1) * cell);
					s.D[z * n + x] = (float)(Math.Atan(Math.Sqrt(gx * gx + gz * gz)) * 180 / Math.PI);
				}
			});
			return s;
		}

		public static float Smoothstep(float e0, float e1, float x)
		{
			float t = (x - e0) / (e1 - e0);
			if (t < 0) t = 0; else if (t > 1) t = 1;
			return t * t * (3 - 2 * t);
		}

		public static float Lerp(float a, float b, float t) => a + (b - a) * t;
		public static float Clamp01(float v) => v < 0 ? 0 : v > 1 ? 1 : v;
	}
}
