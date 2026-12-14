// Draws the terrain as the game does in a match: the game's own
// RTS_TerrainLit material (from the installed game's bundles) on its
// DeformableTerrain, through a BatchRendererGroup (TerrainBatchRenderer).
// The material is set up as MapManager.ApplySanMap does it.
//
// The editor keeps its Unity Terrain for heights, painting, undo and
// raycasts; that terrain no longer draws (DeformableTerrain turns its
// heightmap off). Height edits reach the drawn terrain through
// HeightsChanged, which the MapScene height functions call.
//
// The editor's world is the game's at 1/10 scale (FA heritage), shifted by
// -Size/10 in z. The shader takes layer UVs from world position, so every
// tiling is multiplied by 10 (WorldScale) and every distance divided by it.
//
// The game's shader takes the masks' UV as world xz / _TerrainSize.xz, for
// a terrain at the origin (UV 0..1; layers fade out past the edges). Here
// the terrain spans z = -length..0, so _TerrainSize.z is set to -length:
// UV y then runs 0..1 from the north edge to the south, which puts the
// textures it reads with that UV (masks, tint, geometry tint) north in
// row 0, the editor's own layout. Copies of the masks and tint are what the
// material samples, refreshed every frame so painting shows at once.
using System;
using EM.Map;
using Newtonsoft.Json.Linq;
using Sanctuary.MapFormat;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sanctuary
{
	public class SanctuaryHdrpTerrain : MonoBehaviour
	{
		/// Editor units per game metre.
		public const float WorldScale = 0.1f;
		const string MaterialPath = "Environment/Common/RTS_TerrainLit.mat";
		const int ChunkSize = 64;

		public static SanctuaryHdrpTerrain Current { get; private set; }
		public static Material Material { get; private set; }

		Terrain terrain;
		DeformableTerrain deformable;
		TerrainBatchRenderer batches;
		NativeArray<float> heights;
		RectInt dirty;
		bool hasDirty;
		int frames;
		RenderTexture mask14, mask58, tint;
		Texture2D geometry;
		static Material flipMaterial;

		/// Called once the Unity Terrain exists with its heights (MapScene.LoadHeights).
		public static void Attach(Terrain t)
		{
			if (Current != null) Destroy(Current);
			var game = SanGamedata.LoadGameAsset<Material>(MaterialPath);
			if (game == null)
			{
				Debug.LogError("The game's terrain material wasn't found (" + MaterialPath + "); the terrain can't be drawn.");
				return;
			}
			Material = new Material(game) { name = "RTS_TerrainLit (map)" };
			t.materialTemplate = Material;
			t.shadowCastingMode = ShadowCastingMode.TwoSided; // as MapManager.prefab's Terrain
			Current = t.gameObject.AddComponent<SanctuaryHdrpTerrain>();
			Current.Init(t);
			// The old terrain material stores _HideTerrainType as 0 (shown); the
			// terrain-type tool turns it on and off itself. Start hidden.
			MapScene.Current?.TerrainMaterial?.SetInteger("_HideTerrainType", 1);
		}

		void Init(Terrain t)
		{
			terrain = t;
			var data = t.terrainData;
			int res = data.heightmapResolution;
			heights = new NativeArray<float>(res * res, Allocator.Persistent);
			CopyHeights(new RectInt(0, 0, res, res));
			deformable = gameObject.AddComponent<DeformableTerrain>();
			deformable.Initialize(t, heights, 0f);
			batches = gameObject.AddComponent<TerrainBatchRenderer>();
			batches.Init(deformable, Camera.main);
			SetGlobals();
		}

		/// Heights changed in [x, x+w) x [y, y+h) of the heightmap (columns, rows).
		public static void HeightsChanged(int x, int y, int w, int h)
		{
			if (Current == null) return;
			SanctuaryHdrpWater.HeightsChanged();
			var r = new RectInt(x, y, w, h);
			if (!Current.hasDirty) { Current.dirty = r; Current.hasDirty = true; }
			else
			{
				int x0 = Mathf.Min(Current.dirty.xMin, r.xMin), y0 = Mathf.Min(Current.dirty.yMin, r.yMin);
				int x1 = Mathf.Max(Current.dirty.xMax, r.xMax), y1 = Mathf.Max(Current.dirty.yMax, r.yMax);
				Current.dirty = new RectInt(x0, y0, x1 - x0, y1 - y0);
			}
		}

		public static void AllHeightsChanged()
		{
			if (Current == null) return;
			int res = Current.terrain.terrainData.heightmapResolution;
			HeightsChanged(0, 0, res, res);
		}

		void CopyHeights(RectInt r)
		{
			var src = MapScene.Heights;
			float scale = terrain.terrainData.size.y;
			int res = terrain.terrainData.heightmapResolution;
			for (int z = Mathf.Max(0, r.yMin); z < Mathf.Min(res, r.yMax); z++)
				for (int x = Mathf.Max(0, r.xMin); x < Mathf.Min(res, r.xMax); x++)
					heights[z * res + x] = src[z, x] * scale;
		}

		void LateUpdate()
		{
			if (hasDirty)
			{
				hasDirty = false;
				int res = terrain.terrainData.heightmapResolution;
				var r = dirty;
				CopyHeights(r);
				int per = (res + ChunkSize - 1) / ChunkSize;
				var chunks = new NativeList<int>(64, Allocator.Temp);
				for (int cz = Mathf.Max(0, r.yMin) / ChunkSize; cz <= Mathf.Min(res - 1, r.yMax) / ChunkSize; cz++)
					for (int cx = Mathf.Max(0, r.xMin) / ChunkSize; cx <= Mathf.Min(res - 1, r.xMax) / ChunkSize; cx++)
						chunks.Add(cz * per + cx);
				deformable.ApplyHeightChanges(heights, chunks, ChunkSize);
				chunks.Dispose();
			}
			if (batches.cam != Camera.main && Camera.main != null) batches.cam = Camera.main;
			RefreshPaintedTextures();
			SetGlobals();
			if (++frames == 30 && Array.IndexOf(Environment.GetCommandLineArgs(), "-hdrpdebug") >= 0 && batches.cam != null)
			{
				SanctuaryHdrpLighting.LogState(batches.cam);
				LogMaps();
			}
			if (batches.cam != null)
			{
				float size = GroundFootprint(batches.cam, out float reach);
				SanctuaryHdrpLighting.UpdateShadowDistance(size, reach);
			}
		}

		/// MapShadows sizes the shadow distance from the camera's view of the
		/// ground: the largest extent of the frustum corners on the terrain plane.
		float GroundFootprint(Camera cam, out float reach)
		{
			reach = 0;
			float ground = terrain.GetPosition().y;
			var plane = new Plane(Vector3.up, new Vector3(0, ground, 0));
			Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
			foreach (var v in new[] { new Vector3(0, 0), new Vector3(1, 0), new Vector3(0, 1), new Vector3(1, 1) })
			{
				var ray = cam.ViewportPointToRay(v);
				float d = plane.Raycast(ray, out float t) ? Mathf.Min(t, cam.farClipPlane) : cam.farClipPlane;
				var p = ray.GetPoint(d);
				reach = Mathf.Max(reach, d);
				min = Vector3.Min(min, p);
				max = Vector3.Max(max, p);
			}
			return Mathf.Max(max.x - min.x, max.z - min.z);
		}

		/// -hdrpdebug: averages of the generated normal map and height samples.
		public void LogMaps()
		{
			var nm = deformable.normalmap;
			var tmp = RenderTexture.GetTemporary(nm.width, nm.height, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
			Graphics.Blit(nm, tmp);
			var prev = RenderTexture.active;
			RenderTexture.active = tmp;
			var t = new Texture2D(nm.width, nm.height, TextureFormat.RGBAFloat, false, true);
			t.ReadPixels(new Rect(0, 0, nm.width, nm.height), 0, 0);
			RenderTexture.active = prev;
			RenderTexture.ReleaseTemporary(tmp);
			var px = t.GetPixels();
			Vector3 sum = Vector3.zero;
			foreach (var c in px) sum += new Vector3(c.r * 2 - 1, c.g * 2 - 1, c.b * 2 - 1);
			sum /= px.Length;
			int res = nm.width;
			Color mid = px[(res / 2) * res + res / 2], q = px[(res / 4) * res + res / 4];
			Debug.Log($"HDRP normalmap {nm.graphicsFormat} {res}: mean decoded {sum} mid {mid} quarter {q}; heights mid {heights[(res / 2) * res + res / 2]} quarter {heights[(res / 4) * res + res / 4]} scale {deformable.heightmapScale}");
			Destroy(t);
		}

		void SetGlobals()
		{
			// MapManager.UpdateGlobalShaderValues
			Shader.SetGlobalVector("_TerrainPosition", terrain.GetPosition());
			var size = terrain.terrainData.size;
			Shader.SetGlobalVector("_TerrainSize", new Vector3(size.x, size.y, -size.z)); // see the header
			Shader.SetGlobalTexture("_TerrainHeightmap", deformable.heightmap);
			Shader.SetGlobalFloat("_TerrainHeightmapR8G8", deformable.heightmap.format == RenderTextureFormat.R16 ? 0f : 1f);
		}

		// ---- material (MapManager.ApplySanMap) ---------------------------

		/// Sets every layer, mask and tint input from the map. Call after the
		/// map's layers are loaded and whenever a layer's settings change.
		public static void ApplyMap(SanMapFolder folder)
		{
			if (Current == null || Material == null || folder == null) return;
			var m = folder.Map;
			var mat = Material;
			float ht = (float)((double?)m.Json["heightTransition"] ?? 0.5);
			mat.SetFloat("_HeightTransition", Mathf.Max(ht * ht, 0.0001f));
			mat.SetFloat("_FadeDistance", (float)((double?)m.Json["fadeDistance"] ?? 128) * WorldScale);
			mat.SetFloat("_FadeStartDistance", (float)((double?)m.Json["fadeStartDistance"] ?? 1) * WorldScale);
			var layers = m.StratumLayers;
			for (int i = 0; i < SanMapDocument.StratumCount; i++)
				ApplyLayer(m, i, layers != null && i < layers.Count ? layers[i] as JObject : null);
			// MapManager.UpdateSceneWater, WaterTerrainValues, UpdateSceneWind
			Shader.SetGlobalVector("_WaterLevel", m.HasWater ? new Vector4((float)m.WaterLevel * WorldScale, (float)m.WaterDepth * WorldScale, 0, 1) : Vector4.zero);
			if (mat.HasProperty("_WaterDepthMask")) Shader.SetGlobalTexture("_GlobalWaterDepthMask", mat.GetTexture("_WaterDepthMask"));
			Shader.SetGlobalFloat("_InfiniteTerrain", 0f);
			var windRot = Quaternion.Euler(0, (float)((double?)m.Json["windDirection"] ?? 0), 0);
			var wv = windRot * Vector3.forward;
			Shader.SetGlobalVector("_Wind", new Vector4(wv.x, wv.y, wv.z, Mathf.Lerp(0, 4, (float)((double?)m.Json["windSpeed"] ?? 0))));
			var wm = Matrix4x4.TRS(Vector3.zero, windRot, Vector3.one);
			Shader.SetGlobalMatrix("_WindMatrix", wm);
			Shader.SetGlobalMatrix("_WindMatrix_Invert", wm.inverse);
			Current.LoadGeometry(folder);
			Current.RefreshPaintedTextures();
			SanctuaryHdrpWater.Apply(folder);
		}

		/// Re-applies layer `i` after an edit (texture pick, tint, scale,
		/// undo). The Textures page's scale lives on the editor's layer until
		/// saved (SanctuaryMapSaver.WriteLayerTiling), so it is applied here
		/// the way the save will write it: near tiling = scale, far tiling
		/// keeping its ratio.
		public static void RefreshLayer(int i)
		{
			var m = SanctuaryMapLoader.Folder?.Map;
			var layers = m?.StratumLayers;
			if (m == null || i < 0 || i >= SanMapDocument.StratumCount) return;
			var tex = MapScene.Current?.Textures;
			float? scale = tex != null && i < tex.Length ? tex[i].AlbedoScale : (float?)null;
			ApplyLayer(m, i, layers != null && i < layers.Count ? layers[i] as JObject : null, scale);
		}

		public static void ApplyLayer(SanMapDocument m, int i, JObject L, float? editorScale = null)
		{
			var mat = Material;
			if (mat == null) return;
			Texture albedo = LoadLayerTexture(m.GetStratumTexture(i, "albedo"), false);
			Texture normal = LoadLayerTexture(m.GetStratumTexture(i, "normal"), true);
			Texture mask = LoadLayerTexture(m.GetStratumTexture(i, "mask"), true);
			mat.SetTexture("_LayerAlbedo" + i, albedo);
			mat.SetTexture("_LayerNormal" + i, normal);
			mat.SetTexture("_LayerMask" + i, mask);
			float s = 1f / WorldScale;
			Vector2 near = V2(L?["tileSize"], 1), far = V2(L?["tileSizeFar"], 1);
			if (editorScale is float es && es > 0 && L?["tileSize"] != null && Mathf.Abs(es - near.x) > 1e-4f)
			{
				float ratio = near.x > 0 ? es / near.x : 1f;
				near = new Vector2(es, es);
				far *= ratio;
			}
			mat.SetVector("_LayerTilling" + i, new Vector4(s / near.x, s / near.y, s / Pos(F(L, "tileSizeTriplanar", 1)), 0));
			mat.SetVector("_LayerTillingFar" + i, new Vector4(s / far.x, s / far.y, s / Pos(F(L, "tileSizeFarTriplanar", 1)), 0));
			mat.SetVector("_LayerNormalScale" + i, new Vector4(F(L, "normalScale", 1), F(L, "normalScaleFar", 1), F(L, "normalFarNearBlend", 0.5f), 1));
			mat.SetVector("_LayerDiffuseRemapScale" + i, (Vector4)Col(L?["diffuseRemap"], Color.gray));
			mat.SetVector("_LayerDiffuseFarRemapScale" + i, (Vector4)Col(L?["farColorRemap"], new Color(1, 1, 1, 0)).linear);
			mat.SetVector("_LayerMaskMapRemapOffset" + i, V4(L?["maskRemapMin"], Vector4.zero));
			mat.SetVector("_LayerMaskMapRemapScale" + i, V4(L?["maskRemapMax"], Vector4.one));
			mat.SetVector("_LayerMaskExist" + i, new Vector4(mask != null ? 1 : 0, F(L, "heightFarNearBlend", 0.5f), 0, 0));
		}

		/// A layer texture as the game uses it: the bundle's own GPU texture,
		/// or one decoded from the packs.
		static Texture LoadLayerTexture(string path, bool linear)
		{
			if (string.IsNullOrEmpty(path)) return null;
			if (SanGamedata.IsBundleAsset(path)) return SanGamedata.LoadGameAsset<Texture2D>(path);
			return SanGamedata.LoadTexture(path, linear);
		}

		void LoadGeometry(SanMapFolder folder)
		{
			if (geometry != null) Destroy(geometry);
			geometry = null;
			try
			{
				var tga = folder.GetTexture("tint_geometry");
				if (tga != null) geometry = WithMips(SanGamedata.TgaToTexture(tga, true, false, northUp: true));
			}
			catch (Exception e) { Debug.LogWarning("tint_geometry: " + e.Message); }
			// Never leave it unset: the material's default is white, which
			// reads as a normal leaning 55 degrees and darkens the whole map.
			Material.SetTexture("_TerrainNormalTintTexture", geometry != null ? (Texture)geometry : FlatNormal);
		}

		static Texture2D flatNormal;
		static Texture2D FlatNormal
		{
			get
			{
				if (flatNormal == null)
				{
					flatNormal = new Texture2D(4, 4, TextureFormat.RGBA32, false, true) { name = "FlatNormal" };
					var px = new Color32[16];
					for (int i = 0; i < px.Length; i++) px[i] = new Color32(128, 128, 255, 255);
					flatNormal.SetPixels32(px);
					flatNormal.Apply(false, true);
				}
				return flatNormal;
			}
		}

		/// A mipmapped linear copy (TgaToTexture fills level 0 only).
		static Texture2D WithMips(Texture2D src)
		{
			var t = new Texture2D(src.width, src.height, TextureFormat.RGBA32, true, true) { name = src.name };
			t.SetPixels32(src.GetPixels32());
			t.Apply(true, true);
			Destroy(src);
			return GameTexture(t);
		}

		/// SanMap.LoadMapTexture's sampling: Mirror wrap, bilinear, aniso 9.
		static Texture2D GameTexture(Texture2D t)
		{
			t.wrapMode = TextureWrapMode.Mirror;
			t.filterMode = FilterMode.Bilinear;
			t.anisoLevel = 9;
			return t;
		}

		void RefreshPaintedTextures()
		{
			var map = MapScene.Current?.map;
			if (map == null || Material == null) return;
			// the editor's "hide stratum" toggles (old terrain material's _HideStratum0-7)
			var old = MapScene.Current.TerrainMaterial;
			Vector4 Keep(int first)
			{
				var k = Vector4.one;
				if (old != null)
					for (int c = 0; c < 4; c++)
						if (old.HasProperty("_HideStratum" + (first + c)) && old.GetInteger("_HideStratum" + (first + c)) != 0) k[c] = 0;
				return k;
			}
			Flip(map.TexturemapTex, ref mask14, "_Alphamap0", Keep(0));
			Flip(map.TexturemapTex2, ref mask58, "_Alphamap1", Keep(4));
			Flip(SanctuaryTerrainLook.Tint, ref tint, "_TerrainTintTexture", Vector4.one);
		}

		static ComputeShader maskFlip;

		/// Copies `src` (north in row 0) into `dst` with south in row 0, as
		/// the game's textures are, and binds it.
		void Flip(Texture src, ref RenderTexture dst, string property, Vector4 keep)
		{
			if (src == null) { Material.SetTexture(property, null); return; }
			if (dst == null || dst.width != src.width || dst.height != src.height)
			{
				if (dst != null) dst.Release();
				dst = new RenderTexture(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
				{
					useMipMap = true,
					autoGenerateMips = false,
					wrapMode = TextureWrapMode.Mirror,
					filterMode = FilterMode.Bilinear,
					anisoLevel = 9,
					name = property,
					enableRandomWrite = true,
				};
				dst.Create();
			}
			if (keep == Vector4.one)
				Graphics.Blit(src, dst);
			else
			{
				if (maskFlip == null) maskFlip = Resources.Load<ComputeShader>("Shaders/Terrain/MaskFlip");
				maskFlip.SetTexture(0, "_Src", src);
				maskFlip.SetTexture(0, "_Dst", dst);
				maskFlip.SetVector("_Keep", keep);
				maskFlip.SetInts("_Size", src.width, src.height);
				maskFlip.Dispatch(0, (src.width + 7) / 8, (src.height + 7) / 8, 1);
			}
			dst.GenerateMips();
			Material.SetTexture(property, dst);
		}

		void OnDestroy()
		{
			if (heights.IsCreated) heights.Dispose();
			foreach (var rt in new[] { mask14, mask58, tint }) if (rt != null) rt.Release();
			if (geometry != null) Destroy(geometry);
			if (Current == this) Current = null;
		}

		// ---- JSON helpers -----------------------------------------------

		static float F(JToken t, string k, float d) => t?[k] != null && t[k].Type != JTokenType.Null ? t[k].Value<float>() : d;
		static float Pos(float v) => Mathf.Max(0.001f, v);
		static Vector2 V2(JToken t, float d) => new Vector2(Pos(F(t, "x", d)), Pos(F(t, "y", d)));
		static Vector4 V4(JToken t, Vector4 d) => t == null ? d : new Vector4(F(t, "x", d.x), F(t, "y", d.y), F(t, "z", d.z), F(t, "w", d.w));
		static Color Col(JToken t, Color d) => t == null ? d : new Color(F(t, "r", d.r), F(t, "g", d.g), F(t, "b", d.b), F(t, "a", d.a));
	}
}
