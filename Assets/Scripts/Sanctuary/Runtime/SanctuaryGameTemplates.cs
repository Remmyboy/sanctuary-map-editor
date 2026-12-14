// What the game itself names for its markers, read from the installed game's
// Lua data the way the game reads it, so the editor follows the game when it
// changes them:
// - common/resourceSpot.lua: ResourcesInfo.alloys gives the alloy spot's
//   decal (.sandecal), its marker template (.santp) and its strategic icon;
// - a marker template (common/markers/markerTemplates/*/*.santp) lists mesh
//   renderers, each a mesh and a material by game asset path
//   (VisualMarkerLoader.AddVisualMarkerPrefab);
// - a unit template's general.icon {shape, tech, symbol} names its strategic
//   icon "<shape>_<tech>_<symbol>_normal" (unitTemplateLoader.lua), loaded
//   from Gameplay/StrategicIcons/ (client/entities/icon.lua).
// The assets those paths name are loaded from the game's bundles
// (SanGamedata). The Lua files are plain tables; only the fields used here
// are read.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Sanctuary
{
	public static class SanctuaryGameTemplates
	{
		public const string StrategicIconsFolder = "Gameplay/StrategicIcons/";

		public struct MeshRendererTemplate
		{
			public string Mesh, Material;
			public float LocalScale;
			public Vector3 LocalRotation; // degrees
		}

		public class ResourceSpotInfo
		{
			public string Decal, MarkerTemplate, StrategicIcon;
		}

		static string LuaDir => SanctuaryPaths.EngineDir == null ? null : Path.Combine(SanctuaryPaths.EngineDir, "lua");

		static string Read(string relative)
		{
			var dir = LuaDir;
			if (dir == null) return null;
			var path = Path.Combine(dir, relative.Replace('/', Path.DirectorySeparatorChar));
			try { return File.Exists(path) ? File.ReadAllText(path) : null; }
			catch (Exception e) { Debug.LogWarning("Cannot read " + path + ": " + e.Message); return null; }
		}

		static string Str(string text, string key)
		{
			var m = Regex.Match(text, key + @"\s*=\s*""([^""]*)""");
			return m.Success ? m.Groups[1].Value : null;
		}

		static float Num(string text, string key, float fallback)
		{
			var m = Regex.Match(text, key + @"\s*=\s*(-?[0-9.]+)");
			return m.Success && float.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;
		}

		/// The block that follows `key = {` (braces balanced), or null.
		static string Block(string text, string key)
		{
			var m = Regex.Match(text, @"\b" + Regex.Escape(key) + @"\s*=\s*\{");
			if (!m.Success) return null;
			int depth = 0;
			for (int i = m.Index + m.Length - 1; i < text.Length; i++)
			{
				if (text[i] == '{') depth++;
				else if (text[i] == '}' && --depth == 0) return text.Substring(m.Index + m.Length, i - m.Index - m.Length);
			}
			return null;
		}

		static ResourceSpotInfo alloys;

		/// ResourcesInfo.alloys from common/resourceSpot.lua, or null.
		public static ResourceSpotInfo Alloys
		{
			get
			{
				if (alloys != null) return alloys;
				var text = Read("common/resourceSpot.lua");
				var block = text == null ? null : Block(text, "alloys");
				if (block == null) return null;
				return alloys = new ResourceSpotInfo
				{
					Decal = Str(block, "decal"),
					MarkerTemplate = Str(block, "markerTemplate"),
					StrategicIcon = Str(block, "strategicIcon"),
				};
			}
		}

		/// The mesh renderers of a marker template (a path under lua/).
		public static List<MeshRendererTemplate> MarkerTemplate(string path)
		{
			var list = new List<MeshRendererTemplate>();
			var text = path == null ? null : Read(path);
			var renderers = text == null ? null : Block(text, "meshRenderers");
			if (renderers == null) return list;
			// One entry per "{ entityName = ..., meshPath = ..., ... }".
			foreach (Match e in Regex.Matches(renderers, @"\{([^{}]*(\{[^{}]*\}[^{}]*)*)\}"))
			{
				var body = e.Groups[1].Value;
				var mesh = Str(body, "meshPath");
				if (mesh == null) continue;
				var rot = Block(body, "localRotation");
				list.Add(new MeshRendererTemplate
				{
					Mesh = mesh,
					Material = Str(body, "materialPath"),
					LocalScale = Num(body, "localScale", 1f),
					LocalRotation = rot == null ? Vector3.zero : new Vector3(Num(rot, "x", 0), Num(rot, "y", 0), Num(rot, "z", 0)),
				});
			}
			return list;
		}

		static string commanderIcon;

		/// The commander's strategic icon (game asset path), from the unit
		/// template named "Commander", or null.
		public static string CommanderIcon
		{
			get
			{
				if (commanderIcon != null) return commanderIcon;
				var dir = LuaDir == null ? null : Path.Combine(LuaDir, "common", "units", "unitsTemplates");
				if (dir == null || !Directory.Exists(dir)) return null;
				foreach (var file in Directory.GetFiles(dir, "*.santp", SearchOption.AllDirectories))
				{
					string text;
					try { text = File.ReadAllText(file); } catch { continue; }
					var general = Block(text, "general");
					if (general == null || Str(general, "displayName") != "Commander") continue;
					var icon = Block(general, "icon");
					if (icon == null) continue;
					string shape = Str(icon, "shape"), tech = Str(icon, "tech"), symbol = Str(icon, "symbol");
					if (shape == null || tech == null || symbol == null) continue;
					return commanderIcon = StrategicIconsFolder + $"{shape}_{tech}_{symbol}_normal.png";
				}
				return null;
			}
		}

		/// A .sandecal's settings (a JSON file in the bundles).
		public class DecalInfo
		{
			public Material Material;
			public float DrawDistance = 1000f, FadeStart = 0.9f, FadeFactor = 1f;
		}

		static readonly Dictionary<string, DecalInfo> decals = new Dictionary<string, DecalInfo>(StringComparer.OrdinalIgnoreCase);

		/// A decal blueprint (.sandecal) and its material, or null.
		public static DecalInfo Decal(string path)
		{
			if (string.IsNullOrEmpty(path)) return null;
			if (decals.TryGetValue(path, out var d)) return d;
			d = null;
			try
			{
				var bytes = SanGamedata.ReadExact(path);
				if (bytes != null)
				{
					var json = Newtonsoft.Json.Linq.JObject.Parse(System.Text.Encoding.UTF8.GetString(bytes));
					var mat = SanGamedata.LoadGameAsset<Material>((string)json["material"]);
					if (mat != null)
						d = new DecalInfo
						{
							Material = mat,
							DrawDistance = (float?)json["drawDistance"] ?? 1000f,
							FadeStart = (float?)json["fadeStart"] ?? 0.9f,
							FadeFactor = (float?)json["fadeFactor"] ?? 1f,
						};
				}
			}
			catch (Exception e) { Debug.LogWarning("Decal " + path + ": " + e.Message); }
			if (d == null) Debug.LogWarning("Decal " + path + " is not in the game's bundles");
			return decals[path] = d;
		}
	}
}
