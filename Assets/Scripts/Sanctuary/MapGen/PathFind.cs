// Shortest walks on the heightmap grid (8 neighbours, 1 and √2 metres).
// A plain binary heap ordered by (distance, cell index): it pops cells in
// exactly the order a SortedSet<(float, int)> would, so routes (and their
// ties) match the older SortedSet code, at a fraction of the cost.
using System;
using System.Collections.Generic;

namespace Sanctuary.MapGen
{
	public static class PathFind
	{
		public static readonly int[] DX = { 1, -1, 0, 0, 1, 1, -1, -1 };
		public static readonly int[] DZ = { 0, 0, 1, -1, 1, -1, 1, -1 };
		public const float Diag = 1.4142f;

		/// Walking distance from cell s to every cell, through cells where
		/// walk[i] != 0 (the start itself always counts). Unreached cells
		/// are +infinity. With `stopCells`, the search ends once `stopAfter`
		/// of them (counted with multiplicity) are settled; their distances,
		/// nearest first, go to `stopped`, and other cells are left unfinished.
		public static float[] Distances(int n, int s, byte[] walk, int[] stopCells = null, int stopAfter = 0, List<float> stopped = null)
		{
			var dist = new float[n * n];
			Array.Fill(dist, float.PositiveInfinity);
			var heap = new Heap(1 << 12);
			dist[s] = 0; heap.Push(0, s);
			while (heap.Count > 0)
			{
				heap.Pop(out float d, out int i);
				if (d > dist[i]) continue;
				if (stopCells != null && stopCells[i] > 0)
				{
					for (int c = 0; c < stopCells[i] && stopped.Count < stopAfter; c++) stopped.Add(d);
					if (stopped.Count >= stopAfter) break;
				}
				int x = i % n, z = i / n;
				for (int k = 0; k < 8; k++)
				{
					int nx = x + DX[k], nz = z + DZ[k];
					if ((uint)nx >= (uint)n || (uint)nz >= (uint)n) continue;
					int j = nz * n + nx;
					if (walk[j] == 0) continue;
					float nd = d + (k < 4 ? 1f : Diag);
					if (nd < dist[j]) { dist[j] = nd; heap.Push(nd, j); }
				}
			}
			return dist;
		}

		/// Min-heap of (distance, cell) pairs; stale entries are left in and
		/// skipped by the caller (d > dist[i]).
		public sealed class Heap
		{
			float[] d; int[] c; int count;
			public Heap(int capacity) { d = new float[capacity]; c = new int[capacity]; }
			public int Count => count;
			public float TopDistance => d[0];

			static bool Less(float da, int ca, float db, int cb) => da < db || (da == db && ca < cb);

			public void Push(float dist, int cell)
			{
				if (count == d.Length) { Array.Resize(ref d, count * 2); Array.Resize(ref c, count * 2); }
				int k = count++;
				while (k > 0)
				{
					int p = (k - 1) >> 1;
					if (!Less(dist, cell, d[p], c[p])) break;
					d[k] = d[p]; c[k] = c[p]; k = p;
				}
				d[k] = dist; c[k] = cell;
			}

			public void Pop(out float dist, out int cell)
			{
				dist = d[0]; cell = c[0];
				int last = --count;
				if (last == 0) return;
				float ld = d[last]; int lc = c[last];
				int k = 0;
				while (true)
				{
					int a = 2 * k + 1;
					if (a >= last) break;
					int b = a + 1;
					if (b < last && Less(d[b], c[b], d[a], c[a])) a = b;
					if (!Less(d[a], c[a], ld, lc)) break;
					d[k] = d[a]; c[k] = c[a]; k = a;
				}
				d[k] = ld; c[k] = lc;
			}
		}
	}
}
