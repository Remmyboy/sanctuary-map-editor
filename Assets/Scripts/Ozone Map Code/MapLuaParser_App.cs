using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public partial class MapLuaParser : MonoBehaviour
{

	static string[] Args;
	void Start () {
		Args = System.Environment.GetCommandLineArgs();

		// -setInstallationPath <Sanctuary install, engine or Sanctuary_Data folder>
		for (int i = 1; i < Args.Length - 1; i++)
			if (Args[i] == "-setInstallationPath")
				Sanctuary.SanctuaryPaths.SetEngineDir(Args[i + 1]);

		// -newmap <maps dir> <name> <playable m> <armies> <ground m> <water m or -1>
		for (int i = 1; i < Args.Length - 6; i++)
		{
			if (Args[i] == "-newmap")
			{
				var o = new Sanctuary.MapFormat.NewMapOptions
				{
					Name = Args[i + 2],
					PlayableWidth = int.Parse(Args[i + 3]), PlayableLength = int.Parse(Args[i + 3]),
					Armies = int.Parse(Args[i + 4]),
					GroundHeight = double.Parse(Args[i + 5], System.Globalization.CultureInfo.InvariantCulture),
				};
				double w = double.Parse(Args[i + 6], System.Globalization.CultureInfo.InvariantCulture);
				o.Water = w >= 0; o.WaterLevel = w;
				StartCoroutine(NewMapFromCommandLine(Args[i + 1], o));
				break;
			}
		}

		// -newmapui <name> <before png> <after png>: the New map window as the
		// start screen opens it, then its Create button's code, for the tests.
		for (int i = 1; i < Args.Length - 3; i++)
			if (Args[i] == "-newmapui") { StartCoroutine(NewMapUiTest(Args[i + 1], Args[i + 2], Args[i + 3])); break; }

		// -sanmap <folder or .sanmap> [-screenshot <png>] [-quit]
		for (int i = 1; i < Args.Length - 1; i++)
		{
			if (Args[i] == "-sanmap")
			{
				StartCoroutine(OpenSanmapFromCommandLine(Args[i + 1]));
				break;
			}
		}
	}

	IEnumerator NewMapFromCommandLine(string mapsDir, Sanctuary.MapFormat.NewMapOptions o)
	{
		yield return null;
		yield return null;
		yield return StartCoroutine(Sanctuary.SanctuaryNewMap.Create(mapsDir, o));
		for (int i = 1; i < Args.Length; i++)
			if (Args[i] == "-screenshot" && i + 1 < Args.Length)
			{
				for (int f = 0; f < 30; f++) yield return null;
				yield return new WaitForEndOfFrame();
				ScreenCapture.CaptureScreenshot(Args[i + 1]);
				yield return null; yield return null;
			}
		for (int i = 1; i < Args.Length; i++)
			if (Args[i] == "-quit") OnEditorQuit.ForceQuit();
	}

	IEnumerator NewMapUiTest(string name, string before, string after)
	{
		for (int f = 0; f < 60; f++) yield return null;
		AppMenu.instance.OpenNewMap();
		yield return null;
		var w = AppMenu.instance.NewMapWindow.GetComponentInChildren<EditMap.NewMap>(true);
		Sanctuary.SanctuaryNewMapDialog.Dump(AppMenu.instance.NewMapWindow.transform);
		Sanctuary.SanctuaryNewMapDialog.Dump(EditMenu.MapInfoMenu.transform);
		for (int f = 0; f < 20; f++) yield return null;
		yield return new WaitForEndOfFrame();
		ScreenCapture.CaptureScreenshot(before);
		yield return null; yield return null;
		w.Name.SetValue(name);
		w.Desc.SetValue("A test map");
		w.CreateMap();
		yield return null;
		while (LoadingMapProcess || SavingMapProcess) yield return null;
		for (int f = 0; f < 60; f++) yield return null;
		Debug.Log($"Sanctuary test newmapui: loaded {Sanctuary.SanctuaryMapLoader.IsActive}, folder {Sanctuary.SanctuaryMapLoader.Folder?.Directory}");
		yield return new WaitForEndOfFrame();
		ScreenCapture.CaptureScreenshot(after);
		yield return null; yield return null;
		OnEditorQuit.ForceQuit();
	}

	IEnumerator OpenSanmapFromCommandLine(string path)
	{
		// Let the preload scene and UI settle first.
		yield return null;
		yield return null;
		yield return StartCoroutine(Sanctuary.SanctuaryMapLoader.Load(path));

		string shot = null, saveTo = null, saveAs = null;
		bool quit = false, testEdit = false, menuSave = false;
		for (int i = 1; i < Args.Length; i++)
		{
			if (Args[i] == "-screenshot" && i + 1 < Args.Length) shot = Args[i + 1];
			if (Args[i] == "-saveto" && i + 1 < Args.Length) saveTo = Args[i + 1];
			if (Args[i] == "-saveas" && i + 1 < Args.Length) saveAs = Args[i + 1];
			if (Args[i] == "-menusave") menuSave = true;
			if (Args[i] == "-testedit") testEdit = true;
			if (Args[i] == "-testmarkers") Sanctuary.SanctuaryTestEdit.ApplyMarkers();
			if (Args[i] == "-testlayers") Sanctuary.SanctuaryTestEdit.ApplyLayers();
			if (Args[i] == "-testprops") Sanctuary.SanctuaryTestEdit.ApplyProps();
			if (Args[i] == "-teststamps") Sanctuary.SanctuaryTestEdit.ApplyStamps();
			if (Args[i] == "-testregen" && i + 1 < Args.Length) Sanctuary.SanctuaryTestEdit.ApplyRegen(Args[i + 1]);
			if (Args[i] == "-testtools") Sanctuary.SanctuaryTestEdit.ApplyTools();
			if (Args[i] == "-testplace") Sanctuary.SanctuaryTestEdit.ApplyPlace();
				if (Args[i] == "-testdrag") Sanctuary.SanctuaryTestEdit.ApplyDrag();
				if (Args[i] == "-testfeatures" && i + 1 < Args.Length) Sanctuary.SanctuaryTestEdit.ApplyFeatures(Args[i + 1]);
				if (Args[i] == "-points") Sanctuary.SanctuaryBeacons.Show(true);
				if (Args[i] == "-overlay" && i + 1 < Args.Length && System.Enum.TryParse(Args[i + 1], true, out Sanctuary.SanctuaryPathability.OverlayMode overlay))
					Sanctuary.SanctuaryPathability.SetMode(overlay);
				// -view grid,build,ai,lines,slope,mask3: editor overlays, for screenshots
				if (Args[i] == "-view" && i + 1 < Args.Length)
					foreach (var v in Args[i + 1].Split(','))
					{
						var ms = MapScene.Current;
						if (v == "grid") ms.ToogleGeneraldGrid(true);
						else if (v == "build") ms.ToogleBuildGrid(true);
						else if (v == "ai") ms.ToogleAIGrid(true);
						else if (v == "lines") ms.ToogleCenterLines(true);
						else if (v == "slope") ms.ToogleSlope(true);
						else if (v == "untextured") ms.ToggleTexturesView(true);
						else if (v == "normals") ms.ToggleNormalsView(true);
						else if (v == "layermask") ms.ToggleMaskView(true);
						else if (v == "noicons") Sanctuary.SanctuaryGameMarkers.AlloyIcons = false;
						else if (v == "nomarkers") Markers.MarkersControler.Current.MasterChains[0].gameObject.SetActive(false);
						else if (v.StartsWith("hide") && int.TryParse(v.Substring(4), out int hs)) ms.TerrainMaterial.SetInteger("_HideStratum" + hs, 1);
						else if (v.StartsWith("mask") && int.TryParse(v.Substring(4), out int st)) { ms.TerrainMaterial.SetInteger("_SelectedStratum", st); ms.ToggleMaskView(true); }
					}
				if (Args[i] == "-toolbarwindow" && i + 1 < Args.Length) Sanctuary.SanctuaryToolbar.OpenWindow(Args[i + 1]);
				if (Args[i] == "-testpreset" && i + 1 < Args.Length) Sanctuary.SanctuaryTestEdit.ApplyPreset(Args[i + 1]);
			if (Args[i] == "-quit") quit = true;
		}
		if (testEdit) Sanctuary.SanctuaryTestEdit.Apply();
		for (int i = 1; i < Args.Length - 1; i++)
			if (Args[i] == "-layercolours") Sanctuary.SanctuaryMapLoader.DumpLayerColours(Args[i + 1]);
		for (int i = 1; i < Args.Length - 1; i++)
			if (Args[i] == "-previewdebug")
			{
				for (int f = 0; f < 5; f++) yield return new WaitForEndOfFrame();
				var persp = MapScene.Current.PreviewRenderer.RenderPreview(0, 400, 400, false, false);
				CameraControler.SaveTexture(persp, Args[i + 1] + "-persp.png");
				yield return new WaitForEndOfFrame();
				Sanctuary.SanctuaryPreview.WriteTo(Sanctuary.SanctuaryMapLoader.Folder, Args[i + 1] + "-ortho.png");
				PreviewTex.PlainPreview = true;
				Sanctuary.SanctuaryPreview.WriteTo(Sanctuary.SanctuaryMapLoader.Folder, Args[i + 1] + "-plain.png");
				PreviewTex.PlainPreview = false;
			}
		if (saveTo != null && Sanctuary.SanctuaryMapLoader.IsActive)
			yield return StartCoroutine(Sanctuary.SanctuaryMapSaver.Save(saveTo));
		// The menu's own entry points, minus the dialogs.
		if (saveAs != null) { AppMenu.SaveSanctuaryMapTo(saveAs); yield return null; while (SavingMapProcess) yield return null; }
		if (menuSave) { SaveMap(); yield return null; while (SavingMapProcess) yield return null; }
		for (int i = 1; i < Args.Length - 1; i++)
			if (Args[i] == "-uidump") Sanctuary.SanctuaryUiTour.Dump(Args[i + 1]);
		for (int i = 1; i < Args.Length - 1; i++)
			if (Args[i] == "-uitour")
				yield return StartCoroutine(Sanctuary.SanctuaryUiTour.Run(Args[i + 1]));
		// -cam x,z,zoom,pitch,yaw (map metres, degrees), as -gen-cam
		for (int i = 1; i < Args.Length - 1; i++)
			if (Args[i] == "-cam")
			{
				var c = Args[i + 1].Split(',');
				if (c.Length == 5)
				{
					var v = new float[5];
					for (int k = 0; k < 5; k++) float.TryParse(c[k], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v[k]);
					float size = Sanctuary.SanctuaryMapLoader.Size;
					var at = new Vector3(v[0] / 10f, 0, (v[1] - size) / 10f);
					at.y = MapScene.Current.Teren.SampleHeight(at);
					CameraControler.FocusCamera(at, Quaternion.Euler(v[3], v[4], 0), v[2]);
				}
			}
		if (shot != null)
		{
			for (int f = 0; f < 30; f++) yield return null;
			yield return new WaitForEndOfFrame();
			ScreenCapture.CaptureScreenshot(shot);
			yield return null;
			yield return null;
			Debug.Log("Screenshot: " + shot);
		}
		if (quit) OnEditorQuit.ForceQuit();
	}

}
