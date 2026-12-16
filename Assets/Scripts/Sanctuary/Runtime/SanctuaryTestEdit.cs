// A fixed, known edit for checking the save path end to end (-testedit on
// the command line). Tools~/SanFormatTests --diff then confirms exactly these
// changes reached the files and nothing else moved:
//   heightmap   a 40x40-cell square at the centre raised by 5 m
//   stratums    a 16x16-pixel square at the centre set to layer 1 only
//   markers     the first spawn moved 8 m east
using System.Linq;
using MapLua;
using UnityEngine;

namespace Sanctuary
{
	public static class SanctuaryTestEdit
	{
		public const int HeightBox = 40;
		public const float RaiseMetres = 5f;
		public const int MaskBox = 16;
		public const float MoveEastMetres = 8f;

		/// -testmarkers: a new spawn and a new alloy spot at the map centre
		/// (through the Markers tool's own constructor and naming), and the
		/// first existing alloy spot deleted.
		public static void ApplyMarkers()
		{
			if (!SanctuaryMapLoader.IsActive) return;
			var list = MapLuaParser.Current.SaveLuaFile.Data.MasterChains[0].Markers;
			float c = SanctuaryMapLoader.Size / 2f;
			var spawn = new SaveLua.Marker(SaveLua.Marker.MarkerTypes.BlankMarker);
			spawn.position = OnGround(c, c);
			list.Add(spawn);
			var alloy = new SaveLua.Marker(SaveLua.Marker.MarkerTypes.Mass);
			alloy.position = OnGround(c + 20, c);
			list.Add(alloy);
			var gone = list.Find(m => m.MarkerType == SaveLua.Marker.MarkerTypes.Mass && m != alloy);
			if (gone != null) list.Remove(gone);
			Debug.Log($"Sanctuary test markers: added {spawn.Name}, {alloy.Name}; removed {gone?.Name}");
		}

		/// -testdrag: the first alloy spot moved 20 m east the way a drag
		/// moves it - its object only, not its saved position - so the save
		/// has to pick the move up from the map.
		public static void ApplyDrag()
		{
			if (!SanctuaryMapLoader.IsActive) return;
			var mk = MapLuaParser.Current.SaveLuaFile.Data.MasterChains[0].Markers
				.Find(m => m.MarkerType == SaveLua.Marker.MarkerTypes.Mass && m.MarkerObj);
			if (mk == null) { Debug.Log("Sanctuary test drag: no alloy spot with an object"); return; }
			var before = mk.position;
			mk.MarkerObj.Tr.localPosition += new Vector3(2f, 0, 0); // 20 m in world units
			Debug.Log($"Sanctuary test drag: moved {mk.Name} object from {before}");
		}

		/// -testlayers: layer 2 gets Winter's dirty_ground (with its sibling
		/// normal/mask and the shipped maps' tint for it), layer 1's scale
		/// doubles, and the texture picker opens on layer 2 for a screenshot.
		public static void ApplyLayers()
		{
			if (!SanctuaryMapLoader.IsActive) return;
			SanctuaryLayers.SetTexture(2, "Environment/Winter/Stratum/dirty_ground_albedo");
			var ed = MapScene.Current;
			ed.Textures[1].AlbedoScale *= 2;
			ed.SetTextures(1);
			SanctuaryTexturePicker.Open(2);
			Debug.Log($"Sanctuary test layers: layer 2 -> dirty_ground, layer 1 scale -> {ed.Textures[1].AlbedoScale}");
			ed.StartCoroutine(CheckLayerTextures());
		}

		/// The picker's thumbnails and the pick load the same bundle textures
		/// the terrain draws: once the thumbnails are drawn, none of the
		/// terrain's may be gone (they were unloaded, and the map went grey).
		static System.Collections.IEnumerator CheckLayerTextures()
		{
			yield return new WaitForSecondsRealtime(3);
			CountLostLayerTextures("picker open");
			// Closing frees the thumbnails' sources (SanGamedata.FreeUnused).
			var picker = Object.FindAnyObjectByType<SanctuaryTexturePicker>();
			if (picker != null) picker.enabled = false;
			yield return new WaitForSecondsRealtime(2);
			CountLostLayerTextures("picker closed");
		}

		static void CountLostLayerTextures(string when)
		{
			int lost = 0, set = 0;
			var mat = SanctuaryHdrpTerrain.Material;
			var m = SanctuaryMapLoader.Folder?.Map;
			for (int i = 0; mat != null && m != null && i < Sanctuary.MapFormat.SanMapDocument.StratumCount; i++)
				foreach (var slot in new[] { "Albedo", "Normal", "Mask" })
				{
					if (string.IsNullOrEmpty(m.GetStratumTexture(i, slot.ToLowerInvariant()))) continue;
					set++;
					if (mat.GetTexture("_Layer" + slot + i) == null) { lost++; Debug.Log($"Sanctuary test layers: layer {i} {slot} lost"); }
				}
			Debug.Log($"Sanctuary test layers ({when}): terrain textures lost {lost}/{set}");
		}

		/// -teststamps: presses three built-in stamps around the map centre
		/// (a peak raised, a plateau levelled, a crater), checks a preview
		/// leaves the heights as they were, that undo and redo put them back
		/// exactly, and that a made stamp saves to and reads back from the
		/// user folder. Opens the Sculpt window for a screenshot.
		public static void ApplyStamps()
		{
			if (!SanctuaryMapLoader.IsActive) return;
			SanctuarySculptPanel.Ensure();
			var lib = SanctuaryStamps.Library;
			var images = SanctuarySculpt.Images();
			float c = SanctuaryMapLoader.Size / 2f;
			var before = (float[,])MapScene.Heights.Clone();

			bool Same(float[,] a, float[,] b) { for (int z = 0; z < a.GetLength(0); z++) for (int x = 0; x < a.GetLength(1); x++) if (a[z, x] != b[z, x]) return false; return true; }
			float MaxDiff(float[,] a, float[,] b) { float m = 0; for (int z = 0; z < a.GetLength(0); z++) for (int x = 0; x < a.GetLength(1); x++) m = Mathf.Max(m, Mathf.Abs(a[z, x] - b[z, x])); return m * SanctuarySculpt.Top; }
			void Report(string what, bool ok) => Debug.Log($"Sanctuary test stamps: {(ok ? "PASS" : "FAIL")} {what}");

			// a preview changes nothing once cleared
			var peak = lib.Find(s => s.Name == "Peak");
			var pp = new SanctuaryStamps.Placement { Stamp = peak, At = new Vector2(c, c), Diameter = 220, Height = 80, Mode = StampMode.Raise, Soft = 0.35f };
			SanctuarySculpt.BeginPreview(SanctuaryStamps.Bounds(pp, images));
			SanctuaryStamps.Apply(pp, images);
			float shown = MaxDiff(MapScene.Heights, before);
			SanctuarySculpt.ClearPreview();
			Report($"preview raised up to {shown:0.0} m (80 m asked) and cleared to the original", shown > 60 && Same(MapScene.Heights, before));

			var placements = new[]
			{
				pp,
				new SanctuaryStamps.Placement { Stamp = lib.Find(s => s.Name == "Plateau"), At = new Vector2(c + 170, c), Diameter = 200, Height = 40, Mode = StampMode.Level, Soft = 0.35f },
				new SanctuaryStamps.Placement { Stamp = lib.Find(s => s.Name == "Crater"), At = new Vector2(c - 170, c), Diameter = 180, Height = 30, Mode = StampMode.Raise, Soft = 0.35f },
			};
			foreach (var p in placements)
			{
				var pre = (float[,])MapScene.Heights.Clone();
				SanctuarySculpt.RegisterUndo(false);
				var r = SanctuaryStamps.Apply(p, images);
				SanctuarySculpt.FinishHeights(r);
				Report($"{p.Stamp.Name} ({p.Mode}) changed the ground by up to {MaxDiff(MapScene.Heights, pre):0.0} m over {r.width}x{r.height} cells", MaxDiff(MapScene.Heights, pre) > 5);
			}
			var after = (float[,])MapScene.Heights.Clone();
			for (int i = 0; i < placements.Length; i++) Undo.Current.DoUndo();
			Report("undo of all three restores the heights", Same(MapScene.Heights, before));
			for (int i = 0; i < placements.Length; i++) Undo.Current.DoRedo();
			Report("redo of all three restores the stamped heights", Same(MapScene.Heights, after));

			// make, save, read back, delete
			var made = SanctuaryStamps.FromRecipe(new Sanctuary.MapGen.StampRecipe { Kind = Sanctuary.MapGen.StampKind.Volcano, Seed = 7 }, StampMode.Raise, 200, 60);
			var saved = SanctuaryStamps.Save(made, "Test volcano");
			var file = saved.File;
			float err = 0;
			for (int i = 0; i < made.H.Length; i++) err = Mathf.Max(err, Mathf.Abs(made.H[i] - saved.H[i]));
			bool exists = System.IO.File.Exists(file);
			SanctuaryStamps.Delete(saved);
			Report($"a made stamp saves as {System.IO.Path.GetFileName(file)} and deletes again", exists && !System.IO.File.Exists(file));

			SanctuarySculptPanel.Show(0);
			var world = new Vector3(c / 10f, 0, (c - SanctuaryMapLoader.Size) / 10f);
			world.y = MapScene.Current.Teren.SampleHeight(world);
			CameraControler.FocusCamera(world, Quaternion.Euler(-50, 0, 0), 55);
			Debug.Log($"Sanctuary test stamps: {lib.Count} stamps in the library");
		}

		/// -testregen <seed>: regenerates a 320 m box at the map centre (Highlands
		/// style, the map's own biome guess), checks the box changed and ground
		/// far outside it didn't, that undo restores it, then redoes it for a
		/// screenshot with the Sculpt window on Regenerate area.
		public static void ApplyRegen(string seedText)
		{
			if (!SanctuaryMapLoader.IsActive) return;
			SanctuarySculptPanel.Ensure();
			long.TryParse(seedText, out long seed);
			float c = SanctuaryMapLoader.Size / 2f;
			var before = (float[,])MapScene.Heights.Clone();
			var req = new SanctuaryAreaRegen.Request
			{
				Area = new Rect(c - 160, c - 160, 320, 320), Seed = seed == 0 ? 5 : seed,
				Biome = SanctuaryAreaRegen.GuessBiome(), Style = Sanctuary.MapGen.MapStyle.Highlands,
			};
			var sw = System.Diagnostics.Stopwatch.StartNew();
			string status = SanctuaryAreaRegen.RunNow(req);
			Debug.Log($"Sanctuary test regen: {status} ({sw.ElapsedMilliseconds} ms)");
			int res = SanctuarySculpt.Res;
			float cell = SanctuarySculpt.Cell, inside = 0, outside = 0;
			for (int z = 0; z < res; z++)
				for (int x = 0; x < res; x++)
				{
					float d = Mathf.Abs(MapScene.Heights[z, x] - before[z, x]) * SanctuarySculpt.Top;
					var p = new Vector2(x * cell, z * cell);
					bool far = SanctuarySculpt.Images().TrueForAll(im => !req.Area.Overlaps(new Rect(SanctuarySculpt.FromImage(im, p) - Vector2.one * 2, Vector2.one * 4)));
					if (req.Area.Contains(p)) inside = Mathf.Max(inside, d);
					else if (far) outside = Mathf.Max(outside, d);
				}
			Debug.Log($"Sanctuary test regen: {(inside > 1 ? "PASS" : "FAIL")} the box changed by up to {inside:0.0} m");
			Debug.Log($"Sanctuary test regen: {(outside == 0 ? "PASS" : "FAIL")} ground outside the box (and its symmetric copies) unchanged (max {outside:0.00} m)");
			Undo.Current.DoUndo();
			bool same = true;
			for (int z = 0; z < res && same; z++) for (int x = 0; x < res; x++) if (MapScene.Heights[z, x] != before[z, x]) { same = false; break; }
			Debug.Log($"Sanctuary test regen: {(same ? "PASS" : "FAIL")} undo restores the heights");
			// -testregen-before: leave it undone, for a before/after pair of screenshots
			if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-testregen-before") < 0) Undo.Current.DoRedo();
			SanctuarySculptPanel.ShowArea(req);
			var world = new Vector3(c / 10f, 0, (c - SanctuaryMapLoader.Size) / 10f);
			world.y = MapScene.Current.Teren.SampleHeight(world);
			CameraControler.FocusCamera(world, Quaternion.Euler(-55, 0, 0), 70);
		}

		/// -testpreset <text>: the first texture preset whose name contains
		/// the text, applied as the Presets window's Apply button does.
		public static void ApplyPreset(string text)
		{
			if (!SanctuaryMapLoader.IsActive) return;
			var p = SanctuaryTexturePresets.All().Find(x => x.Name.IndexOf(text, System.StringComparison.OrdinalIgnoreCase) >= 0);
			if (p == null) { Debug.Log($"Sanctuary test preset: none matches {text}"); return; }
			UndoHistory.HistorySanctuaryState.Register(SanctuaryTexturePresets.Snapshot);
			SanctuaryTexturePresets.Apply(p);
			Debug.Log($"Sanctuary test preset: {p.Name}");
		}

		/// -testprops: 25 Highlands trees painted in a 30 m circle at the map
		/// centre, every prop within 40 m of a point 120 m east erased, the
		/// Props panel opened, and the camera brought down to look at the
		/// painted trees for a screenshot.
		public static void ApplyProps()
		{
			if (!SanctuaryMapLoader.IsActive) return;
			float c = SanctuaryMapLoader.Size / 2f;
			int placed = SanctuaryProps.Paint("Environment/01_Highlands/Props/edbm0149/edbm0149.santp", c, c, 30, 25, new System.Random(1));
			int erased = SanctuaryProps.Erase(c + 120, c, 40);
			var world = new Vector3(c / 10f, 0, (c - SanctuaryMapLoader.Size) / 10f);
			world.y = MapScene.Current.Teren.SampleHeight(world);
			CameraControler.FocusCamera(world, Quaternion.Euler(-35, 0, 0), 3);
			Debug.Log($"Sanctuary test props: painted {placed}, erased {erased}; {SanctuaryProps.Count} props now");
		}

		/// -testplace: the Markers tool as a click uses it: Markers tab, the
		/// Spawn (then Alloy) button, the placement ghost moved to a point
		/// 40 m (then 60 m) east of the centre, and the placement's own Place
		/// (what a left click calls). Logs whether each marker was created,
		/// is shown, and where, then aims the camera at them.
		public static void ApplyPlace()
		{
			if (!SanctuaryMapLoader.IsActive) return;
			var edit = MapLuaParser.Current.EditMenu;
			edit.ButtonFunction("Markers");
			var markers = MapLuaParser.Current.SaveLuaFile.Data.MasterChains[0].Markers;
			float c = SanctuaryMapLoader.Size / 2f;
			var place = typeof(PlacementManager).GetMethod("Place", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
			foreach (var (button, east) in new[] { (0, 40f), (1, 60f) })
			{
				int before = markers.Count;
				EditMap.NewMarkersInfo.Current.SelectCreateNew(button);
				var pm = PlacementManager.Current;
				var world = MapScene.ScmapPosToWorld(new Vector3(c + east, 0, c));
				world.y = MapScene.Current.Teren.SampleHeight(world);
				string error = null;
				if (pm == null || pm.PlacementObject == null) error = "no placement object";
				else
				{
					pm.PlacementObject.transform.position = world;
					try { place.Invoke(pm, null); } catch (System.Exception e) { error = (e.InnerException ?? e).ToString(); }
				}
				var added = markers.Count > before ? markers[markers.Count - 1] : null;
				var obj = added?.MarkerObj;
				var r = obj != null ? obj.GetComponentInChildren<Renderer>(true) : null;
				Debug.Log($"Sanctuary test place (button {button}): {(added == null ? "NOT created" : $"created {added.Name} ({added.MarkerType}) at {added.position}")}; " +
					$"object {(obj == null ? "none" : obj.gameObject.activeInHierarchy ? "shown" : "hidden")}, renderer {(r == null ? "none" : r.enabled && r.gameObject.activeInHierarchy ? "on" : "off")}, layer {(obj != null ? LayerMask.LayerToName(obj.gameObject.layer) : "-")}" +
					(r != null ? $", mesh {obj.Mf.sharedMesh?.name} {r.bounds.size}, material {r.sharedMaterial?.name} shader {r.sharedMaterial?.shader?.name} supported {r.sharedMaterial?.shader?.isSupported}, at world {r.bounds.center}, on screen {Camera.main.WorldToScreenPoint(r.bounds.center)}" : "") + (error != null ? "; error " + error : ""));
				EditMap.NewMarkersInfo.Current.SelectCreateNew(button); // back to selection
			}
			var focus = MapScene.ScmapPosToWorld(new Vector3(c + 50, 0, c));
			focus.y = MapScene.Current.Teren.SampleHeight(focus);
			CameraControler.FocusCamera(focus, Quaternion.Euler(-50, 0, 0), 4);
		}

		/// -testtools: the props Select tool, a paint stroke, a texture pick
		/// and a drawn playable area, each through the code the mouse calls,
		/// each undone and redone through the editor's Undo, with every
		/// result checked and logged as PASS/FAIL. Leaves three edits for a
		/// save to show: playable area 200-824 m on both axes, the first
		/// prop moved 20 m east, the second prop deleted.
		public static void ApplyTools()
		{
			if (!SanctuaryMapLoader.IsActive) return;
			int fails = 0;
			void Check(string what, bool ok) { if (!ok) fails++; Debug.Log($"Sanctuary tools test: {(ok ? "PASS" : "FAIL")} {what}"); }
			var undo = global::Undo.Current;
			float c = SanctuaryMapLoader.Size / 2f;

			// Paint, then undo: count and saved state come back.
			int n0 = SanctuaryProps.Count;
			UndoHistory.HistorySanctuaryState.Register(SanctuaryProps.Snapshot);
			int painted = SanctuaryProps.Paint("Environment/01_Highlands/Props/edbm0149/edbm0149.santp", c, c, 30, 12, new System.Random(2));
			Check($"paint adds {painted}", painted > 0 && SanctuaryProps.Count == n0 + painted && SanctuaryProps.Dirty);
			undo.DoUndo();
			Check("undo paint restores the count and the clean state", SanctuaryProps.Count == n0 && !SanctuaryProps.Dirty);
			undo.DoRedo();
			Check("redo paint", SanctuaryProps.Count == n0 + painted && SanctuaryProps.Dirty);
			undo.DoUndo();

			// Symmetry: Place, Paint and Erase (as the Props panel calls them)
			// act on every image the Symmetry menu gives, mirrored about the
			// map centre.
			{
				const string tree = "Environment/01_Highlands/Props/edbm0149/edbm0149.santp";
				int images = SanctuarySculpt.Images().Count;
				var at = new Vector2(c - 200, c - 90);
				UndoHistory.HistorySanctuaryState.Register(SanctuaryProps.Snapshot);
				var one = SanctuaryProps.Place(tree, at.x, at.y, 30, 1.5, true);
				var all = SanctuaryProps.Groups().SelectMany(g => g.Transforms).ToList();
				bool mirrored = SanctuarySculpt.Images().All(im =>
				{
					var q = SanctuarySculpt.ToImage(im, at);
					return all.Any(t => Mathf.Abs((float)t.Position.X - q.x) < 0.01f && Mathf.Abs((float)t.Position.Z - q.y) < 0.01f && Mathf.Abs((float)t.Scale.Y - 1.5f) < 0.001f);
				});
				Check($"place adds one prop per symmetry image ({images})", one != null && SanctuaryProps.Count == n0 + images && mirrored);
				undo.DoUndo();
				Check("undo place", SanctuaryProps.Count == n0);

				UndoHistory.HistorySanctuaryState.Register(SanctuaryProps.Snapshot);
				int strokes = SanctuaryProps.Paint(tree, at.x, at.y, 10, 6, new System.Random(3), true);
				Check($"symmetric paint adds {strokes} x {images}", SanctuaryProps.Count == n0 + strokes * images);
				var mirror = SanctuarySculpt.ToImage(SanctuarySculpt.Images()[images - 1], at);
				int gone = SanctuaryProps.Erase(mirror.x, mirror.y, 12, tree, true);
				Check($"symmetric erase at a mirror image removes all {gone}", gone == strokes * images && SanctuaryProps.Count == n0);
				undo.DoUndo();
				Check("undo symmetric paint and erase", SanctuaryProps.Count == n0);
			}

			// Select: a click on a prop picks that prop (or one standing on
			// the same spot: props come in clumps).
			var groups = SanctuaryProps.Groups();
			var first = groups[0].Transforms[0];
			string type = groups[0].BlueprintPath;
			bool got = SanctuaryProps.Pick((float)first.Position.X, (float)first.Position.Z, 3f, out var pickedType, out var picked);
			Check($"pick at a prop finds a prop {(got ? System.Math.Sqrt((picked.Position.X - first.Position.X) * (picked.Position.X - first.Position.X) + (picked.Position.Z - first.Position.Z) * (picked.Position.Z - first.Position.Z)) : -1):0.00} m from the click",
				got && System.Math.Abs(picked.Position.X - first.Position.X) < 0.01 && System.Math.Abs(picked.Position.Z - first.Position.Z) < 0.01);
			Check("pick far from any prop finds none", !SanctuaryProps.Pick(-500, -500, 3f, out _, out _));

			// Turn 90 degrees, undo, redo, undo.
			float h0 = SanctuaryPropsPanel.Heading(first);
			UndoHistory.HistorySanctuaryState.Register(SanctuaryProps.Snapshot);
			var turned = SanctuaryPropsPanel.Turn(first, 90);
			SanctuaryProps.Replace(type, first, turned);
			Check($"turn 90: heading {h0:0} -> {SanctuaryPropsPanel.Heading(turned):0}", Mathf.Abs(Mathf.DeltaAngle(h0 + 90, SanctuaryPropsPanel.Heading(turned))) < 0.5f);
			undo.DoUndo();
			Check("undo turn puts the original back", SanctuaryProps.Contains(type, first) && !SanctuaryProps.Contains(type, turned) && !SanctuaryProps.Dirty);
			undo.DoRedo();
			Check("redo turn", SanctuaryProps.Contains(type, turned));
			undo.DoUndo();

			// Scale.
			UndoHistory.HistorySanctuaryState.Register(SanctuaryProps.Snapshot);
			var bigger = SanctuaryPropsPanel.Scaled(first, 1.1);
			SanctuaryProps.Replace(type, first, bigger);
			Check($"scale x1.1: {first.Scale.Y:0.000} -> {bigger.Scale.Y:0.000}", System.Math.Abs(bigger.Scale.Y - first.Scale.Y * 1.1) < 0.001);
			undo.DoUndo();
			Check("undo scale", SanctuaryProps.Contains(type, first));

			// Texture pick on layer 3, undone: the layer's JSON is exactly as loaded.
			var layers = SanctuaryMapLoader.Folder.Map.StratumLayers;
			string json0 = layers[3].ToString();
			UndoHistory.HistorySanctuaryState.Register(() => SanctuaryLayers.Snapshot(3));
			SanctuaryLayers.SetTexture(3, "Environment/Winter/Stratum/dirty_ground_albedo");
			Check("texture pick changes layer 3", layers[3].ToString() != json0);
			undo.DoUndo();
			Check("undo texture pick restores layer 3 exactly", layers[3].ToString() == json0 && MapScene.Current.Textures[3].AlbedoPath != null && !MapScene.Current.Textures[3].AlbedoPath.Contains("Winter"));
			undo.DoRedo();
			Check("redo texture pick", layers[3].ToString() != json0);
			undo.DoUndo();
			UndoHistory.HistorySanctuaryState.Register(() => SanctuaryLayers.Snapshot(3));
			SanctuaryLayers.SetTint(3, new Color(0.5f, 0.4f, 0.3f));
			undo.DoUndo();
			Check("undo tint restores layer 3 exactly", layers[3].ToString() == json0);

			// Playable area drawn from (200, 200) to (824, 824), undone, redone (kept).
			var area0 = MapLuaParser.Current.SaveLuaFile.Data.areas[0].rectangle;
			UndoHistory.HistorySanctuaryState.Register(global::AreaInfo.CaptureAreas);
			global::AreaInfo.SetPlayableArea(new Vector2(824, 200), new Vector2(200, 824));
			var r = MapLuaParser.Current.SaveLuaFile.Data.areas[0].rectangle;
			float size = SanctuaryMapLoader.Size;
			Check($"draw area: {r}", r.x == 200 && r.width == 824 && r.y == size - 824 && r.height == size - 200);
			undo.DoUndo();
			Check("undo area", MapLuaParser.Current.SaveLuaFile.Data.areas[0].rectangle == area0);
			undo.DoRedo();
			Check("redo area", MapLuaParser.Current.SaveLuaFile.Data.areas[0].rectangle == r);

			// Kept for the save: first prop 20 m east (on the ground), second prop deleted.
			UndoHistory.HistorySanctuaryState.Register(SanctuaryProps.Snapshot);
			var moved = SanctuaryPropsPanel.Moved(first, first.Position.X + 20, first.Position.Z);
			SanctuaryProps.Replace(type, first, moved);
			var second = groups[0].Transforms[1];
			UndoHistory.HistorySanctuaryState.Register(SanctuaryProps.Snapshot);
			SanctuaryProps.Remove(groups[0].BlueprintPath, second);
			Check($"kept: {groups[0].BlueprintPath} #0 moved to x {moved.Position.X:0.###} y {moved.Position.Y:0.###}, #1 deleted; {SanctuaryProps.Count} props", SanctuaryProps.Count == n0 - 1 && SanctuaryProps.Dirty);
			Debug.Log($"Sanctuary tools test: {fails} failed");
		}

		/// Editor map coordinates (x, metres up, z from north) on the terrain, as the
		/// Markers tool places them.
		static Vector3 OnGround(float x, float z)
		{
			var world = MapScene.ScmapPosToWorld(new Vector3(x, 0, z));
			world.y = MapScene.Current.Teren.SampleHeight(world) + MapScene.Current.Teren.transform.position.y;
			return MapScene.WorldPosToScmap(world);
		}

		public static void Apply()
		{
			if (!SanctuaryMapLoader.IsActive) return;
			var ed = MapScene.Current;

			var data = ed.Teren.terrainData;
			int c = data.heightmapResolution / 2 - HeightBox / 2;
			var h = data.GetHeights(c, c, HeightBox, HeightBox);
			float add = RaiseMetres / SanctuaryMapLoader.Folder.Map.Height;
			for (int y = 0; y < HeightBox; y++)
				for (int x = 0; x < HeightBox; x++)
					h[y, x] = Mathf.Clamp01(h[y, x] + add);
			data.SetHeights(c, c, h);

			var t1 = ed.map.TexturemapTex;
			var t2 = ed.map.TexturemapTex2;
			int mx = t1.width / 2 - MaskBox / 2, my = t1.height / 2 - MaskBox / 2;
			var a = new Color[MaskBox * MaskBox];
			var b = new Color[MaskBox * MaskBox];
			for (int i = 0; i < a.Length; i++) { a[i] = new Color(1, 0, 0, 0); b[i] = new Color(0, 0, 0, 0); }
			t1.SetPixels(mx, my, MaskBox, MaskBox, a); t1.Apply(false);
			t2.SetPixels(mx, my, MaskBox, MaskBox, b); t2.Apply(false);

			foreach (var mk in MapLuaParser.Current.SaveLuaFile.Data.MasterChains[0].Markers)
			{
				if (mk.MarkerType != SaveLua.Marker.MarkerTypes.BlankMarker) continue;
				var p = mk.position;
				p.x += MoveEastMetres;
				mk.position = p;
				Debug.Log($"Sanctuary test edit: moved {mk.Name} {MoveEastMetres} m east");
				break;
			}
			Debug.Log($"Sanctuary test edit: raised {HeightBox}x{HeightBox} cells at ({c},{c}) by {RaiseMetres} m; painted {MaskBox}x{MaskBox} px at ({mx},{my}) layer 1");
		}

		/// -testfeatures <scratch dir>: the toolbar's tools, each checked and
		/// logged PASS/FAIL. Leaves the map changed (tint, decals, lighting);
		/// layer order, masks and heights end as they began.
		public static void ApplyFeatures(string dir)
		{
			if (!SanctuaryMapLoader.IsActive) return;
			System.IO.Directory.CreateDirectory(dir);
			var ed = MapScene.Current;
			var doc = SanctuaryMapLoader.Folder.Map;
			float size = SanctuaryMapLoader.Size, c = size / 2f;
			void Check(string what, bool ok, string detail) => Debug.Log($"Sanctuary test features: {(ok ? "PASS" : "FAIL")} {what}: {detail}");

			// Pathability: some ground blocked (edges at least), not all.
			SanctuaryPathability.Show(true);
			float share = SanctuaryPathability.BlockedCells / (float)Mathf.Max(1, SanctuaryPathability.Cells);
			Check("pathability", share > 0f && share < 0.9f, $"{share * 100f:0.0}% blocked");

			// Tint: a warm stroke at the centre changes the centre texel, then undo puts it back.
			var tint = SanctuaryTerrainLook.Tint;
			if (tint != null)
			{
				int tx = tint.width / 2, ty = tint.height / 2;
				var before = tint.GetPixel(tx, ty);
				var undo = SanctuaryTerrainLook.SnapshotTint();
				var warm = new Color(0.7f, 0.5f, 0.3f);
				SanctuaryTerrainLook.PaintTint(c, c, 60f, 0.8f, warm);
				var after = tint.GetPixel(tx, ty);
				// Moved towards the paint colour (a map's tint may already match one channel).
				float Dist(Color k) => new Vector3(k.r - warm.r, k.g - warm.g, k.b - warm.b).magnitude;
				Check("tint paint", Dist(after) < Dist(before) - 0.05f && SanctuaryTerrainLook.TintDirty, $"centre {before} -> {after}");
				undo();
				Check("tint undo", tint.GetPixel(tx, ty) == before, $"centre {tint.GetPixel(tx, ty)}");
				SanctuaryTerrainLook.PaintTint(c, c, 60f, 0.8f, new Color(0.7f, 0.5f, 0.3f)); // left painted for the save check
			}
			else Check("tint", false, "no tint_colors");

			// Masks: export layer 1, scramble it, import the export: back exactly.
			string mpath = System.IO.Path.Combine(dir, "layer1_mask.png");
			var mtex = ed.map.TexturemapTex;
			var orig = mtex.GetPixels32();
			SanctuaryToolbar.ExportMaskTo(1, mpath);
			var scrambled = mtex.GetPixels32();
			for (int i = 0; i < scrambled.Length; i++) scrambled[i].r = (byte)(255 - scrambled[i].r);
			mtex.SetPixels32(scrambled); mtex.Apply(false);
			bool read = SanctuaryToolbar.ImportMaskFrom(1, mpath);
			var back = mtex.GetPixels32();
			int diff = 0;
			for (int i = 0; i < orig.Length; i++) if (orig[i].r != back[i].r || orig[i].g != back[i].g) diff++;
			Check("mask export/import", read && diff == 0, $"{diff} texels differ of {orig.Length}");

			// Layer order: swapping 1 and 2 swaps their JSON and masks; swapping back restores.
			var layers = doc.StratumLayers;
			string a1 = doc.GetStratumTexture(1, "albedo"), a2 = doc.GetStratumTexture(2, "albedo");
			var stratum = MapLuaParser.Current.EditMenu.EditStratum;
			stratum.SwitchLayers(1, 2);
			bool swapped = doc.GetStratumTexture(1, "albedo") == a2 && doc.GetStratumTexture(2, "albedo") == a1;
			var sw = mtex.GetPixels32();
			bool masksSwapped = sw[sw.Length / 2].r == orig[orig.Length / 2].g && sw[sw.Length / 2].g == orig[orig.Length / 2].r;
			stratum.SwitchLayers(1, 2);
			var re = mtex.GetPixels32();
			Check("layer reorder", swapped && masksSwapped && doc.GetStratumTexture(1, "albedo") == a1 && re[re.Length / 2].r == orig[orig.Length / 2].r,
				$"layer 1 {a1} <-> layer 2 {a2}");

			// Heightmap PNG: write and read back within one 16-bit step.
			var td = ed.Teren.terrainData;
			int n = td.heightmapResolution;
			var hs = td.GetHeights(0, 0, n, n);
			string hpath = System.IO.Path.Combine(dir, "heightmap.png");
			EditMap.TerrainInfo.WritePngHeightmap(hpath, hs);
			var hb = new float[n, n];
			bool hread = EditMap.TerrainInfo.ReadPngHeightmap(hpath, hb);
			float worst = 0;
			for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) worst = Mathf.Max(worst, Mathf.Abs(hs[y, x] - hb[y, x]));
			Check("heightmap png", hread && worst <= 1.01f / 65535f, $"worst {worst * doc.Height * 100f:0.000} cm over {n}x{n}, {new System.IO.FileInfo(hpath).Length / 1024} KB");

			// Decals: add two, erase one.
			int d0 = SanctuaryDecals.Count;
			SanctuaryDecals.Add(SanctuaryDecals.AlloySpot, c + 30, c, 8f, 45f);
			SanctuaryDecals.Add(SanctuaryDecals.AlloySpot, c - 30, c, 8f, 0f);
			int erased = SanctuaryDecals.Erase(c - 30, c, 3f);
			Check("decals", SanctuaryDecals.Count == d0 + 1 && erased == 1, $"{d0} -> {SanctuaryDecals.Count}, {SanctuaryDecals.Catalog().Count} types in the game");

			// Lighting: a new sun direction reaches the HDRP sun.
			Vector3 SunDir() => SanctuaryHdrpLighting.Sun != null ? SanctuaryHdrpLighting.Sun.transform.forward : Vector3.zero;
			var sunBefore = SunDir();
			doc.Json["sunRA"] = ((double?)doc.Json["sunRA"] ?? 0) + 90.0;
			SanctuaryMapLoader.RefreshLighting();
			Check("lighting", SanctuaryHdrpLighting.Sun != null && (SunDir() - sunBefore).magnitude > 0.1f, $"sun {sunBefore} -> {SunDir()}");
		}
	}
}
