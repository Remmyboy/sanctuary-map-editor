// -guideshots <folder>: screenshots of every panel for the user guide
// (docs/guide). With -sanmap it opens each rail tab, Sculpt tab, toolbar
// window and overlay in turn on the open map; without a map it takes the
// start screen and the New map dialog. Changes nothing on the map, then quits.
using System.Collections;
using System.IO;
using UnityEngine;

namespace Sanctuary
{
	public class SanctuaryGuideShots : MonoBehaviour
	{
		string dir;

		static int bootSym, bootAngles = 2;

		/// Opening a map applies its symmetry, which is saved for the user too: put theirs back.
		static void Quit()
		{
			SymmetryWindow.SetSymmetry(bootSym, bootAngles);
			OnEditorQuit.ForceQuit();
		}

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		static void Boot()
		{
			var a = System.Environment.GetCommandLineArgs();
			int i = System.Array.IndexOf(a, "-guideshots");
			if (i < 0 || i + 1 >= a.Length) return;
			bootSym = SymmetryWindow.GetSymmetryType(); bootAngles = SymmetryWindow.GetRotationSym();
			var go = new GameObject("SanctuaryGuideShots");
			DontDestroyOnLoad(go);
			go.AddComponent<SanctuaryGuideShots>().dir = a[i + 1];
		}

		IEnumerator Shot(string name)
		{
			yield return new WaitForSecondsRealtime(1.2f);
			yield return new WaitForEndOfFrame();
			ScreenCapture.CaptureScreenshot(Path.Combine(dir, name + ".png"));
			yield return new WaitForSecondsRealtime(0.6f);
			Debug.Log("Sanctuary guide shot " + name);
		}

		static void CloseAll()
		{
			SanctuarySculptPanel.Close();
			SanctuaryPropsPanel.Close();
			if (SanctuaryGeneratorPanel.IsOpen) SanctuaryGeneratorPanel.Toggle();
			SanctuaryToolbar.OpenWindow("None");
		}

		IEnumerator Start()
		{
			Directory.CreateDirectory(dir);
			bool withMap = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-sanmap") >= 0;
			if (!withMap)
			{
				yield return new WaitForSecondsRealtime(5);
				yield return Shot("start");
				AppMenu.instance?.OpenNewMap();
				yield return Shot("newmap");
				Quit();
				yield break;
			}
			float t0 = Time.realtimeSinceStartup;
			while (!(SanctuaryMapLoader.IsActive && SanctuaryMapLoader.Loaded) && Time.realtimeSinceStartup - t0 < 240) yield return null;
			yield return new WaitForSecondsRealtime(5);
			SanctuarySculptPanel.Ensure();
			float size = SanctuaryMapLoader.Size, c = size / 2;
			var edit = MapLuaParser.Current.EditMenu;

			void Look(Vector2 at, float dist, float pitch = -55)
			{
				var w = new Vector3(at.x / 10f, 0, (at.y - size) / 10f);
				w.y = MapScene.Current.Teren.SampleHeight(w);
				CameraControler.FocusCamera(w, Quaternion.Euler(pitch, 0, 0), dist);
			}

			Look(new Vector2(c, c), 95, -60);
			foreach (var tab in new[] { "Map", "Terrain", "Textures", "Markers" })
			{
				CloseAll();
				edit.ButtonFunction(tab);
				yield return Shot("tab-" + tab.ToLowerInvariant());
			}
			edit.ButtonFunction("Map");

			CloseAll(); SanctuaryPropsPanel.Toggle();
			yield return Shot("props");

			Look(new Vector2(c - 150, c), 60);
			string[] sculpt = { "stamps", "newstamp", "regenerate", "splines", "paint", "erosion" };
			for (int i = 0; i < sculpt.Length; i++)
			{
				CloseAll();
				if (i == 2) SanctuarySculptPanel.ShowArea(new SanctuaryAreaRegen.Request { Area = new Rect(c - 300, c - 120, 240, 240), Seed = 5, Biome = SanctuaryAreaRegen.GuessBiome() });
				else if (i == 3)
					SanctuarySculptPanel.ShowSpline(new TerrainSpline
					{
						Kind = SplineKind.Cliff, Points = { new Vector2(c - 260, c - 160), new Vector2(c - 200, c), new Vector2(c - 250, c + 160) },
						Scales = { 1, 1, 1 }, FaceLayer = 5,
					}, false);
				else if (i == 4) SanctuarySculptPanel.ShowPaint(SanctuaryAutoPaint.DefaultRules(), "");
				else if (i == 5) SanctuarySculptPanel.ShowErosionBox(new Rect(c - 300, c - 120, 240, 240), "");
				else SanctuarySculptPanel.Show(i);
				yield return Shot("sculpt-" + sculpt[i]);
			}
			SanctuarySculpt.ClearPreview();

			Look(new Vector2(c, c), 95, -60);
			CloseAll(); SanctuaryGeneratorPanel.Toggle();
			yield return Shot("generate");

			foreach (var w in new[] { "Lighting", "Tint", "Masks", "Decals", "Presets", "Detail" })
			{
				CloseAll();
				SanctuaryToolbar.OpenWindow(w);
				yield return Shot("toolbar-" + w.ToLowerInvariant());
			}
			CloseAll();

			SanctuaryPathability.SetMode(SanctuaryPathability.OverlayMode.Pathing);
			yield return Shot("overlay-pathing");
			SanctuaryPathability.SetMode(SanctuaryPathability.OverlayMode.Build);
			yield return Shot("overlay-build");
			SanctuaryPathability.SetMode(SanctuaryPathability.OverlayMode.Off);
			SanctuaryBeacons.Show(true);
			yield return Shot("points");
			SanctuaryBeacons.Show(false);

			var ms = MapScene.Current;
			ms.ToggleTexturesView(true); yield return Shot("view-untextured"); ms.ToggleTexturesView(false);
			ms.ToggleNormalsView(true); yield return Shot("view-normals"); ms.ToggleNormalsView(false);
			ms.ToggleMaskView(true); yield return Shot("view-layermask"); ms.ToggleMaskView(false);
			ms.ToogleGeneraldGrid(true); ms.ToogleCenterLines(true); yield return Shot("view-grid"); ms.ToogleGeneraldGrid(false); ms.ToogleCenterLines(false);

			Quit();
		}
	}
}
