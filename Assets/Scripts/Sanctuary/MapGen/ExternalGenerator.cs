// Runs the generator in the SanMapGen command-line tool (shipped next to the
// editor) instead of in the editor's own process. Unity's Mono runtime runs
// the generator's number crunching several times slower than .NET does, so
// the editor hands a roll to the tool and reads the result back: the tool
// prints its progress and ends with one "RESULT {json}" line.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace Sanctuary.MapGen
{
	public static class ExternalGenerator
	{
		const string Prefix = "RESULT ";

		/// The tool's last line for a finished roll (r) or a failed one (error).
		public static string ResultLine(GenResult r, string error)
		{
			var o = new JObject();
			if (r == null) o["error"] = error;
			else
			{
				o["folder"] = r.Folder;
				o["props"] = r.PropCount;
				o["seconds"] = r.Elapsed.TotalSeconds;
				o["errors"] = new JArray(r.Report.Errors.Cast<object>().ToArray());
				o["info"] = new JArray(r.Report.Info.Cast<object>().ToArray());
				o["notes"] = new JArray(r.Notes.Cast<object>().ToArray());
			}
			return Prefix + o.ToString(Newtonsoft.Json.Formatting.None);
		}

		/// Generates with the tool at `exe`. Progress lines go to `log`
		/// (without the tool's timestamps). Throws GenerationFailed for a
		/// roll the generator gave up on (the message is the generator's),
		/// and other exceptions if the tool could not be run at all.
		/// `started` receives the process, so a caller can kill it.
		public static GenResult Run(string exe, GenOptions o, string mapsDir, Action<string> log, string outDir, Action<Process> started = null)
		{
			var args = new List<string>
			{
				"--result", "--seed", o.Seed.ToString(CultureInfo.InvariantCulture),
				"--size", o.Playable.ToString(CultureInfo.InvariantCulture),
				"--players", o.Players.ToString(CultureInfo.InvariantCulture),
				"--biome", o.Biome,
				"--resources", o.Resources.ToString("R", CultureInfo.InvariantCulture),
				"--props", o.Props.ToString("R", CultureInfo.InvariantCulture),
				"--relief", o.Relief.ToString("R", CultureInfo.InvariantCulture),
				"--maps", mapsDir,
			};
			if (!string.IsNullOrWhiteSpace(o.Name)) { args.Add("--name"); args.Add(o.Name); }
			if (o.Teams > 0) { args.Add("--teams"); args.Add(o.Teams.ToString(CultureInfo.InvariantCulture)); }
			if (o.Symmetry.HasValue) { args.Add("--symmetry"); args.Add(o.Symmetry.Value.ToString()); }
			if (o.Style.HasValue) { args.Add("--style"); args.Add(o.Style.Value.ToString()); }
			if (!o.Erode) args.Add("--no-erosion");
			if (outDir != null) { args.Add("--out"); args.Add(outDir); }

			var psi = new ProcessStartInfo(exe, string.Join(" ", args.Select(Quote)))
			{
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				StandardOutputEncoding = Encoding.UTF8,
				WorkingDirectory = System.IO.Path.GetDirectoryName(exe),
			};
			string result = null;
			var err = new StringBuilder();
			using (var p = new Process { StartInfo = psi })
			{
				p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
				p.Start();
				started?.Invoke(p);
				p.BeginErrorReadLine();
				string line;
				while ((line = p.StandardOutput.ReadLine()) != null)
				{
					if (line.StartsWith(Prefix, StringComparison.Ordinal)) { result = line.Substring(Prefix.Length); continue; }
					// "[  12.3s] text" -> "text"
					int close = line.StartsWith("[", StringComparison.Ordinal) ? line.IndexOf("] ", StringComparison.Ordinal) : -1;
					log?.Invoke(close > 0 ? line.Substring(close + 2) : line);
				}
				p.WaitForExit();
				if (result == null)
				{
					string msg;
					lock (err) msg = err.ToString().Trim();
					throw new InvalidOperationException($"the generator tool stopped (exit code {p.ExitCode})" + (msg.Length > 0 ? ": " + msg : ""));
				}
			}

			var j = JObject.Parse(result);
			if (j["error"] != null) throw new GenerationFailed((string)j["error"]);
			var rep = new Report();
			rep.Errors.AddRange(j["errors"].Select(t => (string)t));
			rep.Info.AddRange(j["info"].Select(t => (string)t));
			return new GenResult
			{
				Folder = (string)j["folder"],
				Report = rep,
				Notes = j["notes"].Select(t => (string)t).ToList(),
				PropCount = (int)j["props"],
				Elapsed = TimeSpan.FromSeconds((double)j["seconds"]),
			};
		}

		/// Windows command-line quoting for one argument.
		static string Quote(string a)
		{
			if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
			var sb = new StringBuilder("\"");
			int slashes = 0;
			foreach (char c in a)
			{
				if (c == '\\') { slashes++; continue; }
				if (c == '"') { sb.Append('\\', slashes * 2 + 1); slashes = 0; sb.Append('"'); continue; }
				sb.Append('\\', slashes); slashes = 0; sb.Append(c);
			}
			sb.Append('\\', slashes * 2).Append('"');
			return sb.ToString();
		}

		/// The generator ran but gave up on this roll (no valid layout, ...).
		public sealed class GenerationFailed : Exception
		{
			public GenerationFailed(string message) : base(message) { }
		}
	}
}
