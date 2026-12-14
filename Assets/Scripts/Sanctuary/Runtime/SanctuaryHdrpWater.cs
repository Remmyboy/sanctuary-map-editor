// Draws the map's water as the game does in a match: the game's FFT water
// (WaterFFT, WaterTerrainValues, WaterPass, ported into GameRendering) with
// the game's own material, mesh, compute shader and SDF material from the
// installed game's bundles. Apply does what MapManager.UpdateSceneWater does.
//
// The editor's world is the game's at 1/10 scale, shifted by -length/10 in z.
// The water objects sit under a root at (0, 0, -length/10) scaled by 1/10, so
// everything placed in game metres (the water plane, its height) lands where
// the game puts it. The FFT simulation runs in game metres, unchanged. What
// the shader does in world units is rescaled on our copy of the material
// (ScaleMaterial): the world-position UV scale is multiplied by 10 so the wave
// textures, foam, ice and noise keep their real size, displacement heights
// and camera/depth distances are multiplied by 1/10.
//
// The game's water only draws through the WaterPass custom pass (a global
// Custom Pass Volume, Before Transparent, Water layer); this creates that
// volume too and keeps the Water layer out of the main camera's culling mask
// so HDRP's own transparent pass doesn't draw it a second time.
//
// Shore waves (the VisualEffect from waterShoreGeneratorBlueprint) aren't
// drawn: their particles live in world space with sizes, speeds and
// distances in metres inside the effect.
using EM.Map;
using Newtonsoft.Json.Linq;
using Sanctuary.MapFormat;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace Sanctuary
{
	public class SanctuaryHdrpWater : MonoBehaviour
	{
		const string MeshPath = "Shaders/WaterFFT/Models/WaterPlaneDense.fbx";
		const string MaterialPath = "Environment/Water/WaterFFT.mat";
		/// The game's "Water" layer; the editor's TagManager has it at 4 too.
		const int WaterLayer = 4;
		/// Heights edits refresh the SDF and depth at most this often (seconds).
		const float RefreshInterval = 0.5f;

		public static SanctuaryHdrpWater Current { get; private set; }

		GameObject waterObject;
		WaterFFT fft;
		WaterTerrainValues values;
		MeshFilter meshFilter;
		MeshRenderer meshRenderer;
		Material material;
		ComputeShader simulationShader;
		CustomPassVolume passVolume;
		Terrain terrain;
		Texture heightmap;
		bool hasWater;
		bool heightsDirty;
		int dirtyFrame;
		float lastRefresh = float.NegativeInfinity;
		static bool visible = true;

		// ---- API ----------------------------------------------------------

		/// MapManager.UpdateSceneWater: shows the map's water with its settings,
		/// or hides it when the map has none. Call after SanctuaryHdrpTerrain
		/// has attached (the shore SDF is made from its heightmap) and whenever
		/// a water setting changes.
		public static void Apply(SanMapFolder folder)
		{
			if (folder == null) return;
			if (Current == null)
			{
				var root = new GameObject("Water (game)");
				Current = root.AddComponent<SanctuaryHdrpWater>();
				if (!Current.Build())
				{
					Destroy(root);
					Current = null;
					return;
				}
			}
			Current.ApplyMap(folder.Map);
		}

		/// Heights changed: the shore SDF and the flipped heightmap are rebuilt
		/// a frame later (after SanctuaryHdrpTerrain uploads the heights), at
		/// most every RefreshInterval while editing goes on.
		public static void HeightsChanged()
		{
			if (Current == null) return;
			Current.heightsDirty = true;
			Current.dirtyFrame = Time.frameCount;
		}

		/// Shows or hides the water surface. The water globals (level, depth)
		/// stay set, so the terrain's underwater look doesn't change.
		public static void SetVisible(bool on)
		{
			visible = on;
			if (Current == null) return;
			if (Current.meshRenderer != null) Current.meshRenderer.enabled = on;
			// The FFT stops (and frees its textures) while hidden.
			if (Current.fft != null) Current.fft.enabled = on;
		}

		// ---- setup --------------------------------------------------------

		bool Build()
		{
			var gameMaterial = SanGamedata.LoadGameAsset<Material>(MaterialPath);
			if (gameMaterial == null)
			{
				Debug.LogError("The game's water material wasn't found (" + MaterialPath + "); the water can't be drawn.");
				return false;
			}
			var mesh = SanGamedata.LoadGameAsset<Mesh>(MeshPath);
			if (mesh == null)
			{
				Debug.LogError("The game's water mesh wasn't found (" + MeshPath + "); the water can't be drawn.");
				return false;
			}
			simulationShader = SanGamedata.LoadGameAsset<ComputeShader>(WaterFFT.SimulationShaderPath);
			if (simulationShader == null)
				Debug.LogError("Water waves are off: the game's bundles are missing " + WaterFFT.SimulationShaderPath + ".");

			material = new Material(gameMaterial) { name = "WaterFFT (map)" };
			ScaleMaterial(material, SanctuaryHdrpTerrain.WorldScale);

			// Water.prefab: the Water object, on the Water layer, inactive
			// until its fields are set (WaterTerrainValues.OnEnable uses them).
			waterObject = new GameObject("Water");
			waterObject.SetActive(false);
			waterObject.layer = WaterLayer;
			waterObject.transform.SetParent(transform, false);
			meshFilter = waterObject.AddComponent<MeshFilter>();
			meshFilter.sharedMesh = mesh;
			meshRenderer = waterObject.AddComponent<MeshRenderer>();
			meshRenderer.sharedMaterial = material;
			meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
			meshRenderer.receiveShadows = true;
			meshRenderer.allowOcclusionWhenDynamic = false;
			meshRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
			meshRenderer.renderingLayerMask = 4097;
			meshRenderer.enabled = visible;
			fft = waterObject.AddComponent<WaterFFT>(); // its defaults are Water.prefab's settings
			fft.enabled = visible;
			values = waterObject.AddComponent<WaterTerrainValues>();
			values.water = fft;
			values.worldScale = SanctuaryHdrpTerrain.WorldScale;

			// WaterPass.prefab: a global volume drawing the Water layer before
			// transparents. No shore waves are drawn, so the shore layer mask is
			// empty (the game's ShoreWave layer 7 has no name in the editor).
			var passObject = new GameObject("WaterPass");
			passObject.transform.SetParent(transform, false);
			passVolume = passObject.AddComponent<CustomPassVolume>();
			passVolume.isGlobal = true;
			passVolume.injectionPoint = CustomPassInjectionPoint.BeforeTransparent;
			passVolume.customPasses.Add(new WaterPass
			{
				name = "Custom Pass",
				layerMask = 1 << WaterLayer,
				shoreLayerMask = 0,
			});
			return true;
		}

		void ApplyMap(SanMapDocument m)
		{
			var json = m.Json;
			float s = SanctuaryHdrpTerrain.WorldScale;
			// Game origin -> editor: x * s, (z - length) * s.
			transform.SetPositionAndRotation(new Vector3(0, 0, -m.Length * s), Quaternion.identity);
			transform.localScale = Vector3.one * s;

			// MapManager.UpdateSceneWater
			hasWater = m.HasWater;
			if (!hasWater)
			{
				// WaterTerrainValues.OnDisable clears the water globals.
				waterObject.SetActive(false);
				Shader.SetGlobalVector(WaterTerrainValues._WaterLevel, Vector4.zero);
				return;
			}

			fft.SetSimulationShader(simulationShader);
			values.waterLevel = (float)m.WaterLevel;
			values.waterDepth = (float)m.WaterDepth;
			values.waterWindSpeed = F(json, "waterWindSpeed", 0.25f);
			values.waterWindDirection = F(json, "waterWindDirection", 160f);
			values.waterWindShoreWavesRemap = F(json, "waterWindShoreWavesRemap", 0.5f);
			values.waterShoreDepthOffset = F(json, "waterShoreDepthOffset", 8f);
			values.waterShoreDepthStrength = F(json, "waterShoreDepthStrength", 0.7f);
			values.waterShoreDistanceOffset = F(json, "waterShoreDistanceOffset", 0f);
			values.waterShoreDistanceStrength = F(json, "waterShoreDistanceStrength", 2f);
			values.waterWavesGeneratorPath = (string)json["waterShoreGeneratorBlueprint"];
			// The game's SDF has one texel per metre of the map's width.
			values.sdfResolution = Mathf.Max(1, m.Width);

			terrain = FindTerrain();
			heightmap = HeightmapOf(terrain);
			if (!waterObject.activeSelf)
			{
				WaterTerrainValues.SetActiveTerrain(terrain); // OnEnable does the rest
				waterObject.SetActive(true);
			}
			else
			{
				WaterTerrainValues.SetActiveTerrain(terrain); // re-runs OnEnable while active
			}
			heightsDirty = false;
			lastRefresh = Time.unscaledTime;
			KeepWaterOutOfMainCamera();
		}

		/// The terrain the game's DeformableTerrain draws (its heightmap feeds
		/// the water's depth and SDF).
		static Terrain FindTerrain()
		{
			if (SanctuaryHdrpTerrain.Current != null && SanctuaryHdrpTerrain.Current.TryGetComponent(out Terrain t))
				return t;
			return MapScene.Current != null ? MapScene.Current.Teren : null;
		}

		static Texture HeightmapOf(Terrain t) =>
			t != null && t.TryGetComponent(out DeformableTerrain d) ? d.heightmap : null;

		void LateUpdate()
		{
			if (!hasWater || !waterObject.activeSelf) return;
			KeepWaterOutOfMainCamera();

			// The terrain (or its DeformableTerrain) came after Apply: rebind.
			var t = FindTerrain();
			var hm = HeightmapOf(t);
			if (t != terrain || hm != heightmap)
			{
				terrain = t;
				heightmap = hm;
				WaterTerrainValues.SetActiveTerrain(t);
				heightsDirty = false;
				lastRefresh = Time.unscaledTime;
				return;
			}

			if (heightsDirty && Time.frameCount > dirtyFrame && Time.unscaledTime - lastRefresh >= RefreshInterval)
			{
				heightsDirty = false;
				lastRefresh = Time.unscaledTime;
				values.UpdateHeightMapTexture();
			}
		}

		/// The game's camera doesn't render the Water layer itself; WaterPass
		/// adds it to culling and draws it. Without this HDRP's transparent
		/// pass would draw the water again.
		static void KeepWaterOutOfMainCamera()
		{
			var cam = Camera.main;
			if (cam != null && (cam.cullingMask & (1 << WaterLayer)) != 0)
				cam.cullingMask &= ~(1 << WaterLayer);
		}

		void OnDestroy()
		{
			if (material != null) Destroy(material);
			if (Current == this) Current = null;
		}

		// ---- material scale ----------------------------------------------

		/// Rescales the water material's world-unit properties for a world at
		/// `s` units per metre. The shader takes its wave UV as world xz *
		/// _Scale and divides it by the FFT's cascade lengths (published in
		/// metres), so _Scale / s keeps every worldUV-based pattern at its game
		/// size; the rest is in metres (x s) or per metre (/ s).
		public static void ScaleMaterial(Material mat, float s)
		{
			float inv = 1f / s;
			// worldUV = positionWS.xz * _Scale: the FFT cascades, foam, ice, snow, SDF noise.
			MulFloat(mat, "_Scale", inv);
			// Sampled at positionWS.xz (worldUV / _Scale) * xy; zw is a UV scroll speed.
			MulVector(mat, "_NormalVariation1Tilling", new Vector4(inv, inv, 1, 1));
			// LodScale = cascade length (m) / camera distance * _LOD_scale.
			MulFloat(mat, "_LOD_scale", s);
			// Displacement (m) * _Distortion / _DistortionDepth: the wave offset in world units.
			MulVector(mat, "_Distortion", Vector4.one * s);
			MulVector(mat, "_DistortionDepth", Vector4.one * s);
			MulFloat(mat, "_ShoreWaveDisplacement", s);
			// Camera distances (m).
			MulVector(mat, "_Lod0Distances", new Vector4(s, s, 1, 1));
			MulVector(mat, "_Load1Distances", new Vector4(s, s, 1, 1));
			MulVector(mat, "_TesselationDistances", new Vector4(s, s, 1, 1));
			MulVector(mat, "_NearFarRemap", new Vector4(s, s, 1, 1));
			MulFloat(mat, "_WaterSpecularOcclusionDistance", s);
			MulFloat(mat, "_RefractionFarDistance", s);
			MulFloat(mat, "_ShoreWaveDirectDistance", s);
			// Scene depth behind the water minus the water's depth (m).
			MulVector(mat, "_SoftFadeRange", new Vector4(s, s, 1, 1));
			MulFloat(mat, "_EdgeOffset", inv);
			MulFloat(mat, "_RefractionDepthOffset", inv);
			// HDRP tessellation (m).
			MulFloat(mat, "_TessellationFactorMinDistance", s);
			MulFloat(mat, "_TessellationFactorMaxDistance", s);
			MulFloat(mat, "_TessellationMaxDisplacement", s);
			MulFloat(mat, "_RefractionDistance", s);
		}

		static void MulFloat(Material mat, string name, float f)
		{
			if (mat.HasProperty(name)) mat.SetFloat(name, mat.GetFloat(name) * f);
		}

		static void MulVector(Material mat, string name, Vector4 f)
		{
			if (mat.HasProperty(name)) mat.SetVector(name, Vector4.Scale(mat.GetVector(name), f));
		}

		static float F(JObject j, string k, float d) =>
			j?[k] != null && j[k].Type != JTokenType.Null ? j[k].Value<float>() : d;
	}
}
