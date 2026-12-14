// A biome: which shipped map lends the look (stratum layers, lighting, fog,
// sky, water style), what each stratum layer is used for, and which props
// grow there. The look is read from the player's own install at generation
// time, so no game texture or setting is copied into this repository; only
// asset paths are named here.
//
// Layer roles were measured from the shipped maps: for each layer, where its
// mask is strong, the mean slope and height (see docs/map-generator.md).
using System;
using System.Collections.Generic;

namespace Sanctuary.MapGen
{
	public enum LayerRole
	{
		/// Broad secondary ground cover (lush grass, second sand).
		Ground2,
		/// Moderate slopes (moss, scree).
		SlopeMid,
		/// Shorelines, river beds, frozen basins.
		Shore,
		/// Steep cliff faces.
		Cliff,
		/// Large soft patches on uplands (heather, dunes).
		Patch,
		/// Wet ground at the waterline and along flow channels.
		Wet,
		/// Small-scale variation patches.
		Fine,
		/// Layered rock on cliff faces, ledges and talus aprons.
		Strata,
	}

	public sealed class PropSet
	{
		public string[] Blueprints;
		public double ScaleMin = 0.9, ScaleMax = 1.1;
		public PropSet(double min, double max, params string[] bps) { ScaleMin = min; ScaleMax = max; Blueprints = bps; }
	}

	public sealed class Biome
	{
		public string Name;
		/// Folder of the shipped map whose look this biome starts from.
		public string TemplateMap;
		/// Layer index -> (shipped map, layer index) to copy that layer from.
		public Dictionary<int, (string map, int layer)> LayerSources = new Dictionary<int, (string, int)>();
		public Dictionary<LayerRole, int> Roles = new Dictionary<LayerRole, int>();
		public bool Water = true;
		/// Ground height of the lowlands, metres.
		public double Ground = 32;
		/// Terrace step on cliffs (0 = smooth).
		public double Strata = 6.5;
		/// Erosion strength multiplier.
		public double Erosion = 1;

		public PropSet Trees, TreesAlt, Bushes, Rocks, Boulders, Pebbles;
		public double TreeDensity = 1, RockDensity = 1;

		/// Approximate on-screen colour per layer (0-8), for preview.png only.
		public int[][] PreviewColors;
		public int[] WaterColor = { 40, 80, 100 };

		/// Light values written over the template's. None by default: the
		/// game's own generator keeps each template's lighting (its Tropical
		/// maps carry The Forge's sun, sky and exposure exactly), and the game
		/// draws whatever the map holds.
		public Dictionary<string, double> LightOverrides = new Dictionary<string, double>();

		public int Role(LayerRole r) => Roles.TryGetValue(r, out int i) ? i : -1;

		static string HL(string id) => $"Environment/01_Highlands/Props/{id}/{id}.santp";
		static string WD(string dir, string id) => $"Environment/10_WhiteDesert/Props/{dir}/{id}.santp";

		public static readonly Biome Highlands = new Biome
		{
			Name = "Highlands",
			TemplateMap = "The_Forge",
			LayerSources = { [8] = ("There_Is_Time", 4) },
			Roles =
			{
				[LayerRole.Ground2] = 1, [LayerRole.SlopeMid] = 2, [LayerRole.Shore] = 3, [LayerRole.Cliff] = 4,
				[LayerRole.Patch] = 5, [LayerRole.Wet] = 6, [LayerRole.Fine] = 7, [LayerRole.Strata] = 8,
			},
			Water = true, Ground = 32, Strata = 6.5,
			Trees = new PropSet(0.86, 1.14, HL("edbm0141"), HL("edbm0142"), HL("edbm0143"), HL("edbm0144"), HL("edbm0145"),
				HL("edbm0146"), HL("edbm0147"), HL("edbm0148"), HL("edbm0149"), HL("edbm0150")),
			TreesAlt = new PropSet(0.82, 1.08, HL("edbm0121"), HL("edbm0122"), HL("edbm0123"), HL("edbm0124"), HL("edbm0125")),
			Bushes = new PropSet(0.88, 1.08, HL("edbs0110"), HL("edbs0111"), HL("edbs0112"), HL("edbs0113"), HL("edbs0114"), HL("edbs0115"), HL("edbs0116")),
			Rocks = new PropSet(0.7, 1.4, HL("edmm0102"), HL("edmm0103"), HL("edmm0104"), HL("edmm0105"), HL("edmm0106"), HL("edmm0107"),
				HL("edmm0108"), HL("edmm0110"), HL("edmm0111"), HL("edmm0112"), HL("edmm0113")),
			Boulders = new PropSet(0.8, 1.3, HL("edml0101"), HL("edml0102"), HL("edml0111")),
			Pebbles = new PropSet(0.8, 1.3, HL("edms0101"), HL("edms0102"), HL("edms0103"), HL("edms0104"), HL("edms0105"), HL("edms0110"), HL("edms0111"), HL("edms0112")),
			PreviewColors = new[]
			{
				new[] { 92, 100, 58 }, new[] { 78, 104, 52 }, new[] { 72, 92, 62 }, new[] { 176, 150, 108 }, new[] { 118, 104, 96 },
				new[] { 112, 92, 70 }, new[] { 84, 68, 52 }, new[] { 104, 112, 62 }, new[] { 184, 124, 84 },
			},
		};

		public static readonly Biome Desert = new Biome
		{
			Name = "Desert",
			TemplateMap = "White_Desert",
			Roles =
			{
				[LayerRole.Ground2] = 1, [LayerRole.Patch] = 2, [LayerRole.Fine] = 3, [LayerRole.Cliff] = 4,
				[LayerRole.Shore] = 5, [LayerRole.SlopeMid] = 7, [LayerRole.Strata] = 8,
			},
			Water = true, Ground = 30, Strata = 5, Erosion = 1.2, TreeDensity = 0.35, RockDensity = 1.3,
			Trees = new PropSet(0.85, 1.15, WD("edbm0301", "edbm0301"), WD("edbm0302", "edbm0302"), WD("edbm0303", "edbm0303")),
			Bushes = new PropSet(0.85, 1.1, WD("edbs0301", "edbs0301"), WD("edbs0302", "edbs0302"), WD("edbs0311", "edbs0311"),
				WD("edbs0312", "edbs0312"), WD("edbs0313", "edbs0313"), WD("edbs0314", "edbs0314")),
			Rocks = new PropSet(0.8, 1.3, WD("edmm0301_chalkrock_01", "edmm0301"), WD("edmm0302_chalkrock_02", "edmm0302"),
				WD("edmm0303_chalkrock_03", "edmm0303"), WD("edmm0304_chalkrock_04", "edmm0304"), WD("edmm0305_chalkrock_05", "edmm0305"),
				WD("edmm0306_chalkrock_06", "edmm0306"), WD("edmm0307_chalkrock_07", "edmm0307")),
			Boulders = new PropSet(0.8, 1.2, WD("edml0301_chalkrock_large_01", "edml0301"), WD("edml0302_chalkrock_large_02", "edml0302")),
			PreviewColors = new[]
			{
				new[] { 196, 178, 146 }, new[] { 188, 170, 140 }, new[] { 206, 190, 160 }, new[] { 196, 178, 146 }, new[] { 214, 200, 178 },
				new[] { 150, 130, 104 }, new[] { 128, 128, 128 }, new[] { 140, 132, 96 }, new[] { 120, 112, 100 },
			},
			WaterColor = new[] { 50, 110, 120 },
		};

		/// Snow and ice: no water; river styles become ravines with frozen beds.
		public static readonly Biome Winter = new Biome
		{
			Name = "Winter",
			TemplateMap = "There_Is_Time",
			Roles =
			{
				[LayerRole.Ground2] = 1, [LayerRole.Cliff] = 4, [LayerRole.SlopeMid] = 5, [LayerRole.Patch] = 6,
				[LayerRole.Fine] = 7, [LayerRole.Shore] = 8,
			},
			Water = false, Ground = 34, Strata = 7, Erosion = 0.8, TreeDensity = 0.8,
			Trees = new PropSet(0.85, 1.2, "Environment/04_Baikal/Props/edbm0401/edbm0401.santp", "Environment/04_Baikal/Props/edbm0402/edbm0402.santp"),
			Rocks = new PropSet(0.7, 1.4, HL("edmm0102"), HL("edmm0103"), HL("edmm0104"), HL("edmm0105"), HL("edmm0106"), HL("edmm0107")),
			Boulders = new PropSet(0.8, 1.2, HL("edml0101"), HL("edml0102")),
			PreviewColors = new[]
			{
				new[] { 226, 230, 236 }, new[] { 150, 146, 140 }, new[] { 200, 200, 210 }, new[] { 200, 200, 210 }, new[] { 120, 104, 96 },
				new[] { 196, 198, 206 }, new[] { 176, 178, 186 }, new[] { 214, 218, 226 }, new[] { 170, 200, 220 },
			},
		};

		public static readonly Biome[] All = { Highlands, Desert, Winter };

		public static Biome Find(string name)
		{
			foreach (var b in All) if (string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase)) return b;
			throw new ArgumentException($"unknown biome '{name}'; have: {string.Join(", ", Array.ConvertAll(All, b => b.Name))}");
		}
	}
}
