// The editor's frame, built at runtime around the original editor's panels:
//   top bar     menus at the left, the open map's name in the middle, the
//               view toggles (SanctuaryToolbar) at the right
//   rail        one icon per tool: Map, Terrain, Textures, Markers, then
//               Props and Generate (the IMGUI windows)
//   inspector   the active tool's panel under a title, docked by the rail
//   status bar  cursor position, map size, history, saved or not, version
// The old tab buttons stay in the scene, hidden; the rail calls the same
// Editing.ButtonFunction they did.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using T = Sanctuary.SanctuaryTheme;

namespace Sanctuary
{
	public class SanctuaryShell : MonoBehaviour
	{
		/// Marks UI this file built, which SanctuaryRestyle leaves alone.
		public class Own : MonoBehaviour { }

		static SanctuaryShell current;
		EditMap.Editing editing;
		Text title, inspectorTitle, status, history, saved, version;
		Image savedDot;
		GameObject cursorHolder;
		bool propsArgDone;
		readonly List<(RailButton b, Func<bool> on)> rail = new List<(RailButton, Func<bool>)>();

		static int savedHistory;

		/// The undo history length when the map was last loaded or saved.
		public static void MarkSaved() { savedHistory = Undo.Current != null ? Undo.Current.History.Count : 0; SanctuaryNewMapDialog.AuthorDirty = false; }

		public static bool Dirty => SanctuaryMapLoader.IsActive && (Undo.Current != null && Undo.Current.History.Count != savedHistory
			|| SanctuaryProps.Dirty || SanctuaryTerrainLook.TintDirty || SanctuaryNewMapDialog.AuthorDirty);

		public static void Ensure()
		{
			if (current != null || !SanctuaryRestyle.Enabled) return;
			var editing = FindAnyObjectByType<EditMap.Editing>(FindObjectsInactive.Include);
			var menu = AppMenu.instance;
			if (editing == null || menu == null) return;
			// on the core canvas, which stays on while the editing screen is hidden
			current = editing.transform.parent.gameObject.AddComponent<SanctuaryShell>();
			current.editing = editing;
			try { current.Build(menu); }
			catch (Exception e) { Debug.LogException(e); }
		}

		// ---- building ---------------------------------------------------------

		static RectTransform Rect(string name, Transform parent)
		{
			var go = new GameObject(name, typeof(RectTransform));
			go.transform.SetParent(parent, false);
			return (RectTransform)go.transform;
		}

		static void Stretch(RectTransform r, float l, float b, float rgt, float top)
		{
			r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
			r.offsetMin = new Vector2(l, b); r.offsetMax = new Vector2(-rgt, -top);
		}

		static Image Fill(RectTransform r, Color c, Sprite sprite = null)
		{
			var im = r.gameObject.AddComponent<Image>();
			im.sprite = sprite; im.type = sprite != null ? Image.Type.Sliced : Image.Type.Simple; im.color = c;
			return im;
		}

		static Text Label(Transform parent, string name, string text, Font font, int size, Color color, TextAnchor anchor)
		{
			var r = Rect(name, parent);
			var t = r.gameObject.AddComponent<Text>();
			t.font = font; t.fontSize = size; t.color = color; t.alignment = anchor; t.text = text;
			t.horizontalOverflow = HorizontalWrapMode.Overflow; t.verticalOverflow = VerticalWrapMode.Overflow;
			t.raycastTarget = false;
			return t;
		}

		static void Line(Transform parent, bool vertical, bool atEnd)
		{
			var r = Rect("Hairline", parent);
			r.anchorMin = vertical ? new Vector2(atEnd ? 1 : 0, 0) : new Vector2(0, atEnd ? 0 : 1);
			r.anchorMax = vertical ? new Vector2(atEnd ? 1 : 0, 1) : new Vector2(1, atEnd ? 0 : 1);
			r.pivot = new Vector2(atEnd ? 1 : 0, atEnd ? 0 : 1);
			r.sizeDelta = vertical ? new Vector2(1, 0) : new Vector2(0, 1);
			r.anchoredPosition = Vector2.zero;
			Fill(r, T.Border).raycastTarget = false;
		}

		void Build(AppMenu menu)
		{
			// ---- top bar
			var bar = (RectTransform)menu.transform;
			bar.sizeDelta = new Vector2(bar.sizeDelta.x, T.TopBar);
			var popupRoot = bar.Find("Popup");
			if (popupRoot != null)
				foreach (RectTransform p in popupRoot)
					p.anchoredPosition = new Vector2(p.anchoredPosition.x, -T.TopBar + 2);
			var bg = bar.Find("BG");
			if (bg != null)
			{
				var list = bg.Find("List") as RectTransform;
				if (list != null) list.anchoredPosition = new Vector2(8, 0);
			}
			var topOwn = Rect("SanctuaryTopBar", bar);
			topOwn.gameObject.AddComponent<Own>();
			Stretch(topOwn, 0, 0, 0, 0);
			Line(topOwn, false, true);
			title = Label(topOwn, "MapTitle", "", T.Medium, 13, T.Text, TextAnchor.MiddleCenter);
			Stretch(title.rectTransform, 0, 0, 0, 0);

			// ---- status bar: a strip across the bottom of the editing screen
			var core = editing.transform.parent; // the UiCore canvas
			var sb = Rect("SanctuaryStatusBar", core);
			sb.gameObject.AddComponent<Own>();
			sb.anchorMin = Vector2.zero; sb.anchorMax = new Vector2(1, 0); sb.pivot = new Vector2(0.5f, 0);
			sb.sizeDelta = new Vector2(0, T.StatusBar); sb.anchoredPosition = Vector2.zero;
			Fill(sb, T.Panel);
			Line(sb, false, false);
			// the camera's cursor readout moves down here
			var info = bar.Find("Info") as RectTransform;
			var cursorText = info != null ? info.GetComponentInChildren<Text>(true) : null;
			if (cursorText != null)
			{
				var holder = Rect("Cursor", sb);
				cursorHolder = holder.gameObject;
				holder.anchorMin = new Vector2(0, 0); holder.anchorMax = new Vector2(0, 1); holder.pivot = new Vector2(0, 0.5f);
				holder.sizeDelta = new Vector2(330, 0); holder.anchoredPosition = new Vector2(12, 0);
				cursorText.transform.SetParent(holder, false);
				var ct = cursorText.rectTransform; Stretch(ct, 0, 0, 0, 0);
				cursorText.font = T.Mono; cursorText.fontSize = 12; cursorText.color = T.Text2; cursorText.alignment = TextAnchor.MiddleLeft;
				foreach (var fx in cursorText.GetComponents<Shadow>()) fx.enabled = false;
				info.gameObject.SetActive(false);
			}
			status = Label(sb, "Map", "", T.Regular, 12, T.Text3, TextAnchor.MiddleLeft);
			status.rectTransform.anchorMin = new Vector2(0, 0); status.rectTransform.anchorMax = new Vector2(0, 1);
			status.rectTransform.pivot = new Vector2(0, 0.5f); status.rectTransform.anchoredPosition = new Vector2(352, 0); status.rectTransform.sizeDelta = new Vector2(400, 0);
			version = Label(sb, "Version", "Unofficial · Sanctuary Map Editor " + EditorVersion.Current, T.Regular, 11, T.Text3, TextAnchor.MiddleRight);
			RightOf(version.rectTransform, 12, 280);
			saved = Label(sb, "Saved", "", T.Medium, 12, T.Text2, TextAnchor.MiddleRight);
			RightOf(saved.rectTransform, 290, 90);
			var dot = Rect("Dot", sb);
			dot.anchorMin = dot.anchorMax = new Vector2(1, 0.5f); dot.pivot = new Vector2(1, 0.5f); dot.sizeDelta = new Vector2(8, 8);
			dot.anchoredPosition = new Vector2(-386, 0);
			savedDot = Fill(dot, T.Good, T.Circle); savedDot.type = Image.Type.Simple; savedDot.raycastTarget = false;
			history = Label(sb, "History", "", T.Regular, 12, T.Text3, TextAnchor.MiddleRight);
			RightOf(history.rectTransform, 410, 120);

			// ---- inspector: the original side panel, moved right of the rail, under a title
			var left = editing.transform.Find("MenuLeft") as RectTransform;
			if (left != null)
			{
				left.anchorMin = new Vector2(0, 0); left.anchorMax = new Vector2(0, 1); left.pivot = new Vector2(0, 0.5f);
				left.offsetMin = new Vector2(T.Rail, T.StatusBar); left.offsetMax = new Vector2(T.Rail + T.Inspector, -T.TopBar);
				var tabs = left.Find("SwitchButtons");
				if (tabs != null) tabs.gameObject.SetActive(false);
				foreach (RectTransform panel in left)
					if (panel.GetComponent("MapInfo") != null || panel.GetComponent("TerrainInfo") != null || panel.GetComponent("StratumInfo") != null || panel.GetComponent("MarkersInfo") != null)
					{
						panel.anchorMin = Vector2.zero; panel.anchorMax = Vector2.one; panel.pivot = new Vector2(0, 1);
						panel.offsetMin = new Vector2(8, 6); panel.offsetMax = new Vector2(-6, -50);
					}
				var head = Rect("SanctuaryInspectorHead", left);
				head.gameObject.AddComponent<Own>();
				head.anchorMin = new Vector2(0, 1); head.anchorMax = new Vector2(1, 1); head.pivot = new Vector2(0.5f, 1);
				head.sizeDelta = new Vector2(0, 46); head.anchoredPosition = Vector2.zero;
				inspectorTitle = Label(head, "Title", "", T.Medium, 15, T.Text, TextAnchor.MiddleLeft);
				Stretch(inspectorTitle.rectTransform, 16, 0, 16, 2);
				var hl = Rect("Hairline", head);
				hl.anchorMin = new Vector2(0, 0); hl.anchorMax = new Vector2(1, 0); hl.pivot = new Vector2(0.5f, 0);
				hl.offsetMin = new Vector2(12, 0); hl.offsetMax = new Vector2(-12, 1);
				Fill(hl, T.BorderSoft).raycastTarget = false;
			}

			// ---- rail
			var railRoot = Rect("SanctuaryRail", editing.transform);
			railRoot.gameObject.AddComponent<Own>();
			railRoot.anchorMin = new Vector2(0, 0); railRoot.anchorMax = new Vector2(0, 1); railRoot.pivot = new Vector2(0, 0.5f);
			railRoot.offsetMin = new Vector2(0, T.StatusBar); railRoot.offsetMax = new Vector2(T.Rail, -T.TopBar);
			Fill(railRoot, T.Hex(0x101215));
			Line(railRoot, true, true);
			float y = 8;
			RailButton Add(string label, T.Icon icon, Action click, Func<bool> on, string tip)
			{
				var b = RailButton.Make(railRoot, label, icon, click, tip);
				((RectTransform)b.transform).anchoredPosition = new Vector2(0, -y);
				y += 58;
				rail.Add((b, on));
				return b;
			}
			Add("Map", T.Icon.Info, () => editing.ButtonFunction("Map"), () => editing.GetCategoryId() == 0, "Map: name, description, playable area");
			Add("Terrain", T.Icon.Terrain, () => editing.ButtonFunction("Terrain"), () => editing.GetCategoryId() == 1, "Terrain: sculpt the heightmap, water");
			Add("Textures", T.Icon.Layers, () => editing.ButtonFunction("Textures"), () => editing.GetCategoryId() == 2, "Textures: the nine stratum layers");
			Add("Markers", T.Icon.Pin, () => editing.ButtonFunction("Markers"), () => editing.GetCategoryId() == 4, "Markers: spawns and alloy spots");
			var sep = Rect("Separator", railRoot);
			sep.anchorMin = sep.anchorMax = new Vector2(0.5f, 1); sep.pivot = new Vector2(0.5f, 1);
			sep.sizeDelta = new Vector2(32, 1); sep.anchoredPosition = new Vector2(0, -y - 2);
			Fill(sep, T.Border).raycastTarget = false;
			y += 10;
			Add("Props", T.Icon.Props, SanctuaryPropsPanel.Toggle, () => SanctuaryPropsPanel.IsOpen, "Props: trees and rocks");
			Add("Sculpt", T.Icon.Sculpt, SanctuarySculptPanel.Toggle, () => SanctuarySculptPanel.IsOpen, "Sculpt: terrain stamps, regenerate an area");
			Add("Generate", T.Icon.Spark, SanctuaryGeneratorPanel.Toggle, () => SanctuaryGeneratorPanel.IsOpen, "Generate a new map from a seed");

			// the start screen: a lighter title, the subtitle in the accent
			foreach (var t in FindObjectsByType<Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
				if (t.name == "SanctuaryTitle")
				{
					t.font = T.Medium; t.fontSize = 72; t.lineSpacing = 0.9f; t.supportRichText = true;
					t.text = "SANCTUARY\n<size=20><color=#F2A33A>M A P     E D I T O R</color></size>\n<size=13><color=#8A919B>UNOFFICIAL  ·  FAN-MADE</color></size>";
					foreach (var fx in t.GetComponents<Shadow>()) fx.enabled = false;
				}
			// the start screen: credits on one line each
			foreach (var t in FindObjectsByType<Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
				if (t.name.StartsWith("Credits") && t.transform.parent != null && t.transform.parent.name == "Credits")
				{
					var cr = (RectTransform)t.transform.parent;
					cr.sizeDelta = new Vector2(480, cr.sizeDelta.y);
					t.fontSize = 13; t.transform.parent.GetComponent<Text>().fontSize = 14;
				}
			// the start screen: say it's unofficial, under the credits
			foreach (var t in FindObjectsByType<Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
				if (t.text == "For Sanctuary: Shattered Sun")
				{
					t.supportRichText = true;
					t.text = "For Sanctuary: Shattered Sun\n<color=#F2A33A>" + EditorVersion.Disclaimer + "</color>";
					t.verticalOverflow = VerticalWrapMode.Overflow;
					t.horizontalOverflow = HorizontalWrapMode.Overflow;
					t.resizeTextForBestFit = false;
					// its rect runs under the status bar: lift it a line so both show
					t.rectTransform.anchoredPosition += new Vector2(0, 22);
				}
			SanctuaryRestyle.Now();
		}

		static void RightOf(RectTransform r, float fromRight, float width)
		{
			r.anchorMin = new Vector2(1, 0); r.anchorMax = new Vector2(1, 1); r.pivot = new Vector2(1, 0.5f);
			r.sizeDelta = new Vector2(width, 0); r.anchoredPosition = new Vector2(-fromRight, 0);
		}

		// ---- every frame -------------------------------------------------------

		static readonly string[] CategoryNames = { "Map", "Terrain", "Textures", "Lighting", "Markers", "Decals", "Props", "AI" };

		void Update()
		{
			bool active = SanctuaryMapLoader.IsActive;
			if (title != null)
				title.text = active ? $"{Pretty(SanctuaryMapLoader.Folder.FolderName)}  <color=#6B727C>·  {Playable} m</color>" : "";
			if (inspectorTitle != null)
			{
				int id = editing.GetCategoryId();
				inspectorTitle.text = id >= 0 && id < CategoryNames.Length ? CategoryNames[id] : "";
			}
			// -openprops: open the props window once a map is in (for screenshots)
			if (active && !propsArgDone)
			{
				if (Array.IndexOf(Environment.GetCommandLineArgs(), "-openprops") < 0) propsArgDone = true;
				else { SanctuaryPropsPanel.Toggle(); propsArgDone = SanctuaryPropsPanel.IsOpen; }
			}
			foreach (var (b, on) in rail) b.Selected = on();
			if (cursorHolder != null && cursorHolder.activeSelf != active) cursorHolder.SetActive(active);
			if (status != null) status.text = !active ? "No map open" : Playable == SanctuaryMapLoader.Size ? $"{Playable} m" : $"{Playable} m playable  ·  {SanctuaryMapLoader.Size} m terrain";
			if (history != null) history.text = active && Undo.Current != null ? $"History {Undo.Current.History.Count}" : "";
			if (saved != null)
			{
				bool dirty = Dirty;
				saved.text = !active ? "" : dirty ? "Unsaved" : "Saved";
				savedDot.gameObject.SetActive(active);
				savedDot.color = dirty ? T.Accent : T.Good;
			}
		}

		static string Pretty(string folder) => folder.Replace('_', ' ');

		/// The playable area's width (the terrain is often twice that).
		static int Playable
		{
			get
			{
				var a = SanctuaryMapLoader.Folder?.Map?.PlayableArea;
				return a != null && a.Width > 0 ? (int)Math.Round(a.Width) : SanctuaryMapLoader.Size;
			}
		}

		// ---- rail button ----------------------------------------------------------

		public class RailButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
		{
			Image bg, icon, marker;
			Text label;
			Action click;
			bool hover, selected;

			public bool Selected { set { if (selected != value) { selected = value; Paint(); } } }

			public static RailButton Make(RectTransform parent, string text, T.Icon ic, Action click, string tip)
			{
				var r = Rect(text, parent);
				r.anchorMin = r.anchorMax = new Vector2(0.5f, 1); r.pivot = new Vector2(0.5f, 1);
				r.sizeDelta = new Vector2(T.Rail - 12, 52);
				var b = r.gameObject.AddComponent<RailButton>();
				b.click = click;
				r.gameObject.AddComponent<Tooltip>().text = tip;
				b.bg = Fill(r, Color.clear, T.Solid(8));
				var m = Rect("Marker", r);
				m.anchorMin = new Vector2(0, 0.5f); m.anchorMax = new Vector2(0, 0.5f); m.pivot = new Vector2(0, 0.5f);
				m.sizeDelta = new Vector2(3, 22); m.anchoredPosition = new Vector2(-6, 0);
				b.marker = Fill(m, T.Accent, T.Solid(2)); b.marker.raycastTarget = false;
				var i = Rect("Icon", r);
				i.anchorMin = i.anchorMax = new Vector2(0.5f, 1); i.pivot = new Vector2(0.5f, 1);
				i.sizeDelta = new Vector2(22, 22); i.anchoredPosition = new Vector2(0, -8);
				b.icon = i.gameObject.AddComponent<Image>(); b.icon.sprite = T.IconSprite(ic); b.icon.raycastTarget = false;
				b.label = Label(r, "Label", text, T.Medium, 10, T.Text3, TextAnchor.LowerCenter);
				Stretch(b.label.rectTransform, 0, 6, 0, 0);
				b.Paint();
				return b;
			}

			void Paint()
			{
				bg.color = selected ? T.AccentDim : hover ? T.Raised : Color.clear;
				var fg = selected ? T.Accent : hover ? T.Text : T.Text2;
				icon.color = fg; label.color = selected ? T.Accent : hover ? T.Text : T.Text3;
				marker.enabled = selected;
			}

			public void OnPointerEnter(PointerEventData e) { hover = true; Paint(); }
			public void OnPointerExit(PointerEventData e) { hover = false; Paint(); }
			public void OnPointerClick(PointerEventData e) { if (e.button == PointerEventData.InputButton.Left) click?.Invoke(); }
		}
	}
}
