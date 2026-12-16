// The Sculpt window's Splines, Paint and Erosion tabs.
// - Splines: click the map to lay points; the curve through them shapes the
//   ground (SanctuarySplines), shown live until Apply. Drag a point to move
//   it, right-click it or press Delete to remove it. After Apply the spline
//   stays: changing it takes the applied one back (if nothing else was done
//   since) and shows the new shape, to apply again.
// - Paint: texture rules by slope, height and shape, and a tint generated
//   from the ground (SanctuaryAutoPaint), for the whole map or a box.
// - Erosion: a brush, and Weather this area for a box (SanctuaryWeather).
using System;
using System.Collections.Generic;
using System.Linq;
using Sanctuary.MapFormat;
using UnityEngine;

namespace Sanctuary
{
	public partial class SanctuarySculptPanel
	{
		// ---- splines state
		TerrainSpline spline = new TerrainSpline();
		bool drawingSpline, splineDirty, splineCommitted;
		int selPoint = -1, dragPoint = -1;
		int committedStage = -1;
		float nextSplinePreview, lastSplineChange;
		bool splineSettled = true;
		float splineSecsPerCell = 1e-6f;
		bool paintRegions;
		readonly List<SanctuaryOutline> dots = new List<SanctuaryOutline>();
		readonly List<SanctuaryOutline> curves = new List<SanctuaryOutline>();
		string splineStatus = "";

		// ---- paint state
		List<PaintRule> rules;
		bool paintBox;
		readonly SanctuaryAutoPaint.TintSettings tintSet = new SanctuaryAutoPaint.TintSettings();
		string paintStatus = "";

		// ---- erosion state
		bool erodeBrush = true, eroding, brushOn;
		float erodeSize = 120, erodeStrength = 0.35f, boxTime = 0.5f, talus = 34;
		bool scree;
		float protectSpawn = 30, protectAlloy = 14;
		float nextDab;
		long erodeSeed = 1;
		double strokeMoved, strokeNet;
		string erodeStatus = "";

		bool ShapeToolActive => (tab == Tab.Splines && drawingSpline) || (tab == Tab.Erosion && erodeBrush && brushOn);

		void StopShapeTools()
		{
			drawingSpline = false; dragPoint = -1;
			brushOn = false; eroding = false;
			foreach (var d in dots) d.Hide();
			foreach (var c in curves) c.Hide();
		}

		static string[] LayerLabels(bool withOff)
		{
			var l = new List<string>();
			if (withOff) l.Add("Off");
			for (int i = 0; i < SanMapDocument.StratumCount; i++) l.Add(i.ToString());
			return l.ToArray();
		}

		static string LayerName(int i)
		{
			var doc = SanctuaryMapLoader.Folder?.Map;
			if (doc == null || i < 0) return "";
			string a = doc.GetStratumTexture(i, "albedo");
			if (string.IsNullOrEmpty(a)) return i == 0 ? "base" : "empty";
			a = a.Replace('\\', '/');
			a = a.Substring(a.LastIndexOf('/') + 1);
			int dot = a.LastIndexOf('.');
			if (dot > 0) a = a.Substring(0, dot);
			return a.Replace("_albedo", "").Replace('_', ' ');
		}

		int LayerPicker(string label, int layer, bool withOff)
		{
			GUILayout.Label(label + (layer >= 0 ? ": " + LayerName(layer) : withOff ? ": leave as it is" : ""), SanctuaryTheme.Style("caption"));
			int sel = SanctuaryTheme.Segmented(withOff ? layer + 1 : Mathf.Max(0, layer), LayerLabels(withOff));
			return withOff ? sel - 1 : sel;
		}

		// ====================================================================
		// Splines
		// ====================================================================

		void DrawSplines()
		{
			var kinds = (SplineKind[])Enum.GetValues(typeof(SplineKind));
			int k = SanctuaryTheme.Segmented((int)spline.Kind, kinds.Select(x => x.ToString()).ToArray());
			if (k != (int)spline.Kind) { Edit(); spline.Kind = (SplineKind)k; KindDefaults(); }
			GUILayout.Label(KindHelp(spline.Kind), SanctuaryTheme.Style("caption"));

			bool draw = GUILayout.Toggle(drawingSpline, drawingSpline ? "Drawing..." : spline.Points.Count > 0 ? "Edit points" : "Draw on the map", "Button", GUILayout.Height(30));
			if (draw != drawingSpline) { if (draw) { drawingSpline = true; TakeOverMouse(); splineDirty = true; } else { drawingSpline = false; dragPoint = -1; } }
			GUILayout.Label("Click: add   Drag: move   Right-click/Del: remove   Enter: apply", SanctuaryTheme.Style("caption"));

			SanctuaryTheme.Heading("Shape");
			float hMax = spline.Kind == SplineKind.Path ? 200 : 400;
			Slide("Height", ref spline.Height, spline.Kind == SplineKind.Riverbed ? 1 : 2, hMax, "0' m'");
			Slide("Width", ref spline.Width, 6, 600, "0' m'");
			Slide("Edge softness", ref spline.Soft, 0.05f, 1f, "0.00");
			Slide("Roughness", ref spline.Rough, 0, 1f, "0.00");
			if (spline.Kind == SplineKind.Cliff)
			{
				int side = SanctuaryTheme.Segmented(spline.HighRight ? 1 : 0, new[] { "High on the left", "High on the right" });
				if ((side == 1) != spline.HighRight) { Edit(); spline.HighRight = side == 1; }
			}
			if (selPoint >= 0 && selPoint < spline.Points.Count)
			{
				while (spline.Scales.Count < spline.Points.Count) spline.Scales.Add(1);
				float sc = spline.Scales[selPoint];
				Slide($"Point {selPoint + 1} height", ref sc, 0, 2, "0.00'x'");
				spline.Scales[selPoint] = sc;
			}
			GUILayout.BeginHorizontal();
			GUILayout.Label("Seed", GUILayout.Width(84));
			string st = GUILayout.TextField(spline.Seed.ToString());
			if (long.TryParse(st, out long sd) && sd != spline.Seed) { Edit(); spline.Seed = sd; }
			if (GUILayout.Button("New seed", GUILayout.Width(80))) { Edit(); spline.Seed = rng.Next(1, 999999); }
			GUILayout.EndHorizontal();

			SanctuaryTheme.Heading("Regions");
			bool pr = GUILayout.Toggle(paintRegions, spline.Kind == SplineKind.Cliff ? " Paint face, top, foot" : spline.Kind == SplineKind.Riverbed ? " Paint banks, bed" : spline.Kind == SplineKind.Ridge ? " Paint slopes, crest" : " Paint the band");
			if (pr != paintRegions) { paintRegions = pr; }
			if (paintRegions)
			{
				if (spline.Kind != SplineKind.Ramp && spline.Kind != SplineKind.Path)
					spline.FaceLayer = LayerPicker(spline.Kind == SplineKind.Riverbed ? "Banks" : "Face", spline.FaceLayer, true);
				if (spline.Kind != SplineKind.Riverbed)
					spline.TopLayer = LayerPicker(spline.Kind == SplineKind.Ridge ? "Crest" : spline.Kind == SplineKind.Cliff ? "Top" : "Band", spline.TopLayer, true);
				if (spline.Kind == SplineKind.Cliff || spline.Kind == SplineKind.Riverbed)
					spline.FootLayer = LayerPicker(spline.Kind == SplineKind.Riverbed ? "Bed" : "Foot", spline.FootLayer, true);
				spline.PaintStrength = SanctuaryTheme.Slider("Paint strength", spline.PaintStrength, 0, 1, "0.00");
			}

			GUILayout.Space(6);
			GUI.enabled = spline.Points.Count >= 2 && !splineCommitted;
			if (GUILayout.Button("Apply", GUILayout.Height(32))) ApplySpline();
			GUI.enabled = true;
			GUILayout.BeginHorizontal();
			if (GUILayout.Button("New spline")) { NewSpline(); }
			GUI.enabled = spline.Points.Count > 0 && !splineCommitted;
			if (GUILayout.Button("Clear points")) { spline.Points.Clear(); spline.Scales.Clear(); selPoint = -1; splineDirty = true; }
			GUI.enabled = true;
			GUILayout.EndHorizontal();
			if (!string.IsNullOrEmpty(splineStatus)) GUILayout.Label(splineStatus, SanctuaryTheme.Style("caption"));
		}

		static string KindHelp(SplineKind k)
		{
			switch (k)
			{
				case SplineKind.Cliff: return "A step, raised Height on the high side out to Width.";
				case SplineKind.Ridge: return "A crest, Height tall and Width across.";
				case SplineKind.Ramp: return "A slope from the first point's ground to the last's.";
				case SplineKind.Riverbed: return "A channel, Height deep.";
				default: return "Levels a band to the ground along it.";
			}
		}

		void KindDefaults()
		{
			switch (spline.Kind)
			{
				case SplineKind.Cliff: spline.Height = 40; spline.Width = 80; spline.Soft = 0.45f; spline.Rough = 0.4f; break;
				case SplineKind.Ridge: spline.Height = 50; spline.Width = 120; spline.Soft = 0.5f; spline.Rough = 0.4f; break;
				case SplineKind.Ramp: spline.Width = 40; spline.Soft = 0.5f; spline.Rough = 0.1f; break;
				case SplineKind.Riverbed: spline.Height = 10; spline.Width = 40; spline.Soft = 0.6f; spline.Rough = 0.35f; break;
				case SplineKind.Path: spline.Height = 20; spline.Width = 24; spline.Soft = 0.5f; spline.Rough = 0.1f; break;
			}
		}

		void Slide(string label, ref float v, float min, float max, string fmt)
		{
			float n = SanctuaryTheme.Slider(label, v, min, max, fmt);
			if (n != v) { Edit(); v = n; }
		}

		/// Something about the spline is about to change: an applied spline
		/// is taken back first (if nothing else was done since), so the
		/// change shows instead of stacking on it.
		void Edit()
		{
			splineDirty = true;
			if (!splineCommitted) return;
			splineCommitted = false;
			var u = Undo.Current;
			if (u != null && committedStage > 0 && u.Stage == committedStage && u.History.Count == committedStage)
			{
				u.DoUndo();
				splineStatus = "Editing the applied spline: Apply again to keep the change.";
			}
			else splineStatus = "Things changed since it was applied, so this goes on top as a new spline.";
		}

		void NewSpline()
		{
			SanctuarySculpt.ClearPreview();
			var keep = spline;
			spline = new TerrainSpline { Kind = keep.Kind, Height = keep.Height, Width = keep.Width, Soft = keep.Soft, Rough = keep.Rough, HighRight = keep.HighRight, Seed = rng.Next(1, 999999),
				FaceLayer = keep.FaceLayer, TopLayer = keep.TopLayer, FootLayer = keep.FootLayer, PaintStrength = keep.PaintStrength };
			splineCommitted = false; selPoint = -1; dragPoint = -1; splineDirty = true; splineStatus = "";
		}

		void ApplySpline()
		{
			if (spline.Points.Count < 2) return;
			var images = SanctuarySculpt.Images();
			bool paint = paintRegions && (spline.FaceLayer >= 0 || spline.TopLayer >= 0 || spline.FootLayer >= 0);
			SanctuarySculpt.RegisterUndo(paint);
			var r = SanctuarySplines.Apply(spline, images, paint);
			SanctuarySculpt.FinishHeights(r);
			splineCommitted = true;
			committedStage = Undo.Current != null ? Undo.Current.Stage : -1;
			splineStatus = $"{spline.Kind} applied over {r.width} x {r.height} cells{(paint ? ", regions painted" : "")}. Change it to edit it, or New spline.";
		}

		/// Search radius for grabbing a point, in metres: about 12 pixels.
		float GrabRadius(Vector2 at)
		{
			var cam = Camera.main;
			if (cam == null) return 8;
			float size = SanctuaryMapLoader.Size;
			var w = new Vector3(at.x / 10f, 0, (at.y - size) / 10f);
			w.y = MapScene.Current.Teren.SampleHeight(w);
			float d = Vector3.Distance(cam.transform.position, w) * 10f; // metres
			float perPixel = 2 * d * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Screen.height;
			return Mathf.Max(3, perPixel * 12);
		}

		int NearestPoint(Vector2 at, float within)
		{
			int best = -1; float bd = within;
			for (int i = 0; i < spline.Points.Count; i++)
			{
				float d = Vector2.Distance(spline.Points[i], at);
				if (d < bd) { bd = d; best = i; }
			}
			return best;
		}

		void UpdateSplines(EditMap.Editing edit, bool inside)
		{
			bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
			if (drawingSpline && !CameraControler.IsInputFieldFocused())
			{
				if (Input.GetKeyDown(KeyCode.Escape)) { drawingSpline = false; dragPoint = -1; }
				if ((Input.GetKeyDown(KeyCode.Delete) || Input.GetKeyDown(KeyCode.Backspace)) && selPoint >= 0 && selPoint < spline.Points.Count)
				{
					Edit(); RemovePoint(selPoint);
				}
				if ((Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) && spline.Points.Count >= 2 && !splineCommitted) ApplySpline();
			}

			if (drawingSpline)
			{
				bool onMap = edit.MauseOnGameplay && !inside;
				if (onMap && SanctuarySculpt.MouseOnMap(out var at))
				{
					float grab = GrabRadius(at);
					if (Input.GetMouseButtonDown(0) && !ctrl)
					{
						int near = NearestPoint(at, grab);
						if (near >= 0) { dragPoint = selPoint = near; }
						else { Edit(); spline.Points.Add(at); spline.Scales.Add(1); selPoint = dragPoint = spline.Points.Count - 1; }
					}
					else if (Input.GetMouseButton(0) && dragPoint >= 0 && dragPoint < spline.Points.Count && (spline.Points[dragPoint] - at).sqrMagnitude > 0.01f)
					{
						if (splineCommitted) Edit();
						spline.Points[dragPoint] = at; splineDirty = true;
					}
					if (Input.GetMouseButtonDown(1))
					{
						int near = NearestPoint(at, grab);
						if (near >= 0) { Edit(); RemovePoint(near); }
					}
				}
				if (Input.GetMouseButtonUp(0)) dragPoint = -1;
			}

			// the live view: not while Ctrl is down (undo and save read the heights)
			if (ctrl || splineCommitted || spline.Points.Count < 2) { if (!splineCommitted || ctrl) SanctuarySculpt.ClearPreview(); if (ctrl) splineDirty = true; }
			else
			{
				if (splineDirty) { splineSettled = false; lastSplineChange = Time.unscaledTime; }
				// while things change, a coarse preview as often as it keeps up;
				// once they've been still a moment, one at full detail
				bool fine = !splineDirty && !splineSettled && Time.unscaledTime - lastSplineChange > 0.25f;
				if ((splineDirty || fine) && Time.unscaledTime >= nextSplinePreview)
				{
					var t0 = Time.realtimeSinceStartup;
					var images = SanctuarySculpt.Images();
					var box = SanctuarySplines.Bounds(spline, images);
					// pick the detail from how fast the last preview went: ~30 ms a
					// preview while things change, up to ~250 ms once still
					float cells = box.width * (float)box.height * images.Count;
					float budget = fine ? 0.25f : 0.03f;
					int step = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(cells * splineSecsPerCell / budget)), 1, 8);
					SanctuarySculpt.BeginPreview(box);
					SanctuarySplines.Apply(spline, images, false, step);
					SanctuarySculpt.ShowPreview();
					if (fine) splineSettled = true;
					splineDirty = false;
					float took = Time.realtimeSinceStartup - t0;
					// learn the speed, per cell actually worked out
					splineSecsPerCell = Mathf.Lerp(splineSecsPerCell, took / Mathf.Max(1, cells / (step * step)), 0.5f);
					// leave the frames between previews free for the mouse
					nextSplinePreview = Time.unscaledTime + Mathf.Max(0.04f, took * 1.5f);
				}
			}
			DrawSplineOutline();
		}

		void RemovePoint(int i)
		{
			spline.Points.RemoveAt(i);
			if (i < spline.Scales.Count) spline.Scales.RemoveAt(i);
			selPoint = Mathf.Min(selPoint, spline.Points.Count - 1);
			dragPoint = -1;
			splineDirty = true;
		}

		readonly List<Vector2> curvePts = new List<Vector2>();
		readonly List<float> curveSc = new List<float>();

		void DrawSplineOutline()
		{
			HideRings();
			var images = SanctuarySculpt.Images();
			SanctuarySplines.Sample(spline, curvePts, curveSc);
			int ci = 0;
			if (curvePts.Count >= 2)
			{
				var tmp = new List<Vector2>(curvePts.Count);
				foreach (var im in images)
				{
					tmp.Clear();
					foreach (var p in curvePts) tmp.Add(SanctuarySculpt.ToImage(im, p));
					while (curves.Count <= ci) curves.Add(new SanctuaryOutline("spline " + curves.Count, new Color(0.35f, 0.85f, 1f, 0.9f)));
					curves[ci].SetColor(ci == 0 ? new Color(0.35f, 0.85f, 1f, 0.95f) : new Color(0.35f, 0.85f, 1f, 0.4f));
					curves[ci++].Path(tmp, 3);
				}
			}
			for (int i = ci; i < curves.Count; i++) curves[i].Hide();
			float r = spline.Points.Count > 0 ? GrabRadius(spline.Points[0]) * 0.6f : 4;
			for (int i = 0; i < spline.Points.Count; i++)
			{
				while (dots.Count <= i) dots.Add(new SanctuaryOutline("spline point " + dots.Count, Color.white));
				dots[i].SetColor(i == selPoint ? new Color(1f, 0.75f, 0.25f, 1f) : new Color(1f, 1f, 1f, 0.9f));
				dots[i].Circle(spline.Points[i].x, spline.Points[i].y, r);
			}
			for (int i = spline.Points.Count; i < dots.Count; i++) dots[i].Hide();
		}

		/// For tests and screenshots: show a spline in the tab.
		public static void ShowSpline(TerrainSpline s, bool committed)
		{
			Show((int)Tab.Splines);
			current.spline = s.Clone();
			current.splineCommitted = committed;
			current.committedStage = Undo.Current != null ? Undo.Current.Stage : -1;
			current.selPoint = s.Points.Count - 1;
			current.paintRegions = s.FaceLayer >= 0 || s.TopLayer >= 0 || s.FootLayer >= 0;
			current.DrawSplineOutline();
		}

		// ====================================================================
		// Paint
		// ====================================================================

		void DrawPaint()
		{
			if (rules == null) rules = SanctuaryAutoPaint.DefaultRules();
			GUILayout.Label("Layers by slope and height. Later rules paint over earlier ones.", SanctuaryTheme.Style("caption"));
			int where = SanctuaryTheme.Segmented(paintBox ? 1 : 0, new[] { "Whole map", "A box" });
			if ((where == 1) != paintBox) { paintBox = where == 1; drawingArea = false; if (paintBox) { drawingArea = !hasArea; TakeOverMouse(); } }
			if (paintBox)
			{
				bool draw = GUILayout.Toggle(drawingArea, drawingArea ? "Drag a box on the map..." : hasArea ? "Draw a new box" : "Draw a box on the map", "Button");
				if (draw != drawingArea) { drawingArea = draw; if (draw) TakeOverMouse(); }
				if (hasArea) GUILayout.Label($"Box: {req.Area.width:0} x {req.Area.height:0} m", SanctuaryTheme.Style("caption"));
			}

			SanctuaryTheme.Heading("Rules");
			float top = SanctuarySculpt.Top;
			for (int i = 0; i < rules.Count; i++)
			{
				var r = rules[i];
				GUILayout.BeginHorizontal();
				r.On = GUILayout.Toggle(r.On, $" Rule {i + 1}: {LayerName(r.Layer)}");
				GUILayout.FlexibleSpace();
				GUI.enabled = i > 0;
				if (GUILayout.Button("Up", GUILayout.Width(40))) { rules.RemoveAt(i); rules.Insert(i - 1, r); }
				GUI.enabled = true;
				if (GUILayout.Button("Remove", GUILayout.Width(70))) { rules.RemoveAt(i); GUILayout.EndHorizontal(); break; }
				GUILayout.EndHorizontal();
				if (!r.On) continue;
				r.Layer = LayerPicker("Layer", r.Layer, false);
				r.SlopeMin = SanctuaryTheme.Slider("Slope from", r.SlopeMin, -10, 90, "0'°'");
				r.SlopeMax = SanctuaryTheme.Slider("Slope to", r.SlopeMax, 0, 95, "0'°'");
				r.HeightMin = SanctuaryTheme.Slider("Height from", Mathf.Clamp(r.HeightMin, -50, top), -50, top, "0' m'");
				r.HeightMax = SanctuaryTheme.Slider("Height to", Mathf.Clamp(r.HeightMax, 0, top + 50), 0, top + 50, "0' m'");
				r.Shape = SanctuaryTheme.Segmented(r.Shape + 1, new[] { "Hollows only", "Anywhere", "Ridges only" }) - 1;
				r.Blend = SanctuaryTheme.Slider("Blend", r.Blend, 0.5f, 30, "0.0");
				r.Strength = SanctuaryTheme.Slider("Strength", r.Strength, 0, 1, "0.00");
				SanctuaryTheme.Divider();
			}
			GUILayout.BeginHorizontal();
			if (GUILayout.Button("Add a rule")) rules.Add(new PaintRule { Layer = 1, SlopeMin = 30, SlopeMax = 95 });
			if (GUILayout.Button("Guess from layers")) rules = SanctuaryAutoPaint.DefaultRules();
			GUILayout.EndHorizontal();
			GUI.enabled = !paintBox || hasArea;
			if (GUILayout.Button("Paint the rules", GUILayout.Height(30)))
			{
				var images = SanctuarySculpt.Images();
				SanctuarySculpt.RegisterUndo(true);
				int n = SanctuaryAutoPaint.ApplyRules(rules, PaintArea, 24, images);
				paintStatus = $"Painted {n} mask pixels.";
			}
			GUI.enabled = true;

			SanctuaryTheme.Heading("Generated tint");
			tintSet.Strength = SanctuaryTheme.Slider("Strength", tintSet.Strength, 0, 1, "0.00");
			tintSet.Hollows = SanctuaryTheme.Slider("Hollows", tintSet.Hollows, 0, 2, "0.00");
			tintSet.Ridges = SanctuaryTheme.Slider("Ridges", tintSet.Ridges, 0, 2, "0.00");
			tintSet.Sun = SanctuaryTheme.Slider("Sun warmth", tintSet.Sun, 0, 2, "0.00");
			tintSet.Joins = SanctuaryTheme.Slider("Blend joins", tintSet.Joins, 0, 1, "0.00");
			GUI.enabled = (!paintBox || hasArea) && SanctuaryTerrainLook.Tint != null;
			if (GUILayout.Button("Generate tint", GUILayout.Height(30)))
			{
				var images = SanctuarySculpt.Images();
				SanctuarySculpt.RegisterUndo(false, tint: true);
				paintStatus = SanctuaryAutoPaint.GenerateTint(tintSet, PaintArea, 24, images) ? "Tint generated." : "This map has no tint to set.";
			}
			GUI.enabled = true;
			if (SanctuaryTerrainLook.Tint == null) GUILayout.Label("This map has no tint.", SanctuaryTheme.Style("caption"));
			if (!string.IsNullOrEmpty(paintStatus)) GUILayout.Label(paintStatus, SanctuaryTheme.Style("caption"));
		}

		Rect? PaintArea => paintBox && hasArea ? req.Area : (Rect?)null;

		// ====================================================================
		// Erosion
		// ====================================================================

		void DrawErosion()
		{
			int m = SanctuaryTheme.Segmented(erodeBrush ? 0 : 1, new[] { "Brush", "Weather a box" });
			if ((m == 0) != erodeBrush) { erodeBrush = m == 0; brushOn = false; drawingArea = false; }
			if (erodeBrush)
			{
				erodeSize = SanctuaryTheme.Slider("Size", erodeSize, 20, 600, "0' m'");
				erodeStrength = SanctuaryTheme.Slider("Strength", erodeStrength, 0.05f, 1, "0.00");
				bool on = GUILayout.Toggle(brushOn, brushOn ? "Brushing: hold the mouse" : "Brush on the map", "Button", GUILayout.Height(30));
				if (on != brushOn) { brushOn = on; if (on) TakeOverMouse(); }
			}
			else
			{
				bool draw = GUILayout.Toggle(drawingArea, drawingArea ? "Drag a box on the map..." : hasArea ? "Draw a new box" : "Draw a box on the map", "Button");
				if (draw != drawingArea) { drawingArea = draw; if (draw) TakeOverMouse(); }
				if (hasArea) GUILayout.Label($"Box: {req.Area.width:0} x {req.Area.height:0} m", SanctuaryTheme.Style("caption"));
				boxTime = SanctuaryTheme.Slider("Time", boxTime, 0.05f, 2, "0.00");
			}
			SanctuaryTheme.Heading("Options");
			scree = GUILayout.Toggle(scree, " Scree (steep ground slides)");
			if (scree) talus = SanctuaryTheme.Slider("Talus angle", talus, 20, 60, "0'°'");
			protectSpawn = SanctuaryTheme.Slider("Spare spawns", protectSpawn, 0, 80, "0' m'");
			protectAlloy = SanctuaryTheme.Slider("Spare alloy", protectAlloy, 0, 40, "0' m'");
			if (!erodeBrush)
			{
				GUI.enabled = hasArea;
				if (GUILayout.Button("Weather this area", GUILayout.Height(32)))
				{
					var images = SanctuarySculpt.Images();
					SanctuarySculpt.RegisterUndo(false);
					var res = SanctuaryWeather.Apply(ErosionRequest(true, default), images);
					SanctuarySculpt.FinishHeights(res.Cells);
					erodeStatus = "Weathered: " + res;
				}
				GUI.enabled = true;
			}
			if (!string.IsNullOrEmpty(erodeStatus)) GUILayout.Label(erodeStatus, SanctuaryTheme.Style("caption"));
		}

		SanctuaryWeather.Request ErosionRequest(bool box, Vector2 at)
		{
			return new SanctuaryWeather.Request
			{
				IsBox = box, Box = req.Area, Centre = at, Radius = erodeSize / 2,
				Time = box ? boxTime : erodeStrength * 0.12f,
				TalusDeg = scree ? talus : 0, ThermalPasses = box ? 20 : 4,
				ProtectSpawn = protectSpawn, ProtectAlloy = protectAlloy, Seed = erodeSeed++,
			};
		}

		void UpdateErosion(EditMap.Editing edit, bool inside)
		{
			if (!erodeBrush) { UpdateArea(edit, inside); return; }
			SanctuarySculpt.ClearPreview();
			if (!brushOn) { HideRings(); return; }
			if (Input.GetKeyDown(KeyCode.Escape) && !CameraControler.IsInputFieldFocused()) { brushOn = false; HideRings(); return; }
			bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
			bool onMap = edit.MauseOnGameplay && !inside;
			if (!onMap || !SanctuarySculpt.MouseOnMap(out var at)) { HideRings(); FinishStroke(); return; }
			var images = SanctuarySculpt.Images();
			float keepSize = size; size = erodeSize; ShowRings(images, at); size = keepSize;
			if (Input.GetMouseButtonDown(0) && !ctrl)
			{
				SanctuarySculpt.RegisterUndo(false);
				eroding = true; strokeMoved = strokeNet = 0; nextDab = 0;
			}
			if (eroding && Input.GetMouseButton(0) && Time.unscaledTime >= nextDab)
			{
				var res = SanctuaryWeather.Apply(ErosionRequest(false, at), images);
				SanctuarySculpt.FinishHeights(res.Cells);
				strokeMoved += res.Moved; strokeNet += res.Net;
				nextDab = Time.unscaledTime + 0.12f;
			}
			if (Input.GetMouseButtonUp(0)) FinishStroke();
		}

		void FinishStroke()
		{
			if (!eroding) return;
			eroding = false;
			erodeStatus = strokeMoved > 0 ? $"Brush stroke moved {strokeMoved:0} m³; total volume changed by {strokeNet:0.0} m³ ({100 * Math.Abs(strokeNet) / Math.Max(1, strokeMoved):0.00}%)." : "Nothing moved (flat ground, or all of it kept).";
		}

		/// For tests and screenshots: the Erosion tab with a box.
		public static void ShowErosionBox(Rect box, string status)
		{
			Show((int)Tab.Erosion);
			current.erodeBrush = false;
			current.req.Area = box;
			current.hasArea = true;
			current.erodeStatus = status;
		}

		/// For tests and screenshots: the Paint tab.
		public static void ShowPaint(List<PaintRule> r, string status)
		{
			Show((int)Tab.Paint);
			current.rules = r;
			current.paintStatus = status;
		}
	}
}
