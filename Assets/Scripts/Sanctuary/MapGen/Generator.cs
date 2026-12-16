// The generator pipeline: plan -> sculpt -> erode -> pads -> paint -> props
// -> validate -> write. Usable from the editor or the dotnet CLI
// (Tools~/SanMapGen). The look of each biome comes from a shipped map in the
// player's Maps folder, read at generation time.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Sanctuary.MapFormat;

namespace Sanctuary.MapGen
{
	public sealed class GenResult
	{
		public string Folder;
		public Layout Layout;
		public Report Report;
		/// The layout's notes (symmetry and style picked, fallbacks used).
		public List<string> Notes = new List<string>();
		public int PropCount;
		public TimeSpan Elapsed;
	}

	public static class Generator
	{
		public const double WaterLevel = 20;
		public const int VerticalScale = 512;
		/// Also writes debug images next to the map.
		public static bool Debug;

		/// Generates a map into mapsDir/<FolderName>. Refuses to overwrite a
		/// folder it did not make (one without a .mapgen marker) unless the
		/// folder does not exist.
		public static GenResult Generate(GenOptions o, string mapsDir, Action<string> log = null, string outDir = null)
		{
			log = log ?? (_ => { });
			o.Validate();
			var sw = Stopwatch.StartNew();
			var biome = Biome.Find(o.Biome);
			var L = Layout.Plan(o, biome);
			foreach (var note in L.Notes) log(note);
			try { L.SunElevation = LoadTemplate(SanmapIn(mapsDir, biome.TemplateMap)).Json.Value<double?>("sunDA") ?? 45; }
			catch (Exception e) { log("sun height: " + e.Message + "; assuming 45 degrees"); }

			var f = Terrain.Sculpt(L, s => log("terrain: " + s));
			var H = f.H;
			int n = H.N;

			Grid deposit = null;
			if (o.Erode)
			{
				log("erosion");
				var es = new Erosion.Settings { Droplets = (int)(0.07 * n * n * biome.Erosion) };
				deposit = Erosion.Hydraulic(H, f.Protect, L.Sym, o.Seed, es);
				Erosion.Thermal(H, f.Protect, 6, 52);
			}

			log("pads");
			foreach (var m in L.Mesas.Where(m => m.IsBase))
				Flatten(H, m.C, m.R * 0.55, 10, null);
			foreach (var a in L.AllAlloys) Flatten(H, a, 3.5, 4, null);
			foreach (var sp in L.Spawns) Flatten(H, sp, 24, 6, null);
			H = H.Blur(0.6);
			L.Sym.EnforceAverage(H);
			H.Apply((x, z, h) => Math.Max(1, Math.Min(VerticalScale - 1, h)));
			f.H = H;
			// a repair ramp may run past a pad: level the pads again and re-check
			for (int round = 0; round < 3 && Repair.Run(L, f, WaterLevel, biome.Water, log) > 0; round++)
			{
				foreach (var a in L.AllAlloys) Flatten(f.H, a, 3.5, 4, null);
				L.Sym.EnforceAverage(f.H);
			}
			H = f.H;

			var surface = Paint.Run(L, f, deposit, s => log("paint: " + s));
			// the checks only read the terrain: they run alongside props and writing
			log("validate");
			var check = System.Threading.Tasks.Task.Run(() => Validate.Run(L, H, surface.Slope, WaterLevel, biome.Water));
			var props = Props.Scatter(L, f, surface, log);
			log($"{props.Count} props");

			string name = string.IsNullOrWhiteSpace(o.Name) ? Names.For(o.Seed, $"{L.Style}/{biome.Name}/{L.Sym.Label}/{o.Playable}/{o.Players}/{o.TeamCount}") : o.Name.Trim();
			string folder = Path.Combine(outDir ?? mapsDir, FolderName(name));
			Write(folder, name, L, f, surface, props, mapsDir, log);
			var rep = check.GetAwaiter().GetResult();
			foreach (var line in rep.ToString().Split('\n')) log(line);
			return new GenResult { Folder = folder, Layout = L, Report = rep, Notes = L.Notes.ToList(), PropCount = props.Count, Elapsed = sw.Elapsed };
		}

		public static string FolderName(string name)
		{
			var chars = name.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray();
			return new string(chars).Trim('_');
		}

		static void Flatten(Grid H, V2 c, double r, double soft, float? target)
		{
			float t;
			if (target.HasValue) t = target.Value;
			else
			{
				double sum = 0; int cnt = 0;
				for (int z = (int)(c.Z - r); z <= c.Z + r; z++)
					for (int x = (int)(c.X - r); x <= c.X + r; x++)
						if ((x - c.X) * (x - c.X) + (z - c.Z) * (z - c.Z) <= r * r) { sum += H.At(x, z); cnt++; }
				t = (float)(sum / Math.Max(1, cnt));
			}
			Terrain.Stamp(H, c, r + soft + 1, (x, z, h) =>
			{
				float d = (float)Math.Sqrt((x - c.X) * (x - c.X) + (z - c.Z) * (z - c.Z));
				float w = Grid.Smoothstep((float)(r + soft), (float)r, d);
				return h * (1 - w) + t * w;
			});
		}

		// ------------------------------------------------------------ writing

		public const string MarkerFile = ".mapgen";

		/// The editor's own settings for a map (its symmetry), beside the
		/// .sanmap; the game ignores it.
		public const string EditorSettingsFile = "SanctuaryEditor.json";

		/// The editor's Symmetry menu entry for a generator symmetry: 1 mirror
		/// west/east, 2 north/south, 3 half turn, 5 the SW-NE diagonal, 8 turns
		/// by 360/angles.
		public static int EditorSymmetry(SymmetryKind k)
		{
			switch (k)
			{
				case SymmetryKind.MirrorX: return 1;
				case SymmetryKind.MirrorZ: return 2;
				case SymmetryKind.Point2: return 3;
				case SymmetryKind.Diagonal: return 5;
				default: return 8;
			}
		}

		static void Write(string folder, string name, Layout L, TerrainFields f, Surface s, List<PlacedProp> props, string mapsDir, Action<string> log)
		{
			if (Directory.Exists(folder) && Directory.GetFileSystemEntries(folder).Length > 0 && !File.Exists(Path.Combine(folder, MarkerFile)))
				throw new IOException($"{folder} exists and was not made by the generator; pick another name");
			log("write " + folder);
			var b = L.Biome;
			var template = LoadTemplate(SanmapIn(mapsDir, b.TemplateMap));
			var json = (JObject)template.Json.DeepClone();
			var rng = new Rng(L.Options.Seed, "look");
			int T = (int)L.T, res = T + 1;

			json["name"] = name;
			json["credits"] = "";
			json["mapVersion"] = 1;
			json["width"] = T; json["length"] = T; json["height"] = VerticalScale;
			json["heightmapResolution"] = res;
			json.Remove("layerResolution");
			json["hasWater"] = b.Water;
			json["waterLevel"] = b.Water ? WaterLevel : 0.0;
			json["waterDepth"] = 3.0;
			var layers = (JArray)json["stratumLayers"];
			foreach (var kv in b.LayerSources)
			{
				var other = LoadTemplate(SanmapIn(mapsDir, kv.Value.map));
				layers[kv.Key] = other.StratumLayers[kv.Value.layer].DeepClone();
			}
			foreach (var kv in b.LightOverrides) json[kv.Key] = kv.Value;
			if (json["sunRA"] != null) json["sunRA"] = Math.Round(json.Value<double>("sunRA") + rng.Range(-40, 40), 2);
			json["areas"] = new JObject { ["PlayableArea"] = new JObject { ["x"] = L.A, ["y"] = L.A, ["width"] = L.S, ["height"] = L.S } };
			json["chains"] = new JObject();
			var proto = (json["armies"] as JObject)?.Properties().FirstOrDefault()?.Value as JObject
				?? new JObject { ["faction"] = 0, ["alloys"] = 500.0, ["energy"] = 500.0 };
			var armies = new JObject();
			for (int i = 0; i < L.Spawns.Count; i++) { var a = (JObject)proto.DeepClone(); a["groups"] = new JObject(); armies["Army_" + (i + 1)] = a; }
			json["armies"] = armies;
			json["markers"] = new JObject();
			json["props"] = new JArray();
			json["decals"] = new JArray();
			var doc = new SanMapDocument(json);

			var H = f.H;
			SanTransform Tr(V2 p) => new SanTransform { Position = new SanVec3(Math.Round(p.X, 2), Math.Round(H.Sample(p.X, p.Z), 3), Math.Round(p.Z, 2)) };
			doc.SetMarkers("Spawn", false, L.Spawns.Select((p, i) => new KeyValuePair<string, SanTransform>("Army_" + (i + 1), Tr(p))));
			doc.SetMarkers("Alloys", true, L.AllAlloys.Select((p, i) => new KeyValuePair<string, SanTransform>("Alloys_" + i, Tr(p))));

			var decals = new JArray();
			var spot = new JObject { ["blueprintPath"] = "Environment/Common/Decals/alloy_spot.sandecal" };
			var tl = new JArray();
			double q = Math.Sqrt(0.5);
			foreach (var p in L.AllAlloys)
				tl.Add(new JObject
				{
					["position"] = new JObject { ["x"] = Math.Round(p.X, 2), ["y"] = Math.Round(H.Sample(p.X, p.Z), 3), ["z"] = Math.Round(p.Z, 2) },
					["rotation"] = new JObject { ["x"] = q, ["y"] = 0.0, ["z"] = 0.0, ["w"] = q },
					["scale"] = new JObject { ["x"] = 3.2335, ["y"] = 3.2335, ["z"] = 3.2335 },
				});
			spot["transforms"] = tl; decals.Add(spot);
			json["decals"] = decals;

			var propGroups = props.GroupBy(p => p.Blueprint).Select(g => new SanMapDocument.PropGroup
			{
				BlueprintPath = g.Key,
				Transforms = g.Select(p =>
				{
					double a = p.Yaw * Math.PI / 360;
					return new SanTransform
					{
						Position = new SanVec3(Math.Round(p.X, 3), Math.Round(p.Y, 3), Math.Round(p.Z, 3)),
						Rotation = new SanQuat(0, Math.Round(Math.Sin(a), 6), 0, Math.Round(Math.Cos(a), 6)),
						Scale = new SanVec3(Math.Round(p.Scale, 4), Math.Round(p.Scale, 4), Math.Round(p.Scale, 4)),
					};
				}).ToList(),
			}).ToList();

			Directory.CreateDirectory(folder);
			string folderName = Path.GetFileName(folder);
			// the .sanmap (props streamed in) is written while the textures are
			var save = System.Threading.Tasks.Task.Run(() => doc.Save(Path.Combine(folder, folderName + SanMapDocument.Extension), propGroups));
			File.WriteAllText(Path.Combine(folder, folderName + ".config"), new JObject
			{
				["name"] = name,
				["description"] = $"Generated map ({L.Style}, {L.Biome.Name}, {L.Spawns.Count} players, seed {L.Options.Seed}).",
				["maxPlayers"] = L.Spawns.Count,
			}.ToString());
			File.WriteAllText(Path.Combine(folder, EditorSettingsFile), new JObject
			{
				["symmetry"] = EditorSymmetry(L.Sym.Kind),
				["angles"] = L.Sym.Kind == SymmetryKind.Rotate || L.Sym.Kind == SymmetryKind.Quad ? L.Sym.N : 2,
			}.ToString());
			File.WriteAllText(Path.Combine(folder, MarkerFile), $"seed {L.Options.Seed}\nplayable {L.Options.Playable}\nplayers {L.Options.Players}\nteams {L.Options.TeamCount}\nbiome {L.Biome.Name}\nstyle {L.Style}\nsymmetry {L.Sym.Label}\n");

			string tex = Path.Combine(folder, SanMapFolder.TexturesDir);
			Directory.CreateDirectory(tex);
			var hm = new SanHeightmap(res);
			for (int z = 0; z < res; z++)
				for (int x = 0; x < res; x++)
				{
					double raw = Math.Round(H[x, z] / VerticalScale * SanHeightmap.RawScale);
					hm.SetRaw(x, z, (ushort)Math.Max(0, Math.Min(65535, raw)));
				}
			hm.Write(Path.Combine(tex, "heightmap.raw"));

			int tr = Math.Min(4096, T * 2);
			WriteTga(Path.Combine(tex, "stratums_1_4.tga"), tr, T, s.Layers[1], s.Layers[2], s.Layers[3], s.Layers[4], 255, null);
			WriteTga(Path.Combine(tex, "stratums_5_8.tga"), tr, T, s.Layers[5], s.Layers[6], s.Layers[7], s.Layers[8], 255, null);
			// Alpha 0: the game adds 2a - 1 to smoothness (SampleTintMap), so 0
			// is fully matte, as on the newer shipped maps (There Is Time,
			// Two Step Shuffle) and as the game's team recommends; 128 keeps
			// each layer's own smoothness, 255 is glossy.
			WriteTga(Path.Combine(tex, "tint_colors.tga"), tr, T, s.TintR, s.TintG, s.TintB, null, 1, 0);
			Detail.Bake(L, H, s, tr, log).Write(Path.Combine(tex, "tint_geometry.tga"));

			Preview.Write(Path.Combine(folder, "preview.png"), L, f, s, props, json.Value<double?>("sunRA") ?? 0, json.Value<double?>("sunDA") ?? 45);
			save.GetAwaiter().GetResult();
			if (Debug)
			{
				File.WriteAllBytes(Path.Combine(folder, "debug_walk.png"), Validate.WalkImage(L, H, s.Slope, WaterLevel, b.Water));
				int m = H.N - 1;
				var px = new byte[m * m * 3];
				for (int z = 0; z < m; z++)
					for (int x = 0; x < m; x++)
					{
						int o = ((m - 1 - z) * m + x) * 3;
						px[o] = B(255 * f.RampMask[x, z]);
						px[o + 1] = B(f.Tier == null ? 0 : 90 * f.Tier[z * H.N + x]);
						px[o + 2] = B(255 * f.Protect[x, z]);
					}
				foreach (var path in f.LanePaths ?? new List<List<V2>>())
					foreach (var p in path)
					{
						int o = ((m - 1 - (int)p.Z) * m + (int)p.X) * 3;
						if (o >= 0 && o + 2 < px.Length) { px[o] = 255; px[o + 1] = 255; px[o + 2] = 255; }
					}
				File.WriteAllBytes(Path.Combine(folder, "debug_lanes.png"), PngWriter.Encode(px, m, m));
			}
		}

		static string SanmapIn(string mapsDir, string map)
		{
			string p = Path.Combine(mapsDir, map, map + SanMapDocument.Extension);
			if (!File.Exists(p)) throw new FileNotFoundException($"biome template map '{map}' is not in {mapsDir}", p);
			return p;
		}

		/// Resamples fields (1 sample per metre) to a res x res TGA, rows
		/// bottom-up. `scale` turns field values into bytes; a = null writes
		/// `alpha` everywhere.
		static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime when, SanMapDocument doc)> templates =
			new System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime, SanMapDocument)>();

		/// A shipped map read for its settings and stratum layers only: its
		/// props, decals and markers (most of the file, and all replaced) are
		/// skipped while reading, and the result is kept while the file is
		/// unchanged. Callers deep-clone what they take, so it's never edited.
		static SanMapDocument LoadTemplate(string path)
		{
			var when = File.GetLastWriteTimeUtc(path);
			if (templates.TryGetValue(path, out var hit) && hit.when == when) return hit.doc;
			var o = new JObject();
			using (var sr = new StreamReader(path, System.Text.Encoding.UTF8))
			using (var jr = new Newtonsoft.Json.JsonTextReader(sr) { DateParseHandling = Newtonsoft.Json.DateParseHandling.None, FloatParseHandling = Newtonsoft.Json.FloatParseHandling.Double })
			{
				if (!jr.Read() || jr.TokenType != Newtonsoft.Json.JsonToken.StartObject) throw new InvalidDataException(path + ": not a map");
				while (jr.Read() && jr.TokenType == Newtonsoft.Json.JsonToken.PropertyName)
				{
					string name = (string)jr.Value;
					jr.Read();
					if (name == "props" || name == "decals" || name == "markers") { jr.Skip(); o[name] = name == "markers" ? (JToken)new JObject() : new JArray(); }
					else o[name] = JToken.ReadFrom(jr);
				}
			}
			var doc = new SanMapDocument(o);
			templates[path] = (when, doc);
			return doc;
		}

		static void WriteTga(string path, int res, int T, Grid r, Grid g, Grid b, Grid a, float scale, int? alpha)
		{
			var t = SanTga.Create(res, res);
			var px = t.Pixels;
			double step = (double)T / res;
			System.Threading.Tasks.Parallel.For(0, res, y =>
			{
				double z = (y + 0.5) * step;
				for (int x = 0; x < res; x++)
				{
					double xx = (x + 0.5) * step;
					int o = (y * res + x) * 4;
					px[o + 2] = B(r.Sample(xx, z) * scale);
					px[o + 1] = B(g.Sample(xx, z) * scale);
					px[o + 0] = B(b.Sample(xx, z) * scale);
					px[o + 3] = a != null ? B(a.Sample(xx, z) * scale) : (byte)(alpha ?? 255);
				}
			});
			t.Write(path);
		}

		static byte B(double v) => (byte)Math.Max(0, Math.Min(255, Math.Round(v)));
	}
}
