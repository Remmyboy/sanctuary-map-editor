// Keeps the editor up to date from the GitHub releases.
//
// A few seconds after start it asks GitHub for the latest release. When that
// is newer than this build (and has a "-win64.zip"), a card in the corner
// offers to update. "Update now" downloads the zip to %TEMP%, writes a small
// PowerShell script and closes the editor; the script waits for it to exit,
// unzips the release over the install folder and starts the editor again.
// A running exe can't overwrite itself, hence the script.
//
// Only the install folder is touched. Maps live in the game's Maps folder,
// backups in %LOCALAPPDATA%, settings in the registry, so all of those stay.
// A folder the editor can't write to (Program Files, say) gets the release
// page opened instead.
//
// Command line: -no-update-check turns it off; -update-feed <url> reads
// another release JSON (file:// works) and -update-now presses "Update now"
// as soon as an update is found: both are for testing.
using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;

namespace Sanctuary
{
	public class SanctuaryUpdater : MonoBehaviour
	{
		const string Feed = "https://api.github.com/repos/Remmyboy/sanctuary-map-editor/releases/latest";
		const string SkipKey = "Update_Skip", PendingKey = "Update_Pending";
		const float W = 420, H = 118;

		enum State { Hidden, Available, ConfirmUnsaved, Downloading, Note }
		State state;
		string latest, page, zipUrl, note, logPath;
		long zipSize;
		float progress, noteUntil;
		UnityWebRequest download;
		bool autoUpdate;

		static string[] Args => Environment.GetCommandLineArgs();
		static string Arg(string name)
		{
			int i = Array.IndexOf(Args, name);
			return i >= 0 && i + 1 < Args.Length ? Args[i + 1] : null;
		}

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		static void Boot()
		{
			if (Application.isEditor || Args.Contains("-no-update-check")) return;
			// scripted runs (generate, screenshot, quit) don't want a card in the way
			bool scripted = Args.Contains("-quit") || Args.Contains("-generate") || Args.Contains("-screenshot");
			if (scripted && Arg("-update-feed") == null) return;
			var go = new GameObject("SanctuaryUpdater");
			DontDestroyOnLoad(go);
			go.AddComponent<SanctuaryUpdater>();
		}

		static string InstallDir => Path.GetDirectoryName(Application.dataPath);
		static string WorkDir => Path.Combine(Path.GetTempPath(), "SanctuaryMapEditorUpdate");

		Rect Card => new Rect(Screen.width - W - 16, Screen.height - SanctuaryTheme.StatusBar - H - 16, W, H);

		void Awake()
		{
			autoUpdate = Args.Contains("-update-now");
			SanctuaryPointer.Register(g => this != null && state != State.Hidden && Card.Contains(g));
		}

		IEnumerator Start()
		{
			// after an update: say whether it took
			string pending = PlayerPrefs.GetString(PendingKey, "");
			if (pending.Length > 0)
			{
				PlayerPrefs.DeleteKey(PendingKey);
				logPath = Path.Combine(WorkDir, "update.log");
				if (SameVersion(pending, EditorVersion.Current)) Show($"Updated to {pending}.", 8);
				else Show($"The update to {pending} didn't finish. You're still on {EditorVersion.Current}.", 20, true);
			}

			yield return new WaitForSecondsRealtime(autoUpdate ? 0.5f : 3f);
			yield return Check();
		}

		IEnumerator Check()
		{
			using (var req = UnityWebRequest.Get(Arg("-update-feed") ?? Feed))
			{
				req.SetRequestHeader("User-Agent", "SanctuaryMapEditor");
				req.SetRequestHeader("Accept", "application/vnd.github+json");
				req.timeout = 15;
				yield return req.SendWebRequest();
				if (req.result != UnityWebRequest.Result.Success) { Debug.Log("Update check: " + req.error); yield break; }
				try
				{
					var j = JObject.Parse(req.downloadHandler.text);
					latest = (string)j["tag_name"];
					page = (string)j["html_url"];
					var asset = (j["assets"] as JArray)?.FirstOrDefault(a => ((string)a["name"] ?? "").EndsWith("-win64.zip", StringComparison.OrdinalIgnoreCase));
					zipUrl = (string)asset?["browser_download_url"];
					zipSize = (long?)asset?["size"] ?? 0;
				}
				catch (Exception e) { Debug.Log("Update check: can't read the release: " + e.Message); yield break; }
			}
			Debug.Log($"Update check: latest {latest}, this is {EditorVersion.Current}");
			if (!Newer(latest, EditorVersion.Current) || zipUrl == null) yield break;
			if (!autoUpdate && PlayerPrefs.GetString(SkipKey, "") == latest) yield break;
			state = State.Available;
			if (autoUpdate) UpdateNow(true);
		}

		// ---- versions ----------------------------------------------------------

		static Version Parse(string latest)
		{
			if (string.IsNullOrEmpty(latest)) return null;
			string s = latest.Trim().TrimStart('v', 'V');
			int dash = s.IndexOf('-');
			if (dash >= 0) s = s.Substring(0, dash);
			if (!s.Contains(".")) s += ".0";
			return Version.TryParse(s, out var v) ? v : null;
		}

		static bool Newer(string latest, string current)
		{
			Version l = Parse(latest), c = Parse(current);
			if (l == null || c == null) return false;
			int cmp = l.CompareTo(c);
			return cmp > 0 || (cmp == 0 && current.Contains("-") && !latest.Contains("-"));
		}

		static bool SameVersion(string a, string b) { var x = Parse(a); return x != null && x.Equals(Parse(b)); }

		// ---- updating ----------------------------------------------------------

		void UpdateNow(bool force)
		{
			if (!force && SanctuaryShell.Dirty) { state = State.ConfirmUnsaved; return; }
			if (!CanWrite(InstallDir))
			{
				Application.OpenURL(page);
				Show("The editor's folder is read-only, so the release page is open in your browser instead.", 12);
				return;
			}
			StartCoroutine(Download());
		}

		static bool CanWrite(string dir)
		{
			try
			{
				string probe = Path.Combine(dir, ".update-probe");
				File.WriteAllText(probe, "");
				File.Delete(probe);
				return true;
			}
			catch { return false; }
		}

		IEnumerator Download()
		{
			state = State.Downloading;
			progress = 0;
			Directory.CreateDirectory(WorkDir);
			string zip = Path.Combine(WorkDir, $"SanctuaryMapEditor-{latest}.zip");
			using (download = new UnityWebRequest(zipUrl, UnityWebRequest.kHttpVerbGET))
			{
				download.downloadHandler = new DownloadHandlerFile(zip) { removeFileOnAbort = true };
				download.SetRequestHeader("User-Agent", "SanctuaryMapEditor");
				var op = download.SendWebRequest();
				while (!op.isDone) { progress = download.downloadProgress; yield return null; }
				bool ok = download.result == UnityWebRequest.Result.Success;
				string err = download.error;
				download = null;
				if (!ok) { Show("The download failed: " + err, 15); yield break; }
			}
			if (zipSize > 0 && new FileInfo(zip).Length != zipSize) { Show("The download was incomplete. Try again later.", 15); yield break; }

			try { Launch(zip); }
			catch (Exception e) { Show("Couldn't start the update: " + e.Message, 15); yield break; }
			PlayerPrefs.SetString(PendingKey, latest);
			PlayerPrefs.Save();
			OnFafEditorQuit.ForceQuit();
		}

		void Launch(string zip)
		{
			string script = Path.Combine(WorkDir, "update.ps1");
			File.WriteAllText(script, Script);
			string exe = Path.Combine(InstallDir, "SanctuaryMapEditor.exe");
			string log = Path.Combine(WorkDir, "update.log");
			string args = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File " + Q(script)
				+ " -ParentPid " + Process.GetCurrentProcess().Id
				+ " -Zip " + Q(zip) + " -Dest " + Q(InstallDir) + " -Exe " + Q(exe) + " -Log " + Q(log);
			var psi = new ProcessStartInfo("powershell.exe", args) { UseShellExecute = false, CreateNoWindow = true };
			// a PowerShell 7 module path, if the editor inherited one, breaks Windows PowerShell's modules
			psi.EnvironmentVariables.Remove("PSModulePath");
			Process.Start(psi);
		}

		static string Q(string s) => "\"" + s + "\"";

		// Waits for the editor to close, unzips the release over its folder and
		// starts it again (the old one if anything went wrong).
		const string Script = @"param([int]$ParentPid, [string]$Zip, [string]$Dest, [string]$Exe, [string]$Log)
Start-Transcript -Path $Log -Force | Out-Null
try {
	try { Wait-Process -Id $ParentPid -Timeout 120 -ErrorAction Stop } catch { }
	Start-Sleep -Seconds 1
	$tmp = Join-Path (Split-Path $Zip) 'extract'
	if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
	Add-Type -AssemblyName System.IO.Compression.FileSystem
	[IO.Compression.ZipFile]::ExtractToDirectory($Zip, $tmp)
	$new = Get-ChildItem $tmp -Recurse -Filter 'SanctuaryMapEditor.exe' | Select-Object -First 1
	if (-not $new) { throw 'no SanctuaryMapEditor.exe in the zip' }
	robocopy $new.DirectoryName $Dest /E /R:10 /W:1 /NFL /NDL /NP /NJH
	if ($LASTEXITCODE -ge 8) { throw ""copying failed (robocopy $LASTEXITCODE)"" }
	Remove-Item $tmp -Recurse -Force
	Remove-Item $Zip -Force
	Write-Output 'updated'
} catch {
	Write-Output (""update failed: "" + $_)
}
Start-Process -FilePath $Exe -WorkingDirectory $Dest
Stop-Transcript | Out-Null
";

		// ---- the card ----------------------------------------------------------

		bool noteIsError;

		void Show(string text, float seconds, bool error = false)
		{
			note = text; noteIsError = error;
			noteUntil = Time.realtimeSinceStartup + seconds;
			state = State.Note;
		}

		void Update()
		{
			if (state == State.Note && Time.realtimeSinceStartup > noteUntil) state = State.Hidden;
		}

		void OnGUI()
		{
			if (state == State.Hidden) return;
			GUI.skin = SanctuaryTheme.Skin;
			GUI.depth = -100;
			var r = Card;
			SanctuaryTheme.WindowShadow(r);
			if (Event.current.type == EventType.Repaint)
			{
				SanctuaryTheme.Fill(r, state == State.Note && noteIsError ? SanctuaryTheme.Danger : SanctuaryTheme.Border, 10);
				SanctuaryTheme.Fill(new Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2), SanctuaryTheme.Panel, 9);
			}
			// swallow clicks on the card's background
			if (Event.current.type == EventType.MouseDown && r.Contains(Event.current.mousePosition)) GUI.FocusControl(null);
			var inner = new Rect(r.x + 16, r.y + 12, r.width - 32, r.height - 24);
			GUILayout.BeginArea(inner);
			switch (state)
			{
				case State.Available:
					GUILayout.Label($"Update available: {latest}", SanctuaryTheme.Style("title"));
					GUILayout.Label($"You have {EditorVersion.Current}. Updating closes the editor and reopens it on the new version.", SanctuaryTheme.Style("caption"));
					GUILayout.FlexibleSpace();
					GUILayout.BeginHorizontal();
					if (GUILayout.Button("Update now", SanctuaryTheme.Style("primary"), GUILayout.Width(120), GUILayout.Height(30))) UpdateNow(false);
					if (GUILayout.Button("What's new", SanctuaryTheme.Style("ghost"), GUILayout.Height(30))) Application.OpenURL(page);
					if (GUILayout.Button("Later", SanctuaryTheme.Style("ghost"), GUILayout.Height(30))) state = State.Hidden;
					if (GUILayout.Button("Skip", SanctuaryTheme.Style("ghost"), GUILayout.Height(30))) { PlayerPrefs.SetString(SkipKey, latest); PlayerPrefs.Save(); state = State.Hidden; }
					GUILayout.EndHorizontal();
					break;
				case State.ConfirmUnsaved:
					GUILayout.Label("Your map has unsaved changes", SanctuaryTheme.Style("title"));
					GUILayout.Label("Save it first (File > Save), or update anyway and lose them.", SanctuaryTheme.Style("caption"));
					GUILayout.FlexibleSpace();
					GUILayout.BeginHorizontal();
					if (GUILayout.Button("Update anyway", SanctuaryTheme.Style("ghost"), GUILayout.Width(130), GUILayout.Height(30))) UpdateNow(true);
					if (GUILayout.Button("Cancel", SanctuaryTheme.Style("primary"), GUILayout.Width(90), GUILayout.Height(30))) state = State.Available;
					GUILayout.EndHorizontal();
					break;
				case State.Downloading:
					GUILayout.Label($"Downloading {latest}...", SanctuaryTheme.Style("title"));
					GUILayout.Label($"{progress * 100:0}%{(zipSize > 0 ? $" of {zipSize / 1048576.0:0} MB" : "")}. The editor closes and reopens when it's done.", SanctuaryTheme.Style("caption"));
					GUILayout.FlexibleSpace();
					var bar = GUILayoutUtility.GetRect(inner.width, 6);
					if (Event.current.type == EventType.Repaint)
					{
						SanctuaryTheme.Fill(bar, SanctuaryTheme.Raised, 3);
						SanctuaryTheme.Fill(new Rect(bar.x, bar.y, bar.width * progress, bar.height), SanctuaryTheme.Accent, 3);
					}
					break;
				case State.Note:
					GUILayout.Label(noteIsError ? "Update" : "Up to date", SanctuaryTheme.Style("title"));
					GUILayout.Label(note, SanctuaryTheme.Style("caption"));
					GUILayout.FlexibleSpace();
					GUILayout.BeginHorizontal();
					if (noteIsError && logPath != null && File.Exists(logPath) && GUILayout.Button("Open log", SanctuaryTheme.Style("ghost"), GUILayout.Width(100), GUILayout.Height(28)))
						Application.OpenURL("file:///" + logPath.Replace('\\', '/'));
					if (GUILayout.Button("OK", SanctuaryTheme.Style("ghost"), GUILayout.Width(70), GUILayout.Height(28))) state = State.Hidden;
					GUILayout.EndHorizontal();
					break;
			}
			GUILayout.EndArea();
		}

		void OnDestroy() { download?.Abort(); }
	}
}
