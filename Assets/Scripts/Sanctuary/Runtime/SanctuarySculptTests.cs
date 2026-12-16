// Checks for the Splines, Paint and Erosion tools, run from the command line
// on an open map (-sanmap <map>):
//   -testsplines [shot.png]   a cliff, ridge, riverbed and path
//   -testerosion [shot.png]   weathering a box and a brush dab, with scree
//   -testpaint [shot.png]     texture rules and a generated tint
// Each prints "Sanctuary test <tool>: PASS|FAIL ..." lines, leaves the tool's
// tab open for the screenshot, takes it and quits. They run under mirror
// symmetry (west/east) to check every copy matches exactly, then put the
// Symmetry menu back as it was.
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Sanctuary
{
	public class SanctuarySculptTests : MonoBehaviour
	{
		static int bootSym, bootAngles = 2;

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		static void Boot()
		{
			var args = System.Environment.GetCommandLineArgs();
			if (!args.Any(a => a == "-testsplines" || a == "-testerosion" || a == "-testpaint")) return;
			// the user's symmetry, before the map's own setting replaces it
			bootSym = SymmetryWindow.GetSymmetryType(); bootAngles = SymmetryWindow.GetRotationSym();
			var go = new GameObject("SanctuarySculptTests");
			DontDestroyOnLoad(go);
			go.AddComponent<SanctuarySculptTests>();
		}

		static string Arg(string flag)
		{
			var a = System.Environment.GetCommandLineArgs();
			int i = System.Array.IndexOf(a, flag);
			if (i < 0) return null;
			return i + 1 < a.Length && !a[i + 1].StartsWith("-") ? a[i + 1] : "";
		}

		IEnumerator Start()
		{
			// the map loads after the scene; give it time to settle
			float t0 = Time.realtimeSinceStartup;
			while (!(SanctuaryMapLoader.IsActive && SanctuaryMapLoader.Loaded) && Time.realtimeSinceStartup - t0 < 240) yield return null;
			yield return new WaitForSecondsRealtime(4);
			if (!SanctuaryMapLoader.IsActive) { Debug.Log("Sanctuary sculpt tests: no map"); OnEditorQuit.ForceQuit(); yield break; }
			SanctuarySculptPanel.Ensure();
			int symWas = bootSym, angWas = bootAngles;
			SymmetryWindow.SetSymmetry(1, 2);
			string shot = null;
			Vector2 look = Vector2.one * SanctuaryMapLoader.Size / 2;
			try
			{
				if (Arg("-testsplines") != null) { shot = Arg("-testsplines"); look = Splines(); }
				if (Arg("-testerosion") != null) { shot = Arg("-testerosion"); look = Erosion(); }
				if (Arg("-testpaint") != null) { shot = Arg("-testpaint"); look = PaintTest(); }
			}
			catch (System.Exception e) { Debug.Log("Sanctuary sculpt tests: FAIL exception " + e); }
			// the screenshot keeps mirror symmetry (the copies' outlines show);
			// the menu is put back before quitting
			if (!string.IsNullOrEmpty(shot))
			{
				Focus(look, 45);
				yield return new WaitForSecondsRealtime(3);
				yield return new WaitForEndOfFrame();
				ScreenCapture.CaptureScreenshot(shot);
				yield return new WaitForSecondsRealtime(2);
				Debug.Log("Sanctuary sculpt tests: screenshot " + shot);
			}
			SymmetryWindow.SetSymmetry(symWas, angWas);
			OnEditorQuit.ForceQuit(); // past the unsaved-changes question
		}

		static void Focus(Vector2 at, float dist)
		{
			float size = SanctuaryMapLoader.Size;
			var world = new Vector3(at.x / 10f, 0, (at.y - size) / 10f);
			world.y = MapScene.Current.Teren.SampleHeight(world);
			CameraControler.FocusCamera(world, Quaternion.Euler(-55, 0, 0), dist);
		}

		// ---- helpers ----------------------------------------------------------

		static void Report(string tool, string what, bool ok) => Debug.Log($"Sanctuary test {tool}: {(ok ? "PASS" : "FAIL")} {what}");
		static float[,] Heights() => (float[,])MapScene.Heights.Clone();
		static bool Same(float[,] a, float[,] b) { for (int z = 0; z < a.GetLength(0); z++) for (int x = 0; x < a.GetLength(1); x++) if (a[z, x] != b[z, x]) return false; return true; }

		/// The largest difference between a cell's change and its mirror's
		/// (west/east), in metres.
		static float MirrorError(float[,] before, float[,] after)
		{
			int res = after.GetLength(0);
			float top = SanctuarySculpt.Top, m = 0;
			for (int z = 0; z < res; z++)
				for (int x = 0; x < res / 2; x++)
				{
					float a = after[z, x] - before[z, x], b = after[z, res - 1 - x] - before[z, res - 1 - x];
					m = Mathf.Max(m, Mathf.Abs(a - b) * top);
				}
			return m;
		}

		/// Largest change (m) at cells where `outside` says the edit can't reach.
		static float ChangeWhere(float[,] before, float[,] after, System.Func<Vector2, bool> outside)
		{
			int res = after.GetLength(0);
			float top = SanctuarySculpt.Top, cell = SanctuarySculpt.Cell, m = 0;
			for (int z = 0; z < res; z++)
				for (int x = 0; x < res; x++)
					if (outside(new Vector2(x * cell, z * cell))) m = Mathf.Max(m, Mathf.Abs(after[z, x] - before[z, x]) * top);
			return m;
		}

		static float DistToCurve(List<Vector2> pts, Vector2 q)
		{
			float best = float.MaxValue;
			for (int i = 0; i + 1 < pts.Count; i++)
			{
				Vector2 a = pts[i], d = pts[i + 1] - a;
				float t = d.sqrMagnitude > 0 ? Mathf.Clamp01(Vector2.Dot(q - a, d) / d.sqrMagnitude) : 0;
				best = Mathf.Min(best, Vector2.Distance(a + d * t, q));
			}
			return best;
		}

		static float At(float[,] h, Vector2 p) => SanctuarySculpt.HeightAt(h, p.x, p.y);

		// ---- splines ----------------------------------------------------------

		static Vector2 Splines()
		{
			const string T = "splines";
			float c = SanctuaryMapLoader.Size / 2f;
			var images = SanctuarySculpt.Images();
			var start = Heights();

			// a cliff west of the centre, high side to the west (left of a
			// curve running north), with its face painted
			var cliff = new TerrainSpline
			{
				Kind = SplineKind.Cliff, Height = 40, Width = 80, Soft = 0.45f, Rough = 0.4f, Seed = 3,
				Points = { new Vector2(c - 260, c - 180), new Vector2(c - 210, c), new Vector2(c - 250, c + 180) },
				Scales = { 1, 1, 1 }, FaceLayer = 5, TopLayer = -1, FootLayer = -1, PaintStrength = 1,
			};

			// preview leaves nothing behind
			SanctuarySculpt.BeginPreview(SanctuarySplines.Bounds(cliff, images));
			SanctuarySplines.Apply(cliff, images, false);
			SanctuarySculpt.ClearPreview();
			Report(T, "a preview clears back to the original ground", Same(MapScene.Heights, start));

			// how long a live preview takes: full detail, and the coarse one used while dragging
			{
				var box = SanctuarySplines.Bounds(cliff, images);
				var sw = System.Diagnostics.Stopwatch.StartNew();
				SanctuarySculpt.BeginPreview(box); SanctuarySplines.Apply(cliff, images, false, 1); SanctuarySculpt.ClearPreview();
				double full = sw.Elapsed.TotalMilliseconds; sw.Restart();
				SanctuarySculpt.BeginPreview(box); SanctuarySplines.Apply(cliff, images, false, 3); SanctuarySculpt.ClearPreview();
				double coarse = sw.Elapsed.TotalMilliseconds;
				Debug.Log($"Sanctuary test splines: preview of {box.width}x{box.height} cells x{images.Count}: full {full:0} ms, coarse (step 3) {coarse:0} ms");
				Report(T, "the coarse preview clears back too", Same(MapScene.Heights, start));
			}

			var map = MapScene.Current.map;
			var m1Before = map.TexturemapTex2.GetPixels();
			var b0 = Heights();
			SanctuarySculpt.RegisterUndo(true);
			var r = SanctuarySplines.Apply(cliff, images, true);
			SanctuarySculpt.FinishHeights(r);
			var a0 = Heights();

			// shape: well onto the high side it rose by the height, the low side stayed
			var pts = new List<Vector2>(); var sc = new List<float>();
			SanctuarySplines.Sample(cliff, pts, sc);
			Vector2 mid = pts[pts.Count / 2], dir = (pts[pts.Count / 2 + 1] - pts[pts.Count / 2 - 1]).normalized, left = new Vector2(-dir.y, dir.x);
			float rise = At(a0, mid + left * 45) - At(b0, mid + left * 45);
			float low = At(a0, mid - left * 45) - At(b0, mid - left * 45);
			Report(T, $"cliff: high side raised {rise:0.0} m (40 asked), low side {low:0.0} m", rise > 28 && rise < 46 && Mathf.Abs(low) < 2);
			// steepest drop across the face, over one metre
			float steep = 0;
			for (float s = -20; s <= 20; s += 1)
			{
				float d = At(a0, mid + left * (s + 0.5f)) - At(a0, mid + left * (s - 0.5f));
				steep = Mathf.Max(steep, Mathf.Atan(Mathf.Abs(d)) * Mathf.Rad2Deg);
			}
			Report(T, $"cliff face reaches {steep:0}°", steep > 40);
			float mirror = MirrorError(b0, a0);
			Report(T, $"cliff west and its mirror east match (max difference {mirror:0.0000} m)", mirror < 0.001f);
			float reach = SanctuarySplines.Reach(cliff) + 6;
			float outside = ChangeWhere(b0, a0, p => DistToCurve(pts, p) > reach && DistToCurve(pts, new Vector2(2 * c - p.x, p.y)) > reach);
			Report(T, $"ground beyond the cliff's reach unchanged (max {outside:0.000} m)", outside == 0);
			var m1After = map.TexturemapTex2.GetPixels();
			int painted = 0;
			for (int i = 0; i < m1After.Length; i++) if (m1After[i].r > m1Before[i].r + 0.2f) painted++;
			Report(T, $"cliff face painted layer 5 on {painted} mask pixels", painted > 50);

			// ridge, riverbed and path east-ish of the centre line (still west half)
			var kinds = new[]
			{
				new TerrainSpline { Kind = SplineKind.Ridge, Height = 50, Width = 120, Soft = 0.5f, Rough = 0.3f, Points = { new Vector2(c - 120, c - 300), new Vector2(c - 60, c - 220) } },
				new TerrainSpline { Kind = SplineKind.Riverbed, Height = 10, Width = 40, Soft = 0.6f, Rough = 0.3f, Points = { new Vector2(c - 400, c + 300), new Vector2(c - 300, c + 260), new Vector2(c - 200, c + 320) } },
				new TerrainSpline { Kind = SplineKind.Path, Height = 20, Width = 24, Soft = 0.5f, Rough = 0.1f, Points = { new Vector2(c - 420, c - 60), new Vector2(c - 330, c - 20), new Vector2(c - 300, c + 80) } },
			};
			foreach (var k in kinds)
			{
				var b = Heights();
				SanctuarySculpt.RegisterUndo(false);
				var rr = SanctuarySplines.Apply(k, images, false);
				SanctuarySculpt.FinishHeights(rr);
				var a = Heights();
				var kp = new List<Vector2>(); var ks = new List<float>();
				SanctuarySplines.Sample(k, kp, ks);
				float up = 0, down = 0;
				foreach (var p in kp) { float d = At(a, p) - At(b, p); up = Mathf.Max(up, d); down = Mathf.Min(down, d); }
				string what; bool ok;
				if (k.Kind == SplineKind.Ridge) { what = $"ridge crest raised up to {up:0.0} m (50 asked)"; ok = up > 35 && up < 55; }
				else if (k.Kind == SplineKind.Riverbed) { what = $"riverbed cut down to {-down:0.0} m (10 asked)"; ok = -down > 7 && -down < 12; }
				else
				{
					// the path's line: bumps along it (second differences) go down
					float Bumps(float[,] hh) { float s = 0; for (int i = 1; i + 1 < kp.Count; i += 1) s += Mathf.Abs(At(hh, kp[i - 1]) - 2 * At(hh, kp[i]) + At(hh, kp[i + 1])); return s; }
					float bb = Bumps(b), ba = Bumps(a);
					what = $"path levelled: bumps along it {bb:0.0} -> {ba:0.0}"; ok = ba < bb * 0.8f || bb < 0.5f;
				}
				float me = MirrorError(b, a);
				Report(T, what + $"; mirror difference {me:0.0000} m", ok && me < 0.001f);
			}

			// undo all four, redo all four
			var after = Heights();
			var masksAfter = map.TexturemapTex2.GetPixels();
			for (int i = 0; i < 4; i++) Undo.Current.DoUndo();
			bool masksBack = map.TexturemapTex2.GetPixels().SequenceEqual(m1Before);
			Report(T, "undo of all four restores the ground and the masks", Same(MapScene.Heights, start) && masksBack);
			for (int i = 0; i < 4; i++) Undo.Current.DoRedo();
			Report(T, "redo of all four restores the edits", Same(MapScene.Heights, after) && map.TexturemapTex2.GetPixels().SequenceEqual(masksAfter));

			SanctuarySculptPanel.ShowSpline(cliff, true);
			return mid + left * 60;
		}

		// ---- erosion ----------------------------------------------------------

		static Vector2 Erosion()
		{
			const string T = "erosion";
			float c = SanctuaryMapLoader.Size / 2f;
			var images = SanctuarySculpt.Images();
			var start = Heights();
			// a box west of the centre line, around a spawn or alloy spot if there is one
			var spotsAll = SanctuaryWeather.ProtectedSpots(new SanctuaryWeather.Request());
			Debug.Log($"Sanctuary test erosion: {spotsAll.Count} spawns and alloy spots on the map");
			// west of the centre line with room for the reach, so the copies don't meet
			var near = spotsAll.Where(s => s.x < c - 80).OrderBy(s => Vector2.Distance(s, new Vector2(c - 250, c))).FirstOrDefault();
			var centre = near != default ? near : new Vector2(c - 230, c);
			float east = Mathf.Min(centre.x + 100, c - 60);
			var box = new Rect(east - 240, centre.y - 120, 240, 240);
			var req = new SanctuaryWeather.Request { IsBox = true, Box = box, Time = 0.8f, Seed = 11 };

			SanctuarySculpt.RegisterUndo(false);
			var res = SanctuaryWeather.Apply(req, images);
			SanctuarySculpt.FinishHeights(res.Cells);
			var a = Heights();
			Debug.Log("Sanctuary test erosion: box " + res);
			Report(T, $"the box eroded: {res.Moved:0} m³ moved, cut up to {res.MaxCut:0.0} m", res.Moved > 50 && res.MaxCut > 0.2f);
			double pct = 100 * System.Math.Abs(res.Net) / System.Math.Max(1, res.Moved * images.Count);
			Report(T, $"volume kept: total changed by {res.Net:0.0} m³ of {res.Moved * images.Count:0} moved ({pct:0.000}%)", pct < 1);
			float mirror = MirrorError(start, a);
			Report(T, $"west box and its mirror match (max difference {mirror:0.0000} m)", mirror < 0.001f);
			var reach = SanctuaryWeather.Reach(req);
			float outside = ChangeWhere(start, a, p => !reach.Contains(p) && !reach.Contains(new Vector2(2 * c - p.x, p.y)));
			Report(T, $"ground outside the box's reach unchanged (max {outside:0.000} m)", outside == 0);
			// spawns and alloy spots inside the reach kept their ground
			int kept = 0, spots = 0;
			foreach (var s in SanctuaryWeather.ProtectedSpots(req))
			{
				if (!reach.Contains(s)) continue;
				spots++;
				float d = Mathf.Abs(At(a, s) - At(start, s));
				if (d < 0.01f) kept++;
				else Debug.Log($"Sanctuary test erosion: spot {s} moved {d:0.000} m");
			}
			Report(T, $"protected spots in reach kept their ground: {kept} of {spots}", kept == spots);

			// a brush dab with scree
			var b = Heights();
			var dab = new SanctuaryWeather.Request { Centre = new Vector2(c - 250, c + 250), Radius = 80, Time = 0.3f, TalusDeg = 32, ThermalPasses = 10, Seed = 12 };
			SanctuarySculpt.RegisterUndo(false);
			var rd = SanctuaryWeather.Apply(dab, images);
			SanctuarySculpt.FinishHeights(rd.Cells);
			var ad = Heights();
			double pd = 100 * System.Math.Abs(rd.Net) / System.Math.Max(1, rd.Moved * images.Count);
			Report(T, $"brush dab with scree: {rd.Moved:0} m³ moved, total changed {pd:0.000}%", rd.Moved > 5 && pd < 1);
			Report(T, $"brush dab mirrored exactly (max difference {MirrorError(b, ad):0.0000} m)", MirrorError(b, ad) < 0.001f);

			Undo.Current.DoUndo(); Undo.Current.DoUndo();
			Report(T, "undo restores the ground", Same(MapScene.Heights, start));
			Undo.Current.DoRedo(); Undo.Current.DoRedo();
			Report(T, "redo restores the erosion", Same(MapScene.Heights, ad));
			SanctuarySculptPanel.ShowErosionBox(box, "Weathered: " + res);
			return box.center;
		}

		// ---- paint ------------------------------------------------------------

		static Vector2 PaintTest()
		{
			const string T = "paint";
			float c = SanctuaryMapLoader.Size / 2f;
			var images = SanctuarySculpt.Images();
			var map = MapScene.Current.map;
			var m1 = map.TexturemapTex.GetPixels(); var m2 = map.TexturemapTex2.GetPixels();
			var rules = SanctuaryAutoPaint.DefaultRules();
			Debug.Log("Sanctuary test paint: rules " + string.Join("; ", rules.Select(r => $"layer {r.Layer} slope {r.SlopeMin}-{r.SlopeMax} height {r.HeightMin}-{r.HeightMax}")));
			var rock = rules.Last();

			// the rules on their own (no symmetry: this map isn't mirrored
			// west/east, and copies take the average of their sources)
			SymmetryWindow.SetSymmetry(0, 2);
			SanctuarySculpt.RegisterUndo(true);
			int n = SanctuaryAutoPaint.ApplyRules(rules, null, 24, SanctuarySculpt.Images());
			SymmetryWindow.SetSymmetry(1, 2);
			Report(T, $"rules painted {n} mask pixels", n > 1000);

			// steep ground shows the rock layer, flat ground doesn't
			var h = MapScene.Heights;
			int steepOk = 0, steep = 0, flatOk = 0, flat = 0;
			var tex = new[] { map.TexturemapTex, map.TexturemapTex2 };
			float Show(int layer, Vector2 p)
			{
				// what's left of `layer` after the layers above cover it
				float u = p.x / SanctuarySculpt.Size, v = 1 - p.y / SanctuarySculpt.Size;
				var a = tex[0].GetPixelBilinear(u, v); var b = tex[1].GetPixelBilinear(u, v);
				float[] w = { a.r, a.g, a.b, a.a, b.r, b.g, b.b, b.a };
				float s = layer == 0 ? 1 : w[layer - 1];
				for (int l = layer + 1; l <= 8; l++) s *= 1 - w[l - 1];
				return s;
			}
			var rnd = new System.Random(5);
			for (int i = 0; i < 4000 && (steep < 60 || flat < 60); i++)
			{
				var p = new Vector2((float)rnd.NextDouble() * SanctuarySculpt.Size, (float)rnd.NextDouble() * SanctuarySculpt.Size);
				SanctuaryAutoPaint.Signals(h, p, out float sl, out _, out _);
				if (sl > rock.SlopeMin + 8 && steep < 60) { steep++; if (Show(rock.Layer, p) > 0.6f) steepOk++; }
				else if (sl < 8 && flat < 60) { flat++; if (Show(rock.Layer, p) < 0.4f) flatOk++; }
			}
			Report(T, $"rock layer {rock.Layer} shows on {steepOk}/{steep} steep spots and stays off {flatOk}/{flat} flat ones", steep > 0 && steepOk >= steep * 0.85f && flatOk >= flat * 0.85f);

			// generated tint: whole map, mirror symmetric
			var tint = SanctuaryTerrainLook.Tint;
			if (tint == null) Report(T, "this map has no tint (skipped)", true);
			else
			{
				var t0 = tint.GetPixels32();
				SanctuarySculpt.RegisterUndo(false, tint: true);
				bool ok = SanctuaryAutoPaint.GenerateTint(new SanctuaryAutoPaint.TintSettings(), null, 24, images);
				var t1 = tint.GetPixels32();
				int changed = 0, asym = 0, tw = tint.width;
				for (int i = 0; i < t1.Length; i++)
				{
					if (t1[i].r != t0[i].r || t1[i].g != t0[i].g || t1[i].b != t0[i].b) changed++;
					int y = i / tw, x = i % tw, j = y * tw + (tw - 1 - x);
					if (Mathf.Abs(t1[i].r - t1[j].r) > 1 || Mathf.Abs(t1[i].g - t1[j].g) > 1 || Mathf.Abs(t1[i].b - t1[j].b) > 1) asym++;
				}
				Report(T, $"tint generated: {changed} of {t1.Length} pixels changed", ok && changed > t1.Length / 4);
				Report(T, $"tint is mirror symmetric ({asym} pixels differ by more than 1)", asym == 0);
				Undo.Current.DoUndo();
				var t2 = tint.GetPixels32();
				bool back = true;
				for (int i = 0; i < t2.Length && back; i++) back = t2[i].r == t0[i].r && t2[i].g == t0[i].g && t2[i].b == t0[i].b && t2[i].a == t0[i].a;
				Report(T, "undo restores the tint", back);
				Undo.Current.DoRedo();
			}
			Undo.Current.DoUndo();
			if (tint != null) Undo.Current.DoUndo();
			bool masksBack = map.TexturemapTex.GetPixels().SequenceEqual(m1) && map.TexturemapTex2.GetPixels().SequenceEqual(m2);
			Report(T, "undo restores the masks", masksBack);
			Undo.Current.DoRedo();
			if (tint != null) Undo.Current.DoRedo();
			SanctuarySculptPanel.ShowPaint(rules, $"Painted {n} mask pixels.");
			return new Vector2(c, c);
		}
	}
}
