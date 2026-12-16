// The editor's look: one palette, one type ramp, rounded sprites and icons
// drawn in code (no image assets), and an IMGUI skin built from the same
// parts, so the uGUI panels inherited from the original editor and the IMGUI
// windows added for Sanctuary read as one tool.
//
// Graphite surfaces, hairline borders, one amber accent.
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Sanctuary
{
	public static class SanctuaryTheme
	{
		// ---- palette ---------------------------------------------------------

		public static readonly Color Bg = Hex(0x0C0E11);
		public static readonly Color Panel = Hex(0x14161A);
		public static readonly Color Surface = Hex(0x181B20);
		public static readonly Color Raised = Hex(0x22262D);
		public static readonly Color Hover = Hex(0x2B3038);
		public static readonly Color Inset = Hex(0x0E1014);
		/// Input fields and checkboxes: a step above the panel, so their rim shows.
		public static readonly Color Field = Hex(0x1A1D23);
		public static readonly Color Border = Hex(0x2A2F37);
		public static readonly Color BorderSoft = Hex(0x1F2329);
		public static readonly Color Text = Hex(0xE6E8EB);
		public static readonly Color Text2 = Hex(0xA2A8B1);
		public static readonly Color Text3 = Hex(0x6B727C);
		public static readonly Color Accent = Hex(0xF2A33A);
		public static readonly Color AccentHover = Hex(0xF7B860);
		public static readonly Color AccentDim = new Color(0.95f, 0.64f, 0.23f, 0.16f);
		public static readonly Color OnAccent = Hex(0x1C1206);
		public static readonly Color Danger = Hex(0xE5484D);
		public static readonly Color Good = Hex(0x4CC38A);
		public static readonly Color Scrim = new Color(0.03f, 0.035f, 0.045f, 0.72f);

		public const int TopBar = 34, StatusBar = 26, Rail = 64, Inspector = 312;

		public static Color Hex(int rgb, float a = 1)
			=> new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, a);

		// ---- fonts -----------------------------------------------------------

		static Font regular, medium, mono;

		/// Roboto, which the scene already ships; Arial if it isn't loaded.
		public static Font Regular => regular != null ? regular : regular = FindFont("Roboto-Regular");
		public static Font Medium => medium != null ? medium : medium = FindFont("Roboto-Medium") ?? Regular;
		/// Numbers that don't jiggle while the cursor moves.
		public static Font Mono => mono != null ? mono : mono = OsFont(new[] { "Cascadia Mono", "Consolas" }, 12) ?? Regular;

		static Font FindFont(string name)
			=> Resources.FindObjectsOfTypeAll<Font>().FirstOrDefault(f => f.name == name)
			?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

		static Font OsFont(string[] names, int size)
		{
			var have = new HashSet<string>(Font.GetOSInstalledFontNames());
			foreach (var n in names) if (have.Contains(n)) return Font.CreateDynamicFontFromOSFont(n, size);
			return null;
		}

		// ---- sprites (uGUI) ----------------------------------------------------
		// White shapes, tinted by Image.color. "Framed" has a 1px rim a little
		// brighter than its fill, so one tint gives a panel and its hairline.

		public const float FrameFill = 0.6f;
		static readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();

		public static Sprite Solid(int radius) => Shape("solid" + radius, radius, 0, 1);
		public static Sprite Framed(int radius) => Shape("framed" + radius, radius, 1, FrameFill);
		public static Sprite Circle => Shape("circle", 12, 0, 1, 24);
		public static Sprite Ring => Shape("ring", 12, 2, 0, 24);

		/// The tint that makes a framed sprite's fill come out as `fill`.
		public static Color FramedTint(Color fill)
			=> new Color(Mathf.Min(1, fill.r / FrameFill), Mathf.Min(1, fill.g / FrameFill), Mathf.Min(1, fill.b / FrameFill), fill.a);

		static Sprite Shape(string key, int radius, int rim, float fill, int size = 0)
		{
			if (sprites.TryGetValue(key, out var s) && s != null) return s;
			if (size == 0) size = radius * 2 + 4;
			var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "theme-" + key };
			var px = new Color32[size * size];
			float h = size / 2f;
			for (int y = 0; y < size; y++)
				for (int x = 0; x < size; x++)
				{
					// signed distance to a rounded square filling the texture
					float qx = Mathf.Abs(x + 0.5f - h) - (h - radius), qy = Mathf.Abs(y + 0.5f - h) - (h - radius);
					float d = new Vector2(Mathf.Max(qx, 0), Mathf.Max(qy, 0)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0) - radius;
					float a = Mathf.Clamp01(0.5f - d);
					float edge = rim > 0 ? Mathf.Clamp01(d + rim + 0.5f) : 0; // 1 within `rim` px of the edge
					float v = Mathf.Lerp(fill, 1, edge);
					if (fill == 0) { a *= edge; v = 1; }
					px[y * size + x] = new Color(v, v, v, a);
				}
			tex.SetPixels32(px);
			tex.Apply(false, true);
			int b = Mathf.Min(radius + 1, size / 2 - 1);
			s = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect, new Vector4(b, b, b, b));
			s.name = "theme-" + key;
			sprites[key] = s;
			return s;
		}

		// ---- icons -------------------------------------------------------------
		// Line icons on a 24-unit grid, stroked with a signed-distance raster.

		public enum Icon { Info, Terrain, Layers, Pin, Props, Spark, Close, Dot, Sculpt }

		static readonly Dictionary<Icon, Sprite> icons = new Dictionary<Icon, Sprite>();

		public static Sprite IconSprite(Icon icon)
		{
			if (icons.TryGetValue(icon, out var s) && s != null) return s;
			const int N = 48; const float U = N / 24f, W = 1.7f;
			var segs = new List<(Vector2 a, Vector2 b)>();
			var rings = new List<(Vector2 c, float r)>();
			var discs = new List<(Vector2 c, float r)>();
			void Poly(params float[] p) { for (int i = 0; i + 3 < p.Length; i += 2) segs.Add((new Vector2(p[i], p[i + 1]), new Vector2(p[i + 2], p[i + 3]))); }
			switch (icon)
			{
				case Icon.Info: rings.Add((new Vector2(12, 12), 9)); Poly(12, 10.5f, 12, 16.5f); discs.Add((new Vector2(12, 7.6f), 1.25f)); break;
				case Icon.Terrain: Poly(2.5f, 19, 9, 7.5f, 13.5f, 15, 16, 11, 21.5f, 19, 2.5f, 19); Poly(7.2f, 10.7f, 9, 12.2f, 10.8f, 10.7f); break;
				case Icon.Layers:
					Poly(12, 3.5f, 21, 8.5f, 12, 13.5f, 3, 8.5f, 12, 3.5f);
					Poly(3, 12.5f, 12, 17.5f, 21, 12.5f);
					Poly(3, 16.5f, 12, 21.5f, 21, 16.5f);
					break;
				case Icon.Pin:
					rings.Add((new Vector2(12, 9.5f), 2.6f));
					// teardrop: an arc over the top, two lines to the tip
					for (int i = 0; i < 18; i++)
					{
						float a0 = Mathf.Lerp(-40, 220, i / 18f) * Mathf.Deg2Rad, a1 = Mathf.Lerp(-40, 220, (i + 1) / 18f) * Mathf.Deg2Rad;
						segs.Add((new Vector2(12 + 7 * Mathf.Cos(a0), 9.5f - 7 * Mathf.Sin(a0)), new Vector2(12 + 7 * Mathf.Cos(a1), 9.5f - 7 * Mathf.Sin(a1))));
					}
					Poly(12 + 7 * Mathf.Cos(-40 * Mathf.Deg2Rad), 9.5f - 7 * Mathf.Sin(-40 * Mathf.Deg2Rad), 12, 21.5f, 12 + 7 * Mathf.Cos(220 * Mathf.Deg2Rad), 9.5f - 7 * Mathf.Sin(220 * Mathf.Deg2Rad));
					break;
				case Icon.Props: // a pine and a rock
					Poly(9, 3, 3.5f, 13, 6.5f, 13, 2.5f, 19, 15.5f, 19, 11.5f, 13, 14.5f, 13, 9, 3);
					Poly(9, 19, 9, 21.5f);
					Poly(15.5f, 21.5f, 17, 16, 20, 15, 22, 18.5f, 21, 21.5f, 15.5f, 21.5f);
					break;
				case Icon.Sculpt: // a hill pressed down by an arrow
					Poly(2.5f, 20, 8.5f, 12, 12, 15.5f, 16, 10.5f, 21.5f, 20, 2.5f, 20);
					Poly(12, 2.5f, 12, 9);
					Poly(9, 6.5f, 12, 9.5f, 15, 6.5f);
					break;
				case Icon.Spark:
					Poly(10, 3, 11.8f, 9.2f, 18, 11, 11.8f, 12.8f, 10, 19, 8.2f, 12.8f, 2, 11, 8.2f, 9.2f, 10, 3);
					Poly(18.5f, 15, 19.3f, 17.7f, 22, 18.5f, 19.3f, 19.3f, 18.5f, 22, 17.7f, 19.3f, 15, 18.5f, 17.7f, 17.7f, 18.5f, 15);
					break;
				case Icon.Close: Poly(6, 6, 18, 18); Poly(18, 6, 6, 18); break;
				case Icon.Dot: discs.Add((new Vector2(12, 12), 4)); break;
			}
			var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "icon-" + icon };
			var px = new Color32[N * N];
			for (int y = 0; y < N; y++)
				for (int x = 0; x < N; x++)
				{
					var p = new Vector2((x + 0.5f) / U, 24 - (y + 0.5f) / U); // icon grid is y-down
					float d = float.MaxValue;
					foreach (var (a, b) in segs)
					{
						var ab = b - a; float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-5f, ab.sqrMagnitude));
						d = Mathf.Min(d, (p - (a + ab * t)).magnitude - W / 2);
					}
					foreach (var (c, r) in rings) d = Mathf.Min(d, Mathf.Abs((p - c).magnitude - r) - W / 2);
					foreach (var (c, r) in discs) d = Mathf.Min(d, (p - c).magnitude - r);
					byte al = (byte)(255 * Mathf.Clamp01(0.5f - d * U));
					px[y * N + x] = new Color32(255, 255, 255, al);
				}
			tex.SetPixels32(px);
			tex.Apply(false, true);
			s = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100);
			s.name = "icon-" + icon;
			icons[icon] = s;
			return s;
		}

		// ---- IMGUI ---------------------------------------------------------------

		static GUISkin skin;
		static readonly Dictionary<string, Texture2D> texs = new Dictionary<string, Texture2D>();

		/// A rounded box in exact colours (IMGUI doesn't tint backgrounds).
		public static Texture2D Box(Color fill, Color rim, int radius = 6)
		{
			string key = $"{ColorUtility.ToHtmlStringRGBA(fill)}{ColorUtility.ToHtmlStringRGBA(rim)}{radius}";
			if (texs.TryGetValue(key, out var t) && t != null) return t;
			int size = radius * 2 + 4;
			t = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave, name = "imgui-" + key };
			float h = size / 2f;
			var px = new Color[size * size];
			for (int y = 0; y < size; y++)
				for (int x = 0; x < size; x++)
				{
					float qx = Mathf.Abs(x + 0.5f - h) - (h - radius), qy = Mathf.Abs(y + 0.5f - h) - (h - radius);
					float d = new Vector2(Mathf.Max(qx, 0), Mathf.Max(qy, 0)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0) - radius;
					float a = Mathf.Clamp01(0.5f - d);
					var c = Color.Lerp(fill, rim, Mathf.Clamp01(d + 1.5f));
					c.a *= a;
					px[y * size + x] = c;
				}
			t.SetPixels(px);
			t.Apply(false, true);
			texs[key] = t;
			return t;
		}

		static RectOffset RO(int l, int r, int t, int b) => new RectOffset(l, r, t, b);
		static RectOffset RO(int a) => new RectOffset(a, a, a, a);

		/// IMGUI text in a linear-colour project comes out as if its colour were
		/// converted to linear twice: #6B727C shows as #252A33. Pre-brighten so
		/// text shows the colour asked for. Backgrounds and textures are right.
		public static Color Ink(Color c) => QualitySettings.activeColorSpace == ColorSpace.Linear ? c.gamma : c;

		static void FixInk(GUISkin s)
		{
			var all = new List<GUIStyle> { s.box, s.button, s.toggle, s.label, s.textField, s.textArea, s.window,
				s.horizontalSlider, s.horizontalSliderThumb, s.verticalSlider, s.verticalSliderThumb, s.scrollView };
			if (s.customStyles != null) all.AddRange(s.customStyles);
			foreach (var st in all)
			{
				if (st == null) continue;
				foreach (var state in new[] { st.normal, st.hover, st.active, st.focused, st.onNormal, st.onHover, st.onActive, st.onFocused })
					state.textColor = Ink(state.textColor);
			}
		}

		static void States(GUIStyle s, Texture2D normal, Texture2D hover, Texture2D active, Color text, Color hoverText)
		{
			s.normal.background = normal; s.normal.textColor = text;
			s.hover.background = hover; s.hover.textColor = hoverText;
			s.active.background = active; s.active.textColor = hoverText;
			s.focused.background = normal; s.focused.textColor = text;
		}

		/// The skin for the IMGUI windows. Call inside OnGUI (it copies the
		/// built-in styles, which only exist there).
		public static GUISkin Skin
		{
			get
			{
				if (skin != null) return skin;
				var def = GUI.skin;
				skin = Object.Instantiate(def);
				skin.name = "SanctuaryTheme";
				skin.font = Regular;

				var btn = skin.button;
				btn.font = Medium; btn.fontSize = 12; btn.alignment = TextAnchor.MiddleCenter;
				btn.border = RO(7); btn.padding = RO(10, 10, 5, 6); btn.margin = RO(2, 2, 2, 2);
				States(btn, Box(Raised, Border), Box(Hover, Border), Box(Hex(0x343A44), Border), Text, Text);
				btn.onNormal.background = Box(AccentDim, Accent); btn.onNormal.textColor = Accent;
				btn.onHover.background = Box(new Color(0.95f, 0.64f, 0.23f, 0.24f), Accent); btn.onHover.textColor = AccentHover;
				btn.onActive.background = btn.onHover.background; btn.onActive.textColor = AccentHover;
				btn.onFocused.background = btn.onNormal.background; btn.onFocused.textColor = Accent;

				var lbl = skin.label;
				lbl.font = Regular; lbl.fontSize = 12; lbl.normal.textColor = Text2; lbl.padding = RO(2, 2, 3, 3); lbl.wordWrap = true;

				var box = skin.box;
				box.font = Regular; box.fontSize = 12; box.border = RO(7);
				box.normal.background = Box(Inset, BorderSoft); box.normal.textColor = Text3;
				box.padding = RO(8);

				var tf = skin.textField;
				tf.font = Mono; tf.fontSize = 12; tf.border = RO(7); tf.padding = RO(8, 8, 5, 6);
				States(tf, Box(Inset, Border), Box(Inset, Hex(0x3A404A)), Box(Inset, Accent), Text, Text);
				tf.focused.background = Box(Inset, Accent); tf.focused.textColor = Text;
				skin.textArea.font = Regular; skin.textArea.fontSize = 12; skin.textArea.border = RO(7); skin.textArea.padding = RO(8, 8, 5, 6);
				States(skin.textArea, Box(Inset, Border), Box(Inset, Hex(0x3A404A)), Box(Inset, Accent), Text, Text);

				var tg = skin.toggle;
				tg.font = Regular; tg.fontSize = 12; tg.border = RO(0); tg.padding = RO(24, 4, 3, 3); tg.overflow = RO(0); tg.margin = RO(2, 2, 3, 3);
				tg.contentOffset = Vector2.zero; tg.imagePosition = ImagePosition.ImageLeft; tg.fixedHeight = 20; tg.alignment = TextAnchor.MiddleLeft;
				var off = CheckTex(false); var on = CheckTex(true);
				States(tg, off, CheckTex(false, true), off, Text2, Text);
				tg.onNormal.background = on; tg.onNormal.textColor = Text;
				tg.onHover.background = on; tg.onHover.textColor = Text;
				tg.onActive.background = on; tg.onActive.textColor = Text;
				tg.onFocused.background = on; tg.onFocused.textColor = Text;
				tg.border = RO(19, 0, 0, 0); // only the empty column right of the box stretches

				var win = skin.window;
				win.font = Medium; win.fontSize = 13; win.alignment = TextAnchor.UpperLeft;
				win.border = RO(11); win.padding = RO(16, 16, 46, 16); win.contentOffset = new Vector2(2, -32); win.richText = true;
				var wt = Box(Surface, Border, 10);
				win.normal.background = wt; win.onNormal.background = wt; win.focused.background = wt; win.onFocused.background = wt;
				win.normal.textColor = Text; win.onNormal.textColor = Text; win.focused.textColor = Text; win.onFocused.textColor = Text;

				var hs = skin.horizontalSlider;
				// a 14 px strip with the 4 px track in its middle: only the middle column stretches
				hs.normal.background = Track(); hs.border = RO(4, 4, 0, 0); hs.fixedHeight = 14; hs.margin = RO(6, 6, 4, 4); hs.padding = RO(0); hs.overflow = RO(0);
				var th = skin.horizontalSliderThumb;
				var knob = Knob(false); var knobH = Knob(true);
				th.normal.background = knob; th.hover.background = knobH; th.active.background = knobH; th.focused.background = knob;
				th.fixedWidth = 14; th.fixedHeight = 14; th.border = RO(0); th.margin = RO(0); th.padding = RO(0); th.overflow = RO(0);

				foreach (var sb in new[] { skin.verticalScrollbar, skin.horizontalScrollbar })
				{
					sb.normal.background = null; sb.border = RO(0); sb.margin = RO(2);
				}
				skin.verticalScrollbar.fixedWidth = 8; skin.horizontalScrollbar.fixedHeight = 8;
				foreach (var t in new[] { skin.verticalScrollbarThumb, skin.horizontalScrollbarThumb })
				{
					t.normal.background = Box(Hex(0x3A404A), Hex(0x3A404A), 3); t.hover.background = Box(Hex(0x4A515C), Hex(0x4A515C), 3);
					t.active.background = Box(Accent, Accent, 3); t.border = RO(4); t.padding = RO(0); t.margin = RO(0);
				}
				skin.verticalScrollbarThumb.fixedWidth = 8; skin.horizontalScrollbarThumb.fixedHeight = 8;
				foreach (var n in new[] { skin.verticalScrollbarUpButton, skin.verticalScrollbarDownButton, skin.horizontalScrollbarLeftButton, skin.horizontalScrollbarRightButton })
				{ n.fixedWidth = 0; n.fixedHeight = 0; n.normal.background = null; }
				skin.scrollView.normal.background = null;

				skin.settings.cursorColor = Accent;
				skin.settings.selectionColor = new Color(0.95f, 0.64f, 0.23f, 0.35f);
				skin.settings.doubleClickSelectsWord = true;

				var custom = new List<GUIStyle>(skin.customStyles ?? new GUIStyle[0]);
				custom.RemoveAll(s => s != null && s.name.StartsWith("san-"));
				custom.AddRange(new[] { Heading(), Caption(), Primary(), Segment(), Chip(), Card(), Value(), Title(), Ghost(), Tile(), Pill() });
				skin.customStyles = custom.ToArray();
				FixInk(skin);
				return skin;
			}
		}

		static Texture2D CheckTex(bool on, bool hover = false)
		{
			// a 16 px box at the left of a 20 px tall strip; the strip stretches
			string key = "check" + on + hover;
			if (texs.TryGetValue(key, out var t) && t != null) return t;
			const int W = 20, H = 20;
			t = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
			var px = new Color[W * H];
			var fill = on ? Accent : Inset; var rim = on ? Accent : (hover ? Hex(0x4A515C) : Hex(0x3A404A));
			for (int y = 0; y < H; y++)
				for (int x = 0; x < W; x++)
				{
					float qx = Mathf.Abs(x + 0.5f - 9) - 4, qy = Mathf.Abs(y + 0.5f - 10) - 4;
					float d = new Vector2(Mathf.Max(qx, 0), Mathf.Max(qy, 0)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0) - 3.5f;
					var c = Color.Lerp(fill, rim, Mathf.Clamp01(d + 1.5f));
					c.a *= Mathf.Clamp01(0.5f - d);
					if (on)
					{
						// tick: two strokes
						var p = new Vector2(x + 0.5f, y + 0.5f);
						float s = Mathf.Min(Seg(p, new Vector2(5.8f, 10.2f), new Vector2(8.2f, 7.6f)), Seg(p, new Vector2(8.2f, 7.6f), new Vector2(12.6f, 12.6f)));
						float k = Mathf.Clamp01(1.2f - s);
						c = Color.Lerp(c, OnAccent, k * c.a);
					}
					px[y * W + x] = c;
				}
			t.SetPixels(px);
			t.Apply(false, true);
			texs[key] = t;
			return t;
		}

		static float Seg(Vector2 p, Vector2 a, Vector2 b)
		{
			var ab = b - a; float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
			return (p - (a + ab * t)).magnitude;
		}

		static Texture2D Track()
		{
			if (texs.TryGetValue("track", out var t) && t != null) return t;
			const int W = 9, H = 14;
			t = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
			var px = new Color[W * H];
			var c = Hex(0x2C313A);
			for (int y = 0; y < H; y++)
				for (int x = 0; x < W; x++)
				{
					float qx = Mathf.Abs(x + 0.5f - W / 2f) - (W / 2f - 2), qy = Mathf.Abs(y + 0.5f - H / 2f);
					float d = new Vector2(Mathf.Max(qx, 0), Mathf.Max(qy, 0)).magnitude - 2;
					px[y * W + x] = new Color(c.r, c.g, c.b, Mathf.Clamp01(0.5f - d));
				}
			t.SetPixels(px);
			t.Apply(false, true);
			texs["track"] = t;
			return t;
		}

		static Texture2D Knob(bool hover)
		{
			string key = "knob" + hover;
			if (texs.TryGetValue(key, out var t) && t != null) return t;
			const int N = 14;
			t = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
			var px = new Color[N * N];
			for (int y = 0; y < N; y++)
				for (int x = 0; x < N; x++)
				{
					float d = new Vector2(x + 0.5f - N / 2f, y + 0.5f - N / 2f).magnitude;
					var c = Color.Lerp(hover ? AccentHover : Accent, Hex(0xFFF3E0), Mathf.Clamp01(3.2f - d));
					c.a = Mathf.Clamp01(N / 2f - 0.5f - d + 0.5f);
					px[y * N + x] = c;
				}
			t.SetPixels(px);
			t.Apply(false, true);
			texs[key] = t;
			return t;
		}

		static GUIStyle Heading() => new GUIStyle(GUI.skin.label) { name = "san-heading", font = Medium, fontSize = 10, padding = RO(2, 2, 10, 4), normal = { textColor = Text3 }, wordWrap = false };
		static GUIStyle Caption() => new GUIStyle(GUI.skin.label) { name = "san-caption", font = Regular, fontSize = 11, padding = RO(2, 2, 2, 2), normal = { textColor = Text3 }, wordWrap = true };
		static GUIStyle Value() => new GUIStyle(GUI.skin.label) { name = "san-value", font = Mono, fontSize = 12, alignment = TextAnchor.MiddleRight, padding = RO(2, 2, 3, 3), normal = { textColor = Text }, wordWrap = false };
		static GUIStyle Title() => new GUIStyle(GUI.skin.label) { name = "san-title", font = Medium, fontSize = 15, padding = RO(2, 2, 2, 2), normal = { textColor = Text }, wordWrap = false };

		static GUIStyle Primary()
		{
			var s = new GUIStyle(GUI.skin.button) { name = "san-primary", font = Medium, fontSize = 13, border = RO(7), padding = RO(14, 14, 7, 8) };
			States(s, Box(Accent, Accent), Box(AccentHover, AccentHover), Box(Hex(0xD98E2A), Hex(0xD98E2A)), OnAccent, OnAccent);
			return s;
		}

		static GUIStyle Ghost()
		{
			var s = new GUIStyle(GUI.skin.button) { name = "san-ghost", font = Medium, fontSize = 12, border = RO(7), padding = RO(10, 10, 5, 6) };
			States(s, Box(new Color(0, 0, 0, 0), Border), Box(Raised, Border), Box(Hover, Border), Text2, Text);
			return s;
		}

		/// The top bar's view toggles: quiet until on.
		static GUIStyle Pill()
		{
			var s = new GUIStyle(GUI.skin.button) { name = "san-pill", font = Medium, fontSize = 12, border = RO(7), padding = RO(9, 9, 4, 5), margin = RO(2, 2, 0, 0), fixedHeight = 24 };
			States(s, Box(new Color(0, 0, 0, 0), new Color(0, 0, 0, 0)), Box(Raised, Border), Box(Hover, Border), Text2, Text);
			s.onNormal.background = Box(AccentDim, new Color(0.95f, 0.64f, 0.23f, 0.55f)); s.onNormal.textColor = Accent;
			s.onHover.background = Box(new Color(0.95f, 0.64f, 0.23f, 0.24f), Accent); s.onHover.textColor = AccentHover;
			s.onActive.background = s.onHover.background; s.onActive.textColor = AccentHover;
			s.onFocused.background = s.onNormal.background; s.onFocused.textColor = Accent;
			return s;
		}

		/// One button of a segmented control: flat, the chosen one raised in accent.
		static GUIStyle Segment()
		{
			var s = new GUIStyle(GUI.skin.button) { name = "san-segment", font = Medium, fontSize = 12, border = RO(6), padding = RO(6, 6, 6, 7), margin = RO(0, 0, 0, 0) };
			States(s, Box(Inset, Inset), Box(Raised, Raised), Box(Hover, Hover), Text2, Text);
			s.onNormal.background = Box(Accent, Accent); s.onNormal.textColor = OnAccent;
			s.onHover.background = Box(AccentHover, AccentHover); s.onHover.textColor = OnAccent;
			s.onActive.background = s.onHover.background; s.onActive.textColor = OnAccent;
			s.onFocused.background = s.onNormal.background; s.onFocused.textColor = OnAccent;
			return s;
		}

		static GUIStyle Chip()
		{
			var s = new GUIStyle(GUI.skin.button) { name = "san-chip", font = Medium, fontSize = 12, border = RO(9), padding = RO(12, 12, 5, 6), margin = RO(0, 6, 0, 6) };
			States(s, Box(Raised, Border, 8), Box(Hover, Border, 8), Box(Hover, Border, 8), Text2, Text);
			s.onNormal.background = Box(AccentDim, Accent, 8); s.onNormal.textColor = Accent;
			s.onHover.background = s.onNormal.background; s.onHover.textColor = AccentHover;
			s.onActive.background = s.onNormal.background; s.onActive.textColor = AccentHover;
			s.onFocused.background = s.onNormal.background; s.onFocused.textColor = Accent;
			return s;
		}

		/// A selectable card (style tiles, history thumbnails).
		static GUIStyle Card()
		{
			var s = new GUIStyle(GUI.skin.button) { name = "san-card", font = Medium, fontSize = 12, border = RO(9), padding = RO(6, 6, 6, 6), alignment = TextAnchor.MiddleCenter, imagePosition = ImagePosition.ImageAbove };
			States(s, Box(Raised, Border, 8), Box(Hover, Hex(0x3A404A), 8), Box(Hover, Hex(0x3A404A), 8), Text2, Text);
			var on = Box(AccentDim, Accent, 8);
			s.onNormal.background = on; s.onNormal.textColor = Accent;
			s.onHover.background = on; s.onHover.textColor = AccentHover;
			s.onActive.background = on; s.onActive.textColor = AccentHover;
			s.onFocused.background = on; s.onFocused.textColor = Accent;
			return s;
		}

		/// A borderless square for thumbnails; selection is drawn on top.
		static GUIStyle Tile()
		{
			var s = new GUIStyle(GUI.skin.button) { name = "san-tile", border = RO(7), padding = RO(3), margin = RO(0, 8, 0, 0) };
			States(s, Box(Inset, Border), Box(Inset, Hex(0x4A515C)), Box(Inset, Hex(0x4A515C)), Text2, Text);
			var on = Box(Inset, Accent);
			s.onNormal.background = on; s.onHover.background = on; s.onActive.background = on; s.onFocused.background = on;
			return s;
		}

		// ---- IMGUI helpers ---------------------------------------------------------

		public static GUIStyle Style(string name) => Skin.FindStyle("san-" + name) ?? GUI.skin.label;

		/// Fills a rect with a colour (rounded when radius > 0).
		public static void Fill(Rect r, Color c, int radius = 0)
		{
			if (Event.current.type != EventType.Repaint) return;
			GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, c, Vector4.zero, (float)radius);
		}

		/// A small upper-case section label.
		public static void Heading(string text) => GUILayout.Label(text.ToUpperInvariant(), Style("heading"));

		/// A segmented control; returns the chosen index.
		public static int Segmented(int selected, string[] labels, params GUILayoutOption[] opts)
		{
			var r = GUILayoutUtility.GetRect(GUIContent.none, Style("segment"), opts.Length > 0 ? opts : new[] { GUILayout.Height(28), GUILayout.ExpandWidth(true) });
			Fill(r, Inset, 7);
			float w = (r.width - 4) / labels.Length;
			for (int i = 0; i < labels.Length; i++)
			{
				var b = new Rect(r.x + 2 + i * w, r.y + 2, w, r.height - 4);
				if (GUI.Toggle(b, i == selected, labels[i], Style("segment")) && i != selected) selected = i;
			}
			return selected;
		}

		/// A grid of selectable cards, each a picture over a label; an icon
		/// (a texture named icon-...) is drawn small and centred instead.
		public static int PictureCards(int selected, Texture[] images, string[] labels, int columns, float cellH, float width)
		{
			const float gap = 6;
			int rows = (labels.Length + columns - 1) / columns;
			var area = GUILayoutUtility.GetRect(width, rows * cellH + (rows - 1) * gap, GUILayout.Width(width));
			float cw = (area.width - (columns - 1) * gap) / columns;
			var lbl = new GUIStyle(Style("caption")) { alignment = TextAnchor.MiddleCenter, fontSize = 11, font = Medium, wordWrap = false, clipping = TextClipping.Clip };
			for (int i = 0; i < labels.Length; i++)
			{
				var r = new Rect(area.x + (i % columns) * (cw + gap), area.y + (i / columns) * (cellH + gap), cw, cellH);
				bool on = i == selected;
				if (GUI.Toggle(r, on, GUIContent.none, Style("card")) && !on) selected = i;
				if (Event.current.type != EventType.Repaint) continue;
				var img = new Rect(r.x + 4, r.y + 4, r.width - 8, r.height - 26);
				var tex = images != null && i < images.Length ? images[i] : null;
				if (tex != null && tex.name.StartsWith("icon-"))
				{
					Fill(img, Inset, 5);
					float s = Mathf.Min(28, img.height - 8);
					GUI.DrawTexture(new Rect(img.center.x - s / 2, img.center.y - s / 2, s, s), tex, ScaleMode.ScaleToFit, true, 0, on ? Accent : Text3, Vector4.zero, 0f);
				}
				else if (tex != null)
					GUI.DrawTexture(img, tex, ScaleMode.ScaleAndCrop, true, 0, Color.white, Vector4.zero, 5f);
				else Fill(img, Inset, 5);
				lbl.normal.textColor = Ink(on ? Accent : r.Contains(Event.current.mousePosition) ? Text : Text2);
				GUI.Label(new Rect(r.x, r.yMax - 22, r.width, 20), labels[i], lbl);
			}
			return selected;
		}

		/// Chips that wrap onto as many rows as they need within `width`.
		public static int Chips(int selected, string[] labels, float width)
		{
			var style = Style("chip");
			float x = 0;
			GUILayout.BeginHorizontal();
			for (int i = 0; i < labels.Length; i++)
			{
				float w = style.CalcSize(new GUIContent(labels[i])).x + style.margin.right;
				if (x > 0 && x + w > width) { GUILayout.FlexibleSpace(); GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); x = 0; }
				x += w;
				if (GUILayout.Toggle(i == selected, labels[i], style) && i != selected) selected = i;
			}
			GUILayout.FlexibleSpace();
			GUILayout.EndHorizontal();
			return selected;
		}

		/// Multi-select chips that wrap within `width`: each click adds or
		/// removes its index. With `keepOne`, the last one can't be removed.
		public static bool MultiChips(HashSet<int> sel, string[] labels, float width, bool keepOne = false)
		{
			var style = Style("chip");
			float x = 0; bool changed = false;
			GUILayout.BeginHorizontal();
			for (int i = 0; i < labels.Length; i++)
			{
				float w = style.CalcSize(new GUIContent(labels[i])).x + style.margin.right;
				if (x > 0 && x + w > width) { GUILayout.FlexibleSpace(); GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); x = 0; }
				x += w;
				bool on = sel.Contains(i);
				if (GUILayout.Toggle(on, labels[i], style) != on) changed |= Flip(sel, i, keepOne);
			}
			GUILayout.FlexibleSpace();
			GUILayout.EndHorizontal();
			return changed;
		}

		/// A segmented row where any number of segments can be on.
		public static bool MultiSegmented(HashSet<int> sel, string[] labels, bool keepOne = true)
		{
			var r = GUILayoutUtility.GetRect(GUIContent.none, Style("segment"), GUILayout.Height(28), GUILayout.ExpandWidth(true));
			Fill(r, Inset, 7);
			float w = (r.width - 4) / labels.Length; bool changed = false;
			for (int i = 0; i < labels.Length; i++)
			{
				var b = new Rect(r.x + 2 + i * w, r.y + 2, w, r.height - 4);
				bool on = sel.Contains(i);
				if (GUI.Toggle(b, on, labels[i], Style("segment")) != on) changed |= Flip(sel, i, keepOne);
			}
			return changed;
		}

		/// Picture cards where any number can be on.
		public static bool MultiPictureCards(HashSet<int> sel, Texture[] images, string[] labels, int columns, float cellH, float width, bool keepOne = false)
		{
			int clicked = -1;
			const float gap = 6;
			int rows = (labels.Length + columns - 1) / columns;
			var area = GUILayoutUtility.GetRect(width, rows * cellH + (rows - 1) * gap, GUILayout.Width(width));
			float cw = (area.width - (columns - 1) * gap) / columns;
			var lbl = new GUIStyle(Style("caption")) { alignment = TextAnchor.MiddleCenter, fontSize = 11, font = Medium, wordWrap = false, clipping = TextClipping.Clip };
			for (int i = 0; i < labels.Length; i++)
			{
				var r = new Rect(area.x + (i % columns) * (cw + gap), area.y + (i / columns) * (cellH + gap), cw, cellH);
				bool on = sel.Contains(i);
				if (GUI.Toggle(r, on, GUIContent.none, Style("card")) != on) clicked = i;
				if (Event.current.type == EventType.Repaint) DrawCard(r, images != null && i < images.Length ? images[i] : null, labels[i], on, lbl);
			}
			return clicked >= 0 && Flip(sel, clicked, keepOne);
		}

		static bool Flip(HashSet<int> sel, int i, bool keepOne)
		{
			if (sel.Contains(i)) { if (keepOne && sel.Count == 1) return false; sel.Remove(i); }
			else sel.Add(i);
			return true;
		}

		static void DrawCard(Rect r, Texture tex, string label, bool on, GUIStyle lbl)
		{
			var img = new Rect(r.x + 4, r.y + 4, r.width - 8, r.height - 26);
			if (tex != null && tex.name.StartsWith("icon-"))
			{
				Fill(img, Inset, 5);
				float s = Mathf.Min(28, img.height - 8);
				GUI.DrawTexture(new Rect(img.center.x - s / 2, img.center.y - s / 2, s, s), tex, ScaleMode.ScaleToFit, true, 0, on ? Accent : Text3, Vector4.zero, 0f);
			}
			else if (tex != null)
				GUI.DrawTexture(img, tex, ScaleMode.ScaleAndCrop, true, 0, on ? Color.white : new Color(1, 1, 1, 0.55f), Vector4.zero, 5f);
			else Fill(img, Inset, 5);
			lbl.normal.textColor = Ink(on ? Accent : r.Contains(Event.current.mousePosition) ? Text : Text2);
			GUI.Label(new Rect(r.x, r.yMax - 22, r.width, 20), label, lbl);
		}

		/// A labelled slider with its value at the right, in mono.
		public static float Slider(string label, float v, float min, float max, string format)
		{
			GUILayout.BeginHorizontal();
			if (label.Length > 0) GUILayout.Label(label, GUILayout.Width(84));
			v = GUILayout.HorizontalSlider(v, min, max, GUILayout.ExpandWidth(true));
			GUILayout.Label(v.ToString(format), Style("value"), GUILayout.Width(44));
			GUILayout.EndHorizontal();
			return v;
		}

		/// A hairline across the layout.
		public static void Divider(float space = 6)
		{
			GUILayout.Space(space);
			var r = GUILayoutUtility.GetRect(1, 1, GUILayout.ExpandWidth(true));
			Fill(r, BorderSoft);
			GUILayout.Space(space);
		}

		/// Draws a window's frame and title bar (call before GUI.Window; the
		/// skin's window style draws the rest). Adds a soft shadow.
		public static void WindowShadow(Rect r)
		{
			if (Event.current.type != EventType.Repaint) return;
			for (int i = 1; i <= 6; i++)
				Fill(new Rect(r.x - i * 2 + 4, r.y - i * 2 + 8, r.width + i * 4 - 8, r.height + i * 4 - 8), new Color(0, 0, 0, 0.05f), 10 + i * 2);
		}

		/// A close button for a window's title bar; true when pressed.
		public static bool CloseButton(Rect windowRect)
		{
			var r = new Rect(windowRect.width - 34, 9, 24, 24);
			bool hover = r.Contains(Event.current.mousePosition);
			if (hover) Fill(r, Hover, 6);
			var ic = IconSprite(Icon.Close).texture;
			var old = GUI.color; GUI.color = hover ? Text : Text3;
			GUI.DrawTexture(new Rect(r.x + 5, r.y + 5, 14, 14), ic);
			GUI.color = old;
			return GUI.Button(r, GUIContent.none, GUIStyle.none);
		}
	}
}
