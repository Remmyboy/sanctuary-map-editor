// The map generator inside the editor (IMGUI, like the props panel). Pick
// options, press Generate: the map is made on a worker thread into a scratch
// folder and opened at once. "Random batch" makes 1-50 previews with random
// seeds, styles, biomes and symmetry (and size and match, if asked) to choose
// from; every roll stays in the history strip until it is pushed out. Style
// and biome cards show thumbnails from Resources/MapGenThumbs, made with the
// generator itself (Tools~/make-thumbs.sh).
// "Keep" copies the open roll into the maps folder (the game's Maps folder
// unless another was picked) under a
// name, which is when it becomes a real map.
//
// Command line, for screenshots: -generate <seed> [-gen-style X]
// [-gen-biome X] [-gen-players N] [-gen-teams N] [-gen-size N] [-gen-roll4] [-gen-batch N] [-gen-match 1v1,FFA4] [-gen-scroll Y]
// (size, style and biome also take comma lists, to pick several) [-gen-closed]
// [-gen-cam x,z,zoom,pitch,yaw] [-screenshot png] [-quit]
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Sanctuary.MapFormat;
using Sanctuary.MapGen;
using UnityEngine;

namespace Sanctuary
{
	public class SanctuaryGeneratorPanel : MonoBehaviour
	{
		static SanctuaryGeneratorPanel current;

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		static void Boot()
		{
			if (current != null) return;
			current = new GameObject("SanctuaryGeneratorPanel").AddComponent<SanctuaryGeneratorPanel>();
			DontDestroyOnLoad(current.gameObject);
		}

		class Roll
		{
			public GenOptions Options;
			public string Folder, Name, Report;
			public bool Ok;
			public Texture2D Preview;
			public double Seconds;
		}

		bool open;
		Rect window = new Rect(SanctuaryTheme.Rail + SanctuaryTheme.Inspector + 16, 46, 1000, 640);
		readonly GenOptions opt = new GenOptions { Seed = NewSeed() };
		string seedText;
		// What Generate, Reroll and the batch pick from: each map takes one
		// of each at random. An empty style or symmetry set means any.
		readonly HashSet<int> sizeSel = new HashSet<int> { 1 };          // index into Sizes
		readonly HashSet<int> matchSel = new HashSet<int> { 0 };         // index into Matches
		readonly HashSet<MapStyle> styleSel = new HashSet<MapStyle>();
		readonly HashSet<string> biomeSel = new HashSet<string> { "Highlands" };
		readonly HashSet<SymmetryKind> symSel = new HashSet<SymmetryKind>();
		readonly List<Roll> history = new List<Roll>();
		Roll shown;
		string keepName = "";
		string status = "";
		Vector2 histScroll, reportScroll;
		bool overUi;

		// one job at a time on a worker thread
		readonly Queue<(GenOptions o, bool open)> queue = new Queue<(GenOptions, bool)>();
		Task<GenResult> job;
		(GenOptions o, bool open) jobArgs;
		readonly ConcurrentQueue<string> log = new ConcurrentQueue<string>();
		string lastLog = "";

		const int MaxHistory = 60;
		static int[] Sizes => GenOptions.Sizes;

		static Rect Opener => SanctuaryRestyle.Enabled ? new Rect(Screen.width / 2f - 90, Screen.height * 0.5f, 180, 38) : new Rect(Screen.width / 2f - 75 - 96, 3, 90, 22);
		internal static string ScratchDir => Path.Combine(Application.temporaryCachePath, "MapGen");
		static long NewSeed() => UnityEngine.Random.Range(1, 999999);

		/// A roll someone opened and saved: a file in it is newer than the
		/// generator's marker (written last when the map is made). Kept, so a
		/// map edited where it was generated is never thrown away.
		static bool EditedAfterRoll(string dir)
		{
			var marker = Directory.GetFiles(dir, Generator.MarkerFile, SearchOption.AllDirectories).FirstOrDefault();
			if (marker == null) return true;
			var made = File.GetLastWriteTimeUtc(marker).AddSeconds(60);
			return Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Any(f => File.GetLastWriteTimeUtc(f) > made);
		}

		/// Rolls from earlier sessions: their history is gone, so their
		/// folders are only taking space (a kept map was copied to Maps).
		/// Left alone while another copy of the editor runs.
		static void ClearOldRolls()
		{
			try
			{
				if (!Directory.Exists(ScratchDir)) return;
				var me = System.Diagnostics.Process.GetCurrentProcess();
				if (System.Diagnostics.Process.GetProcessesByName(me.ProcessName).Length > 1) return;
				foreach (var d in Directory.GetDirectories(ScratchDir))
					if (Directory.GetLastWriteTime(d) < me.StartTime && !EditedAfterRoll(d))
						try { Directory.Delete(d, true); } catch (Exception) { }
			}
			catch (Exception e) { Debug.LogWarning("MapGen: couldn't clear old rolls: " + e.Message); }
		}

		void Awake() => SanctuaryPointer.Register(g => (open && window.Contains(g)) || (!(SanctuaryRestyle.Enabled && SanctuaryMapLoader.IsActive) && Opener.Contains(g)));

		void Start()
		{
			ClearOldRolls();
			seedText = opt.Seed.ToString();
			var args = Environment.GetCommandLineArgs();
			string A(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
			string g = A("-generate");
			if (g == null) return;
			open = true;
			var o = opt;
			if (long.TryParse(g, out long s)) o.Seed = s;
			if (A("-gen-style") is string st && !st.Contains(",") && Enum.TryParse(st, true, out MapStyle ms)) o.Style = ms;
			if (A("-gen-biome") is string bi && !bi.Contains(",")) o.Biome = bi;
			if (int.TryParse(A("-gen-players"), out int p)) o.Players = p;
			if (int.TryParse(A("-gen-teams"), out int tm)) o.Teams = tm;
			if (int.TryParse(A("-gen-size")?.Split(',')[0], out int z)) o.Playable = z;
			seedText = o.Seed.ToString();
			UseSettings(o);
			// comma lists pick several: -gen-size 512,1024 -gen-match 1v1,FFA4
			// -gen-style Coast,Lakes -gen-biome Desert,Winter
			string[] L(string name) => A(name)?.Split(',') ?? new string[0];
			if (L("-gen-size").Length > 1) { sizeSel.Clear(); foreach (var v in L("-gen-size")) sizeSel.Add(Array.IndexOf(Sizes, int.Parse(v))); }
			if (L("-gen-match").Length > 0)
			{
				matchSel.Clear();
				foreach (var v in L("-gen-match"))
					matchSel.Add(Array.FindIndex(Matches, m => MatchLabel(m.players, m.teams).Replace(" ", "").Replace("×", "x") == v));
				matchSel.Remove(-1); if (matchSel.Count == 0) matchSel.Add(0);
			}
			if (L("-gen-style").Length > 1) { styleSel.Clear(); foreach (var v in L("-gen-style")) styleSel.Add((MapStyle)Enum.Parse(typeof(MapStyle), v, true)); }
			if (L("-gen-biome").Length > 1) { biomeSel.Clear(); biomeSel.UnionWith(L("-gen-biome")); }
			StartCoroutine(CommandLineRun(o.Clone(), A("-screenshot"), args.Contains("-quit"), args.Contains("-gen-closed"), A("-gen-cam")));
		}

		/// cam: "x,z,zoom,pitch,yaw" in map metres and degrees.
		IEnumerator CommandLineRun(GenOptions o, string shot, bool quit, bool closed, string cam)
		{
			for (int i = 0; i < 4; i++) yield return null;
			queue.Enqueue((o, true));
			if (Environment.GetCommandLineArgs().Contains("-gen-roll4"))
				for (int i = 1; i <= 4; i++) { var r = o.Clone(); r.Seed = o.Seed + i; queue.Enqueue((r, false)); }
			var args = Environment.GetCommandLineArgs();
			int bi = Array.IndexOf(args, "-gen-batch");
			if (bi >= 0 && bi + 1 < args.Length && int.TryParse(args[bi + 1], out int bn)) { batchCount = Mathf.Clamp(bn, 1, 50); RollBatch(); }
			int sc = Array.IndexOf(args, "-gen-scroll");
			if (sc >= 0 && sc + 1 < args.Length && float.TryParse(args[sc + 1], out float sy)) optScroll.y = sy;
			while (queue.Count > 0 || job != null || MapLuaParser.LoadingMapProcess) yield return null;
			if (closed) open = false;
			var c = cam?.Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
			if (c != null && c.Length == 5)
			{
				float size = SanctuaryMapLoader.Size;
				float h = MapScene.Current.Teren.SampleHeight(new Vector3(c[0] / 10f, 0, (c[1] - size) / 10f));
				CameraControler.FocusCamera(new Vector3(c[0] / 10f, h, (c[1] - size) / 10f), Quaternion.Euler(c[3], c[4], 0), c[2]);
			}
			for (int i = 0; i < 60; i++) yield return null;
			if (shot != null)
			{
				yield return new WaitForEndOfFrame();
				ScreenCapture.CaptureScreenshot(shot);
				yield return null; yield return null;
			}
			if (quit) OnEditorQuit.ForceQuit();
		}

		// ------------------------------------------------------------ worker

		void Update()
		{
			while (log.TryDequeue(out var line)) lastLog = line.Trim();
			if (job != null && job.IsCompleted) Finish();
			if (job == null && queue.Count > 0 && !MapLuaParser.LoadingMapProcess) StartJob(queue.Dequeue());
			BlockMapInput();
		}

		void StartJob((GenOptions o, bool open) a)
		{
			string maps = SanctuaryPaths.MapsDir;
			if (maps == null || !Directory.Exists(maps)) { status = "The game's Maps folder wasn't found. Set the game folder in Edit > Preferences."; queue.Clear(); return; }
			jobArgs = a;
			status = $"Generating seed {a.o.Seed}...";
			Directory.CreateDirectory(ScratchDir);
			string outDir = Path.Combine(ScratchDir, a.o.Seed + "_" + DateTime.Now.Ticks);
			job = Task.Run(() => Generate(a.o, maps, outDir));
		}

		/// The generator tool shipped next to the editor (SanMapGen\SanMapGen.exe),
		/// or in a development checkout the CLI's Release build; null if absent.
		internal static string ToolExe
		{
			get
			{
				if (Environment.GetCommandLineArgs().Contains("-gen-inprocess")) return null;
				string data = Application.dataPath;
				foreach (var p in new[]
				{
					Path.Combine(data, "..", "SanMapGen", "SanMapGen.exe"),
					Path.Combine(data, "..", "Tools~", "SanMapGen", "bin", "Release", "net10.0", "SanMapGen.exe"),
				})
					if (File.Exists(p)) return Path.GetFullPath(p);
				return null;
			}
		}

		volatile System.Diagnostics.Process tool;

		/// Runs on the worker thread. The tool runs the generator on .NET,
		/// several times faster than the editor's Mono runtime; if it can't be
		/// started, the roll is made here instead.
		GenResult Generate(GenOptions o, string maps, string outDir)
		{
			string exe = ToolExe;
			if (exe != null)
			{
				try { return ExternalGenerator.Run(exe, o, maps, s => log.Enqueue(s), outDir, p => tool = p); }
				catch (ExternalGenerator.GenerationFailed) { throw; }
				catch (Exception e) when (!quitting) { Debug.LogWarning("MapGen: the generator tool didn't run, generating in the editor instead: " + e.Message); }
				finally { tool = null; }
			}
			return Generator.Generate(o, maps, s => log.Enqueue(s), outDir);
		}

		volatile bool quitting;

		void OnDestroy() => StopTool();
		void OnApplicationQuit() => StopTool();

		void StopTool()
		{
			quitting = true;
			try { var p = tool; if (p != null && !p.HasExited) p.Kill(); } catch (Exception) { }
		}

		void Finish()
		{
			var t = job; job = null;
			if (t.IsFaulted)
			{
				var e = t.Exception?.GetBaseException();
				// a warning, not an exception: the editor's crash popup listens
				// for exceptions, and a failed roll leaves the editor untouched
				Debug.LogWarning($"Map generation failed (seed {jobArgs.o.Seed}, {jobArgs.o.Players} players, {jobArgs.o.Playable} m, {jobArgs.o.Symmetry?.ToString() ?? "any"} symmetry, {jobArgs.o.Style?.ToString() ?? "any"} style): {e}");
				status = $"Seed {jobArgs.o.Seed} didn't work out ({e?.Message}). Try another seed.";
				if (batchTotal > 0 && !jobArgs.open && ++batchDone >= batchTotal) batchTotal = 0;
				return;
			}
			var r = t.Result;
			var roll = new Roll
			{
				Options = jobArgs.o, Folder = r.Folder, Name = Path.GetFileName(r.Folder).Replace('_', ' '),
				Report = r.Report.ToString(), Ok = r.Report.Ok, Seconds = r.Elapsed.TotalSeconds,
			};
			string png = Path.Combine(r.Folder, "preview.png");
			if (File.Exists(png))
			{
				roll.Preview = new Texture2D(2, 2);
				roll.Preview.LoadImage(File.ReadAllBytes(png));
			}
			history.Insert(0, roll);
			if (batchTotal > 0 && !jobArgs.open && ++batchDone >= batchTotal) batchTotal = 0;
			while (history.Count > MaxHistory) Drop(history[history.Count - 1]);
			shown = roll;
			keepName = roll.Name;
			status = $"{roll.Name}: seed {roll.Options.Seed}, {r.PropCount:n0} props, {roll.Seconds:0.0} s" + (roll.Ok ? "" : " - CHECKS FAILED");
			var fallback = r.Notes?.FirstOrDefault(n => n.StartsWith("note: "));
			if (fallback != null) status += ". " + char.ToUpper(fallback[6]) + fallback.Substring(7) + ".";
			if (SaveEveryRoll)
			{
				string saved = SaveRoll(roll);
				status += saved != null ? ". Saved to " + saved : ". Couldn't save it to the maps folder";
			}
			if (jobArgs.open) OpenRoll(roll);
		}

		void Drop(Roll r)
		{
			history.Remove(r);
			if (r.Preview != null) Destroy(r.Preview);
			if (SanctuaryMapLoader.Folder?.Directory == r.Folder) return; // open in the editor
			try { Directory.Delete(Path.GetDirectoryName(r.Folder), true); } catch (Exception) { }
		}

		// ------------------------------------------------------------ opening

		bool IsScratch(string dir) => dir != null && Path.GetFullPath(dir).StartsWith(Path.GetFullPath(ScratchDir), StringComparison.OrdinalIgnoreCase);

		void OpenRoll(Roll r)
		{
			// A roll replacing an untouched roll opens straight away; anything
			// else asks to save first, as File > Open does.
			bool untouched = !MapLuaParser.IsMapLoaded || (IsScratch(SanctuaryMapLoader.Folder?.Directory) && (Undo.Current == null || Undo.Current.History.Count == 0));
			if (untouched) { Load(r.Folder); return; }
			GenericPopup.ShowPopup(GenericPopup.PopupTypes.TriButton, "Save map", "Save the open map before opening the generated one?",
				"Yes", () => StartCoroutine(SaveThenLoad(r.Folder)), "No", () => Load(r.Folder), "Cancel", () => { });
		}

		IEnumerator SaveThenLoad(string folder)
		{
			MapLuaParser.Current.SaveMap();
			yield return null;
			while (MapLuaParser.SavingMapProcess) yield return null;
			Load(folder);
		}

		void Load(string folder) => MapLuaParser.Current.StartCoroutine(SanctuaryMapLoader.Load(folder));

		const string SaveRollsPref = "SanctuarySaveEveryRoll";

		/// Every finished roll is copied into the maps folder (the generator's
		/// "Save every map I generate" box).
		static bool SaveEveryRoll
		{
			get => PlayerPrefs.GetInt(SaveRollsPref, 0) == 1;
			set => PlayerPrefs.SetInt(SaveRollsPref, value ? 1 : 0);
		}

		/// Copies the shown roll into the maps folder under keepName and opens the copy.
		void Keep()
		{
			var r = shown;
			string maps = SanctuaryPaths.MyMapsDir;
			string name = keepName.Trim();
			string folderName = SanctuaryMapSaver.SafeFolderName(name);
			if (string.IsNullOrEmpty(folderName)) { status = "The name needs letters or digits."; return; }
			string dest = Path.Combine(maps, folderName);
			if (Directory.Exists(dest)) { status = $"A map folder named {folderName} already exists; pick another name."; return; }
			if (!CopyRoll(r, name, dest, out string error)) { status = "Couldn't keep it: " + error; return; }
			status = $"Kept as {dest}";
			bool openIsThis = SanctuaryMapLoader.Folder?.Directory == r.Folder;
			if (openIsThis && Undo.Current.History.Count > 0)
				status += ". Your edits to the open copy weren't saved into it; save the roll first (Ctrl+S) and keep again under another name to carry them over.";
			Load(dest);
		}

		/// Copies a finished roll into the maps folder without opening it,
		/// under the first free name ("Name", "Name 2", ...).
		static string SaveRoll(Roll r)
		{
			string maps = SanctuaryPaths.MyMapsDir;
			if (maps == null) return null;
			string name = r.Name;
			for (int i = 2; Directory.Exists(Path.Combine(maps, SanctuaryMapSaver.SafeFolderName(name))); i++) name = r.Name + " " + i;
			string dest = Path.Combine(maps, SanctuaryMapSaver.SafeFolderName(name));
			return CopyRoll(r, name, dest, out _) ? dest : null;
		}

		static bool CopyRoll(Roll r, string name, string dest, out string error)
		{
			error = null;
			string folderName = Path.GetFileName(dest);
			try
			{
				Directory.CreateDirectory(dest);
				string oldName = Path.GetFileName(r.Folder);
				foreach (var file in Directory.GetFiles(r.Folder, "*", SearchOption.AllDirectories))
				{
					string rel = file.Substring(r.Folder.Length + 1);
					if (rel == Generator.MarkerFile) continue; // a kept map is the player's, never overwritten by the generator
					if (rel.StartsWith(oldName + ".")) rel = folderName + rel.Substring(oldName.Length);
					string to = Path.Combine(dest, rel);
					Directory.CreateDirectory(Path.GetDirectoryName(to));
					File.Copy(file, to);
				}
				string sanmap = Path.Combine(dest, folderName + SanMapDocument.Extension);
				var doc = SanMapDocument.Load(sanmap);
				doc.Json["name"] = name;
				if (string.IsNullOrEmpty(doc.Credits)) doc.Credits = SanctuaryNewMapDialog.Author;
				doc.Save(sanmap);
				string config = Path.Combine(dest, folderName + ".config");
				if (File.Exists(config))
				{
					var c = JObject.Parse(File.ReadAllText(config));
					c["name"] = name;
					File.WriteAllText(config, c.ToString());
				}
			}
			catch (Exception e)
			{
				Debug.LogException(e);
				error = e.Message;
				return false;
			}
			return true;
		}

		// ------------------------------------------------------------ GUI

		void BlockMapInput()
		{
			var edit = MapLuaParser.Current?.EditMenu;
			if (edit == null) return;
			var m = Input.mousePosition;
			var gui = new Vector2(m.x, Screen.height - m.y);
			bool inside = (open && window.Contains(gui)) || (!(SanctuaryRestyle.Enabled && SanctuaryMapLoader.IsActive) && Opener.Contains(gui));
			if (inside) { edit.MauseOnGameplay = false; overUi = true; }
			else if (overUi)
			{
				overUi = false;
				edit.MauseOnGameplay = SanctuaryPointer.OverMap();
			}
		}

		public static bool IsOpen => current != null && current.open;

		/// Opens or closes the window (the rail's Generate button).
		public static void Toggle() { if (current != null) current.open = !current.open; }

		bool advanced;

		/// A uGUI window (New map, a popup) is up. IMGUI draws over uGUI, so
		/// the start screen's buttons would show through it.
		static bool UguiWindowOpen =>
			(AppMenu.instance != null && AppMenu.instance.NewMapWindow != null && AppMenu.instance.NewMapWindow.activeInHierarchy)
			|| (GenericPopup.Current != null && GenericPopup.Current.Pivot != null && GenericPopup.Current.Pivot.activeInHierarchy);

		void OnGUI()
		{
			GUI.skin = SanctuaryTheme.Skin;
			bool shell = SanctuaryRestyle.Enabled && SanctuaryMapLoader.IsActive;
			if (!SanctuaryRestyle.Enabled)
			{
				if (GUI.Button(Opener, new GUIContent(job != null ? "Generating..." : "Generate", "Open the map generator"))) open = !open;
			}
			else if (!shell && !open && !MapLuaParser.LoadingMapProcess && !UguiWindowOpen)
			{
				// the start screen's actions
				float w = 180 + 10 + 130 + 10 + 110, x = Screen.width / 2f - w / 2, y = Opener.y;
				if (GUI.Button(new Rect(x, y, 180, 38), new GUIContent(job != null ? "Generating..." : "Generate a map", "Open the map generator"), SanctuaryTheme.Style("primary"))) open = true;
				if (GUI.Button(new Rect(x + 190, y, 130, 38), "Open a map...", SanctuaryTheme.Style("ghost"))) AppMenu.instance?.OpenMap();
				if (GUI.Button(new Rect(x + 330, y, 110, 38), "New map", SanctuaryTheme.Style("ghost"))) AppMenu.instance?.OpenNewMap(); // MenuButton only answers while a menu is open
			}
			if (!open) return;
			window.width = Mathf.Min(1000, Screen.width - 20);
			window.height = Mathf.Min(880, Screen.height - SanctuaryTheme.TopBar - SanctuaryTheme.StatusBar - 12);
			window.x = Mathf.Clamp(window.x, 0, Screen.width - window.width);
			window.y = Mathf.Clamp(window.y, SanctuaryTheme.TopBar + 4, Screen.height - 40);
			SanctuaryTheme.WindowShadow(window);
			window = GUI.Window(0x5A9F, window, Draw, job != null ? "Map generator  <color=#F2A33A>· generating</color>" : "Map generator");
		}

		void Draw(int id)
		{
			if (SanctuaryTheme.CloseButton(window)) { open = false; return; }
			const float footer = 64;
			GUILayout.BeginHorizontal(GUILayout.Height(window.height - 46 - 16 - footer));
			GUILayout.BeginVertical(GUILayout.Width(330));
			optScroll = GUILayout.BeginScrollView(optScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none);
			DrawOptions();
			GUILayout.EndScrollView();
			GUILayout.EndVertical();
			// a hairline between the columns
			var sep = GUILayoutUtility.GetRect(25, 10, GUILayout.Width(25), GUILayout.ExpandHeight(true));
			SanctuaryTheme.Fill(new Rect(sep.x + 12, sep.y, 1, sep.height), SanctuaryTheme.BorderSoft);
			GUILayout.BeginVertical();
			DrawShown();
			GUILayout.FlexibleSpace();
			DrawHistory();
			GUILayout.EndVertical();
			GUILayout.EndHorizontal();
			DrawFooter();
			GUI.DragWindow(new Rect(0, 0, window.width - 44, 44));
		}

		Vector2 optScroll;

		void DrawOptions()
		{
			SanctuaryTheme.Heading("Seed");
			GUILayout.BeginHorizontal();
			seedText = GUILayout.TextField(seedText, GUILayout.Height(28), GUILayout.ExpandWidth(true));
			if (long.TryParse(seedText, out long s)) opt.Seed = s;
			if (GUILayout.Button(new GUIContent("Random", "A new random seed"), GUILayout.Height(28), GUILayout.Width(76))) { opt.Seed = NewSeed(); seedText = opt.Seed.ToString(); }
			GUILayout.EndHorizontal();

			SanctuaryTheme.Heading("Size");
			if (SanctuaryTheme.MultiSegmented(sizeSel, Sizes.Select(v => v.ToString()).ToArray())) FitSizes(false);

			SanctuaryTheme.Heading("Match");
			DrawMatches();

			var biomes = Biome.All.Select(b => b.Name).ToArray();
			var styleNames = Enum.GetNames(typeof(MapStyle));
			SanctuaryTheme.Heading("Style");
			string biomeForStyles = biomes.FirstOrDefault(biomeSel.Contains) ?? biomes[0];
			var styleImgs = new Texture[styleNames.Length + 1];
			styleImgs[0] = SanctuaryTheme.IconSprite(SanctuaryTheme.Icon.Spark).texture;
			for (int i = 0; i < styleNames.Length; i++) styleImgs[i + 1] = Thumb(styleNames[i], biomeForStyles);
			var ss = new HashSet<int>(styleSel.Select(x => 1 + (int)x));
			if (ss.Count == 0) ss.Add(0);
			if (SanctuaryTheme.MultiPictureCards(ss, styleImgs, new[] { "Any" }.Concat(styleNames).ToArray(), 4, 92, 310))
			{
				// "Any" clears the others; picking a style turns "Any" off
				bool anyNow = ss.Contains(0) && styleSel.Count > 0;
				styleSel.Clear();
				if (!anyNow) foreach (int i in ss) if (i > 0) styleSel.Add((MapStyle)(i - 1));
			}
			GUILayout.Label(styleSel.Count == 1 ? StyleBlurb(styleSel.First()) : styleSel.Count == 0 ? StyleBlurb(null) : $"One of these {styleSel.Count} styles each time.", SanctuaryTheme.Style("caption"));

			SanctuaryTheme.Heading("Biome");
			string styleForBiomes = styleNames.FirstOrDefault(n => styleSel.Contains((MapStyle)Enum.Parse(typeof(MapStyle), n))) ?? "Highlands";
			var bs = new HashSet<int>(biomes.Select((b, i) => (b, i)).Where(x => biomeSel.Contains(x.b)).Select(x => x.i));
			if (SanctuaryTheme.MultiPictureCards(bs, biomes.Select(b => (Texture)Thumb(styleForBiomes, b)).ToArray(), biomes, 3, 92, 310, keepOne: true))
			{ biomeSel.Clear(); foreach (int i in bs) biomeSel.Add(biomes[i]); }

			// the symmetries any picked match allows
			var kinds = matchSel.SelectMany(m => Symmetry.For(Matches[m].teams)).Distinct().ToArray();
			symSel.IntersectWith(kinds);
			SanctuaryTheme.Heading("Symmetry");
			var ks = new HashSet<int>(kinds.Select((k, i) => (k, i)).Where(x => symSel.Contains(x.k)).Select(x => x.i + 1));
			if (ks.Count == 0) ks.Add(0);
			if (SanctuaryTheme.MultiChips(ks, new[] { "Any" }.Concat(kinds.Select(SymLabel)).ToArray(), 310))
			{
				bool anyNow = ks.Contains(0) && symSel.Count > 0;
				symSel.Clear();
				if (!anyNow) foreach (int i in ks) if (i > 0) symSel.Add(kinds[i - 1]);
			}
			if (matchSel.Count > 1 && symSel.Count > 0)
				GUILayout.Label("A match that allows none of these gets any symmetry.", SanctuaryTheme.Style("caption"));

			GUILayout.Space(4);
			advanced = GUILayout.Toggle(advanced, "Fine-tune resources, props and relief");
			if (advanced)
			{
				opt.Resources = Math.Round(SanctuaryTheme.Slider("Resources", (float)opt.Resources, 0.5f, 2, "0.00'x'"), 2);
				opt.Props = Math.Round(SanctuaryTheme.Slider("Props", (float)opt.Props, 0, 2, "0.00'x'"), 2);
				opt.Relief = Math.Round(SanctuaryTheme.Slider("Relief", (float)opt.Relief, 0.5f, 1.6f, "0.00'x'"), 2);
				opt.Erode = GUILayout.Toggle(opt.Erode, "Erosion");
			}

			SanctuaryTheme.Heading("Random batch");
			batchCount = Mathf.RoundToInt(SanctuaryTheme.Slider("Maps", batchCount, 1, 50, "0"));
			GUILayout.Label("Each map gets a random seed and one of each thing picked above (pick several sizes, matches, styles or biomes to mix them). They're made as previews: pick one to open it.", SanctuaryTheme.Style("caption"));
			GUI.enabled = job == null && queue.Count == 0;
			if (GUILayout.Button(new GUIContent($"Roll {batchCount} random map{(batchCount == 1 ? "" : "s")}", "Previews only, kept in the history"), GUILayout.Height(30))) RollBatch();
			GUI.enabled = true;
		}

		int batchCount = 8, batchTotal, batchDone;

		void RollBatch()
		{
			var rnd = new System.Random();
			for (int i = 0; i < batchCount; i++)
				queue.Enqueue((Pick(rnd.Next(1, 999999), rnd), false));
			batchTotal = batchCount; batchDone = 0;
		}

		/// One map's options from what is picked: a match, a size it fits
		/// on, a style, biome and symmetry.
		GenOptions Pick(long seed, System.Random rnd = null)
		{
			rnd ??= new System.Random((int)(seed % int.MaxValue));
			T One<T>(IEnumerable<T> from) { var a = from.ToArray(); return a[rnd.Next(a.Length)]; }
			var o = opt.Clone();
			o.Seed = seed;
			var m = Matches[One(matchSel)];
			o.Players = m.players; o.Teams = m.teams;
			var fits = sizeSel.Select(i => Sizes[i]).Where(z => m.players <= GenOptions.MaxPlayers(z)).ToArray();
			o.Playable = fits.Length > 0 ? One(fits) : Sizes.First(z => m.players <= GenOptions.MaxPlayers(z));
			o.Style = styleSel.Count == 0 ? (MapStyle?)null : One(styleSel);
			o.Biome = One(biomeSel);
			var ok = symSel.Where(k => Symmetry.For(o.TeamCount).Contains(k)).ToArray();
			o.Symmetry = ok.Length == 0 ? (SymmetryKind?)null : One(ok);
			return o;
		}

		/// Every even split the generator makes, in rows: two teams, three
		/// and four, more teams, free for all.
		static readonly (int players, int teams)[] Matches =
		{
			(2, 2), (4, 2), (6, 2), (8, 2), (10, 2), (12, 2), (14, 2), (16, 2),
			(6, 3), (9, 3), (12, 3), (15, 3), (8, 4), (12, 4), (16, 4),
			(10, 5), (15, 5), (12, 6), (14, 7), (16, 8),
			(3, 3), (4, 4), (5, 5), (6, 6), (7, 7), (8, 8), (10, 10), (12, 12), (16, 16),
		};

		static string MatchLabel(int players, int teams)
		{
			if (teams == players && players > 2) return "FFA " + players;
			if (teams > 4) return $"{teams}×{players / teams}";
			return string.Join("v", Enumerable.Repeat((players / teams).ToString(), teams));
		}

		void DrawMatches()
		{
			var groups = new[]
			{
				("Two teams", (Func<(int players, int teams), bool>)(m => m.teams == 2)),
				("Three and four teams", m => (m.teams == 3 || m.teams == 4) && m.teams < m.players),
				("More teams", m => m.teams > 4 && m.teams < m.players),
				("Free for all", m => m.teams == m.players && m.players > 2),
			};
			foreach (var (name, test) in groups)
			{
				int[] ix = Enumerable.Range(0, Matches.Length).Where(i => test(Matches[i])).ToArray();
				GUILayout.Label(name, SanctuaryTheme.Style("caption"));
				var local = new HashSet<int>(ix.Select((g, k) => (g, k)).Where(x => matchSel.Contains(x.g)).Select(x => x.k));
				if (SanctuaryTheme.MultiChips(local, ix.Select(i => MatchLabel(Matches[i].players, Matches[i].teams)).ToArray(), 310))
				{
					var before = new HashSet<int>(matchSel);
					foreach (int g in ix) matchSel.Remove(g);
					foreach (int k in local) matchSel.Add(ix[k]);
					if (matchSel.Count == 0) matchSel.UnionWith(before);  // keep at least one
					FitSizes(true);
				}
			}
			int combos = matchSel.Sum(m => Math.Max(1, sizeSel.Count(z => Matches[m].players <= GenOptions.MaxPlayers(Sizes[z]))));
			string note = matchSel.Count == 1 && sizeSel.Count == 1
				? $"{Matches[matchSel.First()].players} players on {Sizes[sizeSel.First()]} m (up to {GenOptions.MaxPlayers(Sizes[sizeSel.First()])} fit)."
				: $"{combos} size and match pairs: each map picks one. A match goes only on the sizes it fits.";
			GUILayout.Label(note, SanctuaryTheme.Style("caption"));
		}

		/// Keeps every picked match playable on a picked size: after a match
		/// is added, the smallest size it fits joins the sizes; after sizes
		/// change, matches that fit none of them are dropped (or, if that
		/// would leave none, the biggest that fits replaces them).
		void FitSizes(bool matchesChanged)
		{
			int maxP = sizeSel.Max(z => GenOptions.MaxPlayers(Sizes[z]));
			if (matchesChanged)
			{
				foreach (int m in matchSel)
					if (!sizeSel.Any(z => Matches[m].players <= GenOptions.MaxPlayers(Sizes[z])))
						sizeSel.Add(Array.FindIndex(Sizes, z => Matches[m].players <= GenOptions.MaxPlayers(z)));
				return;
			}
			var keep = matchSel.Where(m => Matches[m].players <= maxP).ToList();
			if (keep.Count == 0)
			{
				var old = Matches[matchSel.First()];
				bool ffa = old.teams == old.players && old.players > 2;
				int best = Enumerable.Range(0, Matches.Length)
					.Where(i => Matches[i].players <= maxP && (ffa ? Matches[i].teams == Matches[i].players : Matches[i].teams == old.teams))
					.DefaultIfEmpty(0).OrderByDescending(i => Matches[i].players).First();
				keep.Add(best);
			}
			matchSel.Clear(); matchSel.UnionWith(keep);
		}

		static readonly Dictionary<string, Texture2D> thumbs = new Dictionary<string, Texture2D>();

		/// A small preview of a style in a biome, made with the generator and
		/// shipped in Resources/MapGenThumbs.
		static Texture2D Thumb(string style, string biome)
		{
			string key = style + "_" + biome;
			if (!thumbs.TryGetValue(key, out var t)) thumbs[key] = t = Resources.Load<Texture2D>("MapGenThumbs/" + key);
			return t;
		}

		static string StyleBlurb(MapStyle? s) => s switch
		{
			null => "Picked from the seed.",
			MapStyle.Highlands => "Low ground with plateaus, some ponds.",
			MapStyle.Canyons => "High ground cut by low valleys.",
			MapStyle.Rift => "A canyon river between the sides, with fords.",
			MapStyle.Crater => "A walled crater lake in the middle, with passes.",
			MapStyle.Lakes => "Lakes between the plateaus, water behind bases.",
			MapStyle.Coast => "Sea on the edges: bays, headlands, islands.",
			_ => "",
		};

		void DrawFooter()
		{
			SanctuaryTheme.Divider(0);
			GUILayout.Space(10);
			GUILayout.BeginHorizontal();
			bool idle = job == null && queue.Count == 0;
			string busy = job != null ? (batchTotal > 0 ? $"Batch {batchDone + 1} of {batchTotal}.  " : "") + $"{status}  {lastLog}" + (batchTotal == 0 && queue.Count > 0 ? $"  (+{queue.Count} queued)" : "") : status;
			GUILayout.Label(busy, SanctuaryTheme.Style("caption"), GUILayout.Width(300), GUILayout.Height(30));
			GUILayout.FlexibleSpace();
			if (queue.Count > 0 && GUILayout.Button(new GUIContent("Stop", "Drop the maps still waiting; the one being made finishes"), SanctuaryTheme.Style("ghost"), GUILayout.Height(30), GUILayout.Width(70)))
			{ queue.Clear(); batchTotal = 0; }
			GUI.enabled = idle;
			if (GUILayout.Button(new GUIContent("Reroll", "A new random seed, made and opened"), GUILayout.Height(30), GUILayout.Width(80)))
			{
				opt.Seed = NewSeed(); seedText = opt.Seed.ToString();
				queue.Enqueue((Pick(opt.Seed), true));
			}
			if (GUILayout.Button(new GUIContent("Generate", "Make this seed and open it"), SanctuaryTheme.Style("primary"), GUILayout.Height(30), GUILayout.Width(120)))
				queue.Enqueue((Pick(opt.Seed), true));
			GUI.enabled = true;
			GUILayout.EndHorizontal();
		}

		static string SymLabel(SymmetryKind k) => k switch
		{
			SymmetryKind.Point2 => "Rotate 180",
			SymmetryKind.MirrorX => "Mirror W|E",
			SymmetryKind.MirrorZ => "Mirror N|S",
			SymmetryKind.Diagonal => "Diagonal",
			SymmetryKind.Quad => "Rotate 90",
			SymmetryKind.Rotate => "Round",
			_ => k.ToString(),
		};

		static void Row(string label, Action body)
		{
			GUILayout.BeginHorizontal();
			GUILayout.Label(label, GUILayout.Width(70));
			body();
			GUILayout.EndHorizontal();
		}

		static void Slider(string label, ref double v, double min, double max, string unit)
		{
			GUILayout.BeginHorizontal();
			GUILayout.Label($"{label} {v:0.00}{unit}", GUILayout.Width(110));
			v = Math.Round(GUILayout.HorizontalSlider((float)v, (float)min, (float)max), 2);
			GUILayout.EndHorizontal();
		}

		void DrawShown()
		{
			float rightW = window.width - 32 - 330 - 25;
			float size = Mathf.Clamp(Mathf.Min(window.height - 46 - 16 - 64 - 170, rightW - 230), 200, 460);
			GUILayout.BeginHorizontal();
			var r = GUILayoutUtility.GetRect(size, size, GUILayout.Width(size), GUILayout.Height(size));
			SanctuaryTheme.Fill(r, SanctuaryTheme.Inset, 10);
			if (shown?.Preview != null)
				GUI.DrawTexture(new Rect(r.x + 2, r.y + 2, r.width - 4, r.height - 4), shown.Preview, ScaleMode.ScaleToFit, true, 0, Color.white, Vector4.zero, 8f);
			else
			{
				var c = new Rect(r.center.x - 16, r.center.y - 44, 32, 32);
				var old = GUI.color; GUI.color = SanctuaryTheme.Text3;
				GUI.DrawTexture(c, SanctuaryTheme.IconSprite(SanctuaryTheme.Icon.Spark).texture);
				GUI.color = old;
				GUI.Label(new Rect(r.x, r.center.y, r.width, 50), job != null ? "Generating..." : "Pick the options, then Generate.\nThe map opens as soon as it's made.",
					new GUIStyle(SanctuaryTheme.Style("caption")) { alignment = TextAnchor.UpperCenter });
			}
			if (job != null && Event.current.type == EventType.Repaint)
			{
				// a sweeping bar along the preview's bottom edge while a job runs
				float t = (float)(Time.realtimeSinceStartup % 1.4) / 1.4f;
				SanctuaryTheme.Fill(new Rect(r.x + 8, r.yMax - 6, r.width - 16, 2), SanctuaryTheme.Border, 1);
				SanctuaryTheme.Fill(new Rect(r.x + 8 + (r.width - 16) * Mathf.Max(0, t - 0.25f), r.yMax - 6, (r.width - 16) * 0.25f, 2), SanctuaryTheme.Accent, 1);
			}

			// the roll's details beside the preview
			GUILayout.Space(14);
			GUILayout.BeginVertical();
			if (shown == null)
			{
				GUILayout.Label("No rolls yet", SanctuaryTheme.Style("title"));
				GUILayout.Label("Rolls stay here until you close the editor.", SanctuaryTheme.Style("caption"));
				GUILayout.Space(8);
				MapsFolderControls();
			}
			else
			{
				bool isOpen = SanctuaryMapLoader.Folder?.Directory == shown.Folder;
				GUILayout.Label(shown.Name.Replace('_', ' '), SanctuaryTheme.Style("title"));
				GUILayout.Label($"Seed {shown.Options.Seed}", SanctuaryTheme.Style("caption"));
				GUILayout.Space(6);
				Fact("Size", $"{shown.Options.Playable} m");
				Fact("Match", MatchLabel(shown.Options.Players, shown.Options.TeamCount));
				Fact("Style", shown.Options.Style?.ToString() ?? "any");
				Fact("Biome", shown.Options.Biome);
				Fact("Time", $"{shown.Seconds:0.0} s");
				Fact("Checks", shown.Ok ? "passed" : "see report", shown.Ok ? SanctuaryTheme.Good : SanctuaryTheme.Danger);
				GUILayout.Space(8);
				GUI.enabled = !isOpen && job == null;
				if (GUILayout.Button(isOpen ? "Open in the editor" : "Open", GUILayout.Height(28))) OpenRoll(shown);
				GUI.enabled = true;
				if (GUILayout.Button(new GUIContent("Use its settings", "Copy this roll's seed and options into the controls"), SanctuaryTheme.Style("ghost"), GUILayout.Height(28))) UseSettings(shown.Options);
				GUILayout.Space(8);
				SanctuaryTheme.Heading("Keep as");
				keepName = GUILayout.TextField(keepName, GUILayout.Height(28));
				GUI.enabled = job == null && SanctuaryPaths.MyMapsDir != null;
				if (GUILayout.Button(new GUIContent("Keep", "Save it to your maps folder and open it"), SanctuaryTheme.Style("primary"), GUILayout.Height(30))) Keep();
				GUI.enabled = true;
				GUILayout.Space(4);
				MapsFolderControls();
				GUILayout.Space(6);
				SanctuaryTheme.Heading("Report");
				reportScroll = GUILayout.BeginScrollView(reportScroll, GUILayout.ExpandHeight(true));
				GUILayout.Label(shown.Report, SanctuaryTheme.Style("caption"));
				GUILayout.EndScrollView();
			}
			GUILayout.EndVertical();
			GUILayout.EndHorizontal();
		}

		/// The maps folder (where Keep, New map and Save As go) and the
		/// save-every-roll box.
		static void MapsFolderControls()
		{
			string dir = SanctuaryPaths.MyMapsDir;
			GUILayout.BeginHorizontal();
			GUILayout.Label(new GUIContent("Maps folder: " + (SanctuaryPaths.MyMapsIsGame ? "the game's Maps" : dir ?? "not set"), dir ?? ""), SanctuaryTheme.Style("caption"));
			GUILayout.FlexibleSpace();
			if (GUILayout.Button(new GUIContent("Change...", "Where maps are saved. The game only lists its own Maps folder."), SanctuaryTheme.Style("ghost"), GUILayout.Height(24), GUILayout.Width(80)))
			{
				var picked = SFB.StandaloneFileBrowser.OpenFolderPanel("Folder for your maps", dir ?? "", false);
				if (picked.Length > 0 && !string.IsNullOrEmpty(picked[0])) SanctuaryPaths.MyMapsDir = picked[0];
			}
			if (!SanctuaryPaths.MyMapsIsGame && SanctuaryPaths.MapsDir != null
				&& GUILayout.Button(new GUIContent("Game's", "Back to the game's Maps folder"), SanctuaryTheme.Style("ghost"), GUILayout.Height(24), GUILayout.Width(60)))
				SanctuaryPaths.MyMapsDir = "";
			GUILayout.EndHorizontal();
			bool every = GUILayout.Toggle(SaveEveryRoll, new GUIContent(" Save every map I generate there", "Copies each roll there as it's made"));
			if (every != SaveEveryRoll) SaveEveryRoll = every;
		}

		static void Fact(string label, string value, Color? color = null)
		{
			GUILayout.BeginHorizontal();
			GUILayout.Label(label, SanctuaryTheme.Style("caption"), GUILayout.Width(64));
			var st = SanctuaryTheme.Style("value");
			var old = st.normal.textColor;
			st.alignment = TextAnchor.MiddleLeft;
			if (color.HasValue) st.normal.textColor = color.Value;
			GUILayout.Label(value, st);
			st.normal.textColor = old; st.alignment = TextAnchor.MiddleRight;
			GUILayout.EndHorizontal();
		}

		void UseSettings(GenOptions o)
		{
			opt.Seed = o.Seed; seedText = o.Seed.ToString();
			opt.Resources = o.Resources; opt.Props = o.Props; opt.Relief = o.Relief; opt.Erode = o.Erode;
			sizeSel.Clear(); sizeSel.Add(Math.Max(0, Array.IndexOf(Sizes, o.Playable)));
			int mi = Array.FindIndex(Matches, m => m.players == o.Players && m.teams == o.TeamCount);
			matchSel.Clear(); matchSel.Add(Math.Max(0, mi));
			styleSel.Clear(); if (o.Style.HasValue) styleSel.Add(o.Style.Value);
			biomeSel.Clear(); biomeSel.Add(o.Biome);
			symSel.Clear(); if (o.Symmetry.HasValue) symSel.Add(o.Symmetry.Value);
		}

		void DrawHistory()
		{
			SanctuaryTheme.Heading(history.Count == 0 ? "History" : $"History  ·  {history.Count}");
			histScroll = GUILayout.BeginScrollView(histScroll, false, false, GUI.skin.horizontalScrollbar, GUIStyle.none, GUIStyle.none, GUILayout.Height(96));
			GUILayout.BeginHorizontal();
			if (history.Count == 0)
				for (int i = 0; i < 5; i++)
				{
					var r = GUILayoutUtility.GetRect(76, 76, GUILayout.Width(76), GUILayout.Height(76));
					SanctuaryTheme.Fill(r, SanctuaryTheme.Inset, 8);
					GUILayout.Space(8);
				}
			foreach (var r in history.ToList())
			{
				var content = new GUIContent(r.Preview, $"{r.Name}, seed {r.Options.Seed}" + (r.Ok ? "" : " (checks failed)"));
				bool sel = r == shown;
				if (GUILayout.Toggle(sel, content, SanctuaryTheme.Style("tile"), GUILayout.Width(76), GUILayout.Height(76)) && !sel) { shown = r; keepName = r.Name; }
				if (!r.Ok && Event.current.type == EventType.Repaint)
				{
					var last = GUILayoutUtility.GetLastRect();
					SanctuaryTheme.Fill(new Rect(last.xMax - 12, last.y + 6, 6, 6), SanctuaryTheme.Danger, 3);
				}
			}
			GUILayout.FlexibleSpace();
			GUILayout.EndHorizontal();
			GUILayout.EndScrollView();
		}
	}
}
