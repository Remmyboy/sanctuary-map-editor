// Sanctuary changes to the FA editor's uGUI windows (New map, the Map
// panel): rows the game has no use for are hidden, and an Author field is
// added. The windows come from the scene, so rows are found by their label.
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace Sanctuary
{
	public static class SanctuaryNewMapDialog
	{
		const string AuthorPref = "SanctuaryAuthor";

		/// The name last typed into an Author field; new and kept generated
		/// maps get it.
		public static string Author
		{
			get => PlayerPrefs.GetString(AuthorPref, "");
			set => PlayerPrefs.SetString(AuthorPref, value ?? "");
		}

		/// The author was edited since the last save.
		public static bool AuthorDirty;

		static UiTextFieldRef authorField;
		struct UiTextFieldRef { public Ozone.UI.UiTextField F; public EditMap.MapInfo Owner; }

		/// Adds an Author field under the Map panel's Description (once) and
		/// fills it from the open map.
		public static void AuthorField(EditMap.MapInfo info)
		{
			if (info == null || info.Name == null || info.Desc == null) return;
			if (authorField.F == null || authorField.Owner != info)
			{
				var go = Object.Instantiate(info.Name.gameObject, info.Name.transform.parent);
				go.name = "Author";
				go.transform.SetSiblingIndex(info.Desc.transform.GetSiblingIndex() + 1);
				var f = go.GetComponent<Ozone.UI.UiTextField>();
				f.OnEndEdit = new UnityEngine.Events.UnityEvent();
				f.OnValueChanged = new UnityEngine.Events.UnityEvent();
				f.OnBeginChange = new UnityEngine.Events.UnityEvent();
				// the Name field's label isn't wired to its Title; find it by text
				foreach (var t in go.GetComponentsInChildren<Text>(true))
					if (t.text.Trim() == "Name") t.text = "Author";
				if (f.Title != null) f.SetTitle("Author");
				f.OnEndEdit.AddListener(() =>
				{
					var folder = SanctuaryMapLoader.Folder;
					string v = f.InputFieldUi.text.Trim();
					if (folder == null || v == folder.Author) return;
					folder.Author = v;
					if (v.Length > 0) Author = v;
					AuthorDirty = true;
				});
				authorField = new UiTextFieldRef { F = f, Owner = info };
			}
			authorField.F.SetValue(SanctuaryMapLoader.Folder?.Author ?? "");
		}

		/// FA's water depth and abyss levels: a Sanctuary map only has a water level.
		public static void Tidy(EditMap.NewMap w)
		{
			if (w == null) return;
			if (w.Water != null)
			{
				w.ToggleWater(); // water level shown only with Water ticked
				if (!tidied) w.Water.onValueChanged.AddListener(_ => HideDepths(w)); // after the scene's own ToggleWater
			}
			tidied = true;
			HideDepths(w);
			foreach (var t in w.GetComponentsInChildren<Text>(true))
			{
				string s = t.text.Trim();
				if (s == "Depth Elevation" || s == "Abyss Elevation") t.gameObject.SetActive(false);
				else if (s == "Water Elevation") t.text = "Water level";
			}
		}

		static bool tidied;

		static void HideDepths(EditMap.NewMap w)
		{
			if (w.DepthElevation != null) w.DepthElevation.gameObject.SetActive(false);
			if (w.AbyssElevation != null) w.AbyssElevation.gameObject.SetActive(false);
		}

		/// Logs a uGUI tree with each element's rect and text (-dumpui).
		public static void Dump(Transform root)
		{
			if (root == null) return;
			var sb = new StringBuilder("Sanctuary UI dump " + root.name + "\n");
			Walk(root, 0, sb);
			Debug.Log(sb.ToString());
		}

		static void Walk(Transform t, int depth, StringBuilder sb)
		{
			var rt = t as RectTransform;
			sb.Append(new string(' ', depth * 2)).Append(t.name);
			if (!t.gameObject.activeSelf) sb.Append(" [off]");
			if (rt != null) sb.Append($" pos {rt.anchoredPosition} size {rt.sizeDelta} anchors {rt.anchorMin}-{rt.anchorMax} pivot {rt.pivot}");
			var text = t.GetComponent<Text>();
			if (text != null) sb.Append($" text \"{text.text}\"");
			if (t.GetComponent<LayoutGroup>() != null) sb.Append(" <" + t.GetComponent<LayoutGroup>().GetType().Name + ">");
			if (t.GetComponent<Ozone.UI.UiTextField>() != null) sb.Append(" {UiTextField}");
			sb.Append('\n');
			if (depth < 6)
				foreach (Transform c in t) Walk(c, depth + 1, sb);
		}
	}
}
