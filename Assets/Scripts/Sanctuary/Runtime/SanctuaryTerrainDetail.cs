// The map's baked terrain detail: tint_geometry.tga's red and green hold a
// normal offset (127 = none) that the game adds to the terrain's own normals,
// so the shipped maps show erosion and ridges finer than the heightmap. The
// offset is baked against the terrain as it was made. Reshape the ground and
// the old ridges stay painted where they were, which in game reads as a
// shadow/contrast filter leaving phantom lines over the edit (a player's
// report). The editor does not draw this detail, so nothing in the editor
// shows the lines.
//
// The fix, as the game's own editor would do it by hand with its "normal
// offset" eraser (red and green back to 0.5): wherever a save finds the
// height changed, fade red and green to neutral, softly at the edges. Blue
// and alpha are a separate painted channel and are left alone.
using System;
using UnityEngine;

namespace Sanctuary
{
	public static class SanctuaryTerrainDetail
	{
		public const string ClearOnEditPrefKey = "SanctuaryClearDetailOnEdit";
		const byte Neutral = 127;

		/// Clear the detail where a save finds heights changed (default on).
		public static bool ClearOnEdit
		{
			get => PlayerPrefs.GetInt(ClearOnEditPrefKey, 1) != 0;
			set => PlayerPrefs.SetInt(ClearOnEditPrefKey, value ? 1 : 0);
		}

		/// A cell that moved this far (metres) loses all its detail; smaller
		/// moves fade it in proportion.
		const float FullClearMetres = 0.5f;

		/// How far beyond an edit the detail still fades, in heightmap cells,
		/// so the cleared patch has no hard edge.
		const int FeatherCells = 3;

		/// `moved`: metres each heightmap cell moved, row-major in the
		/// editor's terrain rows (row 0 = south, as SanHeightmap counts).
		/// Returns how many texels changed.
		public static int ClearWhereMoved(Sanctuary.MapFormat.SanMapFolder folder, float[] moved, int res)
		{
			Sanctuary.MapFormat.SanTga tga;
			try { tga = folder.GetTexture("tint_geometry"); }
			catch (Exception e) { Debug.LogWarning("tint_geometry not read, detail left as it is: " + e.Message); return 0; }

			// Weight per cell, then spread FeatherCells with a linear falloff.
			var w = new float[res * res];
			bool any = false;
			for (int i = 0; i < w.Length; i++)
				if (moved[i] > 0) { w[i] = Mathf.Clamp01(moved[i] / FullClearMetres); any = true; }
			if (!any) return 0;
			w = Feather(w, res, FeatherCells);

			int tw = tga.Width, th = tga.Height, n = 0;
			float sx = (res - 1f) / Mathf.Max(1, tw - 1), sy = (res - 1f) / Mathf.Max(1, th - 1);
			for (int y = 0; y < th; y++)
				for (int x = 0; x < tw; x++)
				{
					float k = Sample(w, res, x * sx, y * sy);
					if (k <= 0.004f) continue;
					int o = tga.Offset(x, y);
					// Pixels are BGRA: red at +2, green at +1.
					byte r0 = tga.Pixels[o + 2], g0 = tga.Pixels[o + 1];
					byte r1 = Toward(r0, k), g1 = Toward(g0, k);
					if (r1 == r0 && g1 == g0) continue;
					tga.Pixels[o + 2] = r1;
					tga.Pixels[o + 1] = g1;
					n++;
				}
			return n;
		}

		/// Red and green to neutral over the whole map. Returns texels changed.
		public static int ClearAll(Sanctuary.MapFormat.SanMapFolder folder)
		{
			var tga = folder.GetTexture("tint_geometry");
			int n = 0;
			for (int o = 0; o + 3 < tga.Pixels.Length; o += 4)
			{
				if (tga.Pixels[o + 2] == Neutral && tga.Pixels[o + 1] == Neutral) continue;
				tga.Pixels[o + 2] = Neutral;
				tga.Pixels[o + 1] = Neutral;
				n++;
			}
			return n;
		}

		/// For undo of ClearAll: the texture's bytes as they are now.
		public static Action Snapshot(Sanctuary.MapFormat.SanMapFolder folder)
		{
			var tga = folder.GetTexture("tint_geometry");
			var copy = (byte[])tga.Pixels.Clone();
			return () => Buffer.BlockCopy(copy, 0, tga.Pixels, 0, Math.Min(copy.Length, tga.Pixels.Length));
		}

		/// Detail still in the map: the share of texels off neutral.
		public static float Coverage(Sanctuary.MapFormat.SanMapFolder folder)
		{
			var tga = folder.GetTexture("tint_geometry");
			long off = 0, all = 0;
			for (int o = 0; o + 3 < tga.Pixels.Length; o += 4 * 16, all++)
				if (Math.Abs(tga.Pixels[o + 2] - Neutral) > 2 || Math.Abs(tga.Pixels[o + 1] - Neutral) > 2) off++;
			return all == 0 ? 0 : off / (float)all;
		}

		static byte Toward(byte v, float k) => (byte)Mathf.RoundToInt(Mathf.Lerp(v, Neutral, k));

		static float Sample(float[] w, int res, float fx, float fy)
		{
			int x0 = Mathf.Clamp((int)fx, 0, res - 1), y0 = Mathf.Clamp((int)fy, 0, res - 1);
			int x1 = Mathf.Min(x0 + 1, res - 1), y1 = Mathf.Min(y0 + 1, res - 1);
			float tx = fx - x0, ty = fy - y0;
			float a = Mathf.Lerp(w[y0 * res + x0], w[y0 * res + x1], tx);
			float b = Mathf.Lerp(w[y1 * res + x0], w[y1 * res + x1], tx);
			return Mathf.Lerp(a, b, ty);
		}

		/// Max-filter with linear falloff: each cell takes the strongest
		/// nearby weight, less 1/(r+1) per cell of distance. Separable.
		static float[] Feather(float[] w, int res, int r)
		{
			var tmp = new float[w.Length];
			var outp = new float[w.Length];
			float step = 1f / (r + 1);
			for (int y = 0; y < res; y++)
				for (int x = 0; x < res; x++)
				{
					float best = 0;
					for (int d = -r; d <= r; d++)
					{
						int xx = x + d;
						if (xx < 0 || xx >= res) continue;
						float v = w[y * res + xx] - Math.Abs(d) * step;
						if (v > best) best = v;
					}
					tmp[y * res + x] = best;
				}
			for (int y = 0; y < res; y++)
				for (int x = 0; x < res; x++)
				{
					float best = 0;
					for (int d = -r; d <= r; d++)
					{
						int yy = y + d;
						if (yy < 0 || yy >= res) continue;
						float v = tmp[yy * res + x] - Math.Abs(d) * step;
						if (v > best) best = v;
					}
					outp[y * res + x] = best;
				}
			return outp;
		}
	}
}
