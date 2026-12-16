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

		/// preview.png only. Each layer's (0-8) mean colour as the game draws
		/// it: albedo x 2 x diffuseRemap, measured with the editor's
		/// -layercolours on a generated map. Null for an empty layer.
		public int[][] PreviewColors;
		/// The template's light seen from straight above, in linear light:
		/// colour = ground x (Ambient + Sun x lit) + Haze, where lit is 1 on
		/// flat sunlit ground, more on slopes facing the sun, 0 in shadow.
		/// Fitted to the editor's game-like preview of the template map.
		public float[] PreviewAmbient = { 0.4f, 0.4f, 0.4f }, PreviewSun = { 0.8f, 0.8f, 0.8f }, PreviewHaze = { 0, 0, 0 };
		/// Water colour 0.5, 2, 4.5, 9 and 16 m deep, measured the same way.
		public int[][] PreviewWater =
		{
			new[] { 139, 152, 157 }, new[] { 124, 146, 151 }, new[] { 84, 119, 129 }, new[] { 64, 101, 114 }, new[] { 53, 88, 102 },
		};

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
				new[] { 98, 102, 54 }, new[] { 109, 112, 49 }, new[] { 108, 100, 40 }, new[] { 149, 121, 75 }, new[] { 107, 91, 77 },
				new[] { 96, 81, 75 }, new[] { 126, 108, 88 }, new[] { 102, 93, 65 }, new[] { 118, 102, 86 },
			},
			// The Forge: a strong sun under a blue sky
			PreviewAmbient = new[] { -0.32f, -0.21f, -0.5f }, PreviewSun = new[] { 1.32f, 1.45f, 2.57f }, PreviewHaze = new[] { 0.042f, 0.029f, 0.033f },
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
				new[] { 158, 138, 113 }, new[] { 152, 150, 139 }, new[] { 144, 128, 111 }, new[] { 183, 180, 167 }, new[] { 165, 142, 131 },
				new[] { 141, 134, 113 }, null, new[] { 113, 114, 62 }, new[] { 123, 124, 115 },
			},
			// White Desert seen from above is mostly haze; from the game's
			// camera height the ground shows, so: plain light, a little haze
			PreviewAmbient = new[] { 0.4f, 0.4f, 0.42f }, PreviewSun = new[] { 0.8f, 0.8f, 0.8f }, PreviewHaze = new[] { 0.03f, 0.035f, 0.05f },
			PreviewWater = new[]
			{
				new[] { 124, 130, 139 }, new[] { 118, 126, 136 }, new[] { 108, 119, 131 }, new[] { 95, 106, 118 }, new[] { 88, 99, 112 },
			},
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
				new[] { 167, 167, 169 }, new[] { 127, 127, 129 }, null, null, new[] { 118, 102, 86 },
				new[] { 145, 144, 144 }, new[] { 120, 116, 113 }, new[] { 158, 158, 160 }, new[] { 135, 160, 161 },
			},
			// There Is Time: a low winter sun, long shadows
			PreviewAmbient = new[] { 0.03f, 0.04f, 0.02f }, PreviewSun = new[] { 0.42f, 0.34f, 0.29f }, PreviewHaze = new[] { 0.011f, 0.002f, 0.014f },
		};

		public static readonly Biome[] All = { Highlands, Desert, Winter };

		public static Biome Find(string name)
		{
			foreach (var b in All) if (string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase)) return b;
			throw new ArgumentException($"unknown biome '{name}'; have: {string.Join(", ", Array.ConvertAll(All, b => b.Name))}");
		}
	}
}
