// Restyles the editor's uGUI (the original editor's prefab scene) with
// SanctuaryTheme, from code: the scene keeps its layout and behaviour, and
// each element gets the theme by what it is (a button, a field, a slider, a
// panel, a section title). Lists filled at runtime (layers, markers) are
// caught by re-scanning now and then; each element is styled once.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Sanctuary
{
	public class SanctuaryRestyle : MonoBehaviour
	{
		static SanctuaryRestyle current;
		readonly HashSet<int> done = new HashSet<int>();
		float next;

		/// Off with -classicui (for comparing).
		public static bool Enabled { get; private set; } = true;

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		static void Boot()
		{
			if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-classicui") >= 0) { Enabled = false; return; }
			var go = new GameObject("SanctuaryRestyle");
			DontDestroyOnLoad(go);
			current = go.AddComponent<SanctuaryRestyle>();
			SceneManager.sceneLoaded += (s, m) => current.Rescan();
			// -startshot <png>: the start screen, for checking its look
			var args = System.Environment.GetCommandLineArgs();
			int i = System.Array.IndexOf(args, "-startshot");
			if (i >= 0 && i + 1 < args.Length) current.StartCoroutine(StartShot(args[i + 1]));
		}

		static System.Collections.IEnumerator StartShot(string png)
		{
			yield return new WaitForSecondsRealtime(4);
			yield return new WaitForEndOfFrame();
			ScreenCapture.CaptureScreenshot(png);
			yield return null; yield return null;
			OnEditorQuit.ForceQuit();
		}

		/// Styles anything new now (after building UI at runtime).
		public static void Now() { if (current != null) current.Pass(); }

		void Rescan() { next = 0; }

		void LateUpdate()
		{
			if (Time.unscaledTime < next) return;
			next = Time.unscaledTime + 0.4f;
			Pass();
			SanctuaryShell.Ensure();
		}

		void Pass()
		{
			foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
			{
				if (!canvas.isRootCanvas || canvas.renderMode == RenderMode.WorldSpace) continue;
				if (canvas.name == "MarkerIcons") continue; // map overlays, not panels
				// selectables first: some keep their colour in the tint, which
				// has to be read before their image is restyled
				foreach (var s in canvas.GetComponentsInChildren<Selectable>(true))
					if (done.Add(s.GetInstanceID()) && s.GetComponentInParent<SanctuaryShell.Own>(true) == null && StyleSelectable(s) && s.targetGraphic != null)
						done.Add(s.targetGraphic.GetInstanceID());
				foreach (var g in canvas.GetComponentsInChildren<Graphic>(true))
				{
					if (!done.Add(g.GetInstanceID())) continue;
					if (g.GetComponentInParent<SanctuaryShell.Own>(true) != null) continue;
					try { Style(g); } catch (System.Exception e) { Debug.LogWarning($"restyle {g.name}: {e.Message}"); }
				}
			}
		}

		// ---- per element ---------------------------------------------------------

		static bool Under(Transform t, string name)
		{
			for (; t != null; t = t.parent) if (t.name == name) return true;
			return false;
		}

		static bool IsBlue(Color c) => c.b > 0.55f && c.b > c.r + 0.3f && c.b > c.g + 0.1f;

		static void Style(Graphic g)
		{
			if (g is Text t) { StyleText(t); return; }
			if (g is Image im) StyleImage(im);
			else if (g is RawImage ri && ri.name == "RegionHighlight") ri.color = SanctuaryTheme.AccentDim;
		}

		static void StyleText(Text t)
		{
			// flat type: no outlines or drop shadows on panel text
			foreach (var fx in t.GetComponents<Shadow>()) fx.enabled = false;
			string font = t.font != null ? t.font.name : "";
			bool title = t.GetComponent("UiTitle") != null;
			if (title)
			{
				t.font = SanctuaryTheme.Medium;
				t.fontSize = 10;
				t.fontStyle = FontStyle.Normal;
				t.color = SanctuaryTheme.Text3;
				if (!string.IsNullOrEmpty(t.text)) t.text = t.text.ToUpperInvariant();
				return;
			}
			if (t.name == "Subtitle") { t.gameObject.SetActive(false); return; }
			if (font.StartsWith("Lato") || font == "LegacyRuntime" || font == "Arial")
				t.font = font.Contains("Black") || font.Contains("Bold") ? SanctuaryTheme.Medium : SanctuaryTheme.Regular;
			if (t.fontStyle == FontStyle.Italic) t.fontStyle = FontStyle.Normal;
			var c = t.color;
			if (IsBlue(c)) t.color = new Color(SanctuaryTheme.Accent.r, SanctuaryTheme.Accent.g, SanctuaryTheme.Accent.b, c.a);
			else if (c.grayscale > 0.78f) t.color = new Color(SanctuaryTheme.Text.r, SanctuaryTheme.Text.g, SanctuaryTheme.Text.b, c.a);
			else if (c.grayscale > 0.45f) t.color = new Color(SanctuaryTheme.Text2.r, SanctuaryTheme.Text2.g, SanctuaryTheme.Text2.b, c.a);
			else if (c.a > 0.5f) t.color = new Color(SanctuaryTheme.Text3.r, SanctuaryTheme.Text3.g, SanctuaryTheme.Text3.b, c.a);
			// numbers in fields read better in mono
			if (t.transform.parent != null && t.transform.parent.GetComponent<InputField>() != null && t.transform.parent.GetComponent<InputField>().textComponent == t)
				t.color = SanctuaryTheme.Text;
		}

		static void SetFramed(Image im, Color fill, int radius = 6)
		{
			im.sprite = SanctuaryTheme.Framed(radius);
			im.type = Image.Type.Sliced;
			im.pixelsPerUnitMultiplier = 1;
			im.color = SanctuaryTheme.FramedTint(fill);
		}

		static void SetSolid(Image im, Color fill, int radius = 6)
		{
			im.sprite = radius > 0 ? SanctuaryTheme.Solid(radius) : null;
			im.type = radius > 0 ? Image.Type.Sliced : Image.Type.Simple;
			im.pixelsPerUnitMultiplier = 1;
			im.color = fill;
		}

		static void Clear(Image im)
		{
			var mask = im.GetComponent<Mask>();
			if (mask != null) { mask.showMaskGraphic = false; return; }
			im.color = new Color(0, 0, 0, 0);
		}

		static void StyleImage(Image im)
		{
			string sprite = im.sprite != null ? im.sprite.name : "";
			string n = im.name;
			var parent = im.transform.parent;

			// sliders: thin track, accent fill, round knob
			var slider = im.GetComponentInParent<Slider>(true);
			if (slider != null && (n == "Background" || n == "Fill" || n == "Handle"))
			{
				var rt = im.rectTransform;
				if (n == "Background") { SetSolid(im, SanctuaryTheme.Hex(0x2A2F37), 2); rt.anchorMin = new Vector2(0, 0.4f); rt.anchorMax = new Vector2(1, 0.6f); }
				else if (n == "Fill") { SetSolid(im, SanctuaryTheme.Accent, 2); var fa = parent as RectTransform; if (fa != null) { fa.anchorMin = new Vector2(0, 0.4f); fa.anchorMax = new Vector2(1, 0.6f); } }
				else { im.sprite = SanctuaryTheme.Circle; im.type = Image.Type.Simple; im.preserveAspect = true; im.color = Color.white; rt.sizeDelta = new Vector2(12, rt.sizeDelta.y); }
				return;
			}
			// scrollbars: no track, slim rounded thumb
			var sb = im.GetComponentInParent<Scrollbar>(true);
			if (sb != null)
			{
				if (im.gameObject == sb.gameObject) { Clear(im); var r = (RectTransform)sb.transform; if (r.anchorMin.x == 1 && r.anchorMax.x == 1) r.sizeDelta = new Vector2(8, r.sizeDelta.y); }
				else if (n == "Sliding Area") Clear(im);
				else if (n == "Handle") { if (im.GetComponent<Mask>() != null) { im.GetComponent<Mask>().showMaskGraphic = true; } SetSolid(im, SanctuaryTheme.Hex(0x3A404A), 3); }
				else if (n == "HandleCenter") im.enabled = false;
				return;
			}
			// toggles (checkboxes and radio rows)
			var toggle = im.GetComponentInParent<Toggle>(true);
			if (toggle != null && toggle.graphic == im && sprite == "ui_toggle")
			{
				im.sprite = SanctuaryTheme.Solid(3); im.type = Image.Type.Sliced; im.color = SanctuaryTheme.Accent;
				var rt = im.rectTransform; rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.sizeDelta = new Vector2(-8, -8);
				return;
			}
			if (toggle != null && toggle.targetGraphic == im && n == "Background")
			{
				SetFramed(im, SanctuaryTheme.Field, 4);
				var rt = im.rectTransform; if (rt.sizeDelta.x >= 16 && rt.sizeDelta.x <= 20) rt.sizeDelta = new Vector2(16, 16);
				return;
			}

			switch (sprite)
			{
				case "ui_field0":
				case "ui_field1":
				{
					if (im.GetComponent<Selectable>() != null) { SetFramed(im, SanctuaryTheme.Raised); return; }
					if (n == "MenuLeft") { SetSolid(im, SanctuaryTheme.Panel, 0); return; }
					if (n == "SwitchButtons") { Clear(im); return; }
					if (Under(im.transform, "MenuLeft")) { Clear(im); return; }
					if (n == "Tille") { SetSolid(im, SanctuaryTheme.Bg, 0); return; }
					if (n == "field1" || n.StartsWith("field")) { SetFramed(im, SanctuaryTheme.Surface, 10); return; }
					SetFramed(im, SanctuaryTheme.Surface, 8);
					return;
				}
				case "ui_field2":
					if (im.GetComponent<InputField>() != null) { SetFramed(im, SanctuaryTheme.Field, 5); return; }
					if (im.GetComponent<Selectable>() != null) { SetFramed(im, SanctuaryTheme.Raised); return; }
					if (im.GetComponent<Mask>() != null && n == "field") { im.GetComponent<Mask>().showMaskGraphic = false; return; }
					SetFramed(im, SanctuaryTheme.Inset, 6);
					return;
				case "ui_field3":
					SetSolid(im, new Color(SanctuaryTheme.Accent.r, SanctuaryTheme.Accent.g, SanctuaryTheme.Accent.b, 0.22f), 5);
					return;
				case "ui_field8":
					if (IsBlue(im.color)) { SetSolid(im, SanctuaryTheme.Accent, 2); var rt = im.rectTransform; rt.anchorMin = new Vector2(0.15f, 0); rt.anchorMax = new Vector2(0.85f, 0); rt.pivot = new Vector2(0.5f, 0); rt.sizeDelta = new Vector2(0, 2); rt.anchoredPosition = Vector2.zero; return; }
					SetSolid(im, new Color(0, 0, 0, 0), 0); im.raycastTarget = true;
					return;
				case "ui_field6": // menu popups
					SetFramed(im, SanctuaryTheme.Surface, 8);
					return;
				case "ui_field10":
				case "ui_field14":
					SetFramed(im, SanctuaryTheme.Raised);
					return;
				case "ui_field11":
					SetSolid(im, SanctuaryTheme.Hex(0x2A2F37), 2);
					return;
				case "ui_field12":
					SetSolid(im, new Color(0, 0, 0, 0), 0); im.raycastTarget = true; // window drag bar: keep it grabbable
					return;
				case "ui_toggle":
					SetSolid(im, SanctuaryTheme.Accent, 3);
					return;
				case "":
				{
					var c = im.color;
					if (n == "bg_glow" || n == "bg_shadow" || n == "Line") { im.color = n == "bg_shadow" ? new Color(0, 0, 0, 0) : SanctuaryTheme.BorderSoft; return; }
					if (IsBlue(c)) { im.color = new Color(SanctuaryTheme.Accent.r, SanctuaryTheme.Accent.g, SanctuaryTheme.Accent.b, c.a); return; }
					// full-screen dimmers behind dialogs
					if (n == "Image" && c.a > 0.4f && c.grayscale < 0.15f && im.rectTransform.anchorMin == Vector2.zero && im.rectTransform.anchorMax == Vector2.one)
					{ im.color = SanctuaryTheme.Scrim; return; }
					if (n == "BG" && parent != null && parent.GetComponent("AppMenu") != null) { SetSolid(im, SanctuaryTheme.Panel, 0); return; }
					return;
				}
				case "Background":
					if (n == "ToolPageGroup") Clear(im);
					return;
				case "loading_wheel":
					im.color = SanctuaryTheme.Accent;
					return;
			}
		}

		/// True when it styled the target graphic too.
		static bool StyleSelectable(Selectable s)
		{
			if (s.transition != Selectable.Transition.ColorTint) return false;
			var cb = s.colors;
			// Buttons whose colour is in the tint, over a white image (the
			// menu bar and its popups): theme colours go into the tint.
			var c0 = cb.normalColor;
			if (s.targetGraphic is Image ti && ti.color.grayscale > 0.95f && c0.grayscale < 0.5f && Mathf.Abs(c0.r - c0.b) < 0.08f)
			{
				bool bar = Under(s.transform, "List") && Under(s.transform, "AppMenu");
				bool pop = !bar && Under(s.transform, "Popup") && Under(s.transform, "AppMenu");
				var baseC = bar ? SanctuaryTheme.Panel : pop ? SanctuaryTheme.Surface : SanctuaryTheme.Raised;
				ti.sprite = SanctuaryTheme.Solid(5); ti.type = Image.Type.Sliced; ti.color = Color.white;
				cb.normalColor = baseC;
				cb.highlightedColor = bar || pop ? SanctuaryTheme.Hover : SanctuaryTheme.Hover;
				cb.pressedColor = SanctuaryTheme.Hex(0x343A44);
				cb.selectedColor = baseC;
				cb.disabledColor = new Color(baseC.r, baseC.g, baseC.b, 0.5f);
				cb.colorMultiplier = 1; cb.fadeDuration = 0.06f;
				s.colors = cb;
				foreach (var t in s.GetComponentsInChildren<Text>(true)) { t.fontSize = Mathf.Min(t.fontSize, 13); }
				return true;
			}
			bool slider = s is Slider;
			cb.normalColor = Color.white;
			cb.highlightedColor = slider ? Color.white : new Color(1.3f, 1.3f, 1.35f, 1);
			cb.pressedColor = slider ? Color.white : new Color(1.6f, 1.6f, 1.65f, 1);
			cb.selectedColor = Color.white;
			cb.disabledColor = new Color(1, 1, 1, 0.4f);
			cb.colorMultiplier = 1;
			cb.fadeDuration = 0.08f;
			s.colors = cb;
			if (s is InputField f)
			{
				f.selectionColor = new Color(SanctuaryTheme.Accent.r, SanctuaryTheme.Accent.g, SanctuaryTheme.Accent.b, 0.35f);
				f.caretColor = SanctuaryTheme.Accent;
				f.customCaretColor = true;
				if (f.textComponent != null) f.textComponent.font = SanctuaryTheme.Mono;
			}
			return false;
		}
	}
}
