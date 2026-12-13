// Inputs the game's terrain shader (RTS/TerrainLit) gets that the original editor's did not,
// fed to the editor's terrain shader as globals (SanctuaryTerrain,
// TerrainAlbedoXP). Read from the game's compiled GBuffer pass (2026-11-10):
//   tint_colors.tga  colour x tint.rgb x 2, always (0.5 neutral); its alpha
//                    only changes smoothness (+2a-1), not drawn here
//   full-range masks the alphamaps blend 0..1; the original XP path dropped < 0.5
//   height blend     each layer's mask blue channel decides where it shows
//                    when weights mix, sharpened by _HeightTransition (the
//                    map's heightTransition squared, at least 0.0001)
//   tint_geometry    a tangent-space normal tint (R east, G north, 128 flat)
//                    blended over the terrain's own normal (whiteout); its
//                    blue is the terrain's alpha, clipped below 0.5 (holes)
// Overridable on the command line for comparisons: -tintgamma, -maskfull 0,
// -notint, -noheightblend, -nogeometry.
using System;
using System.Globalization;
using Sanctuary.MapFormat;
using UnityEngine;

namespace Sanctuary
{
	public static class SanctuaryTerrainLook
	{
		public static float TintGamma = 1f / 2.2f;  // linear factor applied in gamma space
		public static bool MaskFull = true;
		public static bool TintOn = true;
		public static bool HeightBlend = true;
		public static bool GeometryOn = true;
		public static bool FarOn = true;
		public static bool WaterTintOn = true;

		/// tint_geometry as shown, north in row 0; null when the map has none.
		public static Texture2D Geometry { get; private set; }

		/// The tint as shown, north in row 0 like the stratum masks.
		public static Texture2D Tint { get; private set; }

		static readonly int IdTint = Shader.PropertyToID("_SanTint");
		static float heightTransition = 4f;

		public static void Load(SanMapFolder folder)
		{
			ReadArgs();
			TintDirty = false;
			double ht = (double?)folder.Map.Json["heightTransition"] ?? 0.5; // the game's default (SanMap.cs)
			heightTransition = Mathf.Max((float)(ht * ht), 0.0001f); // as MapManager sets _HeightTransition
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
			try
			{
				var geo = folder.GetTexture("tint_geometry");
				if (Geometry != null) UnityEngine.Object.Destroy(Geometry);
				Geometry = geo == null || IsFlat(geo) ? null : SanGamedata.TgaToTexture(geo, true, false, northUp: true);
				if (Geometry != null) { Geometry.wrapMode = TextureWrapMode.Clamp; Geometry.name = "SanctuaryGeometry"; }
			}
			catch (Exception e)
			{
				Debug.LogWarning("Sanctuary tint_geometry not shown: " + e.Message);
				Geometry = null;
			}
			Apply();
		}

		/// True when tint_geometry changes nothing (neutral normal, no holes):
		/// most maps ship it flat, so the editor skips the texture.
		static bool IsFlat(SanTga t)
		{
			var p = t.Pixels; // BGRA
			for (int i = 0; i < p.Length; i += 4)
				if (p[i] < 128 || Math.Abs(p[i + 1] - 127.5f) > 1 || Math.Abs(p[i + 2] - 127.5f) > 1) return false;
			return true;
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

		/// Pushes the current values to the shader; call after editing Tint.
		public static void Apply()
		{
			Shader.SetGlobalTexture(IdTint, Tint != null ? (Texture)Tint : Texture2D.grayTexture);
			Shader.SetGlobalFloat("_SanTintOn", TintOn && Tint != null ? 1f : 0f);
			Shader.SetGlobalFloat("_SanTintGamma", TintGamma);
			Shader.SetGlobalFloat("_SanMaskFull", MaskFull ? 1f : 0f);
			Shader.SetGlobalFloat("_SanHeightBlend", HeightBlend ? 1f : 0f);
			Shader.SetGlobalFloat("_SanHeightTransition", heightTransition);
			Shader.SetGlobalTexture("_SanGeo", Geometry != null ? (Texture)Geometry : Texture2D.normalTexture);
			Shader.SetGlobalFloat("_SanGeoOn", GeometryOn && Geometry != null ? 1f : 0f);
			Shader.SetGlobalFloat("_SanWaterTint", WaterTintOn ? 1f : 0f);
			ApplyFar();
		}

		static readonly Vector4[] far = new Vector4[9], farTint = new Vector4[9];

		/// The game's far pass (learned from TerrainSG_Splatmap.hlsl
		/// TerrainSplatBlendFar_float and MapManager.cs): past
		/// fadeStartDistance from the camera, over fadeDistance, each layer
		/// is drawn at tileSizeFar, coloured albedo x lerp(1, 2 remap, remap.a)
		/// instead of albedo x 2 remap, with its height lerped from the
		/// far-tiled mask to the near one by heightFarNearBlend. Missing
		/// values take the game's defaults (SanMap.cs, SanMap.Components.cs).
		/// farColorRemap is not modelled: its alpha is 0 on every shipped map.
		public static void ApplyFar()
		{
			var m = SanctuaryMapLoader.Folder?.Map;
			var layers = m?.StratumLayers;
			for (int i = 0; i < 9; i++)
			{
				var l = layers != null && i < layers.Count ? layers[i] as Newtonsoft.Json.Linq.JObject : null;
				float near = Mathf.Max(0.001f, (float?)l?["tileSize"]?["x"] ?? 1f);
				float farSize = Mathf.Max(0.001f, (float?)l?["tileSizeFar"]?["x"] ?? 1f);
				float hfnb = (float?)l?["heightFarNearBlend"] ?? 0.5f;
				far[i] = new Vector4(near / farSize, hfnb, 0, 0);
				var r = l?["diffuseRemap"];
				Vector3 remap = new Vector3((float?)r?["r"] ?? 0.5f, (float?)r?["g"] ?? 0.5f, (float?)r?["b"] ?? 0.5f);
				float a = (float?)r?["a"] ?? 1f;
				// far colour over the near one (baked into the layer texture),
				// a linear factor, applied in gamma
				float Ratio(float c) => Mathf.Pow(Mathf.Lerp(1f, 2f * c, a) / Mathf.Max(2f * c, 0.0001f), 1f / 2.2f);
				farTint[i] = new Vector4(Ratio(remap.x), Ratio(remap.y), Ratio(remap.z), 1);
			}
			Shader.SetGlobalVectorArray("_SanFar", far);
			Shader.SetGlobalVectorArray("_SanFarTint", farTint);
			float start = (float?)m?.Json["fadeStartDistance"] ?? 1f, dist = (float?)m?.Json["fadeDistance"] ?? 128f;
			Shader.SetGlobalVector("_SanFade", new Vector4(start, dist, FarOn && m != null ? 1 : 0, 0));
		}

		static void ReadArgs()
		{
			var a = Environment.GetCommandLineArgs();
			for (int i = 0; i < a.Length; i++)
			{
				string v = i + 1 < a.Length ? a[i + 1] : "";
				if (a[i] == "-tintgamma") float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out TintGamma);
				if (a[i] == "-maskfull") MaskFull = v != "0";
				if (a[i] == "-notint") TintOn = false;
				if (a[i] == "-noheightblend") HeightBlend = false;
				if (a[i] == "-nogeometry") GeometryOn = false;
				if (a[i] == "-nofar") FarOn = false;
				if (a[i] == "-nowatertint") WaterTintOn = false;
			}
		}
	}
}
