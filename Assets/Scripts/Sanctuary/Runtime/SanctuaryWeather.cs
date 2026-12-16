// Erosion on the open map (the Sculpt window's Erosion tab): a brush, and
// "Weather this area" for a box. Rain droplets (MapGen.DropletErosion) cut
// gullies and lay the ground they carry down further on; optionally scree
// slides off slopes steeper than the talus angle (thermal erosion).
//
// Ground is moved, not deleted: the erosion conserves it, and what can't
// land (near spawns and alloy spots, which stay as they were, or outside
// the reach of the edit) is shared back over the rest of the deposit, so
// the total volume is unchanged (reported in Result).
//
// Symmetry: the area is eroded once, in the original, and the change is
// copied to every image (each image cell takes the change at its point in
// the original), so a symmetric map stays symmetric.
using System;
using System.Collections.Generic;
using MapLua;
using Sanctuary.MapGen;
using UnityEngine;

namespace Sanctuary
{
	public static class SanctuaryWeather
	{
		public sealed class Request
		{
			/// The area, in map metres: a circle (brush) or a box.
			public Vector2 Centre;
			public float Radius;
			public Rect Box;
			public bool IsBox;
			/// 0.05..1: how long it rains (droplets per cell).
			public float Time = 0.4f;
			/// Scree: thermal passes with this talus angle (0 = none).
			public float TalusDeg = 0;
			public int ThermalPasses = 20;
			/// Spawns and alloy spots: ground within this many metres stays.
			public float ProtectSpawn = 30, ProtectAlloy = 14;
			public long Seed = 1;
		}

		public struct Result
		{
			public RectInt Cells;
			/// Cubic metres taken from where droplets ran (per image) and the
			/// net change of the map's total (all images) after the edit.
			public double Moved, Net;
			public float MaxCut, MaxFill;
			public override string ToString() => Moved <= 0 ? "nothing moved" :
				$"moved {Moved:0} m³ of ground (cut up to {MaxCut:0.0} m, filled up to {MaxFill:0.0} m); total volume changed by {Net:0.0} m³ ({100 * Math.Abs(Net) / Math.Max(1, Moved):0.00}%)";
		}

		const int Margin = 44; // a droplet's reach (lifetime + splat)

		/// The map-space box a request can change (before symmetry).
		public static Rect Reach(Request r)
		{
			var a = r.IsBox ? r.Box : new Rect(r.Centre - Vector2.one * r.Radius, Vector2.one * r.Radius * 2);
			float m = Margin * SanctuarySculpt.Cell;
			return Rect.MinMaxRect(a.xMin - m, a.yMin - m, a.xMax + m, a.yMax + m);
		}

		/// Erodes MapScene.Heights. The caller registers undo and finishes.
		public static Result Apply(Request r, List<SanctuarySculpt.Image> images)
		{
			var h = MapScene.Heights;
			float top = SanctuarySculpt.Top, cell = SanctuarySculpt.Cell;
			int res = SanctuarySculpt.Res;
			var reach = Reach(r);
			var patch = SanctuarySculpt.Cells(reach.min, reach.max);
			int n = Mathf.Max(patch.width, patch.height);
			var result = new Result();
			if (patch.width < 8 || patch.height < 8) return result;

			// the field: metres / cell, so slopes are rise per cell; outside the
			// map (a patch at an edge) repeats the edge
			var f = new float[n * n];
			var start = new float[n * n];
			var keep = new float[n * n]; // 1 = may change
			var markers = ProtectedPoints(r, images);
			float feather = Mathf.Max(6, (r.IsBox ? Mathf.Min(r.Box.width, r.Box.height) * 0.15f : r.Radius * 0.35f));
			for (int j = 0; j < n; j++)
				for (int i = 0; i < n; i++)
				{
					int x = Mathf.Min(res - 1, patch.xMin + i), z = Mathf.Min(res - 1, patch.yMin + j);
					int k = j * n + i;
					f[k] = h[z, x] * top / cell;
					var p = new Vector2(x * cell, z * cell);
					float inside = Inside(r, p, feather);
					// changes may spread past the area by a droplet's reach, fading out
					float near = Inside(r, p, -Margin * cell * 0.8f, Margin * cell * 0.8f);
					float prot = 1;
					foreach (var (m, rad) in markers)
						prot = Mathf.Min(prot, Smooth(rad, rad * 1.5f + 4, Vector2.Distance(p, m)));
					bool inMap = patch.xMin + i < res && patch.yMin + j < res;
					start[k] = inMap ? inside * prot : 0;
					keep[k] = inMap ? near * prot : 0;
				}
			var before = (float[])f.Clone();

			int drops = Mathf.RoundToInt(Area(r) / (cell * cell) * Mathf.Clamp(r.Time, 0.02f, 2f) * 1.2f);
			DropletErosion.Run(f, n, drops, r.Seed, "weather", new DropletErosion.Params { Capacity = 6f, Erode = 0.25f, Deposit = 0.2f }, start, conserve: true);
			if (r.TalusDeg > 0)
				DropletErosion.Thermal(f, n, r.ThermalPasses, Mathf.Tan(r.TalusDeg * Mathf.Deg2Rad), start);

			// the change in metres, cut back where it may not land, then
			// rebalanced so cut and fill match exactly
			var d = new float[n * n];
			double cut = 0, fill = 0;
			for (int k = 0; k < d.Length; k++)
			{
				d[k] = (f[k] - before[k]) * cell * keep[k];
				if (d[k] < 0) cut -= d[k]; else fill += d[k];
			}
			if (cut <= 1e-6) return result;
			float scaleFill = fill > 0 ? (float)(cut / fill) : 0;
			for (int k = 0; k < d.Length; k++)
				if (d[k] > 0) d[k] *= scaleFill;
			result.Moved = cut * cell * cell;

			// every image takes the change at its point in the original
			double total0 = 0, total1 = 0;
			var all = new RectInt();
			foreach (var im in images)
			{
				var rr = SanctuarySculpt.ImageCells(im, reach.min, reach.max);
				all = SanctuarySculpt.Union(all, rr);
			}
			for (int z = all.yMin; z < all.yMax; z++) for (int x = all.xMin; x < all.xMax; x++) total0 += h[z, x];
			foreach (var im in images)
			{
				var rr = SanctuarySculpt.ImageCells(im, reach.min, reach.max);
				for (int z = rr.yMin; z < rr.yMax; z++)
					for (int x = rr.xMin; x < rr.xMax; x++)
					{
						var q = SanctuarySculpt.FromImage(im, new Vector2(x * cell, z * cell));
						float fi = q.x / cell - patch.xMin, fj = q.y / cell - patch.yMin;
						if (fi < 0 || fj < 0 || fi > n - 1 || fj > n - 1) continue;
						float dm = Bilinear(d, n, fi, fj);
						if (dm == 0) continue;
						h[z, x] = Mathf.Clamp01(h[z, x] + dm / top);
						result.MaxCut = Mathf.Max(result.MaxCut, -dm);
						result.MaxFill = Mathf.Max(result.MaxFill, dm);
					}
			}
			for (int z = all.yMin; z < all.yMax; z++) for (int x = all.xMin; x < all.xMax; x++) total1 += h[z, x];
			result.Net = (total1 - total0) * top * cell * cell;
			result.Cells = all;
			return result;
		}

		static float Bilinear(float[] d, int n, float fi, float fj)
		{
			int i = Mathf.Min((int)fi, n - 2), j = Mathf.Min((int)fj, n - 2);
			float u = fi - i, v = fj - j;
			// exact on cells (mirrors and quarter turns land on them)
			if (u < 1e-4f && v < 1e-4f) return d[j * n + i];
			return Mathf.Lerp(Mathf.Lerp(d[j * n + i], d[j * n + i + 1], u), Mathf.Lerp(d[(j + 1) * n + i], d[(j + 1) * n + i + 1], u), v);
		}

		static float Area(Request r) => r.IsBox ? r.Box.width * r.Box.height : Mathf.PI * r.Radius * r.Radius;

		/// 1 well inside the area, fading to 0 at its edge over `feather`
		/// (negative feather: fading out beyond the edge over `grow`).
		static float Inside(Request r, Vector2 p, float feather, float grow = 0)
		{
			float e; // distance inside the edge (negative outside)
			if (r.IsBox)
			{
				var b = r.Box;
				e = Mathf.Min(Mathf.Min(p.x - b.xMin, b.xMax - p.x), Mathf.Min(p.y - b.yMin, b.yMax - p.y));
			}
			else e = r.Radius - Vector2.Distance(p, r.Centre);
			if (grow > 0) return Smooth(-grow, 0, e);
			return Smooth(0, feather, e);
		}

		static float Smooth(float e0, float e1, float x)
		{
			float t = Mathf.Clamp01((x - e0) / (e1 - e0));
			return t * t * (3 - 2 * t);
		}

		/// Spawns and alloy spots, at every image, brought back into the
		/// original: the ground there must not move in any copy.
		static List<(Vector2, float)> ProtectedPoints(Request r, List<SanctuarySculpt.Image> images)
		{
			var list = new List<(Vector2, float)>();
			var chains = MapLuaParser.Current?.SaveLuaFile?.Data?.MasterChains;
			if (chains == null || chains.Length == 0) return list;
			float size = SanctuaryMapLoader.Size;
			foreach (var mk in chains[0].Markers)
			{
				float rad;
				if (mk.MarkerType == SaveLua.Marker.MarkerTypes.Mass) rad = r.ProtectAlloy;
				else if (mk.MarkerType == SaveLua.Marker.MarkerTypes.BlankMarker) rad = r.ProtectSpawn;
				else continue;
				if (rad <= 0) continue;
				Vector3 w = mk.MarkerObj != null ? mk.MarkerObj.Tr.position : MapScene.ScmapPosToWorld(mk.position);
				var p = new Vector2(w.x * 10f, w.z * 10f + size);
				foreach (var im in images) list.Add((SanctuarySculpt.FromImage(im, p), rad));
			}
			return list;
		}

		/// Protected spots, for tests: where the ground must not change.
		public static List<Vector2> ProtectedSpots(Request r)
		{
			var l = new List<Vector2>();
			foreach (var (p, rad) in ProtectedPoints(r, new List<SanctuarySculpt.Image> { SanctuarySculpt.Image.Identity })) l.Add(p);
			return l;
		}
	}
}
