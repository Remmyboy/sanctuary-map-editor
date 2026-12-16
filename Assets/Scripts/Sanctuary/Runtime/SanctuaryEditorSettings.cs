// The editor's own per-map settings (SanctuaryEditor.json beside the
// .sanmap; the game ignores it): the symmetry the map was made with, so it
// comes back when the map is opened. The generator writes it; saving
// records the current symmetry.
using System;
using System.IO;
using Newtonsoft.Json.Linq;
using Sanctuary.MapGen;
using UnityEngine;

namespace Sanctuary
{
	public static class SanctuaryEditorSettings
	{
		static string PathIn(string dir) => System.IO.Path.Combine(dir, Generator.EditorSettingsFile);

		/// Applies a map's saved symmetry; leaves the menu alone when it has none.
		public static void Apply(string dir)
		{
			try
			{
				string p = PathIn(dir);
				if (!File.Exists(p)) return;
				var j = JObject.Parse(File.ReadAllText(p));
				if (j["symmetry"] == null) return;
				int id = (int)j["symmetry"], angles = (int?)j["angles"] ?? 2;
				SymmetryWindow.SetSymmetry(id, angles);
				Debug.Log($"Sanctuary symmetry from the map: {id} ({angles} turns)");
			}
			catch (Exception e) { Debug.LogWarning("Couldn't read " + PathIn(dir) + ": " + e.Message); }
		}

		public static void Write(string dir)
		{
			try
			{
				string p = PathIn(dir);
				var j = File.Exists(p) ? JObject.Parse(File.ReadAllText(p)) : new JObject();
				j["symmetry"] = SymmetryWindow.GetSymmetryType();
				j["angles"] = SymmetryWindow.GetRotationSym();
				File.WriteAllText(p, j.ToString());
			}
			catch (Exception e) { Debug.LogWarning("Couldn't write " + PathIn(dir) + ": " + e.Message); }
		}
	}
}
