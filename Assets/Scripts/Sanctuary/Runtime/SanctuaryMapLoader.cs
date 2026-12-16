// Opens a Sanctuary map folder in the editor.
//
// The editor's state keeps the original editor's shape (ScenarioLua, SaveLua markers,
// a HazardX Map). Rather than rewrite every tool, the loader fills that state
// from the .sanmap the way NewMap fills it for a blank map, and keeps the
// SanMapFolder alongside so saving can write back everything the editor does
// not model.
//
// Coordinates. Sanctuary world: x east, z north, origin at the south-west
// corner, metres. Editor: the original map coordinates (x east, z measured from the
// NORTH edge, metres), shown at 1/10 scale with world z = -mapZ/10. So
// faZ = length - sanZ, heights are metres in both, and the heightmap rows line
// up as they are (file row 0 is the north edge in both formats).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using MapLua;
using Newtonsoft.Json.Linq;
using Sanctuary.MapFormat;
using UnityEngine;

namespace Sanctuary
{
	public static class SanctuaryMapLoader
	{
		/// The open Sanctuary map, or null when no Sanctuary map is open.
		public static SanMapFolder Folder { get; private set; }
		public static bool IsActive => Folder != null;

		/// Terrain extent in metres the editor uses (heightmap resolution - 1).
		public static int Size { get; private set; }

		/// Marker name -> the .sanmap marker type it was loaded from, for saving.
		public static readonly Dictionary<string, string> MarkerSourceType = new Dictionary<string, string>();

		/// Unity terrain heights right after load (see MapScene.LoadHeights).
		public static float[,] TerrainAtLoad;

		public static void Clear()
		{
			SanctuaryProps.Clear();
			SanctuaryPropsPanel.Close();
			SanctuarySculpt.DropPreview();
			SanctuarySculptPanel.Close();
			Folder = null;
			MarkerSourceType.Clear();
			TerrainAtLoad = null;
		}

		/// Name prefix for a marker created in the editor, or null to use the
		/// editor's own naming. Spawns are "Army_"; resource spots copy the
		/// prefix of the map's first resource marker ("Alloys_" on converted
		/// maps, "AlloyMarker_" on the developers').
		public static string NewMarkerPrefix(SaveLua.Marker.MarkerTypes type)
		{
			if (!IsActive) return null;
			var m = Folder.Map;
			if (type == SaveLua.Marker.MarkerTypes.BlankMarker)
			{
				// The map's own spelling: Army_ on the developers' maps, ARMY_ on converted ones.
				foreach (var kv in m.GetMarkers("Spawn"))
				{
					string p = PrefixOf(kv.Key);
					if (p.Length > 0) return p;
				}
				return "Army_";
			}
			if (type != SaveLua.Marker.MarkerTypes.Mass && type != SaveLua.Marker.MarkerTypes.Hydrocarbon) return null;
			foreach (var t in m.MarkerTypes)
			{
				if (!m.IsResourceMarkerType(t)) continue;
				foreach (var kv in m.GetMarkers(t))
				{
					string p = PrefixOf(kv.Key);
					if (p.Length > 0) return p;
				}
			}
			return "Alloys_";
		}

		static string PrefixOf(string name)
		{
			string p = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
			return p.Length == 0 || p.EndsWith("_") || p.EndsWith(" ") ? p : p + "_";
		}

		/// Lowest prefix+n not used by any marker, ignoring case (the game and
		/// the saver match spawn and army names case-insensitively).
		public static string LowestFreeName(string prefix)
		{
			var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var mk in MapLuaParser.Current.SaveLuaFile.Data.MasterChains[0].Markers) taken.Add(mk.Name);
			foreach (var a in Folder.Map.ArmyNames) taken.Add(a);
			int n = 1;
			while (taken.Contains(prefix + n)) n++;
			return prefix + n;
		}

		public static bool IsSanmapPath(string path) =>
			!string.IsNullOrEmpty(path) &&
			(path.EndsWith(SanMapDocument.Extension, StringComparison.OrdinalIgnoreCase) ||
			 (Directory.Exists(path) && Directory.GetFiles(path, "*" + SanMapDocument.Extension).Length > 0));

		public static double SanZToFa(double z) => Size - z;

		// ---- load -------------------------------------------------------

		/// True once a load has finished (markers, props and all).
		public static bool Loaded { get; private set; }

		public static IEnumerator Load(string path)
		{
			Loaded = false;
			var parser = MapLuaParser.Current;
			while (MapLuaParser.SavingMapProcess) yield return null;

			SanMapFolder folder;
			try { folder = SanMapFolder.Open(path); }
			catch (Exception e)
			{
				parser.ReturnLoadingWithError("Cannot open Sanctuary map:\n" + path + "\n" + e.Message);
				yield break;
			}
			var m = folder.Map;
			int res = m.HeightmapResolution;
			if (!SanHeightmap.IsValidResolution(res))
			{
				parser.ReturnLoadingWithError($"{folder.FolderName}: heightmap resolution {res} is not 2^n+1");
				yield break;
			}

			MapLuaParser.LoadingMapProcess = true;
			MapScene.Current.UnloadMap();
			parser.ResetUI();
			parser.SaveLuaFile.Unload();
			Undo.Current.Clear();

			Clear();
			Folder = folder;
			Size = res - 1;
			SanctuaryShell.MarkSaved();

			parser.FolderName = folder.FolderName;
			parser.ScenarioFileName = folder.FolderName;
			parser.FolderParentPath = Path.GetDirectoryName(folder.Directory).Replace('\\', '/') + "/";

			LoadRecentMaps.MoveLastMaps(folder.FolderName, folder.FolderName, parser.FolderParentPath);
			parser.InfoPopup.Show(true, "Loading map...\n(" + folder.FolderName + ")");
			parser.EditMenu.gameObject.SetActive(true);
			parser.Background.SetActive(false);
			yield return null;

			// ---- scenario: name, size, armies --------------------------
			var sc = new ScenarioLua.ScenarioInfo();
			sc.Configurations = new ScenarioLua.Configuration[1];
			sc.Configurations[0] = new ScenarioLua.Configuration { name = "standard" };
			sc.Configurations[0].Teams = new ScenarioLua.Team[1];
			sc.Configurations[0].Teams[0] = new ScenarioLua.Team { name = "FFA", Armys = new List<ScenarioLua.Army>() };
			sc.Configurations[0].ExtraArmys = new List<ScenarioLua.Army>();
			sc.Configurations[0].factions = new ScenarioLua.Factions[0];
			sc.starts = true;
			sc.name = m.Name ?? folder.FolderName;
			sc.description = folder.Description;
			sc.type = "skirmish";
			sc.Size = new[] { Size, Size };
			sc.map = folder.SanmapPath.Replace('\\', '/');
			sc.save = sc.map;
			sc.script = sc.map;
			sc.map_version = m.MapVersion;
			foreach (var a in m.ArmyNames)
			{
				var list = a.StartsWith("NEUTRAL", StringComparison.OrdinalIgnoreCase)
					? sc.Configurations[0].ExtraArmys
					: sc.Configurations[0].Teams[0].Armys;
				list.Add(new ScenarioLua.Army(a));
			}
			parser.ScenarioLuaFile.Data = sc;

			parser.MapCenterPoint = new Vector3(Size / 20f, 0, -Size / 20f);
			CameraControler.Current.MapSize = Size;
			CameraControler.Current.RestartCam();

			// ---- terrain -----------------------------------------------
			parser.InfoPopup.Show(true, "Loading map...\n( heightmap " + res + " )");
			yield return null;
			SanHeightmap heights;
			try { heights = folder.Heightmap; }
			catch (Exception e)
			{
				Fail(parser, "heightmap: " + e.Message);
				yield break;
			}

			ReadDisplayArgs();
			var map = new Map(Size, Size, 0, m.HasWater, 0, 0, 0);
			map.TerrainShader = "TTerrainXP";
			map.Water.HasWater = m.HasWater;
			map.Water.Elevation = (float)m.WaterLevel;
			// The water shader tints water by depth between these levels. The
			// map's waterDepth (1-2.5 m) is a shore setting, not the sea's
			// depth; spanning to the actual sea floor gives the light shelves
			// and dark open water of the game's previews.
			float floor = LowestHeight(heights, m.Height);
			float span = Mathf.Max(4f, (float)m.WaterLevel - floor);
			map.Water.ElevationDeep = (float)m.WaterLevel - span * WaterDeepShare;
			map.Water.ElevationAbyss = (float)m.WaterLevel - span;
			// Depth tint for the water shader: lerp toward this colour by
			// depth, clamped to ColorLerp.
			map.Water.SurfaceColor = new Vector3(WaterColor.r, WaterColor.g, WaterColor.b);
			map.Water.ColorLerp = new Vector2(WaterLerpMin, WaterLerpMax);
			MapScene.Current.map = map;

			parser.InfoPopup.Show(true, "Loading map...\n( textures )");
			yield return null;
			MapScene.Current.ApplyLoadedMap();
			CameraControler.Current.RestartCam();
			yield return null;
			var ter = MapScene.Current.Teren;
			Debug.Log($"Sanctuary terrain: pos {ter.transform.position} size {ter.terrainData.size} res {ter.terrainData.heightmapResolution}; camera {Camera.main?.transform.position} looking {Camera.main?.transform.forward}");

			// ---- markers and playable area ------------------------------
			parser.SaveLuaFile.Data = new SaveLua.Scenario();
			var markers = parser.SaveLuaFile.Data.MasterChains[0].Markers = new List<SaveLua.Marker>();
			var armySet = new HashSet<string>(m.ArmyNames, StringComparer.OrdinalIgnoreCase);
			foreach (var type in m.MarkerTypes)
			{
				bool resource = m.IsResourceMarkerType(type);
				foreach (var kv in m.GetMarkers(type))
				{
					SaveLua.Marker.MarkerTypes mt;
					if (resource) mt = SaveLua.Marker.MarkerTypes.Mass;
					else if (string.Equals(type, "Spawn", StringComparison.OrdinalIgnoreCase)) mt = SaveLua.Marker.MarkerTypes.BlankMarker;
					else mt = SaveLua.Marker.MarkerTypes.BlankMarker;

					// Spawn names follow their army's spelling so the editor
					// pairs them.
					string name = kv.Key;
					if (mt == SaveLua.Marker.MarkerTypes.BlankMarker)
						foreach (var a in m.ArmyNames)
							if (string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) { name = a; break; }

					var marker = new SaveLua.Marker(mt, name);
					var p = kv.Value.Position;
					marker.position = new Vector3((float)p.X, (float)p.Y, (float)SanZToFa(p.Z));
					markers.Add(marker);
					MarkerSourceType[marker.Name] = type;
				}
			}

			var area = m.PlayableArea;
			if (area != null)
			{
				parser.SaveLuaFile.Data.areas = new SaveLua.Areas[1];
				parser.SaveLuaFile.Data.areas[0] = new SaveLua.Areas
				{
					Name = SanMapDocument.PlayableAreaKey,
					// Editor areas are corner pairs (x0, y0, x1, y1), y from the north edge.
					rectangle = new Rect((float)area.X, (float)SanZToFa(area.Y + area.Height),
						(float)(area.X + area.Width), (float)SanZToFa(area.Y)),
				};
			}
			else parser.SaveLuaFile.Data.areas = new SaveLua.Areas[0];

			SanctuaryGameMarkers.Apply();
			Markers.MarkersControler.LoadMarkers();
			yield return null;

			parser.InfoPopup.Show(true, "Loading map...\n( props )");
			yield return null;
			SanctuaryProps.LoadFromMap(m);
			SanctuaryPropsPanel.Ensure();
			SanctuarySculptPanel.Ensure();
			SanctuaryToolbar.Ensure();

			// ---- done ---------------------------------------------------
			var problems = folder.Validate();
			parser.InfoPopup.Show(false);
			WindowStateSever.WindowStateSaver.ChangeWindowName(folder.FolderName);
			MapLuaParser.LoadingMapProcess = false;
			RenderMarkersConnections.Current.UpdateConnections();
			SanctuaryNewMapDialog.AuthorDirty = false;
			parser.EditMenu.Categorys[0].GetComponent<EditMap.MapInfo>().UpdateFields();
			parser.UpdateArea();
			LogMarkerFit();
			parser.EditMenu?.EditTerrain?.FitHeightRange();
			// The layer textures were copied for thumbnails and painting;
			// their bundle originals go unless the terrain draws them.
			SanGamedata.FreeUnused();

			SanctuaryEditorSettings.Apply(folder.Directory);
			string msg = $"Sanctuary map loaded: {folder.FolderName}\n{m.ArmyNames.Count} armies, {markers.Count} markers, {Size} m, {m.Height} m tall";
			if (problems.Count > 0) msg += "\n" + string.Join("\n", problems);
			Debug.Log(msg);
			GenericInfoPopup.ShowInfo(msg);
			Loaded = true;
			MapLuaParser.OnMapLoaded?.Invoke();
		}

		static void Fail(MapLuaParser parser, string error)
		{
			Clear();
			MapLuaParser.LoadingMapProcess = false;
			parser.InfoPopup.Show(false);
			parser.ResetUI();
			parser.ReturnLoadingWithError(error);
		}

		/// Re-applies the map's lighting values (after the Lighting & water
		/// window changes them).
		public static void RefreshLighting()
		{
			if (Folder == null || MapScene.Current == null) return;
			MapScene.Current.UpdateLighting();
		}

		/// Water display (editor water shader): colour approached with depth, the
		/// clamp of that blend, and where "deep" starts as a share of the
		/// water column. Read off The Forge's preview: open sea ~(30,61,69),
		/// shelves ~(65,92,102).
		public static Color WaterColor = new Color(0.10f, 0.22f, 0.25f);
		public static float WaterLerpMin = 0.6f, WaterLerpMax = 0.95f, WaterDeepShare = 0.2f;

		static float LowestHeight(SanHeightmap h, int mapHeight)
		{
			ushort lo = ushort.MaxValue;
			foreach (var v in h.Raw) if (v < lo) lo = v;
			return lo / SanHeightmap.RawScale * mapHeight;
		}

		static void ReadDisplayArgs()
		{
			var a = Environment.GetCommandLineArgs();
			if (Array.IndexOf(a, "-fow") >= 0) SanctuaryLighting.FogOfWar = true;
			for (int i = 0; i < a.Length - 1; i++)
			{
				if (a[i] == "-waterlerp") float.TryParse(a[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out WaterLerpMax);
				if (a[i] == "-waterlerpmin") float.TryParse(a[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out WaterLerpMin);
				if (a[i] == "-waterdeep") float.TryParse(a[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out WaterDeepShare);
			}
		}

		static Texture2D calmWave;

		/// Flat wave normal with zero alpha. The water shader turns the
		/// summed alpha of its four wave textures into white crests, so the
		/// usual flat normal (alpha 0.5) paints the whole sea white.
		public static Texture2D CalmWaveNormal()
		{
			if (calmWave != null) return calmWave;
			calmWave = new Texture2D(4, 4, TextureFormat.RGBA32, false, true) { name = "SanctuaryCalmWave" };
			var px = new Color32[16];
			for (int i = 0; i < 16; i++) px[i] = new Color32(128, 128, 255, 0);
			calmWave.SetPixels32(px);
			calmWave.Apply();
			return calmWave;
		}

		static Texture2D waterRamp;

		/// Shore-to-deep colour ramp for the water shader (u = depth).
		/// Colours are picked to read like the game's sea in its previews;
		/// the real water shading is phase 4.
		public static Texture2D WaterRamp()
		{
			if (waterRamp != null) return waterRamp;
			var shallow = new Color(0.36f, 0.55f, 0.56f, 0.35f);
			var mid = new Color(0.17f, 0.36f, 0.42f, 0.75f);
			var deep = new Color(0.08f, 0.20f, 0.28f, 0.95f);
			waterRamp = new Texture2D(256, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "SanctuaryWaterRamp" };
			for (int x = 0; x < 256; x++)
			{
				float t = x / 255f;
				waterRamp.SetPixel(x, 0, t < 0.4f ? Color.Lerp(shallow, mid, t / 0.4f) : Color.Lerp(mid, deep, (t - 0.4f) / 0.6f));
			}
			waterRamp.Apply();
			return waterRamp;
		}

		// ---- stratum textures -------------------------------------------

		static Texture2D clear;

		/// Called by MapScene.LoadStratumScdTextures in place of the old
		/// gamedata path. Sanctuary has 9 layers (0 = base, 1-8 masked); the
		/// editor has 10 (9 = the old "upper" macro layer), which stays empty.
		public static void ApplyStratumTextures()
		{
			var ed = MapScene.Current;
			var m = Folder.Map;
			var map = ed.map;

			while (map.Layers.Count < ed.Textures.Length) map.Layers.Add(new Layer());

			for (int i = 0; i < ed.Textures.Length; i++)
			{
				var tex = ed.Textures[i];
				if (i >= SanMapDocument.StratumCount)
				{
					if (clear == null)
					{
						clear = new Texture2D(4, 4, TextureFormat.RGBA32, false);
						var px = new Color32[16];
						clear.SetPixels32(px);
						clear.Apply();
					}
					tex.Albedo = clear;
					tex.Normal = GetGamedataFile.emptyNormalTexture;
					tex.AlbedoPath = tex.NormalPath = "";
					tex.AlbedoScale = tex.NormalScale = 1000;
					map.Layers[i].PathTexture = map.Layers[i].PathNormalmap = "";
					continue;
				}

				string albedo = m.GetStratumTexture(i, "albedo");
				string normal = m.GetStratumTexture(i, "normal");
				var layer = m.StratumLayers[i];
				float tile = 10f;
				var ts = layer?["tileSize"];
				if (ts != null && ts["x"] != null) tile = Mathf.Max(0.5f, ts.Value<float>("x"));

				tex.AlbedoPath = albedo ?? "";
				tex.NormalPath = normal ?? "";
				tex.AlbedoScale = tile;
				tex.NormalScale = tile;
				tex.Albedo = SanGamedata.LoadTexture(albedo, false) ?? Texture2D.grayTexture;
				tex.Normal = SanGamedata.LoadTexture(normal, true) ?? GetGamedataFile.emptyNormalTexture;
				if (tex.Albedo.mipmapCount <= 1 && tex.Albedo.width > 4) tex.Albedo = GetGamedataFile.ConvertWithMipmaps(tex.Albedo);

				map.Layers[i].PathTexture = tex.AlbedoPath;
				map.Layers[i].PathNormalmap = tex.NormalPath;
				map.Layers[i].ScaleTexture = tile;
				map.Layers[i].ScaleNormalmap = tile;
			}

			BakeDiffuseRemap(ed, m);

			// Splat masks: stratums_1_4 RGBA = layers 1-4, stratums_5_8 = 5-8,
			// the same packing as the old two texture maps.
			try
			{
				// North in row 0, as the terrain shader and painter expect (the
				// first version left them south-up: every layer drew mirrored
				// north-south - rock off its cliffs, sand off its beaches).
				map.TexturemapTex = SanGamedata.TgaToTexture(Folder.GetTexture("stratums_1_4"), true, false, northUp: true);
				map.TexturemapTex2 = SanGamedata.TgaToTexture(Folder.GetTexture("stratums_5_8"), true, false, northUp: true);
			}
			catch (Exception e)
			{
				Debug.LogError("Stratum masks: " + e.Message);
			}
			SanctuaryTerrainLook.Load(Folder);
			SanctuaryHdrpTerrain.ApplyMap(Folder);
		}

		/// The game draws each stratum as albedo x diffuseRemap: the remap
		/// carries most of a layer's colour (the Forge's sand texture is near
		/// white, its remap a dark tan). The Textures tab's layer thumbnails
		/// show that product, baked here. The terrain itself is drawn by the
		/// game's material from the raw textures (SanctuaryHdrpTerrain), and
		/// the textures written back on save are untouched.
		static void BakeDiffuseRemap(MapScene ed, SanMapDocument m)
		{
			int n = Mathf.Min(SanMapDocument.StratumCount, ed.Textures.Length), baked = 0;
			for (int i = 0; i < n; i++)
				if (BakeLayer(i)) baked++;
			Debug.Log($"Sanctuary diffuseRemap baked into {baked} layers");
		}

		/// The layer's thumbnail albedo: the raw texture times its diffuseRemap,
		/// in linear light. Called on load, after a
		/// texture or tint change, and when undo reloads a layer. Returns false
		/// when the layer has no texture or remap to bake.
		public static bool BakeLayer(int i)
		{
			var ed = MapScene.Current;
			var m = Folder?.Map;
			if (m == null || i < 0 || i >= SanMapDocument.StratumCount || i >= ed.Textures.Length) return false;
			var src = ed.Textures[i].Albedo;
			var r = m.StratumLayers?[i]?["diffuseRemap"] as JObject;
			if (src == null || r == null || string.IsNullOrEmpty(m.GetStratumTexture(i, "albedo")) || !src.isReadable) return false;
			var remap = new Color(r.Value<float>("r"), r.Value<float>("g"), r.Value<float>("b"), 1);
			// The game's RTS/TerrainLit draws a layer as albedo x 2 x
			// diffuseRemap in linear light; the thumbnail is kept at half that
			// (albedo x remap) so bright layers don't clip.
			Color k = remap;
			// Alpha: the layer's height for the game's height blend - its
			// mask texture's blue channel through maskRemapMin/Max.z.
			var heights = LayerHeights(m, i, src.width, src.height);
			// diffuseRemap is a linear-light multiplier (the game's editor
			// stores colour.linear into it; the shader gets it as
			// _DiffuseRemapScale), so the product is taken in linear and
			// converted back. Multiplying sRGB values by it - the first
			// version - crushed dark remaps: The Forge's sand (0.26) came
			// out dark brown where the game draws it pale.
			var px = src.GetPixels(0);
			for (int p = 0; p < px.Length; p++)
			{
				var c = px[p].linear;
				var o = new Color(c.r * k.r, c.g * k.g, c.b * k.b, 1f).gamma;
				px[p] = new Color(Mathf.Clamp01(o.r), Mathf.Clamp01(o.g), Mathf.Clamp01(o.b), heights == null ? 0.5f : heights[p]);
			}
			var baked = new Texture2D(src.width, src.height, TextureFormat.RGBA32, true, false)
			{
				name = src.name + " (remap)", wrapMode = TextureWrapMode.Repeat, anisoLevel = 4, filterMode = FilterMode.Trilinear,
			};
			baked.SetPixels(px, 0);
			baked.Apply(true);
			ed.Textures[i].Albedo = baked;
			return true;
		}

		/// For tuning the generator's preview colours (-layercolours FILE):
		/// each layer's mean colour as the game draws it (albedo x 2 x remap,
		/// from the baked thumbnail), in sRGB 0-255, one line per layer.
		public static void DumpLayerColours(string file)
		{
			var ed = MapScene.Current;
			var lines = new List<string>();
			for (int i = 0; i < Mathf.Min(SanMapDocument.StratumCount, ed.Textures.Length); i++)
			{
				var t = ed.Textures[i].Albedo;
				if (t == null || !t.isReadable || string.IsNullOrEmpty(Folder.Map.GetStratumTexture(i, "albedo"))) { lines.Add(i + " none"); continue; }
				var px = t.GetPixels(Mathf.Min(2, t.mipmapCount - 1));
				double r = 0, g = 0, b = 0;
				foreach (var c in px) { var l = c.linear; r += l.r; g += l.g; b += l.b; }
				var mean = new Color((float)(2 * r / px.Length), (float)(2 * g / px.Length), (float)(2 * b / px.Length)).gamma;
				lines.Add($"{i} {Mathf.RoundToInt(mean.r * 255)} {Mathf.RoundToInt(mean.g * 255)} {Mathf.RoundToInt(mean.b * 255)} {Folder.Map.GetStratumTexture(i, "albedo")}");
			}
			File.WriteAllText(file, string.Join("\n", lines) + "\n");
		}

		/// Per albedo texel (w x h, row order as GetPixels): the layer's mask
		/// blue channel remapped by maskRemapMin/Max.z and saturated, as the
		/// game's shader does before its height blend. Null without a mask.
		static float[] LayerHeights(SanMapDocument m, int i, int w, int h)
		{
			string path = m.GetStratumTexture(i, "mask");
			if (string.IsNullOrEmpty(path)) return null;
			var mask = SanGamedata.LoadTexture(path, true);
			if (mask == null || !mask.isReadable) return null;
			var layer = m.StratumLayers?[i] as JObject;
			float lo = (float?)layer?["maskRemapMin"]?["z"] ?? 0f, hi = (float?)layer?["maskRemapMax"]?["z"] ?? 1f;
			float span = Mathf.Abs(hi - lo) < 1e-4f ? 1e-4f : hi - lo;
			var mp = mask.GetPixels(0);
			int mw = mask.width, mh = mask.height;
			var result = new float[w * h];
			for (int y = 0; y < h; y++)
			{
				int my = Mathf.Min(mh - 1, y * mh / h);
				for (int x = 0; x < w; x++)
				{
					float b = mp[my * mw + Mathf.Min(mw - 1, x * mw / w)].b;
					result[y * w + x] = Mathf.Clamp01((b - lo) / span);
				}
			}
			return result;
		}

		/// Spawn markers should sit on the terrain; a large gap means the
		/// coordinate mapping is wrong. Logged so it can be checked from the
		/// player log without looking at the screen.
		static void LogMarkerFit()
		{
			var markers = MapLuaParser.Current.SaveLuaFile.Data.MasterChains[0].Markers;
			float worst = 0; string worstName = "";
			foreach (var mk in markers)
			{
				Vector3 world = MapScene.ScmapPosToWorld(mk.position);
				float terrain = MapScene.Current.Teren.SampleHeight(world) + MapScene.Current.Teren.transform.position.y;
				float d = Mathf.Abs(terrain - world.y) * 10f;
				if (d > worst) { worst = d; worstName = mk.Name; }
			}
			Debug.Log($"Sanctuary marker fit: worst {worst:0.00} m ({worstName}) over {markers.Count} markers");
		}
	}
}
