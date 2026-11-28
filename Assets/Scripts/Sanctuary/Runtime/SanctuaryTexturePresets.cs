// Texture presets: a whole set of nine stratum layers (textures, tints,
// tiling, normal and mask settings) put on the open map in one go. Painted
// layer masks stay as they are, so the map keeps its layout and only its
// terrain art changes.
//
// Built in: the four hand-made maps' layer sets, which are the game's four
// basic map types (the developers' own map generator copies each biome from
// one of them). They are read from the installed game when the window opens,
// so nothing of the game's ships with the editor.
// Your own: Save writes the open map's layers to
// %LOCALAPPDATA%\SanctuaryMapEditor\TexturePresets\<name>.json; saving under
// an existing name replaces it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Sanctuary.MapFormat;
using UnityEngine;

namespace Sanctuary
{
	public static class SanctuaryTexturePresets
	{
		public sealed class Preset
		{
			public string Name;
			public bool BuiltIn;
			public string File;   // user presets only
			public JArray Layers;
		}

		/// (label, map folder) of the four basic map types.
		static readonly (string label, string folder)[] Basic =
		{
			("Highlands (The Forge)", "The_Forge"),
			("Highlands green (Two Step Shuffle)", "Two_Step_Shuffle"),
			("Winter (There Is Time)", "There_Is_Time"),
			("Desert (White Desert)", "White_Desert"),
		};

		public static string UserDir => Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SanctuaryMapEditor", "TexturePresets");

		static List<Preset> builtIn;

		public static List<Preset> All()
		{
			var list = new List<Preset>();
			if (builtIn == null)
			{
				builtIn = new List<Preset>();
				foreach (var (label, folder) in Basic)
				{
					var layers = ReadShippedLayers(folder);
					if (layers != null) builtIn.Add(new Preset { Name = label, BuiltIn = true, Layers = layers });
				}
			}
			list.AddRange(builtIn);
			list.AddRange(User());
			return list;
		}

		static IEnumerable<Preset> User()
		{
			if (!Directory.Exists(UserDir)) yield break;
			foreach (var f in Directory.GetFiles(UserDir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
			{
				Preset p = null;
				try
				{
					var o = JObject.Parse(File.ReadAllText(f));
					if (o["stratumLayers"] is JArray a && a.Count == SanMapDocument.StratumCount)
						p = new Preset { Name = o.Value<string>("name") ?? Path.GetFileNameWithoutExtension(f), File = f, Layers = a };
				}
				catch (Exception e) { Debug.LogWarning($"Texture preset {f} not read: {e.Message}"); }
				if (p != null) yield return p;
			}
		}

		/// A shipped map's stratumLayers. They sit near the start of the
		/// file, so only the head is read (The Forge is 26 MB of props).
		static JArray ReadShippedLayers(string folder)
		{
			string maps = SanctuaryPaths.MapsDir;
			if (maps == null) return null;
			string f = Path.Combine(maps, folder, folder + SanMapDocument.Extension);
			if (!File.Exists(f)) return null;
			try
			{
				string head;
				using (var s = File.OpenRead(f))
				{
					var buf = new byte[Math.Min(s.Length, 1 << 20)];
					int n = s.Read(buf, 0, buf.Length);
					head = Encoding.UTF8.GetString(buf, 0, n);
				}
				var a = ExtractArray(head, "\"stratumLayers\"") ?? (SanMapDocument.Load(f).StratumLayers?.DeepClone() as JArray);
				if (a == null || a.Count != SanMapDocument.StratumCount) return null;
				// A layer that names the map's own files can't travel to another map.
				foreach (var layer in a.OfType<JObject>())
					foreach (var slot in new[] { "albedo", "normal", "mask" })
						if ((layer[slot] as JObject)?.Value<string>("path")?.StartsWith("map/", StringComparison.OrdinalIgnoreCase) == true)
							layer[slot]["path"] = "";
				return a;
			}
			catch (Exception e)
			{
				Debug.LogWarning($"Texture preset from {folder} not read: {e.Message}");
				return null;
			}
		}

		/// The JSON array after `key` in `text`, or null if it doesn't close
		/// within the text.
		static JArray ExtractArray(string text, string key)
		{
			int at = text.IndexOf(key, StringComparison.Ordinal);
			if (at < 0) return null;
			int start = text.IndexOf('[', at);
			if (start < 0) return null;
			int depth = 0;
			bool str = false, esc = false;
			for (int i = start; i < text.Length; i++)
			{
				char c = text[i];
				if (str)
				{
					if (esc) esc = false;
					else if (c == '\\') esc = true;
					else if (c == '"') str = false;
					continue;
				}
				if (c == '"') str = true;
				else if (c == '[' || c == '{') depth++;
				else if (c == ']' || c == '}')
				{
					if (--depth == 0) return JArray.Parse(text.Substring(start, i - start + 1));
				}
			}
			return null;
		}

		/// For undo: all nine layers as they are now.
		public static Action Snapshot()
		{
			var snaps = Enumerable.Range(0, SanMapDocument.StratumCount).Select(SanctuaryLayers.Snapshot).ToList();
			return () => { foreach (var s in snaps) s(); };
		}

		/// Puts `p`'s layers on the open map. Masks are untouched.
		public static void Apply(Preset p)
		{
			var layers = SanctuaryMapLoader.Folder?.Map.StratumLayers;
			var ed = ScmapEditor.Current;
			if (layers == null || ed == null || p?.Layers == null) return;
			var copy = (JArray)p.Layers.DeepClone();
			SanctuaryLayers.FixTextureExtensions(copy);
			for (int i = 0; i < SanMapDocument.StratumCount && i < layers.Count && i < copy.Count; i++)
			{
				layers[i] = copy[i];
				var doc = SanctuaryMapLoader.Folder.Map;
				string albedo = doc.GetStratumTexture(i, "albedo") ?? "";
				string normal = doc.GetStratumTexture(i, "normal") ?? "";
				float tile = 10f;
				var ts = copy[i]?["tileSize"];
				if (ts != null && ts["x"] != null) tile = Mathf.Max(0.5f, ts.Value<float>("x"));
				var tex = ed.Textures[i];
				tex.AlbedoPath = albedo;
				tex.NormalPath = normal;
				tex.AlbedoScale = tex.NormalScale = tile;
				tex.Albedo = SanGamedata.LoadTexture(albedo, false) ?? Texture2D.grayTexture;
				tex.Normal = SanGamedata.LoadTexture(normal, true) ?? GetGamedataFile.emptyNormalTexture;
				ed.map.Layers[i].ScaleTexture = ed.map.Layers[i].ScaleNormalmap = tile;
				SanctuaryLayers.RefreshLayer(i);
			}
			Debug.Log($"Sanctuary texture preset applied: {p.Name}");
		}

		/// Saves the open map's layers as a preset called `name`, replacing
		/// one of that name. Returns the file written.
		public static string Save(string name)
		{
			var layers = SanctuaryMapLoader.Folder?.Map.StratumLayers;
			if (layers == null) throw new InvalidOperationException("no Sanctuary map open");
			name = name?.Trim();
			if (string.IsNullOrEmpty(name)) throw new ArgumentException("give the preset a name");
			if (Basic.Any(b => string.Equals(b.label, name, StringComparison.OrdinalIgnoreCase)))
				throw new ArgumentException("that name belongs to a built-in preset");
			string file = SanctuaryMapSaver.SafeFolderName(name);
			if (file.Length == 0) throw new ArgumentException("that name has no characters a file name can hold");
			Directory.CreateDirectory(UserDir);
			string path = Path.Combine(UserDir, file + ".json");
			var copy = (JArray)layers.DeepClone();
			SanctuaryLayers.FixTextureExtensions(copy);
			var o = new JObject { ["name"] = name, ["stratumLayers"] = copy };
			File.WriteAllText(path, o.ToString(Formatting.Indented));
			return path;
		}

		public static void Delete(Preset p)
		{
			if (p == null || p.BuiltIn || p.File == null) return;
			if (File.Exists(p.File)) File.Delete(p.File);
		}

		/// True when the preset names a map-local texture, which another map
		/// won't have.
		public static bool UsesMapFiles(Preset p) =>
			p.Layers.OfType<JObject>().Any(l => new[] { "albedo", "normal", "mask" }
				.Any(s => (l[s] as JObject)?.Value<string>("path")?.StartsWith("map/", StringComparison.OrdinalIgnoreCase) == true));
	}
}
