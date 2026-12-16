// The map's tint_colors.tga, the colour tint the game's terrain shader
// (RTS/TerrainLit) multiplies every layer by (0.5 neutral; its alpha shifts
// smoothness). SanctuaryHdrpTerrain hands it to the game's terrain material;
// this loads it, paints it (the Tint tool) and keeps it for undo and saving.
using System;
using Sanctuary.MapFormat;
using UnityEngine;

namespace Sanctuary
{
	public static class SanctuaryTerrainLook
	{
		/// The tint as shown, north in row 0 like the stratum masks.
		public static Texture2D Tint { get; private set; }

		public static void Load(SanMapFolder folder)
		{
			TintDirty = false;
			try
			{
				var tga = folder.GetTexture("tint_colors");
				if (Tint != null) UnityEngine.Object.Destroy(Tint);
				// No mipmaps: TgaToTexture fills level 0 only.
				Tint = tga == null ? null : SanGamedata.TgaToTexture(tga, true, false, northUp: true);
				if (Tint != null) { Tint.wrapMode = TextureWrapMode.Clamp; Tint.name = "SanctuaryTint"; }
			}
			catch (Exception e)
			{
				Debug.LogWarning("Sanctuary tint_colors not shown: " + e.Message);
				Tint = null;
			}
		}

		/// Tint painted since load or the last save.
		public static bool TintDirty { get; private set; }
		public static void MarkTintSaved() => TintDirty = false;

		/// For undo: the tint as it is now.
		public static Action SnapshotTint()
		{
			if (Tint == null) return () => { };
			var copy = Tint.GetPixels32();
			var tex = Tint;
			return () =>
			{
				if (tex != Tint) return; // another map since
				tex.SetPixels32(copy);
				tex.Apply(false);
				TintDirty = true;
			};
		}

		/// Replaces the whole tint (the generated tint).
		public static void SetTint(Color32[] px)
		{
			if (Tint == null || px.Length != Tint.width * Tint.height) return;
			Tint.SetPixels32(px);
			Tint.Apply(false);
			TintDirty = true;
		}

		/// Moves the tint's colour within `radius` metres of map (x, z)
		/// towards `target` (0.5 neutral) by up to `strength` at the centre,
		/// fading to nothing at the edge. Alpha (the game's smoothness
		/// offset) is left as it is.
		public static void PaintTint(float x, float z, float radius, float strength, Color target)
		{
			if (Tint == null) return;
			int w = Tint.width, h = Tint.height;
			float size = SanctuaryMapLoader.Size;
			float cx = x / size * w, cy = (size - z) / size * h; // row 0 = north
			float rr = radius / size * w;
			int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - rr)), x1 = Mathf.Min(w - 1, Mathf.CeilToInt(cx + rr));
			int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - rr)), y1 = Mathf.Min(h - 1, Mathf.CeilToInt(cy + rr));
			if (x1 < x0 || y1 < y0) return;
			var px = Tint.GetPixels32(); // whole: GetPixels32 has no block overload
			var t = (Color32)target;
			for (int py = y0; py <= y1; py++)
				for (int qx = x0; qx <= x1; qx++)
				{
					float d = Mathf.Sqrt((qx - cx) * (qx - cx) + (py - cy) * (py - cy)) / Mathf.Max(0.5f, rr);
					if (d >= 1f) continue;
					float f = strength * (1f - d * d) * (1f - d * d);
					int i = py * w + qx;
					var c = px[i];
					c.r = (byte)Mathf.RoundToInt(Mathf.Lerp(c.r, t.r, f));
					c.g = (byte)Mathf.RoundToInt(Mathf.Lerp(c.g, t.g, f));
					c.b = (byte)Mathf.RoundToInt(Mathf.Lerp(c.b, t.b, f));
					px[i] = c;
				}
			Tint.SetPixels32(px);
			Tint.Apply(false);
			TintDirty = true;
		}
	}
}
