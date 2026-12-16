// The Sculpt window (IMGUI, built at runtime; the rail's Sculpt button):
// - Stamps: pick a stamp, set how big, how tall and which way round, and
//   click the map to press it in. The stamp shows on the terrain under the
//   cursor before the click (a preview; nothing is changed until the click).
//   Capture takes a circle of the map as a new stamp.
// - New stamp: make stamps from a recipe (shape, seed, roughness, erosion,
//   terraces...), try them on the map, save the ones worth keeping.
// - Regenerate: drag a box on the map and fill it from a newly
//   generated map (SanctuaryAreaRegen).
// - Splines, Paint, Erosion: SanctuarySculptPanel.Shapes.cs.
// Stamps and areas follow the Symmetry menu, as the brushes do. Each click,
// capture aside, is one undo step.
using System;
using System.Collections.Generic;
using System.Linq;
using Sanctuary.MapGen;
using UnityEngine;

namespace Sanctuary
{
	public partial class SanctuarySculptPanel : MonoBehaviour
	{
		enum Tab { Stamps, NewStamp, Area, Splines, Paint, Erosion }
		static readonly string[] TabNames = { "Stamps", "New stamp", "Regenerate", "Splines", "Paint", "Erosion" };

		static SanctuarySculptPanel current;
		bool open;
		Tab tab = Tab.Stamps;
		Rect window = new Rect(SanctuaryTheme.Rail + SanctuaryTheme.Inspector + 16, 50, 470, 700);
		Vector2 scroll;

		// placing
		bool placing, capturing;
		Stamp stamp;
		string group;
		StampMode mode = StampMode.Raise;
		float size = 120, height = 30, rotation, soft = 0.35f;
		bool randomTurn = true, livePreview = true;
		string captureName = "";
		Stamp captured;

		// new stamp
		readonly StampRecipe recipe = new StampRecipe { Kind = StampKind.Mountain, Seed = 1 };
		StampMode newMode = StampMode.Raise;
		float newSize = 200, newHeight = 60;
		Stamp made;
		bool madeDirty = true;
		float remakeAt;
		string saveName = "";

		// area
		bool drawingArea, hasArea;
		Vector2 areaStart, areaEnd;
		readonly SanctuaryAreaRegen.Request req = new SanctuaryAreaRegen.Request();
		string seedText = "1";

		readonly List<SanctuaryOutline> rings = new List<SanctuaryOutline>();
		bool overUi;
		int toolCategory = -1;
		readonly System.Random rng = new System.Random();
		// what the preview shows, to redo it only when something changed
		Vector2 previewAt;
		float previewKey;

		public static void Ensure()
		{
			if (current == null) current = new GameObject("SanctuarySculptPanel").AddComponent<SanctuarySculptPanel>();
		}

		public static bool IsOpen => current != null && current.open;

		public static void Close() { if (current != null) { current.open = false; current.StopTools(); } }

		public static void Toggle()
		{
			if (current == null || !SanctuaryMapLoader.IsActive) return;
			current.SetOpen(!current.open);
		}

		/// For tests and screenshots: open on a tab.
		public static void Show(int tabIndex)
		{
			Ensure();
			current.SetOpen(true);
			current.tab = (Tab)Mathf.Clamp(tabIndex, 0, 5);
		}

		/// For tests and screenshots: the Regenerate area tab showing a box.
		public static void ShowArea(SanctuaryAreaRegen.Request r)
		{
			Show(2);
			current.req.Area = r.Area; current.req.Seed = r.Seed; current.req.Biome = r.Biome; current.req.Style = r.Style;
			current.seedText = r.Seed.ToString();
			current.hasArea = true;
		}

		void SetOpen(bool on)
		{
			open = on;
			if (open)
			{
				if (stamp == null)
				{
					var lib = SanctuaryStamps.Library;
					Pick(lib.FirstOrDefault(s => s.Name == "Peak") ?? lib.FirstOrDefault());
				}
				req.Biome = SanctuaryAreaRegen.GuessBiome();
			}
			else StopTools();
		}

		void StopTools()
		{
			placing = capturing = drawingArea = false;
			StopShapeTools();
			SanctuarySculpt.ClearPreview();
			HideRings();
		}

		void Pick(Stamp s)
		{
			stamp = s;
			if (s == null) return;
			group = s.Group;
			mode = s.Mode; size = Mathf.Min(s.Size, MaxSize); height = s.Height;
		}

		static float MaxSize => SanctuaryMapLoader.IsActive ? Mathf.Min(1200f, SanctuaryMapLoader.Size) : 1200f;

		// ---- window --------------------------------------------------------

		void OnGUI()
		{
			if (!SanctuaryMapLoader.IsActive || !open) return;
			GUI.skin = SanctuaryTheme.Skin;
			window.x = Mathf.Clamp(window.x, 0, Screen.width - window.width);
			window.y = Mathf.Clamp(window.y, SanctuaryTheme.TopBar, Mathf.Max(SanctuaryTheme.TopBar, Screen.height - 60));
			window.height = Mathf.Min(700, Screen.height - window.y - 30);
			SanctuaryTheme.WindowShadow(window);
			window = GUI.Window(0x5AA4, window, Draw, "Sculpt");
		}

		void Draw(int id)
		{
			if (SanctuaryTheme.CloseButton(window)) { SetOpen(false); return; }
			int t = SanctuaryTheme.Segmented((int)tab, TabNames);
			if (t != (int)tab) { tab = (Tab)t; StopTools(); }
			GUILayout.Space(6);
			scroll = GUILayout.BeginScrollView(scroll);
			switch (tab)
			{
				case Tab.Stamps: DrawStamps(); break;
				case Tab.NewStamp: DrawNewStamp(); break;
				case Tab.Area: DrawArea(); break;
				case Tab.Splines: DrawSplines(); break;
				case Tab.Paint: DrawPaint(); break;
				case Tab.Erosion: DrawErosion(); break;
			}
			GUILayout.EndScrollView();
			GUI.DragWindow();
		}

		float Inner => window.width - 44;

		void DrawStamps()
		{
			var lib = SanctuaryStamps.Library;
			var groups = SanctuaryStamps.Groups.ToArray();
			if (group == null || !groups.Contains(group)) group = groups.FirstOrDefault();
			int gi = SanctuaryTheme.Chips(Array.IndexOf(groups, group), groups, Inner);
			if (gi >= 0 && gi < groups.Length) group = groups[gi];
			GUILayout.Space(6);
			var inGroup = lib.Where(s => s.Group == group).ToList();
			int sel = inGroup.IndexOf(stamp);
			int ns = SanctuaryTheme.PictureCards(sel, inGroup.Select(s => (Texture)s.Thumb).ToArray(), inGroup.Select(s => s.Name).ToArray(), 4, 96, Inner);
			if (ns != sel && ns >= 0 && ns < inGroup.Count) { Pick(inGroup[ns]); StartPlacing(); }
			if (stamp != null && !stamp.BuiltIn && stamp.File != null)
			{
				GUILayout.BeginHorizontal();
				GUILayout.FlexibleSpace();
				if (GUILayout.Button("Delete this stamp", GUILayout.Width(150))) { var s = stamp; SanctuaryStamps.Delete(s); Pick(SanctuaryStamps.Library.FirstOrDefault()); }
				GUILayout.EndHorizontal();
			}

			SanctuaryTheme.Heading("Placing");
			DrawPlacementSettings();
			GUILayout.Space(4);
			bool on = GUILayout.Toggle(placing, placing ? "Placing: click the map" : "Place on the map", "Button", GUILayout.Height(30));
			if (on != placing) { if (on) StartPlacing(); else StopTools(); }
			GUILayout.Label("[ and ] size, comma and full stop turn, hold Alt to flip Raise and Lower. Ctrl+Z undoes a stamp.", SanctuaryTheme.Style("caption"));

			SanctuaryTheme.Divider();
			SanctuaryTheme.Heading("Capture from the map");
			GUILayout.Label("Click the map to take the ground inside the circle as a new stamp (it uses the size and turn above).", SanctuaryTheme.Style("caption"));
			bool cap = GUILayout.Toggle(capturing, capturing ? "Capturing: click the map" : "Capture", "Button");
			if (cap != capturing) { StopTools(); capturing = cap; if (cap) TakeOverMouse(); }
			if (captured != null)
			{
				GUILayout.BeginHorizontal();
				GUILayout.Box(captured.Thumb, GUILayout.Width(64), GUILayout.Height(64));
				GUILayout.BeginVertical();
				GUILayout.Label($"{captured.Size:0} m across, {captured.Height:0} m from rim to peak", SanctuaryTheme.Style("caption"));
				captureName = GUILayout.TextField(captureName);
				GUILayout.BeginHorizontal();
				if (GUILayout.Button("Save to My stamps")) { Pick(SanctuaryStamps.Save(captured, captureName)); captured = null; }
				if (GUILayout.Button("Discard")) captured = null;
				GUILayout.EndHorizontal();
				GUILayout.EndVertical();
				GUILayout.EndHorizontal();
			}
			GUILayout.Label("My stamps live in " + SanctuaryStamps.UserFolder + ". Greyscale PNGs put there show up too (white high).", SanctuaryTheme.Style("caption"));
		}

		void DrawPlacementSettings()
		{
			mode = (StampMode)SanctuaryTheme.Segmented((int)mode, new[] { "Raise", "Lower", "Level" });
			GUILayout.Label(mode == StampMode.Level ? "Level: shapes the ground to the stamp, measured from the ground at its rim." :
				mode == StampMode.Raise ? "Raise: adds the stamp to the ground." : "Lower: digs the stamp into the ground.", SanctuaryTheme.Style("caption"));
			size = SanctuaryTheme.Slider("Size", size, 10, MaxSize, "0' m'");
			height = SanctuaryTheme.Slider("Height", height, 1, 400, "0' m'");
			rotation = SanctuaryTheme.Slider("Turn", rotation, 0, 359, "0'°'");
			soft = SanctuaryTheme.Slider("Edge fade", soft, 0.05f, 1f, "0.00");
			GUILayout.BeginHorizontal();
			randomTurn = GUILayout.Toggle(randomTurn, "New turn after each click");
			livePreview = GUILayout.Toggle(livePreview, "Preview under the cursor");
			GUILayout.EndHorizontal();
		}

		void DrawNewStamp()
		{
			GUILayout.Label("Make a stamp from a recipe. Try it on the map, then save it to My stamps.", SanctuaryTheme.Style("caption"));
			var kinds = (StampKind[])Enum.GetValues(typeof(StampKind));
			int ki = SanctuaryTheme.Chips(Array.IndexOf(kinds, recipe.Kind), kinds.Select(k => k.ToString()).ToArray(), Inner);
			if (ki >= 0 && kinds[ki] != recipe.Kind) { recipe.Kind = kinds[ki]; DefaultsFor(recipe.Kind); Changed(); }
			GUILayout.Space(6);

			GUILayout.BeginHorizontal();
			GUILayout.Box(made != null ? made.Thumb : null, GUILayout.Width(150), GUILayout.Height(150));
			GUILayout.BeginVertical();
			GUILayout.BeginHorizontal();
			GUILayout.Label("Seed", GUILayout.Width(40));
			string st = GUILayout.TextField(recipe.Seed.ToString());
			if (long.TryParse(st, out long sd) && sd != recipe.Seed) { recipe.Seed = sd; Changed(); }
			if (GUILayout.Button("New seed", GUILayout.Width(80))) { recipe.Seed = rng.Next(1, 999999); Changed(); }
			GUILayout.EndHorizontal();
			GUILayout.Label(madeDirty ? "Making..." : $"{recipe.Kind}, seed {recipe.Seed}", SanctuaryTheme.Style("caption"));
			GUILayout.EndVertical();
			GUILayout.EndHorizontal();

			float rough = SanctuaryTheme.Slider("Roughness", recipe.Roughness, 0, 1, "0.00");
			float ero = SanctuaryTheme.Slider("Erosion", recipe.Erosion, 0, 1, "0.00");
			float sharp = SanctuaryTheme.Slider("Sharpness", recipe.Sharpness, 0, 1, "0.00");
			float stretch = SanctuaryTheme.Slider("Stretch", recipe.Stretch, 0, 1, "0.00");
			int terr = Mathf.RoundToInt(SanctuaryTheme.Slider("Terraces", recipe.Terraces, 0, 6, "0"));
			if (rough != recipe.Roughness || ero != recipe.Erosion || sharp != recipe.Sharpness || stretch != recipe.Stretch || terr != recipe.Terraces)
			{
				recipe.Roughness = rough; recipe.Erosion = ero; recipe.Sharpness = sharp; recipe.Stretch = stretch; recipe.Terraces = terr;
				Changed();
			}
			SanctuaryTheme.Heading("Use");
			newMode = (StampMode)SanctuaryTheme.Segmented((int)newMode, new[] { "Raise", "Lower", "Level" });
			newSize = SanctuaryTheme.Slider("Size", newSize, 10, MaxSize, "0' m'");
			newHeight = SanctuaryTheme.Slider("Height", newHeight, 1, 400, "0' m'");
			GUILayout.Space(4);
			GUI.enabled = made != null && !madeDirty;
			if (GUILayout.Button("Try it on the map", GUILayout.Height(30)))
			{
				made.Mode = newMode; made.Size = newSize; made.Height = newHeight;
				Pick(made); tab = Tab.Stamps; StartPlacing();
			}
			GUILayout.BeginHorizontal();
			saveName = GUILayout.TextField(saveName);
			if (GUILayout.Button("Save to My stamps", GUILayout.Width(150)))
			{
				made.Mode = newMode; made.Size = newSize; made.Height = newHeight;
				var saved = SanctuaryStamps.Save(made, string.IsNullOrWhiteSpace(saveName) ? $"{recipe.Kind} {recipe.Seed}" : saveName);
				Pick(saved);
				saveName = "";
			}
			GUILayout.EndHorizontal();
			GUI.enabled = true;
		}

		void DefaultsFor(StampKind k)
		{
			switch (k)
			{
				case StampKind.Plateau: case StampKind.Mesa: case StampKind.Cliff: case StampKind.Ramp:
					newMode = StampMode.Level; newSize = 180; newHeight = 40; break;
				case StampKind.Mountain: case StampKind.Volcano: newMode = StampMode.Raise; newSize = 240; newHeight = 100; break;
				case StampKind.Dunes: case StampKind.Rocks: newMode = StampMode.Raise; newSize = 120; newHeight = 15; break;
				default: newMode = StampMode.Raise; newSize = 180; newHeight = 35; break;
			}
		}

		void Changed() { madeDirty = true; remakeAt = Time.unscaledTime + 0.2f; }

		void DrawArea()
		{
			GUILayout.Label("Drag a box on the map, pick how it should look, and the generator fills it with new ground. The edges blend into what's there.", SanctuaryTheme.Style("caption"));
			bool draw = GUILayout.Toggle(drawingArea, drawingArea ? "Drag a box on the map..." : hasArea ? "Draw a new box" : "Draw a box on the map", "Button", GUILayout.Height(30));
			if (draw != drawingArea) { StopTools(); drawingArea = draw; if (draw) TakeOverMouse(); }
			if (hasArea) GUILayout.Label($"Box: {req.Area.width:0} x {req.Area.height:0} m", SanctuaryTheme.Style("caption"));

			SanctuaryTheme.Heading("Look");
			var styles = (MapStyle[])Enum.GetValues(typeof(MapStyle));
			int si = SanctuaryTheme.Chips(Array.IndexOf(styles, req.Style), styles.Select(s => s.ToString()).ToArray(), Inner);
			if (si >= 0) req.Style = styles[si];
			var biomes = Biome.All.Select(b => b.Name).ToArray();
			int bi = SanctuaryTheme.Segmented(Math.Max(0, Array.IndexOf(biomes, req.Biome)), biomes);
			req.Biome = biomes[bi];
			req.Relief = SanctuaryTheme.Slider("Relief", req.Relief, 0.3f, 2f, "0.0x");
			GUILayout.BeginHorizontal();
			GUILayout.Label("Seed", GUILayout.Width(84));
			seedText = GUILayout.TextField(seedText);
			if (GUILayout.Button("New seed", GUILayout.Width(80))) seedText = rng.Next(1, 999999).ToString();
			GUILayout.EndHorizontal();

			SanctuaryTheme.Heading("Blend");
			req.Feather = SanctuaryTheme.Slider("Edge blend", req.Feather, 5, 200, "0' m'");
			GUILayout.BeginHorizontal();
			req.Heights = GUILayout.Toggle(req.Heights, "Ground");
			req.Textures = GUILayout.Toggle(req.Textures, "Textures");
			req.Props = GUILayout.Toggle(req.Props, "Props");
			GUILayout.EndHorizontal();
			req.MatchEdge = GUILayout.Toggle(req.MatchEdge, "Raise or lower the new ground to meet the old at the edge");
			GUILayout.Space(6);

			GUI.enabled = hasArea && !SanctuaryAreaRegen.Busy && long.TryParse(seedText, out _);
			if (GUILayout.Button(SanctuaryAreaRegen.Busy ? "Generating..." : "Generate", GUILayout.Height(32))) Regenerate(false);
			GUI.enabled = hasArea && !SanctuaryAreaRegen.Busy && SanctuaryAreaRegen.Last != null;
			if (GUILayout.Button("Try another seed (replaces the last one)")) Regenerate(true);
			GUI.enabled = true;
			if (!string.IsNullOrEmpty(SanctuaryAreaRegen.Status)) GUILayout.Label(SanctuaryAreaRegen.Status, SanctuaryTheme.Style("caption"));
			GUILayout.Label("Textures blend only for layers that use the same textures as the chosen biome. Ctrl+Z undoes the whole area.", SanctuaryTheme.Style("caption"));
		}

		void Regenerate(bool reroll)
		{
			if (reroll)
			{
				// replace the last area if nothing has been done since
				if (Undo.Current != null && Undo.Current.Stage == SanctuaryAreaRegen.HistoryAfterLast && Undo.Current.History.Count == SanctuaryAreaRegen.HistoryAfterLast && SanctuaryAreaRegen.HistoryAfterLast > 0)
					Undo.Current.DoUndo();
				seedText = rng.Next(1, 999999).ToString();
			}
			req.Seed = long.Parse(seedText);
			SanctuaryAreaRegen.Start(req);
		}

		// ---- map input -----------------------------------------------------

		void StartPlacing()
		{
			capturing = drawingArea = false;
			placing = stamp != null;
			if (placing) TakeOverMouse();
		}

		/// The editor's own brushes act on every click over the map, so the
		/// sculpt tools move it to the Map tab; picking another tab turns
		/// them off (as the Props tools do).
		void TakeOverMouse()
		{
			var edit = MapLuaParser.Current?.EditMenu;
			if (edit == null) return;
			if (edit.GetCategoryId() != 0) edit.ButtonFunction("Map");
			toolCategory = edit.GetCategoryId();
		}

		public static bool ToolActive => current != null && current.open && (current.placing || current.capturing || current.drawingArea || current.ShapeToolActive);

		void Awake() => SanctuaryPointer.Register(g => SanctuaryMapLoader.IsActive && open && window.Contains(g));

		void Update()
		{
			if (open) SanctuaryAreaRegen.Poll();
			if (open && madeDirty && tab == Tab.NewStamp && Time.unscaledTime >= remakeAt) RemakeStamp();

			var edit = MapLuaParser.Current?.EditMenu;
			if (edit == null || !SanctuaryMapLoader.IsActive || !open) { if (!open) { SanctuarySculpt.ClearPreview(); HideRings(); } return; }
			if (ToolActive && toolCategory >= 0 && edit.GetCategoryId() != toolCategory) { StopTools(); toolCategory = -1; }

			var mouse = Input.mousePosition;
			var gui = new Vector2(mouse.x, Screen.height - mouse.y);
			bool inside = window.Contains(gui);
			if (inside) { edit.MauseOnGameplay = false; overUi = true; }
			else if (overUi) { overUi = false; edit.MauseOnGameplay = SanctuaryPointer.OverMap(); }

			if (tab == Tab.Area) { UpdateArea(edit, inside); return; }
			if (tab == Tab.Splines) { UpdateSplines(edit, inside); return; }
			if (tab == Tab.Paint) { if (paintBox) UpdateArea(edit, inside); else { SanctuarySculpt.ClearPreview(); HideRings(); } return; }
			if (tab == Tab.Erosion) { UpdateErosion(edit, inside); return; }
			if (!placing && !capturing) { SanctuarySculpt.ClearPreview(); if (!hasArea) HideRings(); return; }

			if (!CameraControler.IsInputFieldFocused())
			{
				if (Input.GetKeyDown(KeyCode.LeftBracket)) size = Mathf.Max(10, size / 1.2f);
				if (Input.GetKeyDown(KeyCode.RightBracket)) size = Mathf.Min(MaxSize, size * 1.2f);
				if (Input.GetKeyDown(KeyCode.Comma)) rotation = (rotation + 345) % 360;
				if (Input.GetKeyDown(KeyCode.Period)) rotation = (rotation + 15) % 360;
				if (Input.GetKeyDown(KeyCode.Escape)) { StopTools(); return; }
			}

			bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
			bool onMap = edit.MauseOnGameplay && !inside;
			Vector2 at = default;
			bool hit = onMap && SanctuarySculpt.MouseOnMap(out at);
			var images = SanctuarySculpt.Images();
			if (!hit) { SanctuarySculpt.ClearPreview(); HideRings(); return; }
			ShowRings(images, at);

			if (capturing)
			{
				SanctuarySculpt.ClearPreview();
				if (Input.GetMouseButtonDown(0))
				{
					captured = SanctuaryStamps.Capture(at, size, rotation);
					captureName = $"{SanctuaryMapLoader.Folder.FolderName.Replace('_', ' ')} {at.x:0}-{at.y:0}";
					capturing = false;
				}
				return;
			}

			var p = Placement(at);
			// no preview while Ctrl is down (undo, save and the like read the heights)
			if (!livePreview || ctrl || Input.GetMouseButton(1) || Input.GetMouseButton(2)) SanctuarySculpt.ClearPreview();
			else
			{
				float key = p.Diameter * 7.1f + p.RotationDeg * 3.3f + p.Height * 1.7f + (int)p.Mode * 1000 + p.Soft * 13f + (p.Stamp?.GetHashCode() ?? 0) * 0.001f;
				if (!SanctuarySculpt.Previewing || (at - previewAt).sqrMagnitude > 0.25f * SanctuarySculpt.Cell * SanctuarySculpt.Cell || key != previewKey)
				{
					SanctuarySculpt.BeginPreview(SanctuaryStamps.Bounds(p, images));
					SanctuaryStamps.Apply(p, images);
					SanctuarySculpt.ShowPreview();
					previewAt = at; previewKey = key;
				}
			}

			if (Input.GetMouseButtonDown(0) && !ctrl)
			{
				SanctuarySculpt.RegisterUndo(false);
				var changed = SanctuaryStamps.Apply(p, images);
				SanctuarySculpt.FinishHeights(changed);
				if (randomTurn) rotation = rng.Next(0, 360);
			}
		}

		SanctuaryStamps.Placement Placement(Vector2 at)
		{
			var m = mode;
			if (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt))
				m = m == StampMode.Raise ? StampMode.Lower : m == StampMode.Lower ? StampMode.Raise : m;
			return new SanctuaryStamps.Placement { Stamp = stamp, At = at, Diameter = size, RotationDeg = rotation, Height = height, Mode = m, Soft = soft };
		}

		void UpdateArea(EditMap.Editing edit, bool inside)
		{
			SanctuarySculpt.ClearPreview();
			var images = SanctuarySculpt.Images();
			if (drawingArea)
			{
				bool onMap = edit.MauseOnGameplay && !inside;
				if (onMap && SanctuarySculpt.MouseOnMap(out var at))
				{
					if (Input.GetMouseButtonDown(0)) { areaStart = areaEnd = at; hasArea = true; }
					else if (Input.GetMouseButton(0) && hasArea) areaEnd = at;
					if (Input.GetMouseButtonUp(0) && hasArea) drawingArea = false;
				}
				if (hasArea)
				{
					var min = Vector2.Min(areaStart, areaEnd); var max = Vector2.Max(areaStart, areaEnd);
					min = Vector2.Max(min, Vector2.zero); max = Vector2.Min(max, Vector2.one * SanctuaryMapLoader.Size);
					req.Area = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
					if (!Input.GetMouseButton(0) && (req.Area.width < 20 || req.Area.height < 20)) hasArea = false;
				}
			}
			if (hasArea) ShowArea(images, req.Area);
			else HideRings();
		}

		// ---- outlines ------------------------------------------------------

		SanctuaryOutline Ring(int i)
		{
			while (rings.Count <= i) rings.Add(new SanctuaryOutline("sculpt " + rings.Count, rings.Count == 0 ? new Color(1f, 0.75f, 0.25f, 0.95f) : new Color(1f, 0.75f, 0.25f, 0.45f)));
			return rings[i];
		}

		void ShowRings(List<SanctuarySculpt.Image> images, Vector2 at)
		{
			for (int i = 0; i < images.Count; i++)
			{
				var c = SanctuarySculpt.ToImage(images[i], at);
				Ring(i).Circle(c.x, c.y, size / 2f);
			}
			for (int i = images.Count; i < rings.Count; i++) rings[i].Hide();
		}

		void ShowArea(List<SanctuarySculpt.Image> images, Rect a)
		{
			var corners = new[] { a.min, new Vector2(a.xMax, a.yMin), a.max, new Vector2(a.xMin, a.yMax) };
			for (int i = 0; i < images.Count; i++)
				Ring(i).Polygon(corners.Select(c => SanctuarySculpt.ToImage(images[i], c)).ToArray());
			for (int i = images.Count; i < rings.Count; i++) rings[i].Hide();
		}

		void HideRings() { foreach (var r in rings) r.Hide(); }

		void RemakeStamp()
		{
			madeDirty = false;
			made?.DropThumb();
			made = SanctuaryStamps.FromRecipe(recipe, newMode, newSize, newHeight);
		}

		void OnDisable() { SanctuarySculpt.ClearPreview(); HideRings(); }
	}
}
