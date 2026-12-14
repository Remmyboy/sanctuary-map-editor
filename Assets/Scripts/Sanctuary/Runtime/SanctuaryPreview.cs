// preview.png for a Sanctuary map: what the lobby shows (LobbyManager reads
// <map folder>/preview.png and nothing else). Like the developers' own: a
// top-down view of the playable area, north up, with a numbered badge on each
// army's spawn (SanPreviewMarks), plus a mark on each alloy spot.
using System;
using System.IO;
using Sanctuary.MapFormat;
using UnityEngine;

namespace Sanctuary
{
	public static class SanctuaryPreview
	{
		/// The shipped maps' previews are 400 px; converted ones 512.
		public const int DefaultSize = 400;

		/// Renders and writes the preview. Returns the path written.
		public static string Write(SanMapFolder folder, int size = 0) =>
			WriteTo(folder, Path.Combine(folder.Directory, "preview.png"), size);

		public static string WriteTo(SanMapFolder folder, string path, int size = 0)
		{
			var m = folder.Map;
			if (size <= 0) size = ExistingSize(path);

			// Region: PlayableArea, else the whole terrain. Sanctuary metres,
			// z north; editor world = metres / 10, world z = (sanZ - Size) / 10.
			int terrain = SanctuaryMapLoader.Size;
			var area = m.PlayableArea ?? new SanArea { X = 0, Y = 0, Width = terrain, Height = terrain };
			float side = (float)Math.Max(area.Width, area.Height);
			float cx = (float)(area.X + area.Width / 2), cz = (float)(area.Y + area.Height / 2);
			var center = new Vector3(cx / 10f, 0, (cz - terrain) / 10f);
			var ter = MapScene.Current.Teren;
			float top = ter.terrainData.size.y + 1f;

			// Frame at the mean ground height of the area (water surface where
			// it is higher), so the edges line up with the playable area.
			float sum = 0; int n = 0;
			float water = MapScene.Current.map.Water.HasWater ? MapScene.Current.map.Water.Elevation / 10f : 0f;
			for (int gy = 0; gy < 16; gy++)
				for (int gx = 0; gx < 16; gx++)
				{
					var p = new Vector3((float)(area.X + (gx + 0.5) * area.Width / 16) / 10f, 0, ((float)(area.Y + (gy + 0.5) * area.Height / 16) - terrain) / 10f);
					sum += Mathf.Max(ter.SampleHeight(p) + ter.transform.position.y, water); n++;
				}

			// Rendered at 2x and box-filtered down: at 1x the strata's detail
			// (sand ripples, heather patches) went to mush next to the game's.
			const int ss = 2;
			// The fog of the game's lighting depends on view distance: use the
			// game camera (60 degree vertical field of view) framing the area.
			Shader.SetGlobalFloat("_SanPhysFogDist", side * 0.5f / Mathf.Tan(30f * Mathf.Deg2Rad));
			var view = CleanView.Begin(MapScene.Current.TerrainMaterial);
			Texture2D tex;
			try { tex = MapScene.Current.PreviewRenderer.RenderPreviewOrtho(center, side / 10f, size * ss, size * ss, top, sum / n); }
			finally { Shader.SetGlobalFloat("_SanPhysFogDist", 0f); view.End(); }
			var px = Downsample(tex.GetPixels32(), size * ss, ss);
			// marks drawn top-down in floats (SanPreviewMarks, shared with the
			// generator); texture row 0 is the bottom (south) edge
			var buf = new float[size * size * 3];
			for (int y = 0; y < size; y++)
				for (int x = 0; x < size; x++)
				{
					var c = px[(size - 1 - y) * size + x]; int o = (y * size + x) * 3;
					buf[o] = c.r; buf[o + 1] = c.g; buf[o + 2] = c.b;
				}
			double left = cx - side / 2, topZ = cz + side / 2;
			(double x, double y) Px(SanVec3 p) => ((p.X - left) / side * size, (topZ - p.Z) / side * size);
			var alloys = new System.Collections.Generic.List<(double x, double y)>();
			var spawns = new System.Collections.Generic.List<(double x, double y)>();
			foreach (var type in m.MarkerTypes)
				if (m.IsResourceMarkerType(type))
					foreach (var kv in m.GetMarkers(type)) alloys.Add(Px(kv.Value.Position));
			foreach (var army in m.ArmyNames) { var sp = m.FindSpawn(army); if (sp != null) spawns.Add(Px(sp.Position)); }
			SanPreviewMarks.Alloys(buf, size, alloys, spawns);
			int i = 0;
			foreach (var army in m.ArmyNames)
			{
				var spawn = m.FindSpawn(army);
				if (spawn == null) continue;
				var q = Px(spawn.Position);
				SanPreviewMarks.Badge(buf, size, q.x, q.y, i);
				i++;
			}
			for (int y = 0; y < size; y++)
				for (int x = 0; x < size; x++)
				{
					int o = (y * size + x) * 3;
					px[(size - 1 - y) * size + x] = new Color32(B(buf[o]), B(buf[o + 1]), B(buf[o + 2]), 255);
				}

			var rgb = new Texture2D(size, size, TextureFormat.RGB24, false);
			rgb.SetPixels32(px);
			rgb.Apply(false);
			File.WriteAllBytes(path, rgb.EncodeToPNG());
			UnityEngine.Object.Destroy(rgb);
			UnityEngine.Object.Destroy(tex);
			return path;
		}

		/// The editor's view toggles (pathing/build overlay, fog of war, grid,
		/// slope, brush, terrain types, hidden strata) are switched off for
		/// the render and put back after, so the preview is the map as the
		/// lobby should show it whatever the view is set to.
		struct CleanView
		{
			static readonly string[] Globals = { "_SanPathOn", "_SanPhysFow" };
			static readonly (string name, int clean)[] Ints =
			{
				("_Grid", 0), ("_Slope", 0), ("_Brush", 0), ("_HideTerrainType", 1),
				("_HideStratum0", 0), ("_HideStratum1", 0), ("_HideStratum2", 0), ("_HideStratum3", 0),
				("_HideStratum4", 0), ("_HideStratum5", 0), ("_HideStratum6", 0), ("_HideStratum7", 0),
				("_HideStratum8", 0),
			};
			Material mat;
			float[] globals;
			int[] ints;

			public static CleanView Begin(Material mat)
			{
				var v = new CleanView { mat = mat, globals = new float[Globals.Length], ints = new int[Ints.Length] };
				for (int i = 0; i < Globals.Length; i++)
				{
					v.globals[i] = Shader.GetGlobalFloat(Globals[i]);
					Shader.SetGlobalFloat(Globals[i], 0f);
				}
				if (mat != null)
					for (int i = 0; i < Ints.Length; i++)
					{
						if (!mat.HasProperty(Ints[i].name)) { v.ints[i] = int.MinValue; continue; }
						v.ints[i] = mat.GetInteger(Ints[i].name);
						mat.SetInteger(Ints[i].name, Ints[i].clean);
					}
				return v;
			}

			public void End()
			{
				for (int i = 0; i < Globals.Length; i++) Shader.SetGlobalFloat(Globals[i], globals[i]);
				if (mat != null)
					for (int i = 0; i < Ints.Length; i++)
						if (ints[i] != int.MinValue) mat.SetInteger(Ints[i].name, ints[i]);
			}
		}

		static Color32[] Downsample(Color32[] src, int srcSize, int f)
		{
			int dst = srcSize / f;
			var o = new Color32[dst * dst];
			int n = f * f;
			for (int y = 0; y < dst; y++)
				for (int x = 0; x < dst; x++)
				{
					int r = 0, g = 0, b = 0;
					for (int dy = 0; dy < f; dy++)
						for (int dx = 0; dx < f; dx++)
						{
							var c = src[(y * f + dy) * srcSize + x * f + dx];
							r += c.r; g += c.g; b += c.b;
						}
					o[y * dst + x] = new Color32((byte)(r / n), (byte)(g / n), (byte)(b / n), 255);
				}
			return o;
		}

		static int ExistingSize(string path)
		{
			try
			{
				if (File.Exists(path))
				{
					using (var f = File.OpenRead(path))
					{
						var h = new byte[24];
						if (f.Read(h, 0, 24) == 24 && h[1] == 'P' && h[2] == 'N' && h[3] == 'G')
						{
							int w = (h[16] << 24) | (h[17] << 16) | (h[18] << 8) | h[19];
							if (w >= 64 && w <= 2048) return w;
						}
					}
				}
			}
			catch (Exception) { }
			return DefaultSize;
		}

		static byte B(float v) => (byte)Math.Max(0, Math.Min(255, Math.Round(v)));
	}
}
