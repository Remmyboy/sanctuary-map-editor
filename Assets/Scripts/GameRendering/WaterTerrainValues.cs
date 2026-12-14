// Ported from the game (Assets/Scripts/EM/Map/Water/WaterTerrainValues.cs).
// Sanctuary changes (each marked "Sanctuary:" below):
// - The fields stay in game metres, as in the map file. The editor's world is
//   the game's at 1/10 scale (worldScale = 0.1): the water object sits under a
//   parent scaled by worldScale, and the _WaterLevel global is scaled here.
// - The editor's terrain spans z -length..0, not 0..length. The water shader
//   takes its terrain UV as worldPos.xz / _TerrainSize.xz (no position), so the
//   water's property block overrides _TerrainSize.z with -length and binds
//   vertically flipped copies of the heightmap and the SDF.
// - The SDF is sized from the map's width in game metres (sdfResolution), not
//   terrainData.size.x, and uses MapManager.GenerateWaterSDF's 32 steps, which
//   is the SDF the game ends up with after loading a map.
// - The shore-wave VFX (GenerateShoreWaves, ShoreWavesTask and the
//   VisualEffect prefab) is not ported: its particle system is in world space
//   with sizes, speeds and distances in metres.
// - MainCamera, MapManager, Log and AssetBundleLoader are replaced by fields
//   and GameAssets.Load.
using System;
using UnityEngine;

namespace EM.Map
{
    [ExecuteAlways]
    public class WaterTerrainValues : MonoBehaviour
    {
        public static readonly int _TerrainSize = Shader.PropertyToID("_TerrainSize");
        public static readonly int _TerrainPosition = Shader.PropertyToID("_TerrainPosition");
        public static readonly int _TerrainHeightmap = Shader.PropertyToID("_TerrainHeightmap");
        public static readonly int _TerrainHeightmapR8G8 = Shader.PropertyToID("_TerrainHeightmapR8G8");

        public static readonly int _WaterDepthMask = Shader.PropertyToID("_WaterDepthMask");
        public static readonly int _GlobalWaterDepthMask = Shader.PropertyToID("_GlobalWaterDepthMask");
        public static readonly int _ShoreWavesBuffor = Shader.PropertyToID("_ShoreWavesBuffor");
        public static readonly int _WaterLevel = Shader.PropertyToID("_WaterLevel");
        public static readonly int _WaterFreezing = Shader.PropertyToID("_WaterFreezing");
        public static readonly int _WindDirection = Shader.PropertyToID("_WindDirection");
        public static readonly int _WindRemap = Shader.PropertyToID("_WindRemap");
        public static readonly int _FoamEdgeOffset = Shader.PropertyToID("_FoamEdgeOffset");
        public static readonly int _FoamEdgePower = Shader.PropertyToID("_FoamEdgePower");
        public static readonly int _FoamSDFOffset = Shader.PropertyToID("_FoamSDFOffset");
        public static readonly int _FoamSDFPower = Shader.PropertyToID("_FoamSDFPower");
        public static readonly int BaseColor = Shader.PropertyToID("BaseColor");

        public const string ShoreWavesEffectPath = "Environment/Water/ShoreWaves/ShoreWaves.prefab";
        // Sanctuary: was MapManager.WaterSDFMaterialPath.
        public const string WaterSDFMaterialPath = "Shaders/WaterFFT/SDF/WaterSDF.mat";

        static WaterTerrainValues instance;
        static Terrain terrain;
        public WaterFFT water;
        [NonSerialized] public string waterWavesGeneratorPath = null;

        [Range(0f, 1f)]
        public float freezing = 0f;

        public float waterLevel;
        public float waterDepth = 8f;
        public float waterWindSpeed = 0.25f;
        public float waterWindDirection = 160f;
        public float waterShoreDepthOffset = 8f;
        public float waterShoreDepthStrength = 0.7f;
        public float waterShoreDistanceOffset = 0;
        public float waterShoreDistanceStrength = 2;

        [Header("Removed")][Range(-1f, 0.9f)]
        public float waterWindShoreWavesRemap = -0.5f;

        // Sanctuary: world units per game metre (the editor's world is 1/10 scale).
        [NonSerialized] public float worldScale = 1f;
        // Sanctuary: the SDF's resolution, in texels = game metres (the map's width).
        // Zero falls back to the game's terrainData.size.x.
        [NonSerialized] public int sdfResolution;

        RenderTexture waterSDFA;
        RenderTexture waterSDFB;
        MaterialPropertyBlock foamProperties;
        // Sanctuary: flipped copies for a terrain that spans -z (see the header).
        RenderTexture flippedHeightmap;
        RenderTexture flippedSDF;
        bool terrainSpansNegativeZ;
        Vector3 terrainSize;

        static readonly int SHADER_WaterSDF = Shader.PropertyToID("_WaterSDF");
        static readonly int SHADER_CostValue = Shader.PropertyToID("_CostValue");

        void OnEnable()
        {
            if (gameObject.layer != 4)
                Debug.LogError("Incorrect water rendering layer! Water GameObject need to be on (4) Water layer to render correctly!");

            instance = this;
            UpdateSceneWater();
            UpdateHeightMapTexture();
            // Sanctuary: no GenerateShoreWaves (the shore-wave VFX isn't ported).
        }

        private void OnDisable()
        {
            // Sanctuary: MainCamera.SetWaterLevel(0f) removed (no game camera).
            Shader.SetGlobalFloat(_WaterFreezing, 0f);
            Shader.SetGlobalVector(_WaterLevel, new Vector4(0f, 0f, 0f, 0f));
            Shader.SetGlobalTexture(_GlobalWaterDepthMask, Texture2D.whiteTexture);
            StopAllCoroutines();
        }

        private void OnDestroy()
        {
            // Sanctuary: release the render textures (the game keeps them for the session).
            ReleaseTexture(ref waterSDFA);
            ReleaseTexture(ref waterSDFB);
            ReleaseTexture(ref flippedHeightmap);
            ReleaseTexture(ref flippedSDF);
            if (instance == this)
                instance = null;
        }

        public static void SetActiveTerrain(Terrain newActiveTerrain)
        {
            terrain = newActiveTerrain;
            if(instance != null && instance.gameObject.activeInHierarchy)
            {
                instance.OnEnable();
            }
        }

        public void UpdateHeightMapTexture()
        {
            // Sanctuary: no MainCamera.ActiveTerrain fallback; the editor sets the terrain.
            Terrain currentTerrain = terrain;

            if (currentTerrain == null)
                return;

            Vector3 terrainPosition = currentTerrain.GetPosition();
            Shader.SetGlobalVector(_TerrainPosition, terrainPosition);
            // Sanctuary: -length in z for a terrain that spans -z, as SanctuaryHdrpTerrain sets it.
            Vector3 globalSize = currentTerrain.terrainData.size;
            if (Mathf.Abs(terrainPosition.z + globalSize.z) <= 0.001f * globalSize.z)
                globalSize.z = -globalSize.z;
            Shader.SetGlobalVector(_TerrainSize, globalSize);
            var heightmap = currentTerrain.TryGetComponent(out DeformableTerrain deformableTerrain) ? deformableTerrain.heightmap : currentTerrain.terrainData.heightmapTexture;
            Shader.SetGlobalTexture(_TerrainHeightmap, heightmap);
            Shader.SetGlobalFloat(_TerrainHeightmapR8G8, heightmap == null || heightmap.format == RenderTextureFormat.R16 ? 0f : 1f);

            if (deformableTerrain != null && deformableTerrain.material != null && deformableTerrain.material.HasProperty(_WaterDepthMask) && deformableTerrain.material.GetTexture(_WaterDepthMask) != null)
            {
                Shader.SetGlobalTexture(_GlobalWaterDepthMask, deformableTerrain.material.GetTexture(_WaterDepthMask));
            }
            else if (currentTerrain != null && currentTerrain.materialTemplate != null && currentTerrain.materialTemplate.HasProperty(_WaterDepthMask) && currentTerrain.materialTemplate.GetTexture(_WaterDepthMask) != null)
            {
                Shader.SetGlobalTexture(_GlobalWaterDepthMask, currentTerrain.materialTemplate.GetTexture(_WaterDepthMask));
            }
            else
            {
                Shader.SetGlobalTexture(_GlobalWaterDepthMask, Texture2D.whiteTexture);
            }

            RenderTexture sdf = GenerateWaterSDF(currentTerrain);

            // Sanctuary: map the water's terrain UV onto a terrain at (0, y, -length).
            terrainSize = currentTerrain.terrainData.size;
            terrainSpansNegativeZ = Mathf.Abs(terrainPosition.z + terrainSize.z) <= 0.001f * terrainSize.z;
            if (Mathf.Abs(terrainPosition.x) > 0.001f || (!terrainSpansNegativeZ && Mathf.Abs(terrainPosition.z) > 0.001f))
                Debug.LogWarning("Water: the terrain is at " + terrainPosition + "; the water shader expects x = 0 and z = 0 or -length. Shore foam and depth will be misplaced.");
            if (terrainSpansNegativeZ)
            {
                if (heightmap != null)
                    FlipCopy(heightmap, ref flippedHeightmap, "Water / Flipped heightmap");
                if (sdf != null)
                    FlipCopy(sdf, ref flippedSDF, "Water / Flipped SDF");
            }
            ApplyPropertyBlock();
        }
        public void UpdateSceneWater()
        {
            // Sanctuary: MainCamera.SetWaterLevel(waterLevel) removed.

            // Sanctuary: heights in world units.
            Shader.SetGlobalVector(_WaterLevel, new Vector4(waterLevel * worldScale, waterDepth * worldScale, 0f, 1));
            Shader.SetGlobalFloat(_WaterFreezing, freezing);
            SetWaterProperties();
        }

        /// <summary>
        /// Range 0 to 1f.
        /// </summary>
        public void SetFreezing(float freezing = 0)
        {
            this.freezing = Mathf.Clamp(freezing, 0, 1f);
            Shader.SetGlobalFloat(_WaterFreezing, this.freezing);

            SetWaterProperties();
        }

        private void SetWaterProperties()
        {
            WaterFFT.GlobalTimeSpeedMultiplier = Mathf.Lerp(1f, 0f, freezing * 2f);
            // Game metres: the parent transform carries worldScale.
            water.transform.localPosition = Vector3.up * waterLevel;
            water.SetWindStrength(waterWindSpeed, 180 - waterWindDirection);
            ApplyPropertyBlock();
            // Sanctuary: the shore-wave VisualEffect isn't loaded (see the header).
        }

        // Sanctuary: the game sets the four foam values here; the terrain UV
        // overrides are added for the editor's terrain placement.
        void ApplyPropertyBlock()
        {
            foamProperties ??= new MaterialPropertyBlock();
            foamProperties.Clear();
            // Dimensionless (water-depth ratio and SDF texels): not scaled.
            foamProperties.SetFloat(_FoamEdgeOffset, waterShoreDepthOffset);
            foamProperties.SetFloat(_FoamEdgePower, waterShoreDepthStrength);
            foamProperties.SetFloat(_FoamSDFOffset, waterShoreDistanceOffset);
            foamProperties.SetFloat(_FoamSDFPower, waterShoreDistanceStrength);
            if (terrainSpansNegativeZ)
            {
                // uv.y = z / -length = 1 - the game's uv.y, so the textures are flipped.
                foamProperties.SetVector(_TerrainSize, new Vector4(terrainSize.x, terrainSize.y, -terrainSize.z, 0f));
                if (flippedHeightmap != null)
                    foamProperties.SetTexture(_TerrainHeightmap, flippedHeightmap);
                if (flippedSDF != null)
                    foamProperties.SetTexture(SHADER_WaterSDF, flippedSDF);
            }
            GetComponent<MeshRenderer>().SetPropertyBlock(foamProperties);
        }

        // Sanctuary: returns the SDF it publishes (null if it couldn't make one).
        RenderTexture GenerateWaterSDF(Terrain terrain)
        {
            Material materialInstance = GameAssets.Load<Material>(WaterSDFMaterialPath);
            if (materialInstance == null)
            {
                Debug.LogError("The water SDF isn't generated: " + WaterSDFMaterialPath + " isn't in the game's bundles. Shore foam will be missing.");
                return null;
            }

#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
            RenderTextureFormat format = RenderTextureFormat.RGFloat;
#else
            RenderTextureFormat format = RenderTextureFormat.R16;
#endif

            if (!SystemInfo.SupportsRenderTextureFormat(format))
            {
                format = RenderTextureFormat.ARGB32;
            }

            // Sanctuary: one texel per game metre, as in the game (its terrain is 1:1).
            int mapFileWidth = sdfResolution > 0 ? sdfResolution : (int)terrain.terrainData.size.x;
            int resoulution = mapFileWidth;

            // Sanctuary: a new size (another map) needs new textures.
            if (waterSDFA != null && waterSDFA.width != resoulution)
                ReleaseTexture(ref waterSDFA);
            if (waterSDFB != null && waterSDFB.width != resoulution)
                ReleaseTexture(ref waterSDFB);

            RenderTextureDescriptor descriptor = new RenderTextureDescriptor()
            {
                autoGenerateMips = false,
                useMipMap = false,
                volumeDepth = 1,
                depthStencilFormat = UnityEngine.Experimental.Rendering.GraphicsFormat.None,
                stencilFormat = UnityEngine.Experimental.Rendering.GraphicsFormat.None,
                msaaSamples = 1,
                dimension = UnityEngine.Rendering.TextureDimension.Tex2D,
                width = resoulution,
                height = resoulution,
                colorFormat = format,
                sRGB = false
            };

            if (waterSDFA == null)
            {
                waterSDFA = new RenderTexture(descriptor);
                waterSDFA.filterMode = FilterMode.Point;
            }
            if (waterSDFB == null)
            {
                waterSDFB = new RenderTexture(descriptor);
                waterSDFB.filterMode = FilterMode.Point;
            }

            Graphics.Blit(waterSDFA, waterSDFB, materialInstance, 0);

            int steps = Mathf.RoundToInt(Mathf.Log(mapFileWidth, 2));
            // Sanctuary: 32 as MapManager.GenerateWaterSDF, whose SDF replaces this one in the game.
            steps = 32;
            bool targetA = false;

            for (int i = 0; i < steps; i++)
            {
                materialInstance.SetFloat(SHADER_CostValue, (1 + i * 2));
                targetA = !targetA;

                if (targetA)
                    Graphics.Blit(waterSDFB, waterSDFA, materialInstance, 1);
                else
                    Graphics.Blit(waterSDFA, waterSDFB, materialInstance, 1);
            }

            if (targetA)
            {
                Shader.SetGlobalTexture(SHADER_WaterSDF, waterSDFA);
                waterSDFA.filterMode = FilterMode.Bilinear;
                waterSDFA.wrapMode = TextureWrapMode.Mirror;
                DestroyImmediate(waterSDFB);
                waterSDFB = null;
                return waterSDFA;
            }
            else
            {
                Shader.SetGlobalTexture(SHADER_WaterSDF, waterSDFB);
                waterSDFB.filterMode = FilterMode.Bilinear;
                waterSDFB.wrapMode = TextureWrapMode.Mirror;
                DestroyImmediate(waterSDFA);
                waterSDFA = null;
                return waterSDFB;
            }
        }

        // Sanctuary: a vertically flipped copy of `source` in `target`.
        static void FlipCopy(Texture source, ref RenderTexture target, string label)
        {
            if (target == null || target.width != source.width || target.height != source.height || target.graphicsFormat != source.graphicsFormat)
            {
                ReleaseTexture(ref target);
                target = new RenderTexture(source.width, source.height, 0, source.graphicsFormat, 1)
                {
                    name = label,
                    filterMode = source.filterMode,
                    wrapMode = source.wrapMode,
                };
                target.Create();
            }
            Graphics.Blit(source, target, new Vector2(1f, -1f), new Vector2(0f, 1f));
        }

        static void ReleaseTexture(ref RenderTexture texture)
        {
            if (texture != null)
            {
                texture.Release();
                DestroyImmediate(texture);
            }
            texture = null;
        }
    }
}
