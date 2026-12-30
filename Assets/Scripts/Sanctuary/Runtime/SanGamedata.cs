// Sanctuary's game files. Two layouts:
//
//  - Up to the November 2026 builds (and the Demo): every *.sanpack under
//    Sanctuary_Data/Gamedata is a plain zip of .dds/.santp/.sanmodel/... files.
//  - From the December 2026 Playtest: Unity AssetBundles under
//    Gamedata/Sanctuary/Windows, each with a text .manifest listing its
//    assets as "Assets/Content/Sanctuary/<game path>". A map's
//    "Environment/.../x_albedo.tga" is the asset
//    "Assets/Content/Sanctuary/Environment/.../x_albedo.tga". Textures from a
//    bundle are GPU-only, so LoadTexture hands back a readable RGBA32 copy
//    (the terrain arrays and the tint bake read pixels).
//
// Both are indexed by path without extension. The game's texture lookup
// ignores the extension a map names (the packs held "..._albedo.dds" where a
// map names "..._albedo.tga"), so texture lookups try every image extension.
// "map/..." paths resolve in the open map's own folder.
using System;
using System.Collections.Generic;
using System.IO;
using ICSharpCode.SharpZipLib.Zip;
using Sanctuary.MapFormat;
using UnityEngine;

namespace Sanctuary
{
	public static class SanGamedata
	{
		static readonly string[] ProbeOrder = { ".dds", ".png", ".tga", ".jpg", ".bmp", ".psd", ".tif", ".exr" };

		/// Where a game file lives: a zip entry in a .sanpack, or an asset in an AssetBundle.
		sealed class Entry
		{
			public ZipFile Zip;
			public ZipEntry ZipEntry;
			public Bundle Bundle;
			public string Asset; // the bundle's asset name, lower case
		}

		sealed class Bundle
		{
			public string File;
			public string[] Dependencies; // bundle names as the manifest gives them ("sanctuary/shared.bundle")
			public AssetBundle Loaded;
			public bool Failed;
		}

		const string BundleAssetPrefix = "Assets/Content/Sanctuary/";

		// key: path without extension (case ignored) -> lower-case extension -> entry
		static Dictionary<string, Dictionary<string, Entry>> index;
		static readonly List<ZipFile> open = new List<ZipFile>();
		static readonly Dictionary<string, Bundle> bundles = new Dictionary<string, Bundle>(StringComparer.OrdinalIgnoreCase);
		static string bundleRoot;
		static readonly Dictionary<string, Texture2D> textureCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

		public static int EntryCount { get; private set; }

		public static void EnsureLoaded()
		{
			if (index != null) return;
			index = new Dictionary<string, Dictionary<string, Entry>>(StringComparer.OrdinalIgnoreCase);
			string dir = SanctuaryPaths.GamedataDir;
			if (dir == null || !Directory.Exists(dir))
			{
				Debug.LogWarning("Sanctuary install not found; game textures will be blank. Set it in preferences.");
				return;
			}
			foreach (var pack in Directory.GetFiles(dir, "*.sanpack"))
			{
				try
				{
					var zf = new ZipFile(File.OpenRead(pack));
					open.Add(zf);
					foreach (ZipEntry e in zf)
					{
						if (!e.IsFile) continue;
						Add(e.Name.Replace('\\', '/').TrimStart('/'), new Entry { Zip = zf, ZipEntry = e });
					}
				}
				catch (Exception ex)
				{
					Debug.LogError("Cannot read " + pack + "\n" + ex);
				}
			}
			GameAssets.Loader = LoadGameAsset;
			int packEntries = EntryCount;
			IndexBundles(dir);
			Debug.Log($"Sanctuary gamedata: {packEntries} files from {open.Count} packs, {EntryCount - packEntries} assets from {bundles.Count} bundles, in {dir}");
		}

		static void Add(string path, Entry entry)
		{
			string ext = Path.GetExtension(path).ToLowerInvariant();
			string key = path.Substring(0, path.Length - ext.Length);
			if (!index.TryGetValue(key, out var byExt)) index[key] = byExt = new Dictionary<string, Entry>();
			if (byExt.ContainsKey(ext)) return; // a pack file wins over a bundle asset of the same name
			byExt[ext] = entry;
			EntryCount++;
		}

		/// Reads every *.bundle.manifest under Gamedata (the Unity build's
		/// own text manifests) into the index. No bundle is opened here.
		static void IndexBundles(string gamedata)
		{
			string[] manifests;
			try { manifests = Directory.GetFiles(Path.GetFullPath(gamedata), "*.bundle.manifest", SearchOption.AllDirectories); }
			catch (Exception ex) { Debug.LogError("Cannot list bundles in " + gamedata + "\n" + ex); return; }
			foreach (var manifest in manifests)
			{
				string file = manifest.Substring(0, manifest.Length - ".manifest".Length);
				if (!File.Exists(file)) continue;
				// Dependencies are named "sanctuary/<path under the platform folder>";
				// the platform folder is the one holding the build's root manifest
				// ("Windows/Windows.manifest").
				if (bundleRoot == null) bundleRoot = FindBundleRoot(Path.GetDirectoryName(file), gamedata);
				var assets = new List<string>();
				var deps = new List<string>();
				List<string> into = null;
				try
				{
					foreach (var raw in File.ReadLines(LongPath(manifest)))
					{
						if (raw.StartsWith("Assets:")) { into = assets; continue; }
						if (raw.StartsWith("Dependencies:")) { into = deps; continue; }
						if (into == null) continue;
						if (raw.StartsWith("- ")) { into.Add(raw.Substring(2).Trim()); continue; }
						// The YAML writer folds a long name that has spaces onto
						// indented lines ("...basalt01_normal" + "  1.tga"); a
						// folded line break reads back as one space.
						if (raw.StartsWith(" ") && into.Count > 0 && raw.Trim().Length > 0) { into[into.Count - 1] += " " + raw.Trim(); continue; }
						into = null;
					}
					for (int k = 0; k < assets.Count; k++) assets[k] = Unquote(assets[k]);
					for (int k = 0; k < deps.Count; k++) deps[k] = Unquote(deps[k]);
				}
				catch (Exception ex) { Debug.LogError("Cannot read " + manifest + "\n" + ex); continue; }
				if (assets.Count == 0) continue;
				var bundle = new Bundle { File = file, Dependencies = deps.ToArray() };
				bundles[file] = bundle;
				foreach (var a in assets)
				{
					if (!a.StartsWith(BundleAssetPrefix, StringComparison.OrdinalIgnoreCase)) continue;
					Add(a.Substring(BundleAssetPrefix.Length), new Entry { Bundle = bundle, Asset = a.ToLowerInvariant() });
				}
			}
		}

		/// Some bundles sit deeper than Windows' 260-character path limit
		/// (Legacy/Gamedata Superseded/VFX/...); the \\?\ form has no limit.
		static string LongPath(string p) =>
			Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor
				? (p.Length < 240 || p.StartsWith(@"\\?\") ? p : @"\\?\" + Path.GetFullPath(p))
				: p;

		static string FindBundleRoot(string from, string gamedata)
		{
			for (var d = from; d != null && d.Length >= gamedata.Length; d = Path.GetDirectoryName(d))
				if (File.Exists(Path.Combine(d, Path.GetFileName(d) + ".manifest"))) return d;
			return null;
		}

		static string Unquote(string s)
		{
			if (s.Length >= 2 && s[0] == '\'' && s[s.Length - 1] == '\'') return s.Substring(1, s.Length - 2).Replace("''", "'");
			if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"') return s.Substring(1, s.Length - 2).Replace("\\\"", "\"").Replace("\\\\", "\\");
			return s;
		}

		static AssetBundle Open(Bundle b)
		{
			if (b.Loaded != null || b.Failed) return b.Loaded;
			// Load what the bundle's assets refer to (shared textures), but not
			// the game's shader bundles: the editor draws with its own shaders.
			foreach (var dep in b.Dependencies)
			{
				if (bundleRoot == null) break;
				int slash = dep.IndexOf('/');
				string rel = slash < 0 ? dep : dep.Substring(slash + 1);
				if (rel.StartsWith("shaders", StringComparison.OrdinalIgnoreCase)) continue;
				if (bundles.TryGetValue(Path.Combine(bundleRoot, rel.Replace('/', Path.DirectorySeparatorChar)), out var d)) Open(d);
			}
			b.Loaded = AssetBundle.LoadFromFile(LongPath(b.File));
			if (b.Loaded == null) { b.Failed = true; Debug.LogError("Cannot open game bundle " + b.File); }
			return b.Loaded;
		}

		/// Opens a bundle with every bundle it depends on, the game's shader
		/// bundles included: what the game's own materials need (HDRP).
		static AssetBundle OpenWithShaders(Bundle b, HashSet<Bundle> seen = null)
		{
			seen ??= new HashSet<Bundle>();
			if (!seen.Add(b)) return b.Loaded;
			foreach (var dep in b.Dependencies)
			{
				if (bundleRoot == null) break;
				int slash = dep.IndexOf('/');
				string rel = slash < 0 ? dep : dep.Substring(slash + 1);
				if (bundles.TryGetValue(Path.Combine(bundleRoot, rel.Replace('/', Path.DirectorySeparatorChar)), out var d)) OpenWithShaders(d, seen);
			}
			if (b.Loaded == null && !b.Failed)
			{
				b.Loaded = AssetBundle.LoadFromFile(LongPath(b.File));
				if (b.Loaded == null) { b.Failed = true; Debug.LogError("Cannot open game bundle " + b.File); }
			}
			return b.Loaded;
		}

		/// A game asset by game path ("Environment/Common/RTS_TerrainLit.mat"),
		/// straight from its bundle with the shaders it needs. It belongs to
		/// the bundle: don't destroy it. Null when it isn't in a bundle.
		public static UnityEngine.Object LoadGameAsset(string path, Type type)
		{
			var e = Find(path);
			if (e?.Bundle == null) return null;
			var ab = OpenWithShaders(e.Bundle);
			return ab == null ? null : ab.LoadAsset(e.Asset, type);
		}

		public static T LoadGameAsset<T>(string path) where T : UnityEngine.Object => LoadGameAsset(path, typeof(T)) as T;

		static T LoadAsset<T>(Entry e) where T : UnityEngine.Object
		{
			var ab = e.Bundle == null ? null : Open(e.Bundle);
			return ab == null ? null : ab.LoadAsset<T>(e.Asset);
		}

		static byte[] ReadEntry(Entry e)
		{
			if (e.Bundle != null)
			{
				var text = LoadAsset<TextAsset>(e);
				return text == null ? null : text.bytes;
			}
			var bytes = new byte[e.ZipEntry.Size];
			using (var s = e.Zip.GetInputStream(e.ZipEntry))
			{
				int read = 0;
				while (read < bytes.Length) { int n = s.Read(bytes, read, bytes.Length - read); if (n <= 0) break; read += n; }
			}
			return bytes;
		}

		static string Normalise(string path) => path.Replace('\\', '/').TrimStart('/');

		/// The path a map should name for a game texture `stem`: the stem with
		/// the extension the install actually has (".dds" in the packs, ".tga"
		/// or ".png" in the bundles), or null when there is none.
		public static string TexturePath(string stem)
		{
			EnsureLoaded();
			if (string.IsNullOrEmpty(stem) || !index.TryGetValue(Normalise(stem), out var byExt)) return null;
			foreach (var ext in ProbeOrder)
				if (byExt.ContainsKey(ext)) return stem + ext;
			return null;
		}

		/// A mesh by the path a prop blueprint names: a .sanmodel in the packs,
		/// or "x.fbx#meshName" in the bundles. Null when there is none. Bundle
		/// meshes belong to the bundle and must not be destroyed.
		public static Mesh LoadBundleMesh(string path)
		{
			if (string.IsNullOrEmpty(path)) return null;
			string sub = null;
			int hash = path.IndexOf('#');
			if (hash >= 0) { sub = path.Substring(hash + 1); path = path.Substring(0, hash); }
			var e = Find(path);
			if (e?.Bundle == null) return null;
			var ab = Open(e.Bundle);
			if (ab == null) return null;
			Mesh first = null;
			foreach (var m in ab.LoadAssetWithSubAssets<Mesh>(e.Asset))
			{
				if (sub == null || string.Equals(m.name, sub, StringComparison.OrdinalIgnoreCase)) return m;
				if (first == null) first = m;
			}
			return first;
		}

		/// A material's base colour texture, by the path a prop blueprint
		/// names, from the bundles (GPU only, not readable). Null when the
		/// material is not in a bundle or has no base colour.
		public static Texture LoadBundleMaterialTexture(string materialPath, string property, out bool alphaTest)
		{
			alphaTest = false;
			var e = Find(materialPath);
			if (e?.Bundle == null) return null;
			var mat = LoadAsset<Material>(e);
			if (mat == null) return null;
			alphaTest = mat.IsKeywordEnabled("_ALPHATEST_ON") || (mat.HasProperty("_AlphaCutoffEnable") && mat.GetFloat("_AlphaCutoffEnable") > 0.5f);
			return mat.HasTexture(property) ? mat.GetTexture(property) : null;
		}

		/// Whether `path` is a game file that lives in an AssetBundle.
		public static bool IsBundleAsset(string path) => Find(path)?.Bundle != null;

		static Entry Find(string path)
		{
			if (string.IsNullOrEmpty(path)) return null;
			path = Normalise(path);
			string ext = Path.GetExtension(path).ToLowerInvariant();
			EnsureLoaded();
			return index.TryGetValue(path.Substring(0, path.Length - ext.Length), out var byExt) && byExt.TryGetValue(ext, out var e) ? e : null;
		}

		/// Every file stem (path without extension) in the game's packs.
		public static IEnumerable<string> Stems()
		{
			EnsureLoaded();
			return index.Keys;
		}

		/// Stems that exist with the given extension (".santp", ...).
		public static IEnumerable<string> StemsWithExtension(string ext)
		{
			EnsureLoaded();
			foreach (var kv in index)
				if (kv.Value.ContainsKey(ext)) yield return kv.Key;
		}

		/// A file by its exact path (extension included), or null.
		/// Text files only when the file is in a bundle (.santp, .sandecal, ...).
		public static byte[] ReadExact(string path)
		{
			if (string.IsNullOrEmpty(path)) return null;
			path = Normalise(path);
			if (path.StartsWith("map/", StringComparison.OrdinalIgnoreCase))
			{
				var map = SanctuaryMapLoader.Folder;
				string full = map == null ? null : Path.Combine(map.Directory, path.Substring(4));
				return full != null && File.Exists(full) ? File.ReadAllBytes(full) : null;
			}
			var entry = Find(path);
			return entry == null ? null : ReadEntry(entry);
		}

		public static bool Exists(string stem)
		{
			EnsureLoaded();
			return index.ContainsKey(stem);
		}

		/// The image a texture path names, trying each image extension:
		/// file bytes (from the map folder or a pack) with the extension found,
		/// or the bundle entry holding it.
		static byte[] FindImage(string path, out string foundExt, out Entry bundleEntry)
		{
			foundExt = null;
			bundleEntry = null;
			if (string.IsNullOrEmpty(path)) return null;
			path = Normalise(path);
			string stem = path.Substring(0, path.Length - Path.GetExtension(path).Length);

			if (path.StartsWith("map/", StringComparison.OrdinalIgnoreCase))
			{
				var map = SanctuaryMapLoader.Folder;
				if (map == null) return null;
				string full = Path.Combine(map.Directory, stem.Substring(4));
				foreach (var ext in ProbeOrder)
					if (File.Exists(full + ext)) { foundExt = ext; return File.ReadAllBytes(full + ext); }
				return null;
			}

			EnsureLoaded();
			if (!index.TryGetValue(stem, out var byExt)) return null;
			foreach (var ext in ProbeOrder)
			{
				if (!byExt.TryGetValue(ext, out var entry)) continue;
				foundExt = ext;
				if (entry.Bundle != null) { bundleEntry = entry; return null; }
				return ReadEntry(entry);
			}
			return null;
		}

		/// A texture by the path a .sanmap names, or null when it cannot be found.
		/// The result is readable (GetPixels works) whatever the install's layout.
		public static Texture2D LoadTexture(string path, bool linear, bool cache = true)
		{
			if (string.IsNullOrEmpty(path)) return null;
			string key = (linear ? "lin:" : "srgb:") + path;
			if (cache && textureCache.TryGetValue(key, out var t) && t != null) return t;
			t = null;

			byte[] b = FindImage(path, out string ext, out var bundled);
			if (b == null && bundled == null)
			{
				Debug.LogWarning("Sanctuary texture not found: " + path);
				return null;
			}

			try
			{
				if (bundled != null)
				{
					var src = LoadAsset<Texture2D>(bundled);
					if (src == null) { Debug.LogWarning("Sanctuary texture not in its bundle: " + path); return null; }
					t = ReadableCopy(src, linear, src.width, src.height, true);
					// Not Resources.UnloadAsset: a bundle asset is one object per
					// bundle, so the terrain material may be drawing this same
					// texture (LoadGameAsset). Unloading it there turned layers
					// grey. FreeUnused releases the ones nothing holds.
				}
				else if (ext == ".dds") t = DecodeDds(b, path, linear);
				else if (ext == ".tga") t = TgaToTexture(SanTga.Read(b, path), linear, true);
				else
				{
					t = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
					t.LoadImage(b);
				}
			}
			catch (Exception e)
			{
				Debug.LogError("Cannot decode " + path + "\n" + e);
				return null;
			}
			t.name = Path.GetFileName(path);
			t.wrapMode = TextureWrapMode.Repeat;
			if (cache) textureCache[key] = t;
			return t;
		}

		/// Frees bundle textures that were only loaded to be copied (pickers,
		/// layer thumbnails). Unlike Resources.UnloadAsset it keeps whatever
		/// a material or other live object still uses.
		public static void FreeUnused() => Resources.UnloadUnusedAssets();

		/// A small preview of a game texture (for pickers), at w x h, without
		/// keeping a full-size copy. The caller owns the result.
		public static Texture2D LoadPreview(string path, int w, int h)
		{
			byte[] b = FindImage(path, out _, out var bundled);
			if (bundled != null)
			{
				var src = LoadAsset<Texture2D>(bundled);
				if (src == null) return null;
				var small = ReadableCopy(src, false, w, h, false, forceSrgbTarget: true);
				// Not unloaded here: see LoadTexture. FreeUnused does it.
				return small;
			}
			if (b == null) return null;
			var full = LoadTexture(path, false, cache: false);
			if (full == null) return null;
			var preview = ReadableCopy(full, false, w, h, false, forceSrgbTarget: true);
			UnityEngine.Object.Destroy(full);
			return preview;
		}

		/// A CPU-readable RGBA32 copy of any texture, through the GPU. The
		/// render target matches the source's colour space, so the bytes come
		/// back as stored (no sRGB round trip), and `linear` then says how the
		/// copy is sampled, as for a DDS read from a pack.
		static Texture2D ReadableCopy(Texture src, bool linear, int w, int h, bool mipmaps, bool forceSrgbTarget = false)
		{
			bool srgbSource = src.isDataSRGB;
			var rw = forceSrgbTarget || srgbSource ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear;
			var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, rw);
			var prev = RenderTexture.active;
			Graphics.Blit(src, rt);
			RenderTexture.active = rt;
			var t = new Texture2D(w, h, TextureFormat.RGBA32, mipmaps, forceSrgbTarget ? false : linear);
			t.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
			t.Apply(mipmaps);
			RenderTexture.active = prev;
			RenderTexture.ReleaseTemporary(rt);
			t.anisoLevel = 4;
			t.filterMode = mipmaps ? FilterMode.Trilinear : FilterMode.Bilinear;
			return t;
		}

		/// DDS with a DX10 header (BC7 on most Sanctuary strata, which the old
		/// loader does not know) is decoded here; legacy FourCC files go to the
		/// old loader.
		static Texture2D DecodeDds(byte[] b, string name, bool linear)
		{
			if (b.Length < 148 || b[84] != 'D' || b[85] != 'X' || b[86] != '1' || b[87] != '0')
				return GetGamedataFile.TextureFromDdsBytes(b, name);

			int height = BitConverter.ToInt32(b, 12);
			int width = BitConverter.ToInt32(b, 16);
			int mips = Math.Max(1, BitConverter.ToInt32(b, 28));
			int dxgi = BitConverter.ToInt32(b, 128);
			TextureFormat fmt;
			switch (dxgi)
			{
				case 98: case 99: fmt = TextureFormat.BC7; break;
				case 71: case 72: fmt = TextureFormat.DXT1; break;
				case 77: case 78: fmt = TextureFormat.DXT5; break;
				case 80: fmt = TextureFormat.BC4; break;
				case 83: fmt = TextureFormat.BC5; break;
				case 95: fmt = TextureFormat.BC6H; break;
				case 28: case 29: fmt = TextureFormat.RGBA32; break;
				default: throw new NotSupportedException($"DXGI format {dxgi}");
			}
			const int header = 148;
			var data = new byte[b.Length - header];
			Buffer.BlockCopy(b, header, data, 0, data.Length);
			var t = new Texture2D(width, height, fmt, mips, linear);
			try { t.LoadRawTextureData(data); }
			catch (Exception)
			{
				// Fewer mips stored than declared, or trailing bytes: load the top level only.
				t = new Texture2D(width, height, fmt, 1, linear);
				int top = TopLevelSize(fmt, width, height);
				var first = new byte[top];
				Buffer.BlockCopy(data, 0, first, 0, Math.Min(top, data.Length));
				t.LoadRawTextureData(first);
			}
			t.Apply(false, false);
			t.anisoLevel = 4;
			t.filterMode = FilterMode.Trilinear;
			return t;
		}

		static int TopLevelSize(TextureFormat f, int w, int h)
		{
			int blocks = Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4);
			switch (f)
			{
				case TextureFormat.DXT1: case TextureFormat.BC4: return blocks * 8;
				case TextureFormat.RGBA32: return w * h * 4;
				default: return blocks * 16;
			}
		}

		/// A Unity texture from a map TGA. Unity row 0 is the bottom row,
		/// which is what SanTga's accessors count from.
		/// `northUp` puts the north edge in texture row 0, which is what the
		/// editor's terrain shader samples (v = -10 z / L); the game's own row 0 is
		/// the south edge.
		public static Texture2D TgaToTexture(SanTga tga, bool linear, bool mipmaps, bool northUp = false)
		{
			int w = tga.Width, h = tga.Height;
			var rgba = new byte[w * h * 4];
			for (int y = 0; y < h; y++)
			{
				int src = tga.Offset(0, northUp ? h - 1 - y : y);
				int dst = y * w * 4;
				for (int x = 0; x < w; x++, src += 4, dst += 4)
				{
					rgba[dst] = tga.Pixels[src + 2];
					rgba[dst + 1] = tga.Pixels[src + 1];
					rgba[dst + 2] = tga.Pixels[src];
					rgba[dst + 3] = tga.Pixels[src + 3];
				}
			}
			var t = new Texture2D(w, h, TextureFormat.RGBA32, mipmaps, linear);
			t.LoadRawTextureData(rgba);
			t.Apply(mipmaps);
			return t;
		}

		/// The reverse, for saving painted masks back into the map's TGA.
		public static void TextureToTga(Texture2D tex, SanTga tga, bool northUp = false)
		{
			if (tex.width != tga.Width || tex.height != tga.Height)
				throw new ArgumentException($"texture {tex.width}x{tex.height} does not match TGA {tga.Width}x{tga.Height}");
			var px = tex.GetPixels32();
			int w = tga.Width;
			for (int y = 0; y < tga.Height; y++)
			{
				int dst = tga.Offset(0, northUp ? tga.Height - 1 - y : y);
				int src = y * w;
				for (int x = 0; x < w; x++, src++, dst += 4)
				{
					tga.Pixels[dst] = px[src].b;
					tga.Pixels[dst + 1] = px[src].g;
					tga.Pixels[dst + 2] = px[src].r;
					tga.Pixels[dst + 3] = px[src].a;
				}
			}
		}
	}
}
