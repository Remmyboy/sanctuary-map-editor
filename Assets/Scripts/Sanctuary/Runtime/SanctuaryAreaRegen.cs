// Regenerates one area of the open map: the map generator makes a whole new
// map from a seed (on a worker thread, with the generator tool when it is
// there), and the chosen box of it is blended into the open map:
// - heights, faded in over the edge band and, by default, shifted so the
//   new ground meets the old at the box's edge;
// - texture masks, for every layer whose albedo is the same texture in both
//   maps (a map made by the generator with the same biome matches all of
//   them; others match the layers they share);
// - props: those in the box are replaced by the generated map's.
// Every image of the editor's symmetry gets the same area, mirrored or
// turned, as the brushes do. The whole thing is one undo step.
// The generated map is the open map's size, so features keep their scale; it
// goes to a scratch folder and is deleted once blended in.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Sanctuary.MapFormat;
using Sanctuary.MapGen;
using UnityEngine;

namespace Sanctuary
{
	public static class SanctuaryAreaRegen
	{
		public sealed class Request
		{
			/// The area in map metres (x east, y = z north).
			public Rect Area;
			public long Seed = 1;
			public MapStyle Style = MapStyle.Highlands;
			public string Biome = "Highlands";
			public float Relief = 1;
			/// Metres over which the new ground fades into the old at the box's edge.
			public float Feather = 40;
			public bool Heights = true, Textures = true, Props = true;
			/// Shift the new ground so it meets the old at the edge.
			public bool MatchEdge = true;
			public Request Clone() => (Request)MemberwiseClone();
		}

		static Task<GenResult> job;
		static Request running;
		static readonly ConcurrentQueue<string> log = new ConcurrentQueue<string>();
		public static bool Busy => job != null;
		public static string Status { get; private set; } = "";
		/// The undo history length right after the last regeneration, so a
		/// reroll can replace it rather than stack on it.
		public static int HistoryAfterLast = -1;
		public static Request Last { get; private set; }

		static string ScratchDir => Path.Combine(Application.temporaryCachePath, "AreaRegen");

		/// A guess at the open map's biome from its layer textures.
		public static string GuessBiome()
		{
			var m = SanctuaryMapLoader.Folder?.Map;
			if (m == null) return "Highlands";
			string all = string.Join(" ", Enumerable.Range(0, SanMapDocument.StratumCount).Select(i => m.GetStratumTexture(i, "albedo") ?? ""));
			if (all.IndexOf("Winter", StringComparison.OrdinalIgnoreCase) >= 0) return "Winter";
			if (all.IndexOf("Desert", StringComparison.OrdinalIgnoreCase) >= 0) return "Desert";
			return "Highlands";
		}

		/// The generator's playable size whose terrain is the open map's size
		/// (or the nearest larger one).
		static int PlayableFor(int terrain)
		{
			foreach (int p in GenOptions.Sizes)
				if (SanMapFactory.TerrainSizeFor(p) >= terrain) return p;
			return GenOptions.Sizes.Last();
		}

		public static void Start(Request r)
		{
			if (Busy || !SanctuaryMapLoader.IsActive) return;
			string maps = SanctuaryPaths.MapsDir;
			if (maps == null || !Directory.Exists(maps)) { Status = "The game's Maps folder wasn't found. Set the game folder in Edit > Preferences."; return; }
			running = r.Clone();
			Status = $"Generating seed {r.Seed}...";
			var o = Options(r);
			string outDir = OutDir(r), exe = SanctuaryGeneratorPanel.ToolExe;
			job = Task.Run(() => Generate(o, exe, maps, outDir));
		}

		/// The same, start to finish on this thread (for tests).
		public static string RunNow(Request r)
		{
			string maps = SanctuaryPaths.MapsDir;
			var res = Generate(Options(r), SanctuaryGeneratorPanel.ToolExe, maps, OutDir(r));
			try { Status = Apply(res.Folder, r); Last = r.Clone(); HistoryAfterLast = Undo.Current != null ? Undo.Current.Stage : -1; }
			finally { try { Directory.Delete(res.Folder, true); } catch (Exception) { } }
			return Status;
		}

		static GenOptions Options(Request r) => new GenOptions
		{
			Seed = r.Seed, Playable = PlayableFor(SanctuaryMapLoader.Size), Players = 2,
			Style = r.Style, Biome = r.Biome, Relief = r.Relief, Name = "Area " + r.Seed,
		};

		static string OutDir(Request r)
		{
			Directory.CreateDirectory(ScratchDir);
			return Path.Combine(ScratchDir, r.Seed + "_" + DateTime.Now.Ticks);
		}

		static GenResult Generate(GenOptions o, string exe, string maps, string outDir)
		{
			if (exe != null)
			{
				try { return ExternalGenerator.Run(exe, o, maps, s => log.Enqueue(s), outDir); }
				catch (ExternalGenerator.GenerationFailed) { throw; }
				catch (Exception e) { log.Enqueue("generator tool didn't run: " + e.Message); }
			}
			return Generator.Generate(o, maps, s => log.Enqueue(s), outDir);
		}

		/// Call every frame: shows progress and blends the area in when the
		/// generator is done.
		public static void Poll()
		{
			while (log.TryDequeue(out var line)) if (Busy) Status = "Generating: " + line.Trim();
			if (job == null || !job.IsCompleted) return;
			var j = job; job = null;
			if (j.IsFaulted || j.Result == null)
			{
				var e = j.Exception?.GetBaseException();
				Status = "Generation failed: " + (e?.Message ?? "no result");
				Debug.LogWarning("Sanctuary area regen: " + e);
				return;
			}
			if (!SanctuaryMapLoader.IsActive) return;
			try
			{
				Status = Apply(j.Result.Folder, running);
				Last = running;
				HistoryAfterLast = Undo.Current != null ? Undo.Current.Stage : -1;
			}
			catch (Exception e)
			{
				Status = "Couldn't blend the area in: " + e.Message;
				Debug.LogError("Sanctuary area regen: " + e);
			}
			finally
			{
				try { Directory.Delete(j.Result.Folder, true); } catch (Exception) { }
			}
		}

		/// Blends `area` of the generated map in `folderPath` into the open map.
		public static string Apply(string folderPath, Request r)
		{
			var gen = SanMapFolder.Open(folderPath);
			var gdoc = gen.Map;
			var gh = gen.Heightmap.ToUnityHeights();
			int gres = gh.GetLength(0);
			float gsize = gres - 1, gtop = gdoc.Height;
			float size = SanctuarySculpt.Size, top = SanctuarySculpt.Top;
			// the generated map is centred on the open one
			float off = (gsize - size) / 2f;
			var area = r.Area;
			var images = SanctuarySculpt.Images();
			float feather = Mathf.Max(1f, r.Feather);

			float Weight(Vector2 q)
			{
				float d = Mathf.Min(Mathf.Min(q.x - area.xMin, area.xMax - q.x), Mathf.Min(q.y - area.yMin, area.yMax - q.y));
				return d <= 0 ? 0 : Mathf.SmoothStep(0, 1, Mathf.Clamp01(d / feather));
			}
			float Gen(Vector2 q)
			{
				float fx = Mathf.Clamp((q.x + off) / gsize * (gres - 1), 0, gres - 1.001f);
				float fz = Mathf.Clamp((q.y + off) / gsize * (gres - 1), 0, gres - 1.001f);
				int ix = (int)fx, iz = (int)fz;
				float tx = fx - ix, tz = fz - iz;
				return Mathf.Lerp(Mathf.Lerp(gh[iz, ix], gh[iz, ix + 1], tx), Mathf.Lerp(gh[iz + 1, ix], gh[iz + 1, ix + 1], tx), tz) * gtop;
			}

			SanctuarySculpt.RegisterUndo(r.Textures);
			var h = MapScene.Heights;
			float cell = SanctuarySculpt.Cell;
			var notes = new List<string>();

			// ---- heights
			if (r.Heights)
			{
				// shift: the average difference over the edge band, in the original
				float shift = 0;
				if (r.MatchEdge)
				{
					double sum = 0; int n = 0;
					var cells = SanctuarySculpt.Cells(area.min, area.max);
					for (int z = cells.yMin; z < cells.yMax; z++)
						for (int x = cells.xMin; x < cells.xMax; x++)
						{
							var q = new Vector2(x * cell, z * cell);
							float w = Weight(q);
							if (w <= 0 || w > 0.5f) continue;
							sum += h[z, x] * top - Gen(q); n++;
						}
					shift = n > 0 ? (float)(sum / n) : 0;
				}
				var changed = new RectInt();
				foreach (var im in images)
				{
					var cells = SanctuarySculpt.ImageCells(im, area.min, area.max);
					changed = SanctuarySculpt.Union(changed, cells);
					for (int z = cells.yMin; z < cells.yMax; z++)
						for (int x = cells.xMin; x < cells.xMax; x++)
						{
							var q = SanctuarySculpt.FromImage(im, new Vector2(x * cell, z * cell));
							float w = Weight(q);
							if (w <= 0) continue;
							h[z, x] = Mathf.Clamp01(Mathf.Lerp(h[z, x], (Gen(q) + shift) / top, w));
						}
				}
				SanctuarySculpt.FinishHeights(changed);
				notes.Add(r.MatchEdge ? $"heights (shifted {shift:+0;-0} m to meet the edge)" : "heights");
			}

			// ---- texture masks
			if (r.Textures) notes.Add(BlendMasks(gen, gdoc, area, images, Weight, off, gsize));

			// ---- props
			if (r.Props)
			{
				int removed = SanctuaryProps.RemoveWhere((x, z) => images.Any(im => Weight(SanctuarySculpt.FromImage(im, new Vector2((float)x, (float)z))) > 0.5f));
				int added = 0;
				foreach (var g in gdoc.GetProps())
				{
					var list = new List<SanTransform>();
					foreach (var t in g.Transforms)
					{
						var q = new Vector2((float)t.Position.X - off, (float)t.Position.Z - off);
						if (Weight(q) <= 0.5f) continue;
						var rot = new Quaternion((float)t.Rotation.X, (float)t.Rotation.Y, (float)t.Rotation.Z, (float)t.Rotation.W);
						if (rot.x == 0 && rot.y == 0 && rot.z == 0 && rot.w == 0) rot = Quaternion.identity;
						var fwd = rot.normalized * Vector3.forward;
						var f2 = new Vector2(fwd.x, fwd.z);
						foreach (var im in images)
						{
							var p = SanctuarySculpt.ToImage(im, q);
							if (p.x < 0 || p.y < 0 || p.x > size || p.y > size) continue;
							var f3 = im.Apply(f2);
							float turn = Vector2.SignedAngle(f3, f2); // Unity yaw runs clockwise from above
							var nr = Quaternion.AngleAxis(turn, Vector3.up) * rot.normalized;
							list.Add(new SanTransform
							{
								Position = new SanVec3(Math.Round(p.x, 3), Math.Round(SanctuaryProps.GroundAt(p.x, p.y), 3), Math.Round(p.y, 3)),
								Rotation = new SanQuat(Math.Round(nr.x, 7), Math.Round(nr.y, 7), Math.Round(nr.z, 7), Math.Round(nr.w, 7)),
								Scale = t.Scale,
							});
						}
					}
					if (list.Count > 0) added += SanctuaryProps.AddMany(g.BlueprintPath, list);
				}
				notes.Add($"props ({removed:n0} removed, {added:n0} placed)");
			}

			string msg = $"Regenerated {area.width:0} x {area.height:0} m from seed {r.Seed}" + (images.Count > 1 ? $" (x{images.Count} for the symmetry)" : "") + ": " + string.Join(", ", notes);
			Debug.Log("Sanctuary area regen: " + msg);
			return msg;
		}

		static string BlendMasks(SanMapFolder gen, SanMapDocument gdoc, Rect area, List<SanctuarySculpt.Image> images, Func<Vector2, float> weight, float off, float gsize)
		{
			var map = MapScene.Current.map;
			var cur = SanctuaryMapLoader.Folder.Map;
			if (map.TexturemapTex == null || map.TexturemapTex2 == null) return "no texture masks to blend";
			// open map layer i <- generated layer j, by albedo texture
			var pairs = new List<(int i, int j)>();
			for (int i = 1; i < SanMapDocument.StratumCount; i++)
			{
				string a = cur.GetStratumTexture(i, "albedo");
				if (string.IsNullOrEmpty(a)) continue;
				for (int j = 1; j < SanMapDocument.StratumCount; j++)
					if (string.Equals(a, gdoc.GetStratumTexture(j, "albedo"), StringComparison.OrdinalIgnoreCase)) { pairs.Add((i, j)); break; }
			}
			int used = Enumerable.Range(1, SanMapDocument.StratumCount - 1).Count(i => !string.IsNullOrEmpty(cur.GetStratumTexture(i, "albedo")));
			if (pairs.Count == 0) return $"textures skipped (none of the {used} layers use the {gdoc.Json["biome"] ?? "generated"} textures)";

			Texture2D g14 = SanGamedata.TgaToTexture(gen.GetTexture("stratums_1_4"), true, false, northUp: true);
			Texture2D g58 = SanGamedata.TgaToTexture(gen.GetTexture("stratums_5_8"), true, false, northUp: true);
			var gp = new[] { g14.GetPixels(), g58.GetPixels() };
			int gw = g14.width, ghh = g14.height;
			UnityEngine.Object.Destroy(g14); UnityEngine.Object.Destroy(g58);

			var texs = new[] { map.TexturemapTex, map.TexturemapTex2 };
			var cp = new[] { texs[0].GetPixels(), texs[1].GetPixels() };
			int mw = texs[0].width, mh = texs[0].height;
			float size = SanctuarySculpt.Size;
			float Get(Color[][] px, int layer, int idx) { var c = px[(layer - 1) / 4][idx]; switch ((layer - 1) % 4) { case 0: return c.r; case 1: return c.g; case 2: return c.b; default: return c.a; } }
			void Set(Color[][] px, int layer, int idx, float v) { ref var c = ref px[(layer - 1) / 4][idx]; switch ((layer - 1) % 4) { case 0: c.r = v; break; case 1: c.g = v; break; case 2: c.b = v; break; default: c.a = v; break; } }

			foreach (var im in images)
			{
				// the image's box in mask pixels (row 0 is north)
				Vector2 lo = new Vector2(float.MaxValue, float.MaxValue), hi = new Vector2(float.MinValue, float.MinValue);
				foreach (var c in new[] { area.min, area.max, new Vector2(area.xMin, area.yMax), new Vector2(area.xMax, area.yMin) })
				{
					var p = SanctuarySculpt.ToImage(im, c);
					lo = Vector2.Min(lo, p); hi = Vector2.Max(hi, p);
				}
				int x0 = Mathf.Clamp(Mathf.FloorToInt(lo.x / size * mw), 0, mw - 1), x1 = Mathf.Clamp(Mathf.CeilToInt(hi.x / size * mw), 0, mw - 1);
				int y0 = Mathf.Clamp(Mathf.FloorToInt((size - hi.y) / size * mh), 0, mh - 1), y1 = Mathf.Clamp(Mathf.CeilToInt((size - lo.y) / size * mh), 0, mh - 1);
				for (int y = y0; y <= y1; y++)
					for (int x = x0; x <= x1; x++)
					{
						var p = new Vector2((x + 0.5f) / mw * size, size - (y + 0.5f) / mh * size);
						var q = SanctuarySculpt.FromImage(im, p);
						float w = weight(q);
						if (w <= 0) continue;
						int gx = Mathf.Clamp((int)((q.x + off) / gsize * gw), 0, gw - 1);
						int gy = Mathf.Clamp((int)((gsize - (q.y + off)) / gsize * ghh), 0, ghh - 1);
						int gi = gy * gw + gx, ci = y * mw + x;
						foreach (var (i, j) in pairs) Set(cp, i, ci, Mathf.Lerp(Get(cp, i, ci), Get(gp, j, gi), w));
					}
			}
			texs[0].SetPixels(cp[0]); texs[0].Apply(false);
			texs[1].SetPixels(cp[1]); texs[1].Apply(false);
			return pairs.Count == used ? $"textures (all {used} layers)" : $"textures ({pairs.Count} of {used} layers share the generated map's textures)";
		}
	}
}
