// Map symmetry. The mirrors and the 90/180 degree turns map grid vertices
// onto grid vertices exactly (the centre of a 2^n+1 grid is a vertex), so
// enforcing them on a field is exact. Turns by other angles (3, 5, 6 or more
// teams) land between vertices: those are enforced by sampling, on the disc
// the map is played on, and are symmetric to a few centimetres.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Sanctuary.MapGen
{
	public enum SymmetryKind
	{
		/// 180 degree rotation about the centre (the classic 1v1 / team split).
		Point2,
		/// Mirror across the vertical (north-south) centre line: west vs east.
		MirrorX,
		/// Mirror across the horizontal centre line: south vs north.
		MirrorZ,
		/// Mirror across the SW-NE diagonal.
		Diagonal,
		/// Four-fold rotation (4-player FFA, 2v2 corners).
		Quad,
		/// N-fold rotation (3 or more teams), played on a round area.
		Rotate,
	}

	public struct V2
	{
		public double X, Z;
		public V2(double x, double z) { X = x; Z = z; }
		public static V2 operator +(V2 a, V2 b) => new V2(a.X + b.X, a.Z + b.Z);
		public static V2 operator -(V2 a, V2 b) => new V2(a.X - b.X, a.Z - b.Z);
		public static V2 operator *(V2 a, double s) => new V2(a.X * s, a.Z * s);
		public double Length => Math.Sqrt(X * X + Z * Z);
		public V2 Normalized { get { double l = Length; return l > 0 ? new V2(X / l, Z / l) : this; } }
		public V2 Perp => new V2(-Z, X);
		public static double Dist(V2 a, V2 b) => (a - b).Length;
		public static double Dot(V2 a, V2 b) => a.X * b.X + a.Z * b.Z;
		public override string ToString() => $"({X:0.#}, {Z:0.#})";
	}

	public sealed class Symmetry
	{
		public readonly SymmetryKind Kind;
		/// Terrain size in metres; the centre is (Size/2, Size/2).
		public readonly double Size;

		/// Number of turns for Rotate.
		public readonly int N;

		public Symmetry(SymmetryKind kind, double size, int n = 0)
		{
			Kind = kind; Size = size;
			N = kind == SymmetryKind.Rotate ? Math.Max(3, n) : kind == SymmetryKind.Quad ? 4 : 2;
			turnCos = new double[N]; turnSin = new double[N];
			for (int k = 0; k < N; k++) { double ang = k * Step; turnCos[k] = Math.Cos(ang); turnSin[k] = Math.Sin(ang); }
		}

		// cos and sin of each turn, for IndexImages (called per cell)
		readonly double[] turnCos, turnSin;

		/// The same symmetry on a grid of another size.
		public Symmetry Resized(double size) => new Symmetry(Kind, size, N);

		public int Order => N;
		/// True for turns that need a round playing area.
		public bool Round => Kind == SymmetryKind.Rotate;
		public string Label => Kind == SymmetryKind.Rotate ? $"Rotate{N}" : Kind.ToString();

		double Step => 2 * Math.PI / N;
		/// Domain 0 is the wedge centred on angle Start + Step/2 (pointing south-west).
		double Start => -3 * Math.PI / 4 - Step / 2;

		V2 Turn(V2 p, int k)
		{
			double c = Size / 2, a = k * Step, ca = Math.Cos(a), sa = Math.Sin(a);
			double dx = p.X - c, dz = p.Z - c;
			return new V2(c + dx * ca - dz * sa, c + dx * sa + dz * ca);
		}

		/// Every image of p, p itself first.
		public V2[] Images(V2 p)
		{
			double s = Size;
			switch (Kind)
			{
				case SymmetryKind.Point2: return new[] { p, new V2(s - p.X, s - p.Z) };
				case SymmetryKind.MirrorX: return new[] { p, new V2(s - p.X, p.Z) };
				case SymmetryKind.MirrorZ: return new[] { p, new V2(p.X, s - p.Z) };
				case SymmetryKind.Diagonal: return new[] { p, new V2(p.Z, p.X) };
				case SymmetryKind.Rotate:
					var r = new V2[N];
					for (int k = 0; k < N; k++) r[k] = k == 0 ? p : Turn(p, k);
					return r;
				default:
					double cx = s / 2;
					double dx = p.X - cx, dz = p.Z - cx;
					return new[] { p, new V2(cx - dz, cx + dx), new V2(cx - dx, cx - dz), new V2(cx + dz, cx - dx) };
			}
		}

		/// The yaw (degrees, about +Y) the k-th image adds to an object placed
		/// at the first, and whether the image is mirrored.
		public double ImageYaw(int k, double yaw, out bool mirrored)
		{
			mirrored = false;
			switch (Kind)
			{
				case SymmetryKind.Point2: return k == 0 ? yaw : yaw + 180;
				case SymmetryKind.MirrorX: mirrored = k == 1; return k == 0 ? yaw : -yaw;
				case SymmetryKind.MirrorZ: mirrored = k == 1; return k == 0 ? yaw : 180 - yaw;
				case SymmetryKind.Diagonal: mirrored = k == 1; return k == 0 ? yaw : 90 - yaw;
				case SymmetryKind.Rotate: return yaw - 360.0 / N * k;
				default: return yaw - 90 * k;
			}
		}

		/// True when p is in the fundamental domain: generating there and
		/// copying to the images covers the map once.
		public bool InDomain(V2 p)
		{
			double s = Size, c = s / 2;
			switch (Kind)
			{
				case SymmetryKind.Point2: return p.X + p.Z < s || (p.X + p.Z == s && p.X < c);
				case SymmetryKind.MirrorX: return p.X < c;
				case SymmetryKind.MirrorZ: return p.Z < c;
				case SymmetryKind.Diagonal: return p.Z < p.X;
				case SymmetryKind.Rotate:
				{
					double a = Math.Atan2(p.Z - c, p.X - c) - Start;
					a -= 2 * Math.PI * Math.Floor(a / (2 * Math.PI));
					return a < Step;
				}
				default:
					double dx = p.X - c, dz = p.Z - c;
					return dx < 0 && dz <= 0 || dx == 0 && dz == 0;
			}
		}

		/// Maps an offset seen around the k-th image back to the generated
		/// copy's frame (the inverse of the image's linear part).
		public V2 ToDomainOffset(int k, V2 o)
		{
			if (k == 0) return o;
			switch (Kind)
			{
				case SymmetryKind.Point2: return new V2(-o.X, -o.Z);
				case SymmetryKind.MirrorX: return new V2(-o.X, o.Z);
				case SymmetryKind.MirrorZ: return new V2(o.X, -o.Z);
				case SymmetryKind.Diagonal: return new V2(o.Z, o.X);
				case SymmetryKind.Rotate:
				{
					double a = -k * Step, ca = Math.Cos(a), sa = Math.Sin(a);
					return new V2(o.X * ca - o.Z * sa, o.X * sa + o.Z * ca);
				}
				default:
					for (int i = 0; i < k; i++) o = new V2(o.Z, -o.X);
					return o;
			}
		}

		/// Distance from p to the edge of the fundamental domain: features
		/// closer than their own radius would overlap their mirror image.
		public double BoundaryDistance(V2 p)
		{
			double s = Size, c = s / 2;
			switch (Kind)
			{
				case SymmetryKind.Point2: return Math.Abs(p.X + p.Z - s) / Math.Sqrt(2);
				case SymmetryKind.MirrorX: return Math.Abs(p.X - c);
				case SymmetryKind.MirrorZ: return Math.Abs(p.Z - c);
				case SymmetryKind.Diagonal: return Math.Abs(p.X - p.Z) / Math.Sqrt(2);
				case SymmetryKind.Rotate:
				{
					// distance to the two rays that bound the wedge holding p
					double dx = p.X - c, dz = p.Z - c, r = Math.Sqrt(dx * dx + dz * dz);
					double a = Math.Atan2(dz, dx) - Start;
					a -= 2 * Math.PI * Math.Floor(a / (2 * Math.PI));
					a -= Step * Math.Floor(a / Step);
					double best = double.MaxValue;
					foreach (double e in new[] { a, Step - a })
						best = Math.Min(best, e < Math.PI / 2 ? r * Math.Sin(e) : r);
					return best;
				}
				default: return Math.Min(Math.Abs(c - p.X), Math.Abs(c - p.Z));
			}
		}

		/// Grid-index images of vertex (x, z) on an n x n grid (n = 2^k + 1).
		public void IndexImages(int n, int x, int z, int[] xs, int[] zs)
		{
			int m = n - 1;
			xs[0] = x; zs[0] = z;
			switch (Kind)
			{
				case SymmetryKind.Point2: xs[1] = m - x; zs[1] = m - z; break;
				case SymmetryKind.MirrorX: xs[1] = m - x; zs[1] = z; break;
				case SymmetryKind.MirrorZ: xs[1] = x; zs[1] = m - z; break;
				case SymmetryKind.Diagonal: xs[1] = z; zs[1] = x; break;
				case SymmetryKind.Rotate:
				{
					// nearest vertex to each turned image, clamped to the grid
					double c2 = m / 2.0;
					for (int k = 1; k < N; k++)
					{
						double ca = turnCos[k], sa = turnSin[k];
						double dx2 = x - c2, dz2 = z - c2;
						xs[k] = Math.Max(0, Math.Min(m, (int)Math.Round(c2 + dx2 * ca - dz2 * sa)));
						zs[k] = Math.Max(0, Math.Min(m, (int)Math.Round(c2 + dx2 * sa + dz2 * ca)));
					}
					break;
				}
				default:
					int c = m / 2, dx = x - c, dz = z - c;
					xs[1] = c - dz; zs[1] = c + dx;
					xs[2] = c - dx; zs[2] = c - dz;
					xs[3] = c + dz; zs[3] = c - dx;
					break;
			}
		}

		/// Makes g exactly symmetric by averaging every orbit.
		public void EnforceAverage(Grid g)
		{
			int n = g.N, k = Order;
			if (Round) { AverageTurns(g); return; }
			var src = g.Clone().D;
			Parallel.For(0, n, z =>
			{
				var xs = new int[k]; var zs = new int[k];
				for (int x = 0; x < n; x++)
				{
					IndexImages(n, x, z, xs, zs);
					float sum = 0;
					for (int i = 0; i < k; i++) sum += src[zs[i] * n + xs[i]];
					g.D[z * n + x] = sum / k;
				}
			});
		}

		/// Turns by any angle: every vertex inside the grid's inscribed disc
		/// becomes the mean of its turned images, sampled bilinearly. Corners outside
		/// the disc have no full orbit and keep their values (they are out of
		/// play on round maps).
		void AverageTurns(Grid g)
		{
			int n = g.N, m = n - 1;
			var src = g.Clone();
			double c = m / 2.0, r2 = (c - 1) * (c - 1);
			var cs = new double[N]; var sn = new double[N];
			for (int k = 0; k < N; k++) { cs[k] = Math.Cos(k * Step); sn[k] = Math.Sin(k * Step); }
			Parallel.For(0, n, z =>
			{
				for (int x = 0; x < n; x++)
				{
					double dx = x - c, dz = z - c;
					if (dx * dx + dz * dz > r2) continue;
					float own = src.D[z * n + x], sum = own;
					for (int k = 1; k < N; k++)
						sum += src.Sample(c + dx * cs[k] - dz * sn[k], c + dx * sn[k] + dz * cs[k]);
					g.D[z * n + x] = sum / N;
				}
			});
		}

		/// Makes g exactly symmetric by copying the fundamental-domain value
		/// to every image (keeps sharp detail; a seam can show on the boundary).
		public void EnforceCopy(Grid g)
		{
			int n = g.N, k = Order;
			double cell = Size / (n - 1);
			var src = g.Clone().D;
			Parallel.For(0, n, z =>
			{
				var xs = new int[k]; var zs = new int[k];
				for (int x = 0; x < n; x++)
				{
					IndexImages(n, x, z, xs, zs);
					for (int i = 0; i < k; i++)
						if (InDomain(new V2(xs[i] * cell, zs[i] * cell)) || i == k - 1)
						{
							g.D[z * n + x] = src[zs[i] * n + xs[i]];
							break;
						}
				}
			});
		}

		/// The symmetries that fit a number of teams: each team gets one
		/// image, so every team has the same start.
		public static SymmetryKind[] For(int teams)
		{
			if (teams == 2) return new[] { SymmetryKind.Point2, SymmetryKind.MirrorX, SymmetryKind.MirrorZ, SymmetryKind.Diagonal };
			if (teams == 4) return new[] { SymmetryKind.Quad, SymmetryKind.Rotate };
			return new[] { SymmetryKind.Rotate };
		}
	}
}
