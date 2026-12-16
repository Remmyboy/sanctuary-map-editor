// What terrain stamps and area regeneration share:
// - the editor's symmetry (Symmetry menu) as 2x2 matrices on map metres, so
//   both tools edit every mirrored or turned copy of the map at once, as the
//   brushes do. An edit is written once per image: each target cell asks
//   "where is this in the original?" (the matrix's transpose: they are all
//   turns and mirrors), so mirrored copies come out mirrored, not just moved;
// - heights in metres on the editor's heightmap (MapScene.Heights, [row, col],
//   row 0 south, one cell per metre on Sanctuary maps);
// - a live preview: heights changed in MapScene.Heights and the HDRP terrain
//   only, never in the Unity terrain the mouse ray hits, so the preview
//   doesn't move the point it is drawn at; cleared before anything else
//   reads or saves the heights;
// - one undo step per edit: heights, optionally the texture masks, and props.
// Map coordinates are metres, x east and z north from the terrain's south-west
// corner, as the props and markers use.
using System;
using System.Collections.Generic;
using UndoHistory;
using UnityEngine;

namespace Sanctuary
{
	public static class SanctuarySculpt
	{
		/// One copy of the map under its symmetry: p' = C + M (p - C).
		public struct Image
		{
			public float A, B, C, D;
			public Vector2 Apply(Vector2 v) => new Vector2(A * v.x + B * v.y, C * v.x + D * v.y);
			/// The inverse (the transpose: turns and mirrors only).
			public Vector2 Back(Vector2 v) => new Vector2(A * v.x + C * v.y, B * v.x + D * v.y);
			public bool Mirrors => A * D - B * C < 0;
			public static Image Identity => new Image { A = 1, D = 1 };
		}

		public static float Size => SanctuaryMapLoader.Size;
		public static Vector2 Centre => new Vector2(Size / 2f, Size / 2f);
		public static int Res => MapScene.HeightmapWidth;
		public static float Cell => Size / (Res - 1);
		/// Metres for a normalised height of 1.
		public static float Top => MapScene.Current.Data.size.y * 10f;

		/// The images the Symmetry menu asks for, the original first; the
		/// same matrices the editor's placement uses (PlacementManager).
		public static List<Image> Images()
		{
			var list = new List<Image> { Image.Identity };
			var ms = new List<Matrix4x4>();
			switch (SymmetryWindow.GetSymmetryType())
			{
				case 1: ms.Add(Matrix4x4.Scale(new Vector3(-1, 1, 1))); break;
				case 2: ms.Add(Matrix4x4.Scale(new Vector3(1, 1, -1))); break;
				case 3: ms.Add(Matrix4x4.Scale(new Vector3(-1, 1, -1))); break;
				case 4:
					ms.Add(Matrix4x4.Scale(new Vector3(-1, 1, 1)));
					ms.Add(Matrix4x4.Scale(new Vector3(1, 1, -1)));
					ms.Add(Matrix4x4.Scale(new Vector3(-1, 1, -1)));
					break;
				case 5: ms.Add(Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0, 90, 0), new Vector3(-1, 1, 1))); break;
				case 6: ms.Add(Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0, -90, 0), new Vector3(-1, 1, 1))); break;
				case 7:
				{
					var a = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0, 90, 0), new Vector3(-1, 1, 1));
					var b = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0, -90, 0), new Vector3(-1, 1, 1));
					ms.Add(a); ms.Add(b); ms.Add(a * b);
					break;
				}
				case 8:
				{
					int n = SymmetryWindow.GetRotationSym();
					for (int i = 1; i < n; i++) ms.Add(Matrix4x4.Rotate(Quaternion.Euler(0, 360f * i / n, 0)));
					break;
				}
			}
			// world x and z run the same way as map x and z (only offset and scaled)
			foreach (var m in ms) list.Add(new Image { A = m.m00, B = m.m02, C = m.m20, D = m.m22 });
			return list;
		}

		/// Where map point p (in the original) lands in image `im`.
		public static Vector2 ToImage(Image im, Vector2 p) => Centre + im.Apply(p - Centre);
		/// Where a point of image `im` came from in the original.
		public static Vector2 FromImage(Image im, Vector2 p) => Centre + im.Back(p - Centre);

		/// Heightmap cells covering a map-space box, clamped to the map.
		public static RectInt Cells(Vector2 min, Vector2 max)
		{
			int res = Res;
			float c = Cell;
			int x0 = Mathf.Clamp(Mathf.FloorToInt(min.x / c), 0, res - 1), z0 = Mathf.Clamp(Mathf.FloorToInt(min.y / c), 0, res - 1);
			int x1 = Mathf.Clamp(Mathf.CeilToInt(max.x / c), 0, res - 1), z1 = Mathf.Clamp(Mathf.CeilToInt(max.y / c), 0, res - 1);
			return new RectInt(x0, z0, x1 - x0 + 1, z1 - z0 + 1);
		}

		/// The cells an image of a map-space circle or box covers.
		public static RectInt ImageCells(Image im, Vector2 min, Vector2 max)
		{
			Vector2 lo = new Vector2(float.MaxValue, float.MaxValue), hi = new Vector2(float.MinValue, float.MinValue);
			foreach (var p in new[] { min, max, new Vector2(min.x, max.y), new Vector2(max.x, min.y) })
			{
				var q = ToImage(im, p);
				lo = Vector2.Min(lo, q); hi = Vector2.Max(hi, q);
			}
			return Cells(lo, hi);
		}

		public static RectInt Union(RectInt a, RectInt b)
		{
			if (a.width <= 0 || a.height <= 0) return b;
			if (b.width <= 0 || b.height <= 0) return a;
			int x0 = Mathf.Min(a.xMin, b.xMin), z0 = Mathf.Min(a.yMin, b.yMin);
			return new RectInt(x0, z0, Mathf.Max(a.xMax, b.xMax) - x0, Mathf.Max(a.yMax, b.yMax) - z0);
		}

		/// Height in metres at map point (x, z), bilinear.
		public static float HeightAt(float[,] h, float x, float z)
		{
			int res = h.GetLength(0);
			float c = Size / (res - 1);
			float fx = Mathf.Clamp(x / c, 0, res - 1.001f), fz = Mathf.Clamp(z / c, 0, res - 1.001f);
			int ix = (int)fx, iz = (int)fz;
			float tx = fx - ix, tz = fz - iz;
			float v = Mathf.Lerp(Mathf.Lerp(h[iz, ix], h[iz, ix + 1], tx), Mathf.Lerp(h[iz + 1, ix], h[iz + 1, ix + 1], tx), tz);
			return v * Top;
		}

		// ---- live preview -----------------------------------------------------

		static RectInt previewRect;
		static float[,] previewBackup;
		public static bool Previewing => previewBackup != null;

		/// Keeps the cells in `r` so ClearPreview can put them back.
		public static void BeginPreview(RectInt r)
		{
			ClearPreview();
			var h = MapScene.Heights;
			previewRect = r;
			previewBackup = new float[r.height, r.width];
			for (int z = 0; z < r.height; z++)
				for (int x = 0; x < r.width; x++)
					previewBackup[z, x] = h[r.yMin + z, r.xMin + x];
		}

		/// Shows the preview's heights (HDRP terrain only).
		public static void ShowPreview() { if (Previewing) SanctuaryHdrpTerrain.HeightsChanged(previewRect.xMin, previewRect.yMin, previewRect.width, previewRect.height); }

		/// Forgets the preview without putting heights back (the map is going).
		public static void DropPreview() => previewBackup = null;

		public static void ClearPreview()
		{
			if (previewBackup == null) return;
			var h = MapScene.Heights;
			var r = previewRect;
			if (h.GetLength(0) >= r.yMax && h.GetLength(1) >= r.xMax)
				for (int z = 0; z < r.height; z++)
					for (int x = 0; x < r.width; x++)
						h[r.yMin + z, r.xMin + x] = previewBackup[z, x];
			previewBackup = null;
			SanctuaryHdrpTerrain.HeightsChanged(r.xMin, r.yMin, r.width, r.height);
		}

		// ---- committing an edit ---------------------------------------------

		/// Registers the undo step for an edit about to happen (heights,
		/// props and, when `masks`, the texture masks).
		public static void RegisterUndo(bool masks, bool tint = false)
		{
			ClearPreview();
			HistorySanctuaryState.Register(() =>
			{
				var a = Capture(masks);
				if (!tint) return a;
				var t = SanctuaryTerrainLook.SnapshotTint();
				return () => { a(); t(); };
			});
		}

		static Action Capture(bool masks)
		{
			var h = (float[,])MapScene.Heights.Clone();
			var map = MapScene.Current.map;
			Color[] m1 = masks && map.TexturemapTex != null ? map.TexturemapTex.GetPixels() : null;
			Color[] m2 = masks && map.TexturemapTex2 != null ? map.TexturemapTex2.GetPixels() : null;
			var props = SanctuaryProps.Snapshot();
			return () =>
			{
				ClearPreview();
				var cur = MapScene.Heights;
				if (cur.GetLength(0) == h.GetLength(0) && cur.GetLength(1) == h.GetLength(1))
				{
					Array.Copy(h, cur, h.Length);
					MapScene.ApplyHeightmap(false);
				}
				if (m1 != null) { map.TexturemapTex.SetPixels(m1); map.TexturemapTex.Apply(false); }
				if (m2 != null) { map.TexturemapTex2.SetPixels(m2); map.TexturemapTex2.Apply(false); }
				props();
				AfterHeights();
			};
		}

		/// After heights in `r` changed in MapScene.Heights: the Unity terrain
		/// (collider, picking), the HDRP terrain, markers and props follow.
		public static void FinishHeights(RectInt r)
		{
			if (r.width <= 0 || r.height <= 0) return;
			var h = MapScene.Heights;
			var sub = new float[r.height, r.width];
			for (int z = 0; z < r.height; z++)
				for (int x = 0; x < r.width; x++)
					sub[z, x] = h[r.yMin + z, r.xMin + x];
			MapScene.Current.Data.SetHeightsDelayLOD(r.xMin, r.yMin, sub);
			SanctuaryHdrpTerrain.HeightsChanged(r.xMin, r.yMin, r.width, r.height);
			MapScene.SyncHeightmap(true);
			float c = Cell;
			float x0 = r.xMin * c, z0 = r.yMin * c, x1 = r.xMax * c, z1 = r.yMax * c;
			SanctuaryProps.Reseat((x, z) => x >= x0 && x <= x1 && z >= z0 && z <= z1);
			AfterHeights();
		}

		static void AfterHeights()
		{
			Markers.MarkersControler.UpdateMarkersHeights();
			if (MapScene.Current.Slope && GenerateControlTex.Current != null) GenerateControlTex.Current.GenerateSlopeTexture();
			GenerateControlTex.GenerateWater();
		}

		/// Ground under the mouse, in map metres.
		public static bool MouseOnMap(out Vector2 at) => SanctuaryPropsPanel.MouseOnMap(out at);
	}
}
