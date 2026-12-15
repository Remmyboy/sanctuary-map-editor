// Terrain stamps: ready-made shapes (hills, ridges, cliffs, craters...)
// pressed into the heightmap at a size, turn and height, faded out towards
// the edge of their circle.
//
// The library is:
// - built in: StampGen recipes at fixed seeds, made when first needed (no
//   image files are shipped);
// - the user's own, in %LOCALAPPDATA%\SanctuaryMapEditor\Stamps: stamps made
//   in the New stamp tab or captured from a map, and any greyscale PNG
//   dropped there (white high, black low; 16-bit keeps full precision).
//   A .json next to a PNG keeps its settings; "signed": true means mid grey
//   is zero (the stamp digs as well as raises).
//
// How a stamp meets the ground (Mode):
// - Raise: adds the stamp's shape x height (negative parts dig);
// - Lower: the same, turned upside down;
// - Level: sets the ground to the stamp's shape x height above the ground
//   around the stamp's edge, for cliffs, plateaus and ramps that should sit
//   at the same height whatever was there.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Sanctuary.MapFormat;
using Sanctuary.MapGen;
using UnityEngine;

namespace Sanctuary
{
	public enum StampMode { Raise, Lower, Level }

	public sealed class Stamp
	{
		public string Name, Group;
		public int N;
		/// [j * N + i], i west to east, j south to north; -1..1.
		public float[] H;
		public StampMode Mode = StampMode.Raise;
		/// Suggested size (diameter, m) and height (m).
		public float Size = 120, Height = 40;
		public bool BuiltIn;
		/// The PNG it came from (user stamps).
		public string File;
		public StampRecipe Recipe;
		Texture2D thumb;

		public float Sample(float u, float v)
		{
			// u, v in [-1, 1]
			float fx = (u * 0.5f + 0.5f) * (N - 1), fz = (v * 0.5f + 0.5f) * (N - 1);
			if (fx < 0 || fz < 0 || fx > N - 1 || fz > N - 1) return 0;
			int ix = Math.Min((int)fx, N - 2), iz = Math.Min((int)fz, N - 2);
			float tx = fx - ix, tz = fz - iz;
			int o = iz * N + ix;
			return Mathf.Lerp(Mathf.Lerp(H[o], H[o + 1], tx), Mathf.Lerp(H[o + N], H[o + N + 1], tx), tz);
		}

		/// A shaded picture of the stamp, lit from the north-west.
		public Texture2D Thumb
		{
			get
			{
				if (thumb != null) return thumb;
				const int T = 72;
				thumb = new Texture2D(T, T, TextureFormat.RGBA32, false) { name = "stamp " + Name, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
				var px = new Color32[T * T];
				var light = new Vector3(-0.6f, 0.75f, 0.45f).normalized;
				Color low = new Color(0.16f, 0.18f, 0.21f), high = new Color(0.78f, 0.74f, 0.66f), dig = new Color(0.30f, 0.22f, 0.16f);
				for (int y = 0; y < T; y++)
					for (int x = 0; x < T; x++)
					{
						float u = (x + 0.5f) / T * 2 - 1, v = (y + 0.5f) / T * 2 - 1;
						float r = Mathf.Sqrt(u * u + v * v);
						if (r > 1) { px[y * T + x] = new Color32(0, 0, 0, 0); continue; }
						float e = 2f / T;
						float h = Sample(u, v);
						float gx = (Sample(u + e, v) - Sample(u - e, v)) * 6f, gz = (Sample(u, v + e) - Sample(u, v - e)) * 6f;
						var n = new Vector3(-gx, 1, -gz).normalized;
						float shade = 0.45f + 0.75f * Mathf.Max(0, Vector3.Dot(n, light));
						var c = h >= 0 ? Color.Lerp(low, high, h) : Color.Lerp(low, dig, -h);
						c *= shade;
						c.a = 1 - SanctuaryStamps.Smooth(0.92f, 1f, r);
						px[y * T + x] = c;
					}
				thumb.SetPixels32(px);
				thumb.Apply(false, true);
				return thumb;
			}
		}

		public void DropThumb() { if (thumb != null) UnityEngine.Object.Destroy(thumb); thumb = null; }
	}

	public static class SanctuaryStamps
	{
		/// 0 below e0, 1 above e1, smooth between (GLSL smoothstep; Unity's
		/// Mathf.SmoothStep blends between its first two arguments instead).
		public static float Smooth(float e0, float e1, float x)
		{
			float t = Mathf.Clamp01((x - e0) / (e1 - e0));
			return t * t * (3 - 2 * t);
		}

		static List<Stamp> library;

		public static string UserFolder
		{
			get
			{
				string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SanctuaryMapEditor", "Stamps");
				Directory.CreateDirectory(p);
				return p;
			}
		}

		/// The built-in recipes: name, group, recipe, how it meets the ground,
		/// suggested size and height.
		static IEnumerable<Stamp> BuiltIns()
		{
			Stamp S(string name, string group, StampRecipe r, StampMode mode, float size, float height) =>
				new Stamp { Name = name, Group = group, Recipe = r, Mode = mode, Size = size, Height = height, BuiltIn = true };
			StampRecipe R(StampKind k, long seed, float rough = 0.35f, float erosion = 0.3f, int terraces = 0, float sharp = 0.5f, float stretch = 0) =>
				new StampRecipe { Kind = k, Seed = seed, Roughness = rough, Erosion = erosion, Terraces = terraces, Sharpness = sharp, Stretch = stretch };

			yield return S("Round hill", "Hills", R(StampKind.Hill, 11, 0.3f, 0.2f), StampMode.Raise, 120, 25);
			yield return S("Long hill", "Hills", R(StampKind.Hill, 12, 0.3f, 0.25f, stretch: 0.7f), StampMode.Raise, 160, 22);
			yield return S("Dunes", "Hills", R(StampKind.Dunes, 13, 0.3f, 0f, sharp: 0.4f), StampMode.Raise, 160, 8);
			yield return S("Peak", "Mountains", R(StampKind.Mountain, 21, 0.45f, 0.45f, sharp: 0.6f), StampMode.Raise, 220, 90);
			yield return S("Eroded mountain", "Mountains", R(StampKind.Mountain, 22, 0.55f, 0.9f, sharp: 0.5f), StampMode.Raise, 260, 110);
			yield return S("Ridge", "Mountains", R(StampKind.Ridge, 23, 0.45f, 0.5f, sharp: 0.55f), StampMode.Raise, 240, 60);
			yield return S("Jagged ridge", "Mountains", R(StampKind.Ridge, 24, 0.8f, 0.6f, sharp: 0.85f), StampMode.Raise, 240, 70);
			yield return S("Rocky outcrop", "Mountains", R(StampKind.Rocks, 25, 0.7f, 0.2f, sharp: 0.6f), StampMode.Raise, 90, 22);
			yield return S("Plateau", "Plateaus", R(StampKind.Plateau, 31, 0.35f, 0.4f, sharp: 0.65f), StampMode.Level, 200, 40);
			yield return S("Mesa", "Plateaus", R(StampKind.Mesa, 32, 0.4f, 0.35f, terraces: 3, sharp: 0.7f), StampMode.Level, 200, 60);
			yield return S("Cliff", "Plateaus", R(StampKind.Cliff, 33, 0.5f, 0.4f, sharp: 0.75f), StampMode.Level, 160, 35);
			yield return S("Stepped cliff", "Plateaus", R(StampKind.Cliff, 34, 0.45f, 0.3f, terraces: 2, sharp: 0.8f), StampMode.Level, 180, 50);
			yield return S("Ramp", "Plateaus", R(StampKind.Ramp, 35, 0.2f, 0.1f), StampMode.Level, 120, 30);
			yield return S("Crater", "Hollows", R(StampKind.Crater, 41, 0.4f, 0.3f, sharp: 0.55f), StampMode.Raise, 180, 30);
			yield return S("Valley", "Hollows", R(StampKind.Valley, 42, 0.35f, 0.4f), StampMode.Raise, 220, 35);
			yield return S("Canyon", "Hollows", R(StampKind.Canyon, 43, 0.5f, 0.3f, terraces: 2, sharp: 0.7f), StampMode.Raise, 240, 45);
			yield return S("Volcano", "Hollows", R(StampKind.Volcano, 44, 0.4f, 0.6f, sharp: 0.5f), StampMode.Raise, 260, 100);
		}

		/// Every stamp, built-in first (made the first time this is called).
		public static List<Stamp> Library
		{
			get
			{
				if (library != null) return library;
				var sw = System.Diagnostics.Stopwatch.StartNew();
				var list = BuiltIns().ToList();
				// the recipes are independent: make them side by side
				System.Threading.Tasks.Parallel.ForEach(list, s => { s.H = StampGen.Make(s.Recipe); s.N = StampGen.DefaultSize; });
				library = list;
				LoadUserStamps();
				Debug.Log($"Sanctuary stamps: {list.Count(s => s.BuiltIn)} built in, {library.Count(s => !s.BuiltIn)} from {UserFolder} ({sw.ElapsedMilliseconds} ms)");
				return library;
			}
		}

		public static IEnumerable<string> Groups => Library.Select(s => s.Group).Distinct();

		static void LoadUserStamps()
		{
			foreach (var file in Directory.GetFiles(UserFolder, "*.png").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
			{
				try { library.Add(LoadPng(file)); }
				catch (Exception e) { Debug.LogWarning("Stamp " + file + ": " + e.Message); }
			}
		}

		static Stamp LoadPng(string file)
		{
			var img = SanPng.ReadFirstChannel(File.ReadAllBytes(file), out int w, out int h);
			var s = new Stamp { Name = Path.GetFileNameWithoutExtension(file), Group = "My stamps", File = file, Mode = StampMode.Raise, Size = 150, Height = 40 };
			bool signed = false;
			string json = Path.ChangeExtension(file, ".json");
			if (File.Exists(json))
			{
				var o = JObject.Parse(File.ReadAllText(json));
				signed = (bool?)o["signed"] ?? false;
				if (Enum.TryParse((string)o["mode"] ?? "", true, out StampMode m)) s.Mode = m;
				s.Size = (float?)o["size"] ?? s.Size;
				s.Height = (float?)o["height"] ?? s.Height;
				s.Name = (string)o["name"] ?? s.Name;
			}
			// resample to a square (image row 0 is the top: north)
			int n = Math.Min(StampGen.DefaultSize, Math.Max(w, h));
			s.N = n;
			s.H = new float[n * n];
			for (int j = 0; j < n; j++)
				for (int i = 0; i < n; i++)
				{
					int x = Math.Min(w - 1, (int)((i + 0.5f) / n * w)), y = Math.Min(h - 1, (int)((n - 1 - j + 0.5f) / n * h));
					float v = img[y, x];
					s.H[j * n + i] = signed ? v * 2 - 1 : v;
				}
			return s;
		}

		/// Writes a stamp into the user folder (a 16-bit PNG and its settings)
		/// and adds it to the library. Returns the stamp as saved.
		public static Stamp Save(Stamp s, string name)
		{
			name = string.IsNullOrWhiteSpace(name) ? "Stamp" : name.Trim();
			string safe = string.Concat(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
			string file = Path.Combine(UserFolder, safe + ".png");
			for (int k = 2; File.Exists(file); k++) file = Path.Combine(UserFolder, $"{safe} {k}.png");
			int n = s.N;
			var tex = new Texture2D(n, n, UnityEngine.Experimental.Rendering.GraphicsFormat.R16_UNorm, UnityEngine.Experimental.Rendering.TextureCreationFlags.None);
			var px = new ushort[n * n];
			// Texture rows run bottom up, so south (j = 0) is row 0 and the
			// PNG comes out north at the top. Signed: mid grey is zero.
			for (int i = 0; i < px.Length; i++) px[i] = (ushort)Mathf.Clamp(Mathf.RoundToInt((s.H[i] * 0.5f + 0.5f) * 65535f), 0, 65535);
			tex.SetPixelData(px, 0);
			tex.Apply(false);
			File.WriteAllBytes(file, tex.EncodeToPNG());
			UnityEngine.Object.Destroy(tex);
			var o = new JObject { ["name"] = name, ["signed"] = true, ["mode"] = s.Mode.ToString(), ["size"] = Math.Round(s.Size, 1), ["height"] = Math.Round(s.Height, 1) };
			if (s.Recipe != null) o["recipe"] = JObject.FromObject(s.Recipe);
			File.WriteAllText(Path.ChangeExtension(file, ".json"), o.ToString());
			var saved = new Stamp { Name = name, Group = "My stamps", File = file, N = n, H = (float[])s.H.Clone(), Mode = s.Mode, Size = s.Size, Height = s.Height, Recipe = s.Recipe?.Clone() };
			Library.Add(saved);
			Debug.Log($"Sanctuary stamp saved: {file}");
			return saved;
		}

		/// Deletes a user stamp's files and drops it from the library.
		public static void Delete(Stamp s)
		{
			if (s.BuiltIn || s.File == null) return;
			try
			{
				if (File.Exists(s.File)) File.Delete(s.File);
				string json = Path.ChangeExtension(s.File, ".json");
				if (File.Exists(json)) File.Delete(json);
			}
			catch (Exception e) { Debug.LogWarning("Stamp delete: " + e.Message); }
			library?.Remove(s);
			s.DropThumb();
		}

		/// A stamp straight from a recipe (the New stamp tab's preview).
		public static Stamp FromRecipe(StampRecipe r, StampMode mode, float size, float height) =>
			new Stamp { Name = r.Kind.ToString(), Group = "New", Recipe = r.Clone(), N = StampGen.DefaultSize, H = StampGen.Make(r), Mode = mode, Size = size, Height = height };

		/// The ground inside a circle of the map as a stamp: heights above the
		/// lowest point of its rim, scaled to -1..1, for Level mode (it puts
		/// the shape back as it was, wherever it goes).
		public static Stamp Capture(Vector2 at, float diameter, float rotationDeg)
		{
			var h = MapScene.Heights;
			int n = Mathf.Clamp(Mathf.RoundToInt(diameter / SanctuarySculpt.Cell), 32, StampGen.DefaultSize);
			var vals = new float[n * n];
			float rad = diameter / 2f, rot = rotationDeg * Mathf.Deg2Rad, cs = Mathf.Cos(rot), sn = Mathf.Sin(rot);
			for (int j = 0; j < n; j++)
				for (int i = 0; i < n; i++)
				{
					float u = (i + 0.5f) / n * 2 - 1, v = (j + 0.5f) / n * 2 - 1;
					var p = at + new Vector2(u * cs - v * sn, u * sn + v * cs) * rad;
					vals[j * n + i] = SanctuarySculpt.HeightAt(h, p.x, p.y);
				}
			// the rim's average is the stamp's zero, as Level mode measures it
			float rim = 0; int rc = 0;
			for (int j = 0; j < n; j++)
				for (int i = 0; i < n; i++)
				{
					float u = (i + 0.5f) / n * 2 - 1, v = (j + 0.5f) / n * 2 - 1, r = Mathf.Sqrt(u * u + v * v);
					if (r >= 0.85f && r < 1f) { rim += vals[j * n + i]; rc++; }
				}
			rim = rc > 0 ? rim / rc : 0;
			float span = 0;
			for (int k = 0; k < vals.Length; k++) { vals[k] -= rim; span = Mathf.Max(span, Mathf.Abs(vals[k])); }
			if (span < 0.01f) span = 1;
			for (int k = 0; k < vals.Length; k++) vals[k] /= span;
			return new Stamp { Name = "Captured", Group = "My stamps", N = n, H = vals, Mode = StampMode.Level, Size = diameter, Height = span };
		}

		// ---- pressing a stamp into the ground ------------------------------

		public struct Placement
		{
			public Stamp Stamp;
			public Vector2 At;
			public float Diameter, RotationDeg, Height;
			public StampMode Mode;
			/// 0..1: how much of the radius fades out at the edge.
			public float Soft;
		}

		/// The cells every image of a placement can touch.
		public static RectInt Bounds(Placement p, List<SanctuarySculpt.Image> images)
		{
			var r = new RectInt();
			float rad = p.Diameter / 2f;
			foreach (var im in images)
			{
				var c = SanctuarySculpt.ToImage(im, p.At);
				r = SanctuarySculpt.Union(r, SanctuarySculpt.Cells(c - Vector2.one * rad, c + Vector2.one * rad));
			}
			return r;
		}

		/// Presses the stamp into MapScene.Heights at every image. Returns the
		/// cells changed.
		public static RectInt Apply(Placement p, List<SanctuarySculpt.Image> images)
		{
			var h = MapScene.Heights;
			float top = SanctuarySculpt.Top, cell = SanctuarySculpt.Cell;
			float rad = p.Diameter / 2f, rot = p.RotationDeg * Mathf.Deg2Rad, cs = Mathf.Cos(rot), sn = Mathf.Sin(rot);
			float soft = Mathf.Clamp(p.Soft, 0.02f, 1f);
			float sign = p.Mode == StampMode.Lower ? -1 : 1;
			var all = new RectInt();
			foreach (var im in images)
			{
				var centre = SanctuarySculpt.ToImage(im, p.At);
				var r = SanctuarySculpt.Cells(centre - Vector2.one * rad, centre + Vector2.one * rad);
				all = SanctuarySculpt.Union(all, r);

				// Level: the ground around the rim is the stamp's zero
				float baseM = 0;
				if (p.Mode == StampMode.Level)
				{
					double sum = 0; int cnt = 0;
					ForCells(r, im, p.At, rad, cs, sn, cell, (z, x, u, v, rr) =>
					{
						if (rr >= 0.88f) { sum += h[z, x]; cnt++; }
					});
					baseM = cnt > 0 ? (float)(sum / cnt) * top : 0;
				}

				var stamp = p.Stamp;
				float heightN = p.Height / top, baseN = baseM / top;
				ForCells(r, im, p.At, rad, cs, sn, cell, (z, x, u, v, rr) =>
				{
					float a = 1 - Smooth(1 - soft, 1, rr);
					if (a <= 0) return;
					float s = stamp.Sample(u, v);
					float cur = h[z, x], next;
					if (p.Mode == StampMode.Level) next = Mathf.Lerp(cur, baseN + s * heightN, a);
					else next = cur + sign * s * heightN * a;
					h[z, x] = Mathf.Clamp01(next);
				});
			}
			return all;
		}

		// Calls `f(row, col, u, v, r)` for each cell of `r` whose source point
		// (through image `im`) lies inside the stamp's circle; u, v are the
		// stamp's own coordinates (-1..1, turned by the rotation), r = |(u, v)|.
		static void ForCells(RectInt r, SanctuarySculpt.Image im, Vector2 at, float rad, float cs, float sn, float cell, Action<int, int, float, float, float> f)
		{
			for (int z = r.yMin; z < r.yMax; z++)
				for (int x = r.xMin; x < r.xMax; x++)
				{
					var q = SanctuarySculpt.FromImage(im, new Vector2(x * cell, z * cell)) - at;
					// into the stamp's frame: undo the stamp's turn
					float lu = (q.x * cs + q.y * sn) / rad, lv = (-q.x * sn + q.y * cs) / rad;
					float rr = Mathf.Sqrt(lu * lu + lv * lv);
					if (rr >= 1) continue;
					f(z, x, lu, lv, rr);
				}
		}
	}
}
