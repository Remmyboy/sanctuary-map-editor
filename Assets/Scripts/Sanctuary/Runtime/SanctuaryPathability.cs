// Terrain overlays, by the game's own rules. The toolbar button cycles
// Off -> Pathing -> Build.
//
// Pathing: where ground units can go (EM.GameUtils.MapUtils.IsValidTerrain
// and the land navigation layer). A heightmap cell is blocked if it, or any
// of its 8 neighbours, has a normal more than 30 degrees from up; if it lies
// within 2 cells of the edge; if it is under water (land needs height at or
// above the water level); or if it is outside PlayableArea, which the game
// fences with barriers. The normal is the game's CalculateNormalUnsafe:
// normalize(2(hL-hR), 4, 2(hD-hU)), heights in metres, one cell apart.
//
// Build: where structures can stand. A 1 m placement cell is invalid if
// either of its two triangles tilts more than 9 degrees, if any of its four
// corners is below the water level, or if it is outside PlayableArea.
// (Alloy spots are always buildable for extractors, whatever the slope.)
//
// Drawn on the terrain by FaTerrainShader (_SanPath, _SanPathOn: 1 pathing,
// 2 build).
using UnityEngine;

namespace Sanctuary
{
	public static class SanctuaryPathability
	{
		public enum OverlayMode { Off, Pathing, Build }

		public static OverlayMode Mode { get; private set; }
		public static bool Shown => Mode != OverlayMode.Off;
		/// Cells blocked for ground units, as of the last Recompute.
		public static int BlockedCells { get; private set; }
		/// Cells where a structure could stand, as of the last Recompute.
		public static int BuildableCells { get; private set; }
		public static int Cells { get; private set; }
		static Texture2D tex;

		// tan(30 deg): the normal is past 30 degrees when the horizontal part
		// of (2dx, 4, 2dz) exceeds 4 tan 30.
		const float Limit = 4f * 0.57735027f;
		// tan(9 deg): a triangle with legs one cell long tilts past 9 degrees
		// when its height gradient exceeds this.
		const float BuildLimit = 0.15838444f;

		public static void Show(bool on) => SetMode(on ? OverlayMode.Pathing : OverlayMode.Off);

		/// Off -> Pathing -> Build -> Off.
		public static void Cycle() => SetMode(Mode == OverlayMode.Off ? OverlayMode.Pathing : Mode == OverlayMode.Pathing ? OverlayMode.Build : OverlayMode.Off);

		public static void SetMode(OverlayMode mode)
		{
			Mode = mode;
			if (Shown) Recompute();
			Push();
		}

		static void Push() => Shader.SetGlobalFloat("_SanPathOn", tex == null ? 0f : (float)Mode);

		/// Rebuilds the overlay from the terrain as it is now.
		public static void Recompute()
		{
			var ed = ScmapEditor.Current;
			var doc = SanctuaryMapLoader.Folder?.Map;
			if (ed == null || ed.Teren == null || doc == null) return;
			var td = ed.Teren.terrainData;
			int n = td.heightmapResolution;
			float metres = doc.Height; // normalised heights x the map's height
			var h = td.GetHeights(0, 0, n, n); // [row = south to north, col = west to east]

			// Water: land needs height >= the water level; buildings need all
			// four corners above it.
			// The live water settings (Light/water edits them; the document
			// catches up on save).
			var w = ed.map?.Water;
			bool water = w != null ? w.HasWater : doc.HasWater;
			float level = w != null ? w.Elevation : (float)doc.WaterLevel;
			float waterNorm = water ? level / metres : float.NegativeInfinity;

			// PlayableArea in heightmap cells (x = world x, y = world z).
			float cellsPerMetre = doc.Width > 0 ? (n - 1) / (float)doc.Width : 1f;
			int ax0 = 0, az0 = 0, ax1 = n - 1, az1 = n - 1;
			var area = doc.PlayableArea;
			if (area != null && area.Width > 0 && area.Height > 0)
			{
				ax0 = Mathf.Max(0, Mathf.CeilToInt((float)area.X * cellsPerMetre));
				az0 = Mathf.Max(0, Mathf.CeilToInt((float)area.Y * cellsPerMetre));
				ax1 = Mathf.Min(n - 1, Mathf.FloorToInt((float)(area.X + area.Width) * cellsPerMetre));
				az1 = Mathf.Min(n - 1, Mathf.FloorToInt((float)(area.Y + area.Height) * cellsPerMetre));
			}
			bool InArea(int x, int z) => x >= ax0 && x <= ax1 && z >= az0 && z <= az1;

			var px = new byte[n * n];
			if (Mode == OverlayMode.Build) BuildableCells = FillBuild(h, n, metres, waterNorm, InArea, px);
			else BlockedCells = FillPathing(h, n, metres, waterNorm, InArea, px);

			if (tex == null || tex.width != n)
			{
				if (tex != null) Object.Destroy(tex);
				tex = new Texture2D(n, n, TextureFormat.R8, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "SanctuaryPathability" };
			}
			tex.SetPixelData(px, 0);
			tex.Apply(false);
			Shader.SetGlobalTexture("_SanPath", tex);
			Push();
			Cells = n * n;
			if (Mode == OverlayMode.Build)
				Debug.Log($"Sanctuary buildable: {BuildableCells * 100f / (n * n):0.0}% of {n}x{n} cells (slope under 9 degrees, dry, inside the playable area)");
			else
				Debug.Log($"Sanctuary pathability: {BlockedCells * 100f / (n * n):0.0}% of {n}x{n} cells blocked (slope over 30 degrees, water, map edge or outside the playable area)");
		}

		/// 255 where ground units cannot go. Returns the blocked count.
		static int FillPathing(float[,] h, int n, float metres, float waterNorm, System.Func<int, int, bool> inArea, byte[] px)
		{
			// Steep cells first, then the game's 3x3 neighbourhood test.
			var steep = new bool[n * n];
			for (int z = 1; z < n - 1; z++)
				for (int x = 1; x < n - 1; x++)
				{
					float gx = 2f * (h[z, x - 1] - h[z, x + 1]) * metres;
					float gz = 2f * (h[z - 1, x] - h[z + 1, x]) * metres;
					steep[z * n + x] = gx * gx + gz * gz > Limit * Limit;
				}
			int blocked = 0;
			for (int z = 0; z < n; z++)
				for (int x = 0; x < n; x++)
				{
					bool bad = x < 2 || z < 2 || x > n - 3 || z > n - 3 || !inArea(x, z) || h[z, x] < waterNorm;
					for (int dz = -1; dz <= 1 && !bad; dz++)
						for (int dx = -1; dx <= 1 && !bad; dx++)
							bad = steep[(z + dz) * n + x + dx];
					// Row 0 = north, like the stratum masks the shader samples alongside.
					px[(n - 1 - z) * n + x] = bad ? (byte)255 : (byte)0;
					if (bad) blocked++;
				}
			return blocked;
		}

		/// 255 where a structure cannot stand. Cell (x, z) spans vertices
		/// x..x+1, z..z+1 and is stored at its south-west vertex. Returns the
		/// buildable count.
		static int FillBuild(float[,] h, int n, float metres, float waterNorm, System.Func<int, int, bool> inArea, byte[] px)
		{
			float lim2 = BuildLimit * BuildLimit;
			int good = 0;
			for (int z = 0; z < n; z++)
				for (int x = 0; x < n; x++)
				{
					bool bad = x >= n - 1 || z >= n - 1 || !inArea(x, z) || !inArea(x + 1, z + 1);
					if (!bad)
					{
						float h00 = h[z, x], h10 = h[z, x + 1], h01 = h[z + 1, x], h11 = h[z + 1, x + 1];
						bad = h00 < waterNorm || h10 < waterNorm || h01 < waterNorm || h11 < waterNorm;
						if (!bad)
						{
							// the cell's two triangles
							float ax = (h10 - h00) * metres, az = (h01 - h00) * metres;
							float bx = (h11 - h01) * metres, bz = (h11 - h10) * metres;
							bad = ax * ax + az * az > lim2 || bx * bx + bz * bz > lim2;
						}
					}
					px[(n - 1 - z) * n + x] = bad ? (byte)255 : (byte)0;
					if (!bad) good++;
				}
			return good;
		}
	}
}
