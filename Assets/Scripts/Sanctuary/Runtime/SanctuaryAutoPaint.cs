// Texturing from the shape of the ground (the Sculpt window's Paint tab).
//
// Rules: each rule shows one texture layer where the ground matches a slope
// range, a height range and optionally hollows or ridges, with a blend
// width so the edges fade. Rules run in order (a later rule paints over an
// earlier one), into the stratum masks: a layer's mask is an opacity over
// the layers below it, so showing layer L raises L and clears the layers
// above it (SanctuarySplines.PaintLayer). The same signals as the
// generator's own painting (MapGen.Paint): slope, height, curvature.
//
// Generated tint: the map's tint (tint_colors, 0.5 neutral, multiplied into
// every layer) built from the ground: darker in hollows and under higher
// ground around (a cheap occlusion), lighter on ridges, a little warmer on
// slopes facing the sun. "Blend joins" pulls each spot's colour towards
// the colour of the ground around it, so the seams between layers whose
// textures differ in colour stop showing.
//
// Both can cover the whole map or a box, follow the Symmetry menu (every
// copy takes the same value from the original) and are one undo step.
using System;
using System.Collections.Generic;
using System.Linq;
using Sanctuary.MapFormat;
using UnityEngine;

namespace Sanctuary
{
	[Serializable]
	public sealed class PaintRule
	{
		public int Layer = 1;
		public float SlopeMin = 0, SlopeMax = 90;
		public float HeightMin = -1000, HeightMax = 5000;
		/// -1: hollows only, 0: anywhere, 1: ridges only.
		public int Shape;
		/// Blend width, in degrees of slope and metres of height.
		public float Blend = 6;
		public float Strength = 1;
		public bool On = true;

		public PaintRule Clone() => (PaintRule)MemberwiseClone();
	}

	public static class SanctuaryAutoPaint
	{
		// ---- ground signals -------------------------------------------------

		/// Slope (degrees), height (m) and curvature (m above the ground
		/// around, + on ridges) at map point q.
		public static void Signals(float[,] h, Vector2 q, out float slope, out float height, out float curv)
		{
			float c = SanctuarySculpt.Cell * 2;
			height = SanctuarySculpt.HeightAt(h, q.x, q.y);
			float gx = (SanctuarySculpt.HeightAt(h, q.x + c, q.y) - SanctuarySculpt.HeightAt(h, q.x - c, q.y)) / (2 * c);
			float gz = (SanctuarySculpt.HeightAt(h, q.x, q.y + c) - SanctuarySculpt.HeightAt(h, q.x, q.y - c)) / (2 * c);
			slope = Mathf.Atan(Mathf.Sqrt(gx * gx + gz * gz)) * Mathf.Rad2Deg;
			curv = height - Ring(h, q, 8);
		}

		/// The average ground height on a ring `r` metres around q.
		static float Ring(float[,] h, Vector2 q, float r)
		{
			float s = 0;
			for (int k = 0; k < 8; k++)
			{
				float a = k * Mathf.PI / 4;
				s += SanctuarySculpt.HeightAt(h, q.x + Mathf.Cos(a) * r, q.y + Mathf.Sin(a) * r);
			}
			return s / 8;
		}

		static float Band(float v, float lo, float hi, float blend)
		{
			blend = Mathf.Max(0.01f, blend);
			return Smooth(lo - blend * 0.5f, lo + blend * 0.5f, v) * (1 - Smooth(hi - blend * 0.5f, hi + blend * 0.5f, v));
		}

		static float Smooth(float e0, float e1, float x)
		{
			float t = Mathf.Clamp01((x - e0) / (e1 - e0));
			return t * t * (3 - 2 * t);
		}

		public static float Weight(PaintRule r, float slope, float height, float curv)
		{
			if (!r.On) return 0;
			float w = Band(slope, r.SlopeMin, r.SlopeMax, r.Blend) * Band(height, r.HeightMin, r.HeightMax, r.Blend);
			if (r.Shape < 0) w *= Smooth(0.2f, -1.2f, curv);
			else if (r.Shape > 0) w *= Smooth(-0.2f, 1.2f, curv);
			return w * Mathf.Clamp01(r.Strength);
		}

		// ---- where --------------------------------------------------------------

		/// Calls `f(pixel, sources)` for every pixel of a w x h texture (row 0
		/// north) that some image's area covers; `sources` are the points of
		/// the original it comes from (more than one where copies overlap,
		/// and the caller averages them), with the area's fade.
		static void ForPixels(int w, int hgt, Rect? area, float feather, List<SanctuarySculpt.Image> images, Action<int, List<(Vector2 q, float a)>> f)
		{
			float size = SanctuarySculpt.Size;
			var src = new List<(Vector2, float)>();
			for (int y = 0; y < hgt; y++)
				for (int x = 0; x < w; x++)
				{
					var p = new Vector2((x + 0.5f) / w * size, size - (y + 0.5f) / hgt * size);
					src.Clear();
					foreach (var im in images)
					{
						var q = SanctuarySculpt.FromImage(im, p);
						float a = 1;
						if (area.HasValue)
						{
							var b = area.Value;
							float e = Mathf.Min(Mathf.Min(q.x - b.xMin, b.xMax - q.x), Mathf.Min(q.y - b.yMin, b.yMax - q.y));
							a = Smooth(0, feather, e);
							if (a <= 0) continue;
						}
						src.Add((q, a));
					}
					if (src.Count > 0) f(y * w + x, src);
				}
		}

		// ---- rules --------------------------------------------------------------

		/// Paints the rules into the masks. Returns the pixels changed.
		public static int ApplyRules(IList<PaintRule> rules, Rect? area, float feather, List<SanctuarySculpt.Image> images)
		{
			var map = MapScene.Current.map;
			if (map.TexturemapTex == null || map.TexturemapTex2 == null || rules.Count == 0) return 0;
			var texs = new[] { map.TexturemapTex, map.TexturemapTex2 };
			var px = new[] { texs[0].GetPixels(), texs[1].GetPixels() };
			int mw = texs[0].width, mh = texs[0].height;
			var h = MapScene.Heights;
			int changed = 0;
			var weights = new float[rules.Count];
			ForPixels(mw, mh, area, feather, images, (i, src) =>
			{
				Array.Clear(weights, 0, weights.Length);
				float fade = 0;
				foreach (var (q, a) in src)
				{
					Signals(h, q, out float slope, out float height, out float curv);
					for (int k = 0; k < rules.Count; k++) weights[k] += Weight(rules[k], slope, height, curv) * a;
					fade += 1;
				}
				bool any = false;
				for (int k = 0; k < rules.Count; k++)
				{
					float w = weights[k] / fade;
					if (w <= 0.002f) continue;
					SanctuarySplines.PaintLayer(px, i, rules[k].Layer, w);
					any = true;
				}
				if (any) changed++;
			});
			texs[0].SetPixels(px[0]); texs[0].Apply(false);
			texs[1].SetPixels(px[1]); texs[1].Apply(false);
			return changed;
		}

		/// Starting rules for the open map, from its layers' texture names:
		/// grass or the base on flat ground, dirt on gentle slopes, rock on
		/// steep ground, sand low near water.
		public static List<PaintRule> DefaultRules()
		{
			var doc = SanctuaryMapLoader.Folder?.Map;
			var taken = new HashSet<int>();
			int Find(params string[] words)
			{
				if (doc == null) return -1;
				for (int i = SanMapDocument.StratumCount - 1; i >= 0; i--)
				{
					if (taken.Contains(i)) continue;
					string a = doc.GetStratumTexture(i, "albedo")?.ToLowerInvariant() ?? "";
					a = a.Substring(a.LastIndexOf('/') + 1);
					if (a.Length > 0 && words.Any(a.Contains)) { taken.Add(i); return i; }
				}
				return -1;
			}
			var list = new List<PaintRule>();
			// most telling names first, so "groundrock" is rock, not dirt
			int rock = Find("rock", "cliff", "stone"), sand = Find("sand", "beach", "gravel");
			int grass = Find("grass", "moss", "meadow"), dirt = Find("dirt", "soil", "mud", "ground");
			if (grass >= 0) list.Add(new PaintRule { Layer = grass, SlopeMin = -10, SlopeMax = 16, Blend = 8 });
			if (dirt >= 0 && dirt != grass) list.Add(new PaintRule { Layer = dirt, SlopeMin = 14, SlopeMax = 32, Blend = 8, Strength = 0.8f });
			if (sand >= 0 && WaterLevel(out float water)) list.Add(new PaintRule { Layer = sand, SlopeMin = -10, SlopeMax = 14, HeightMin = -1000, HeightMax = water + 3, Blend = 4 });
			list.Add(new PaintRule { Layer = rock >= 0 ? rock : Math.Min(8, Math.Max(1, list.Count + 1)), SlopeMin = 33, SlopeMax = 95, Blend = 8 });
			return list;

			bool WaterLevel(out float w)
			{
				var wt = MapScene.Current?.map?.Water;
				w = wt != null && wt.HasWater ? wt.Elevation : 0;
				return wt != null && wt.HasWater;
			}
		}

		// ---- generated tint ---------------------------------------------------

		public sealed class TintSettings
		{
			/// Overall strength (0..1) and the parts: hollows and occlusion,
			/// ridges, sun warmth, colour blending across layer joins.
			public float Strength = 0.6f, Hollows = 1, Ridges = 0.6f, Sun = 0.5f, Joins = 0.6f;
			/// Metres the join blending reaches.
			public float JoinRadius = 24;
		}

		/// Rebuilds the tint from the ground. Returns false if the map has no tint.
		public static bool GenerateTint(TintSettings t, Rect? area, float feather, List<SanctuarySculpt.Image> images)
		{
			var tint = SanctuaryTerrainLook.Tint;
			if (tint == null) return false;
			int tw = tint.width, th = tint.height;
			var px = tint.GetPixels32();
			var h = MapScene.Heights;
			float size = SanctuarySculpt.Size;
			var sun = SunDirection();
			var sun2 = new Vector2(sun.x, sun.z);

			// the colour the layers show, on a coarse grid, and blurred
			ColourGrid(out var comp, out var blur, out int gn);
			Color Sample(Color[] g, Vector2 q)
			{
				float fx = Mathf.Clamp(q.x / size * gn - 0.5f, 0, gn - 1.001f), fy = Mathf.Clamp(q.y / size * gn - 0.5f, 0, gn - 1.001f);
				int ix = (int)fx, iy = (int)fy; float u = fx - ix, v = fy - iy;
				return Color.Lerp(Color.Lerp(g[iy * gn + ix], g[iy * gn + ix + 1], u), Color.Lerp(g[(iy + 1) * gn + ix], g[(iy + 1) * gn + ix + 1], u), v);
			}

			ForPixels(tw, th, area, feather, images, (i, src) =>
			{
				Color sum = Color.clear; float fade = 0;
				foreach (var (q, a) in src)
				{
					Signals(h, q, out float slope, out float height, out float curv);
					float occ = Ring(h, q, 30) - height; // + where the ground around is higher
					float light = 0;
					light -= t.Hollows * (Smooth(0, 3f, -curv) * 0.10f + Smooth(0, 25f, occ) * 0.12f);
					light += t.Ridges * Smooth(0, 3f, curv) * 0.10f;
					// facing the sun: the downhill direction against the sun's
					float gx = (SanctuarySculpt.HeightAt(h, q.x + 2, q.y) - SanctuarySculpt.HeightAt(h, q.x - 2, q.y)) / 4;
					float gz = (SanctuarySculpt.HeightAt(h, q.x, q.y + 2) - SanctuarySculpt.HeightAt(h, q.x, q.y - 2)) / 4;
					float facing = Mathf.Clamp(-(gx * sun2.x + gz * sun2.y) / Mathf.Max(0.2f, sun2.magnitude), -1, 1) * Smooth(4, 25, slope);
					var c = new Color(0.5f, 0.5f, 0.5f) * (1 + light);
					c.r += t.Sun * facing * 0.05f; c.b -= t.Sun * facing * 0.05f;
					// joins: move the shown colour towards the ground's around it
					if (t.Joins > 0 && comp != null)
					{
						Color here = Sample(comp, q), around = Sample(blur, q);
						for (int ch = 0; ch < 3; ch++)
						{
							float ratio = Mathf.Clamp(around[ch] / Mathf.Max(0.02f, here[ch]), 0.65f, 1.5f);
							c[ch] *= Mathf.Lerp(1, ratio, t.Joins);
						}
					}
					sum += c * a; fade += a;
				}
				var avg = sum / Mathf.Max(1e-4f, src.Count);
				var cur = px[i];
				// from neutral by the strength, blended in by the area's fade
				byte To(byte old, float v) => (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(old, Mathf.Lerp(127.5f, v * 255f, Mathf.Clamp01(t.Strength)), fade / src.Count)), 0, 255);
				cur.r = To(cur.r, avg.r); cur.g = To(cur.g, avg.g); cur.b = To(cur.b, avg.b);
				px[i] = cur;
			});
			SanctuaryTerrainLook.SetTint(px);
			return true;
		}

		/// The sun's direction (towards the sun), from the scene's sun light.
		static Vector3 SunDirection()
		{
			var sun = RenderSettings.sun;
			if (sun == null)
				foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
					if (l.type == LightType.Directional && l.isActiveAndEnabled) { sun = l; break; }
			return sun != null ? -sun.transform.forward : new Vector3(-0.45f, 0.8f, 0.4f).normalized;
		}

		/// The layers' average colours, mixed by the masks on a grid (row 0
		/// south), and the same blurred over the join radius.
		static void ColourGrid(out Color[] comp, out Color[] blur, out int gn)
		{
			comp = blur = null;
			gn = 256;
			var map = MapScene.Current.map;
			if (map.TexturemapTex == null || map.TexturemapTex2 == null) return;
			var cols = LayerColours();
			if (cols == null) return;
			var m1 = map.TexturemapTex; var m2 = map.TexturemapTex2;
			comp = new Color[gn * gn];
			for (int y = 0; y < gn; y++)
				for (int x = 0; x < gn; x++)
				{
					float u = (x + 0.5f) / gn, v = 1 - (y + 0.5f) / gn; // masks: row 0 north
					var a = m1.GetPixelBilinear(u, v); var b = m2.GetPixelBilinear(u, v);
					float[] w = { a.r, a.g, a.b, a.a, b.r, b.g, b.b, b.a };
					var c = cols[0];
					for (int l = 1; l <= 8; l++) if (cols[l].a > 0) c = Color.Lerp(c, cols[l], Mathf.Clamp01(w[l - 1]));
					comp[y * gn + x] = c;
				}
			int r = Mathf.Max(1, Mathf.RoundToInt(24f / (SanctuarySculpt.Size / gn)));
			blur = BoxBlur(BoxBlur(comp, gn, r), gn, r);
		}

		static Color[] BoxBlur(Color[] src, int n, int r)
		{
			var tmp = new Color[src.Length]; var dst = new Color[src.Length];
			for (int y = 0; y < n; y++)
				for (int x = 0; x < n; x++)
				{
					Color s = Color.clear; int c = 0;
					for (int k = Math.Max(0, x - r); k <= Math.Min(n - 1, x + r); k++) { s += src[y * n + k]; c++; }
					tmp[y * n + x] = s / c;
				}
			for (int y = 0; y < n; y++)
				for (int x = 0; x < n; x++)
				{
					Color s = Color.clear; int c = 0;
					for (int k = Math.Max(0, y - r); k <= Math.Min(n - 1, y + r); k++) { s += tmp[k * n + x]; c++; }
					dst[y * n + x] = s / c;
				}
			return dst;
		}

		/// Each layer's average albedo (alpha 0 for an empty layer), read off
		/// the terrain material's textures on the GPU.
		static Color[] LayerColours()
		{
			var mat = SanctuaryHdrpTerrain.Material;
			if (mat == null) return null;
			var cols = new Color[9];
			var rt = RenderTexture.GetTemporary(64, 64, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
			var read = new Texture2D(64, 64, TextureFormat.RGBA32, false);
			var was = RenderTexture.active;
			try
			{
				for (int i = 0; i < 9; i++)
				{
					var tex = mat.HasProperty("_LayerAlbedo" + i) ? mat.GetTexture("_LayerAlbedo" + i) : null;
					if (tex == null) { cols[i] = new Color(0.5f, 0.5f, 0.5f, i == 0 ? 1 : 0); continue; }
					Graphics.Blit(tex, rt);
					RenderTexture.active = rt;
					read.ReadPixels(new Rect(0, 0, 64, 64), 0, 0, false);
					var p = read.GetPixels();
					Color s = Color.clear;
					foreach (var c in p) s += c;
					s /= p.Length; s.a = 1;
					cols[i] = s;
				}
			}
			finally
			{
				RenderTexture.active = was;
				RenderTexture.ReleaseTemporary(rt);
				UnityEngine.Object.Destroy(read);
			}
			return cols;
		}
	}
}
