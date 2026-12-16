// The Props panel (IMGUI, built at runtime): show/hide props; paint a chosen
// prop type with a brush; place one prop a click; erase props under the
// brush; or select one prop to move (drag), turn, scale, drop to the ground
// or delete. Paint, Place and Erase follow the Symmetry menu, as the other
// brushes do. The prop list shows each type's thumbnail and size. A circle on the
// ground shows the brush, a ring the selected prop. Every edit is one undo
// step (Ctrl+Z / Ctrl+Y): a whole brush stroke, a whole drag, each button.
using System;
using System.Collections.Generic;
using System.Linq;
using Sanctuary.MapFormat;
using UndoHistory;
using UnityEngine;

namespace Sanctuary
{
	public class SanctuaryPropsPanel : MonoBehaviour
	{
		enum Mode { Off, Paint, Place, Erase, Select }

		static SanctuaryPropsPanel current;
		bool open;
		Mode mode = Mode.Off;
		float radius = 15f;
		int count = 5;
		bool eraseOnlyBrushType;
		// Place mode: heading and size of the next prop.
		bool randomHeading = true, randomSize = true;
		float heading, size = 1f;
		string sizeFor;
		string group, brushType;
		SortedDictionary<string, List<string>> catalog;
		Vector2 scroll;
		Rect window = new Rect(SanctuaryTheme.Rail + SanctuaryTheme.Inspector + 16, 50, 380, 700);
		readonly System.Random rng = new System.Random();
		float nextStroke;
		bool overUi;

		// The selected prop (Select mode) and the drag in progress.
		string selType;
		SanTransform selProp;
		bool dragging, dragUndoTaken;
		Vector2 dragOffset, dragStartMouse;

		SanctuaryOutline brushRing, selRing;

		// The opener sits in the middle of the menu bar, clear of the menus'
		// drop-downs (IMGUI draws over them and would take their clicks).
		static Rect Opener => new Rect(Screen.width / 2f - 75, 3, 150, 22);

		public static void Ensure()
		{
			if (current == null) current = new GameObject("SanctuaryPropsPanel").AddComponent<SanctuaryPropsPanel>();
		}

		public static bool IsOpen => current != null && current.open;

		/// Opens or closes the window (the rail's Props button).
		public static void Toggle()
		{
			if (current == null || !SanctuaryMapLoader.IsActive) return;
			current.SetOpen(!current.open);
		}

		void SetOpen(bool on)
		{
			open = on;
			if (open && catalog == null)
			{
				catalog = SanctuaryProps.Catalog();
				group = catalog.Keys.FirstOrDefault();
			}
			if (!open) { mode = Mode.Off; Deselect(); }
		}

		public static void Close()
		{
			if (current != null) { current.open = false; current.mode = Mode.Off; current.Deselect(); }
		}

		void OnGUI()
		{
			if (!SanctuaryMapLoader.IsActive) return;
			GUI.skin = SanctuaryTheme.Skin;
			if (!SanctuaryRestyle.Enabled && GUI.Button(Opener, $"Props ({SanctuaryProps.Count:n0})" + (SanctuaryProps.Dirty ? " *" : "")))
				SetOpen(!open);
			if (!open) return;
			window.x = Mathf.Clamp(window.x, 0, Screen.width - window.width);
			window.y = Mathf.Clamp(window.y, SanctuaryTheme.TopBar, Screen.height - 60);
			SanctuaryTheme.WindowShadow(window);
			window = GUI.Window(0x5A9D, window, Draw, $"Props  <color=#6B727C>{SanctuaryProps.Count:n0}{(SanctuaryProps.Dirty ? " · unsaved" : "")}</color>");
		}

		void Draw(int id)
		{
			if (SanctuaryTheme.CloseButton(window)) { SetOpen(false); return; }
			SanctuaryProps.Visible = GUILayout.Toggle(SanctuaryProps.Visible, "Show props on the map");
			GUILayout.Space(4);
			var modes = (Mode[])Enum.GetValues(typeof(Mode));
			int mi = SanctuaryTheme.Segmented(Array.IndexOf(modes, mode), modes.Select(m => m.ToString()).ToArray());
			if (modes[mi] != mode)
			{
				mode = modes[mi];
				if (mode != Mode.Select) Deselect();
				if (mode != Mode.Off) TakeOverMouse();
			}

			if (mode == Mode.Select) { SanctuaryTheme.Divider(); DrawSelected(); GUI.DragWindow(); return; }

			bool hasInfo = brushType != null && SanctuaryProps.Info(brushType, out smin, out smax, out sheight, out sradius);
			if (mode == Mode.Place)
			{
				SanctuaryTheme.Heading("Place");
				randomHeading = GUILayout.Toggle(randomHeading, "Random heading");
				if (!randomHeading) heading = Mathf.Round(SanctuaryTheme.Slider("Heading", heading, 0f, 359f, "0'°'"));
				if (hasInfo && sizeFor != brushType) { sizeFor = brushType; size = (smin + smax) / 2f; }
				randomSize = GUILayout.Toggle(randomSize, hasInfo ? $"Random size ({smin:0.##}–{smax:0.##}, the prop's own range)" : "Random size (the prop's own range)");
				if (!randomSize) size = SanctuaryTheme.Slider("Size", size, 0.1f, Mathf.Max(4f, smax * 2f), "0.00");
			}
			else
			{
				SanctuaryTheme.Heading("Brush");
				radius = SanctuaryTheme.Slider("Radius", radius, 1f, 150f, "0' m'");
				if (mode != Mode.Erase) count = Mathf.RoundToInt(SanctuaryTheme.Slider("Per stroke", count, 1f, 40f, "0"));
				else eraseOnlyBrushType = GUILayout.Toggle(eraseOnlyBrushType, "Erase only the type picked below");
				GUILayout.Label("[ and ] change the radius.", SanctuaryTheme.Style("caption"));
			}
			GUILayout.Label(SymmetryCaption(), SanctuaryTheme.Style("caption"));

			SanctuaryTheme.Heading("Prop");
			var groups = catalog.Keys.ToArray();
			int gi = SanctuaryTheme.Chips(Array.IndexOf(groups, group), groups.Select(k => k.Replace('_', ' ')).ToArray(), window.width - 40);
			if (gi >= 0 && gi < groups.Length) group = groups[gi];
			GUILayout.Space(4);
			if (group != null && catalog.TryGetValue(group, out var list)) DrawGrid(list);
			SanctuaryTheme.Divider(4);
			if (brushType == null) GUILayout.Label("Pick a prop.", SanctuaryTheme.Style("caption"));
			else
			{
				string name = System.IO.Path.GetFileNameWithoutExtension(brushType);
				float mid = (smin + smax) / 2f;
				GUILayout.Label(hasInfo && sheight > 0
					? $"{name}: about {sheight * mid:0.#} m tall, {sradius * 2f * mid:0.#} m across"
					: name, SanctuaryTheme.Style("caption"));
			}
			GUILayout.Label(mode == Mode.Place ? "Click on the map to place one." : "Click or drag on the map.", SanctuaryTheme.Style("caption"));
			GUI.DragWindow();
		}

		float smin, smax, sheight, sradius;
		const float GridHeight = 300f;

		/// The props of one group as thumbnails, three a row, name below.
		void DrawGrid(List<string> list)
		{
			const int cols = 3;
			float cell = (window.width - 44) / cols;
			float rowH = cell + 16;
			scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(GridHeight));
			bool repaint = Event.current.type == EventType.Repaint;
			var caption = new GUIStyle(SanctuaryTheme.Style("caption")) { alignment = TextAnchor.MiddleCenter, fontSize = 10, wordWrap = false, clipping = TextClipping.Clip };
			for (int row = 0; row * cols < list.Count; row++)
			{
				var r = GUILayoutUtility.GetRect(cols * cell, rowH, GUILayout.ExpandWidth(false));
				for (int j = 0; j < cols; j++)
				{
					int i = row * cols + j;
					if (i >= list.Count) break;
					string bp = list[i];
					string name = System.IO.Path.GetFileNameWithoutExtension(bp);
					var c = new Rect(r.x + j * cell, r.y, cell - 4, rowH - 2);
					var img = new Rect(c.x + 3, c.y + 3, c.width - 6, c.width - 6);
					bool on = bp == brushType;
					if (repaint)
					{
						bool hover = c.Contains(Event.current.mousePosition);
						SanctuaryTheme.Fill(c, on ? SanctuaryTheme.AccentDim : hover ? SanctuaryTheme.Hover : SanctuaryTheme.Raised, 6);
						if (on) SanctuaryTheme.Fill(new Rect(c.x, c.yMax - 2, c.width, 2), SanctuaryTheme.Accent);
						bool visible = c.yMax >= scroll.y && c.y <= scroll.y + GridHeight;
						var tex = visible ? SanctuaryPropPreview.Get(bp) : null;
						caption.normal.textColor = SanctuaryTheme.Ink(SanctuaryTheme.Text3);
						if (tex != null) GUI.DrawTexture(img, tex, ScaleMode.ScaleToFit, false);
						else GUI.Label(img, SanctuaryPropPreview.Failed(bp) ? "no model" : "…", caption);
						caption.normal.textColor = SanctuaryTheme.Ink(on ? SanctuaryTheme.Accent : SanctuaryTheme.Text2);
						GUI.Label(new Rect(c.x, c.yMax - 16, c.width, 14), name, caption);
					}
					if (GUI.Button(c, new GUIContent("", name), GUIStyle.none)) brushType = bp;
				}
			}
			GUILayout.EndScrollView();
		}

		static string SymmetryCaption()
		{
			int n = SanctuarySculpt.Images().Count;
			return n <= 1 ? "No symmetry (Symmetry menu): one copy." : $"Follows the Symmetry menu: {n} copies of each.";
		}

		void PlaceOne(Vector2 at)
		{
			if (!SanctuaryProps.Info(brushType, out float min, out float max, out _, out _)) return;
			double yaw = randomHeading ? rng.NextDouble() * 360 : heading;
			double s = randomSize ? min + rng.NextDouble() * (max - min) : size;
			HistorySanctuaryState.Register(SanctuaryProps.Snapshot);
			SanctuaryProps.Place(brushType, at.x, at.y, yaw, s, true);
		}

		/// The ring under the cursor in Place mode: the prop's footprint.
		float PlaceRingRadius()
		{
			if (brushType == null || !SanctuaryProps.Info(brushType, out float min, out float max, out _, out float r) || r <= 0) return 2f;
			return Mathf.Max(1f, r * (randomSize ? (min + max) / 2f : size));
		}

		void DrawSelected()
		{
			if (selProp != null && !SanctuaryProps.Contains(selType, selProp)) Deselect(); // undone or erased
			if (selProp == null)
			{
				GUILayout.Label("Click a prop to select it.");
				return;
			}
			var p = selProp;
			GUILayout.Label(System.IO.Path.GetFileNameWithoutExtension(selType));
			GUILayout.Label($"Position  x {p.Position.X:0.0}  z {p.Position.Z:0.0}  height {p.Position.Y:0.0} m");
			GUILayout.Label($"Heading {Heading(p):0}°   scale {p.Scale.Y:0.00}");
			GUILayout.BeginHorizontal();
			if (GUILayout.Button("Turn -15°")) Edit(t => Turn(t, -15));
			if (GUILayout.Button("Turn +15°")) Edit(t => Turn(t, 15));
			if (GUILayout.Button("Turn 90°")) Edit(t => Turn(t, 90));
			GUILayout.EndHorizontal();
			GUILayout.BeginHorizontal();
			if (GUILayout.Button("Smaller")) Edit(t => Scaled(t, 1 / 1.1));
			if (GUILayout.Button("Bigger")) Edit(t => Scaled(t, 1.1));
			GUILayout.EndHorizontal();
			GUILayout.BeginHorizontal();
			if (GUILayout.Button("Drop to ground")) Edit(t => Moved(t, t.Position.X, t.Position.Z));
			if (GUILayout.Button("Delete")) DeleteSelected();
			GUILayout.EndHorizontal();
			GUILayout.Label("Drag to move. Delete removes.");
		}

		/// True while Paint, Erase or Select is on: the editor's own map tools
		/// (area drawing and the like) leave the mouse alone.
		public static bool ToolActive => current != null && current.open && current.mode != Mode.Off;

		int toolCategory = -1;

		/// The terrain and texture brushes act on every click over the map, so
		/// a props tool moves the editor to the Map tab (which has none);
		/// picking Terrain, Textures or Markers afterwards turns it off again.
		void TakeOverMouse()
		{
			var edit = MapLuaParser.Current?.EditMenu;
			if (edit == null) return;
			if (edit.GetCategoryId() != 0) edit.ButtonFunction("Map");
			toolCategory = edit.GetCategoryId();
		}

		void Awake() => SanctuaryPointer.Register(g => SanctuaryMapLoader.IsActive && ((open && window.Contains(g)) || (!SanctuaryRestyle.Enabled && Opener.Contains(g))));

		void Update()
		{
			var edit = MapLuaParser.Current?.EditMenu;
			if (edit == null || !SanctuaryMapLoader.IsActive) { HideRings(); return; }
			if (open && mode != Mode.Off && toolCategory >= 0 && edit.GetCategoryId() != toolCategory)
			{
				mode = Mode.Off; Deselect(); toolCategory = -1;
			}
			if (brushRing == null)
			{
				brushRing = new SanctuaryOutline("props brush", new Color(1f, 0.85f, 0.3f, 0.9f));
				selRing = new SanctuaryOutline("selected prop", new Color(0.3f, 0.9f, 1f, 1f));
			}

			// IMGUI windows are invisible to the editor's pointer events.
			var mouse = Input.mousePosition;
			var gui = new Vector2(mouse.x, Screen.height - mouse.y);
			bool inside = (open && window.Contains(gui)) || (!SanctuaryRestyle.Enabled && Opener.Contains(gui));
			if (inside) { edit.MauseOnGameplay = false; overUi = true; }
			else if (overUi)
			{
				overUi = false;
				edit.MauseOnGameplay = SanctuaryPointer.OverMap();
			}

			if (selProp != null && SanctuaryProps.Contains(selType, selProp)) selRing.Circle((float)selProp.Position.X, (float)selProp.Position.Z, Mathf.Max(2f, (float)selProp.Scale.Y * 2f));
			else selRing.Hide();

			if (!open || mode == Mode.Off) { brushRing.Hide(); dragging = false; return; }

			if (!CameraControler.IsInputFieldFocused())
			{
				if (Input.GetKeyDown(KeyCode.LeftBracket)) radius = Mathf.Max(1f, radius / 1.25f);
				if (Input.GetKeyDown(KeyCode.RightBracket)) radius = Mathf.Min(150f, radius * 1.25f);
				if (mode == Mode.Select && selProp != null && Input.GetKeyDown(KeyCode.Delete)) DeleteSelected();
			}

			bool onMap = edit.MauseOnGameplay && !inside;
			Vector2 at = default;
			bool hit = onMap && MouseOnMap(out at);
			if (hit && mode == Mode.Place) brushRing.Circle(at.x, at.y, PlaceRingRadius());
			else if (hit && mode != Mode.Select) brushRing.Circle(at.x, at.y, radius);
			else brushRing.Hide();

			if (mode == Mode.Select) { UpdateSelect(hit, at); return; }
			if (mode == Mode.Place)
			{
				if (hit && Input.GetMouseButtonDown(0) && brushType != null) PlaceOne(at);
				return;
			}

			if (!hit || !Input.GetMouseButton(0)) return;
			if (Input.GetMouseButtonDown(0))
			{
				HistorySanctuaryState.Register(SanctuaryProps.Snapshot);
				nextStroke = 0;
			}
			if (Time.unscaledTime < nextStroke) return;
			nextStroke = Time.unscaledTime + 0.12f;
			if (mode == Mode.Paint && brushType != null) SanctuaryProps.Paint(brushType, at.x, at.y, radius, count, rng, true);
			else if (mode == Mode.Erase) SanctuaryProps.Erase(at.x, at.y, radius, eraseOnlyBrushType ? brushType : null, true);
		}

		void UpdateSelect(bool hit, Vector2 at)
		{
			if (hit && Input.GetMouseButtonDown(0))
			{
				// Pick within a few metres, more when zoomed out.
				float reach = Mathf.Clamp(Camera.main.transform.position.y * 10f * 0.02f, 3f, 25f);
				if (SanctuaryProps.Pick(at.x, at.y, reach, out var type, out var prop))
				{
					selType = type; selProp = prop;
					dragging = true; dragUndoTaken = false;
					dragOffset = new Vector2((float)prop.Position.X - at.x, (float)prop.Position.Z - at.y);
					dragStartMouse = Input.mousePosition;
				}
				else Deselect();
			}
			if (!Input.GetMouseButton(0)) { dragging = false; return; }
			if (!dragging || !hit || selProp == null) return;
			// A click without a drag only selects.
			if (!dragUndoTaken && Vector2.Distance(dragStartMouse, Input.mousePosition) < 4f) return;
			if (!dragUndoTaken) { HistorySanctuaryState.Register(SanctuaryProps.Snapshot); dragUndoTaken = true; }
			var moved = Moved(selProp, at.x + dragOffset.x, at.y + dragOffset.y);
			if (SanctuaryProps.Replace(selType, selProp, moved)) selProp = moved;
		}

		void Edit(Func<SanTransform, SanTransform> change)
		{
			if (selProp == null) return;
			HistorySanctuaryState.Register(SanctuaryProps.Snapshot);
			var next = change(selProp);
			if (SanctuaryProps.Replace(selType, selProp, next)) selProp = next;
		}

		void DeleteSelected()
		{
			if (selProp == null) return;
			HistorySanctuaryState.Register(SanctuaryProps.Snapshot);
			SanctuaryProps.Remove(selType, selProp);
			Deselect();
		}

		void Deselect() { selProp = null; selType = null; dragging = false; selRing?.Hide(); }

		void HideRings() { brushRing?.Hide(); selRing?.Hide(); }

		internal static bool MouseOnMap(out Vector2 at)
		{
			at = default;
			var cam = Camera.main;
			var col = MapScene.Current.Teren.GetComponent<TerrainCollider>();
			if (cam == null || col == null) return false;
			if (!col.Raycast(cam.ScreenPointToRay(Input.mousePosition), out var hit, 100000f)) return false;
			at = new Vector2(hit.point.x * 10f, hit.point.z * 10f + SanctuaryMapLoader.Size);
			return true;
		}

		// Props are replaced, never changed in place (undo keeps old lists).
		static SanTransform Copy(SanTransform t) => new SanTransform { Position = t.Position, Rotation = t.Rotation, Scale = t.Scale };

		internal static SanTransform Moved(SanTransform t, double x, double z)
		{
			double size = SanctuaryMapLoader.Size;
			x = Math.Max(0, Math.Min(size, x)); z = Math.Max(0, Math.Min(size, z));
			var c = Copy(t);
			c.Position = new SanVec3(Math.Round(x, 3), Math.Round(SanctuaryProps.GroundAt(x, z), 3), Math.Round(z, 3));
			return c;
		}

		internal static SanTransform Turn(SanTransform t, float degrees)
		{
			var q = Quaternion.AngleAxis(degrees, Vector3.up) * ToUnity(t.Rotation);
			var c = Copy(t);
			c.Rotation = new SanQuat(Math.Round(q.x, 7), Math.Round(q.y, 7), Math.Round(q.z, 7), Math.Round(q.w, 7));
			return c;
		}

		internal static SanTransform Scaled(SanTransform t, double f)
		{
			var c = Copy(t);
			c.Scale = new SanVec3(Math.Round(t.Scale.X * f, 4), Math.Round(t.Scale.Y * f, 4), Math.Round(t.Scale.Z * f, 4));
			return c;
		}

		static Quaternion ToUnity(SanQuat r)
		{
			var q = new Quaternion((float)r.X, (float)r.Y, (float)r.Z, (float)r.W);
			return q.x == 0 && q.y == 0 && q.z == 0 && q.w == 0 ? Quaternion.identity : q.normalized;
		}

		internal static float Heading(SanTransform t)
		{
			float y = ToUnity(t.Rotation).eulerAngles.y;
			return y < 0 ? y + 360 : y;
		}
	}
}
