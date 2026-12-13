using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// One-off scene surgery that turned the original editor into a Sanctuary-only
/// editor. Kept so the change is reviewable and repeatable:
///   Unity.exe -batchmode -quit -projectPath . -executeMethod StandaloneCleanup.Run
/// Objects scripts hold references to are deactivated, not destroyed, so no
/// field goes null; objects whose scripts are deleted are destroyed first.
public static class StandaloneCleanup
{
	const string UI = "Interface/MapEditorUI/";
	const string Menu = UI + "AppMenu/AppMenu/Popup/";
	const string Left = UI + "UiCore/EditingScreen/MenuLeft/";
	const string Prefs = UI + "Windows/Preferences/field1/";

	static readonly string[] Deactivate =
	{
		// Tool tabs whose edits a Sanctuary map does not store.
		Left + "SwitchButtons/LightingBttn",
		Left + "SwitchButtons/PropsBttn",
		Left + "SwitchButtons/DecalsBttn",
		Left + "SwitchButtons/UnitsBttn",
		// File: versioned map folders, launching the old game, the old preview render.
		Menu + "File/SaveAsNewVersion",
		Menu + "File/PlayMap",
		Menu + "File/Render",
		Menu + "File/line (1)",
		// Tools: browsers of the old game's env.scd / units.scd, the map vault uploader.
		Menu + "Tools/ResourceBrowser",
		Menu + "Tools/UnitBrowser",
		Menu + "Tools/Map Uploader",
		// View: the old AI intel grid.
		Menu + "View/AIIntelGridToggle",
		// Help: the original project's Discord, forum, wiki, Gaea tutorial.
		Menu + "Help/Discord",
		Menu + "Help/Forum",
		Menu + "Help/Wiki",
		Menu + "Help/Gaea",
		Menu + "Help/line (1)",
		// Map page: vault versioning, slot advice, the old shader and map-format version.
		Left + "Map/ToolPageGroup/Page_Map/field/Viewport/Pivot/Version",
		Left + "Map/ToolPageGroup/Page_Map/field/Viewport/Pivot/Tools/BoldLabel (1)",
		Left + "Map/ToolPageGroup/Page_Map/field/Viewport/Pivot/Other",
		// Water: the old wave generators.
		Left + "Terrain/ToolPageGroup/Water/field/Pivot/Waves",
		// Textures: the old terrain-shader texture generators (ran the Neroxis toolsuite).
		Left + "Textures/field/Viewport/Pivot/ToolPageGroup/Tools/ShaderSettings",
		Left + "Textures/field/Viewport/Pivot/ToolPageGroup/Tools/ShaderTools",
		// Preferences: the old data folder, maps folder and "play map" options.
		Prefs + "FafFolder",
		Prefs + "MapsFolder",
		Prefs + "PlayMap",
		// Splash: the original editor's logo.
		UI + "Background/Logo",
		// Textures: the old "Upper" macro layer (Sanctuary has base + 8 layers).
		Left + "Textures/field/Viewport/Pivot/Layers/StratumBttn",
	};

	/// Components whose scripts are deleted with this change: their objects go.
	static readonly string[] DestroyWithComponent = { "UploadMapPopUp", "NeroxisProcessRunner" };

	static readonly Dictionary<string, string> Relabel = new Dictionary<string, string>
	{
		{ Prefs + "FoldarName", "Sanctuary: Shattered Sun install folder" },
	};

	public static void Run()
	{
		foreach (var path in new[] { "Assets/MapEditor.unity", "Assets/Preload.unity" })
		{
			var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
			var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList();
			var byPath = new Dictionary<string, GameObject>();
			foreach (var t in all)
			{
				string p = PathOf(t);
				if (!byPath.ContainsKey(p)) byPath[p] = t.gameObject;
			}

			int off = 0, gone = 0, text = 0;
			// Every match, not just the first: the splash has two "Logo"s.
			foreach (var t in all)
			{
				if (t == null || !Deactivate.Contains(PathOf(t)) || !t.gameObject.activeSelf) continue;
				t.gameObject.SetActive(false);
				Record(t.gameObject);
				off++;
			}

			foreach (var t in all.ToList())
			{
				if (t == null) continue;
				foreach (var c in t.GetComponents<MonoBehaviour>())
					if (c != null && DestroyWithComponent.Contains(c.GetType().Name))
					{
						Object.DestroyImmediate(t.gameObject);
						gone++;
						break;
					}
			}

			foreach (var kv in Relabel)
				if (byPath.TryGetValue(kv.Key, out var go) && go != null)
				{
					var label = go.GetComponent<Text>();
					if (label != null) { label.text = kv.Value; Record(label); text++; }
				}

			// Splash credits: the editor this grew from, kept credited.
			foreach (var t in all)
			{
				if (t == null || PathOf(t).IndexOf("/Background/Credits", System.StringComparison.Ordinal) < 0) continue;
				var label = t.GetComponent<Text>();
				if (label == null) continue;
				string before = label.text;
				if (label.text.StartsWith("Made by")) label.text = "Sanctuary Map Editor";
				else if (label.text.StartsWith("Contributors")) label.text = "Based on the FA Forever Map Editor\nby ozonex and contributors (MIT)";
				else if (label.text.StartsWith("Thanks to")) label.text = "For Sanctuary: Shattered Sun";
				if (label.text != before) { Record(label); text++; }
			}

			// A title where the original editor's logo was.
			foreach (var t in all.ToList())
			{
				if (t == null || !PathOf(t).EndsWith("MapEditorUI/Background") || t.Find("SanctuaryTitle") != null) continue;
				var credits = t.GetComponentsInChildren<Text>(true).FirstOrDefault();
				var title = new GameObject("SanctuaryTitle", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text), typeof(Outline));
				title.transform.SetParent(t, false);
				var rt = (RectTransform)title.transform;
				rt.anchorMin = new Vector2(0.5f, 1f); rt.anchorMax = new Vector2(0.5f, 1f); rt.pivot = new Vector2(0.5f, 1f);
				rt.anchoredPosition = new Vector2(0, -120); rt.sizeDelta = new Vector2(1200, 260);
				var label = title.GetComponent<Text>();
				if (credits != null) label.font = credits.font;
				label.fontSize = 84; label.fontStyle = FontStyle.Bold; label.alignment = TextAnchor.UpperCenter;
				label.color = new Color(0.86f, 0.89f, 0.92f, 1f);
				label.text = "SANCTUARY\n<size=46>MAP EDITOR</size>";
				label.supportRichText = true; label.raycastTarget = false;
				title.GetComponent<Outline>().effectColor = new Color(0, 0, 0, 0.6f);
				text++;
			}

			EditorSceneManager.MarkSceneDirty(scene);
			EditorSceneManager.SaveScene(scene);
			Debug.Log($"StandaloneCleanup {path}: {off} deactivated, {gone} destroyed, {text} relabelled");
		}
	}

	/// Second step: the old game's systems themselves. Run before their scripts are
	/// deleted (objects are matched by component type name):
	///   Unity.exe -batchmode -quit -projectPath . -executeMethod StandaloneCleanup.RemoveFaSystems
	/// Destroys every object that exists only to host one of those systems, and
	/// strips the old decal renderer off the two cameras.
	static readonly string[] FaSystemHosts =
	{
		"UnitsInfo", "UnitsControler", "UnitBrowser",
		"PropsInfo", "PropsRenderer",
		"DecalsInfo", "DecalsControler", "OzoneDecal",
		"ResourceBrowser", "LightingInfo", "AdaptiveInfo", "WavesRenderer",
	};
	static readonly string[] FaComponentsOnly = { "OzoneDecalRenderer" };

	public static void RemoveFaSystems()
	{
		foreach (var path in new[] { "Assets/MapEditor.unity", "Assets/Preload.unity" })
		{
			var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
			int objects = 0, comps = 0;
			var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList();
			foreach (var t in all)
			{
				if (t == null) continue;
				var behaviours = t.GetComponents<MonoBehaviour>().Where(c => c != null).ToList();
				if (behaviours.Any(c => FaSystemHosts.Contains(c.GetType().Name)))
				{
					Debug.Log("RemoveFaSystems: destroy " + PathOf(t));
					Object.DestroyImmediate(t.gameObject);
					objects++;
					continue;
				}
				foreach (var c in behaviours.Where(c => FaComponentsOnly.Contains(c.GetType().Name)))
				{
					Debug.Log("RemoveFaSystems: strip " + c.GetType().Name + " from " + PathOf(t));
					Object.DestroyImmediate(c);
					comps++;
				}
			}
			EditorSceneManager.MarkSceneDirty(scene);
			EditorSceneManager.SaveScene(scene);
			Debug.Log($"RemoveFaSystems {path}: {objects} objects destroyed, {comps} components stripped");
		}
	}

	/// After the old scripts are deleted: unit/prop template objects go,
	/// and components left without a script are stripped elsewhere.
	///   Unity.exe -batchmode -quit -projectPath . -executeMethod StandaloneCleanup.RemoveMissingScripts
	static readonly string[] FaTemplates = { "UnitObject", "CreationUnitObject", "PropObject" };

	public static void RemoveMissingScripts()
	{
		foreach (var path in new[] { "Assets/MapEditor.unity", "Assets/Preload.unity" })
		{
			var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
			int objects = 0, comps = 0;
			foreach (var t in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList())
			{
				if (t == null) continue;
				int missing = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
				if (missing == 0) continue;
				if (FaTemplates.Contains(t.name))
				{
					Debug.Log("RemoveMissingScripts: destroy " + PathOf(t));
					Object.DestroyImmediate(t.gameObject);
					objects++;
				}
				else
				{
					Debug.Log($"RemoveMissingScripts: strip {missing} from " + PathOf(t));
					comps += GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
				}
			}
			EditorSceneManager.MarkSceneDirty(scene);
			EditorSceneManager.SaveScene(scene);
			Debug.Log($"RemoveMissingScripts {path}: {objects} objects destroyed, {comps} components stripped");
		}
	}

	/// Markers page: Sanctuary maps carry spawns and resource (alloy) spots.
	///   Unity.exe -batchmode -quit -projectPath . -executeMethod StandaloneCleanup.SanctuaryMarkers
	const string MarkersNone = Left + "Markers/ToolPageGroup/Markers/field/Pivot/None/";
	static readonly string[] FaMarkerControls =
	{
		"CreateNewField/field2/Hydro", "CreateNewField/field2/Camera", "CreateNewField/field2/Spawn Presset",
		"CreateNewField/field2/AI_Path", "CreateNewField/field2/AI_Combat", "CreateNewField/field2/AI_Defense",
		"CreateNewField/field2/AI_Expand", "CreateNewField/field2/AI_Experimental", "CreateNewField/field2/AI_Transport",
		"CreateNewField/field2/AI_Other",
		"AiMarkers_Path", "AiMarkers_Combat", "AiMarkers_Defense", "AiMarkers_Expand", "AiMarkers_Experimental",
		"AiMarkers_Rally", "AiMarkers_Other", "AiMarkers_All", "Presets", "CreateFromCamera",
	};

	public static void SanctuaryMarkers()
	{
		var scene = EditorSceneManager.OpenScene("Assets/MapEditor.unity", OpenSceneMode.Single);
		var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList();
		int off = 0, text = 0;
		foreach (var t in all)
		{
			string p = PathOf(t);
			if (!p.StartsWith(MarkersNone)) continue;
			string rel = p.Substring(MarkersNone.Length);
			if (FaMarkerControls.Contains(rel) && t.gameObject.activeSelf) { t.gameObject.SetActive(false); Record(t.gameObject); off++; }
			var label = t.GetComponent<Text>();
			if (label == null) continue;
			if (rel == "CreateNewField/field2/Blank/Text" && label.text != "Spawn") { label.text = "Spawn"; Record(label); text++; }
			if (rel == "CreateNewField/field2/Mass/Text" && label.text != "Alloy") { label.text = "Alloy"; Record(label); text++; }
		}
		EditorSceneManager.MarkSceneDirty(scene);
		EditorSceneManager.SaveScene(scene);
		Debug.Log($"SanctuaryMarkers: {off} deactivated, {text} relabelled");
	}

	/// Third pass, from clicking through every tab (-uitour): old-game-only
	/// controls still shown, and old wording.
	///   Unity.exe -batchmode -quit -projectPath . -executeMethod StandaloneCleanup.SanctuaryUiPass
	static readonly string[] FaControlsShown =
	{
		// Map > General: old army-ID renumbering and no-rush offsets.
		Left + "Map/ToolPageGroup/Page_Map/field/Viewport/Pivot/Tools",
		// Terrain > Water: old water shader inputs (cubemap, ramp, wave normal
		// maps) and its settings files. A .sanmap stores the elevations only.
		Left + "Terrain/ToolPageGroup/Water/field/Pivot/Basic/WaterSettings/Light Settings",
		Left + "Terrain/ToolPageGroup/Water/field/Pivot/Basic/WaterSettings/Materials",
		Left + "Terrain/ToolPageGroup/Water/field/Pivot/Basic/WaterSettings/OceanWaves",
		Left + "Terrain/ToolPageGroup/Water/field/Pivot/Tools",
		Left + "Terrain/ToolPageGroup/Water/field/Pivot/Basic/WaterSettings/UseLightingSettingsToggle",
		Left + "Terrain/ToolPageGroup/Water/field/Pivot/Basic/WaterSettings/AdvancedWaterToggle",
		// Markers: old marker files and AI marker renaming.
		Left + "Markers/ToolPageGroup/Markers/field/Pivot/BtnSmall",
		Left + "Markers/ToolPageGroup/Markers/field/Pivot/BtnSmall (1)",
		Left + "Markers/ToolPageGroup/Markers/field/Pivot/BtnSmall (2)",
	};

	/// Marker layer toggles for the old AI path and zone markers.
	static readonly string[] FaMarkerLayers =
	{
		"Paths", "Land path nodes", "Amphibious path nodes", "Naval path nodes", "Air path nodes", "All connections",
		"AI", "Combat zone", "Defense point", "Expansion", "Protected experimental", "Rally point", "Other",
		"Camera",
	};

	static readonly Dictionary<string, string> Rewords = new Dictionary<string, string>
	{
		{ "FAF map editor", "the map editor" },
		{ "oGrid", "Grid" },
	};

	public static void SanctuaryUiPass()
	{
		var scene = EditorSceneManager.OpenScene("Assets/MapEditor.unity", OpenSceneMode.Single);
		var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList();
		int off = 0, text = 0;
		const string layers = Left + "Markers/ToolPageGroup/Layers/OptionGroup/LayersList/";
		foreach (var t in all)
		{
			string p = PathOf(t);
			bool hide = FaControlsShown.Contains(p);
			if (!hide && p.StartsWith(layers) && p.IndexOf('/', layers.Length) < 0)
			{
				var label = t.GetComponentsInChildren<Text>(true).FirstOrDefault();
				hide = label != null && FaMarkerLayers.Contains(label.text.Trim());
			}
			if (hide && t.gameObject.activeSelf) { t.gameObject.SetActive(false); Record(t.gameObject); off++; }
			// Spawns are the editor's blank markers.
			if (p == layers + "Blank/Label" && t.GetComponent<Text>() is Text blank && blank.text != "Spawns") { blank.text = "Spawns"; Record(blank); text++; }
		}
		foreach (var label in all.Select(t => t.GetComponent<Text>()).Where(l => l != null))
		{
			string before = label.text;
			foreach (var kv in Rewords) label.text = label.text.Replace(kv.Key, kv.Value);
			if (label.text != before) { Record(label); text++; }
		}
		foreach (var p in FaControlsShown)
			if (!all.Any(t => PathOf(t) == p)) Debug.LogWarning("SanctuaryUiPass: not found " + p);
		EditorSceneManager.MarkSceneDirty(scene);
		EditorSceneManager.SaveScene(scene);
		Debug.Log($"SanctuaryUiPass: {off} deactivated, {text} reworded");
	}

	/// Changes to objects inside a prefab instance are dropped on save
	/// unless recorded as overrides (the splash Background is a prefab).
	static void Record(Object o)
	{
		if (PrefabUtility.IsPartOfPrefabInstance(o))
			PrefabUtility.RecordPrefabInstancePropertyModifications(o);
		EditorUtility.SetDirty(o);
	}

	static string PathOf(Transform t)
	{
		string p = t.name;
		for (var x = t.parent; x != null; x = x.parent) p = x.name + "/" + p;
		return p;
	}
}
