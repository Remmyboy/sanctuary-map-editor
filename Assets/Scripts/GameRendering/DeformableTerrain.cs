using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace EM.Map
{
    public class DeformableTerrain : MonoBehaviour
    {
        public const float DefaultPixelsPerQuad = 8f;
        public const int UploadBufferSize = 1048576;
        // Unity's 16 bit heightmap textures hold normalized height * 32766.
        public const float StoredMaxHeight = 32766f;

        static readonly int TerrainHeightmapTextureID = Shader.PropertyToID("_TerrainHeightmapTexture");
        static readonly int TerrainNormalmapTextureID = Shader.PropertyToID("_TerrainNormalmapTexture");
        static readonly int TerrainHeightmapScaleID = Shader.PropertyToID("_TerrainHeightmapScale");
        static readonly int TerrainHeightmapRecipSizeID = Shader.PropertyToID("_TerrainHeightmapRecipSize");
        static readonly int DeformableTerrainTileHeightmapTextureID = Shader.PropertyToID("_DeformableTerrainTileHeightmapTexture");
        static readonly int DeformableTerrainTileNormalmapTextureID = Shader.PropertyToID("_DeformableTerrainTileNormalmapTexture");
        static readonly int DeformableTerrainPositionID = Shader.PropertyToID("_DeformableTerrainPosition");
        static readonly int DeformableTerrainCameraPositionID = Shader.PropertyToID("_DeformableTerrainCameraPosition");
        static readonly int DeformableTerrainMorphConstantsID = Shader.PropertyToID("_DeformableTerrainMorphConstants");
        static readonly int DeformableTerrainFlattenHeightID = Shader.PropertyToID("_DeformableTerrainFlattenHeight");
        static readonly int UploadedHeightsID = Shader.PropertyToID("_UploadedHeights");
        static readonly int HeightmapTargetID = Shader.PropertyToID("_HeightmapTarget");
        static readonly int HeightRangeID = Shader.PropertyToID("_HeightRange");
        static readonly int HeightmapID = Shader.PropertyToID("_Heightmap");
        static readonly int NormalmapID = Shader.PropertyToID("_Normalmap");
        static readonly int HeightmapScaleID = Shader.PropertyToID("_HeightmapScale");
        static readonly int RegionID = Shader.PropertyToID("_Region");
        static readonly int ResolutionID = Shader.PropertyToID("_Resolution");
        static readonly int HeightmapIsR8G8ID = Shader.PropertyToID("_HeightmapIsR8G8");
        static readonly int NormalmapSourceID = Shader.PropertyToID("_NormalmapSource");
        static readonly int NormalmapTargetID = Shader.PropertyToID("_NormalmapTarget");
        static readonly int SourceSizeID = Shader.PropertyToID("_SourceSize");
        static readonly int TargetSizeID = Shader.PropertyToID("_TargetSize");

        [Tooltip("Target on-screen size of one terrain quad, in pixels. Smaller is more detailed.")]
        public float pixelsPerQuad = DefaultPixelsPerQuad;
        [NonSerialized] public bool drawInfiniteTerrain;
        [NonSerialized] public float flattenHeight; // The height the infinite terrain flattens towards.

        [NonSerialized] public Terrain terrain;
        [NonSerialized] public Material material;
        [NonSerialized] public RenderTexture heightmap;
        [NonSerialized] public RenderTexture normalmap;
        // The heightmap and normalmap as loaded, for the infinite terrain.
        [NonSerialized] public RenderTexture tileHeightmap;
        [NonSerialized] public RenderTexture tileNormalmap;
        [NonSerialized] public GraphicsBuffer heightUploadBuffer;
        [NonSerialized] public ComputeShader computeShader;
        [NonSerialized] public int uploadHeightsKernel;
        [NonSerialized] public int generateNormalsKernel;
        [NonSerialized] public int downsampleNormalsKernel;
        [NonSerialized] public Mesh patchMesh;
        [NonSerialized] public Mesh quarterPatchMesh;
        [NonSerialized] public Vector4 heightmapScale;
        [NonSerialized] public Vector4[] morphConstants = new Vector4[DeformableTerrainQuadtree.MaxLevelCount];

        public DeformableTerrainQuadtree quadtree;
        // The infinite terrain's quadtree, its own copy of the loaded node bounds and level spans, so that we can modify the main quadtree without changing the infinite terrain
        public DeformableTerrainQuadtree tileQuadtree;
        public NativeArray<float> heightUpload;
        public NativeArray<float> lodRanges;

        public void Initialize(Terrain sourceTerrain, in NativeArray<float> heights, float configuredPixelsPerQuad)
        {
            terrain = sourceTerrain;
            if (configuredPixelsPerQuad > 0f)
                pixelsPerQuad = configuredPixelsPerQuad;

            material = terrain.materialTemplate;

            var terrainData = terrain.terrainData;
            var resolution = terrainData.heightmapResolution;
            var sampleScale = terrainData.heightmapScale;

            quadtree = new DeformableTerrainQuadtree(resolution, new float2(sampleScale.x, sampleScale.z), Allocator.Persistent);
            quadtree.heights.CopyFrom(heights);
            quadtree.RebuildMinMax(0, resolution - 1);

            heightmapScale = new Vector4(sampleScale.x, sampleScale.y * 65535f / StoredMaxHeight, sampleScale.z, 0f);

            var heightmapFormat = terrainData.heightmapTexture.graphicsFormat;
            heightmap = new RenderTexture(new RenderTextureDescriptor(resolution, resolution, heightmapFormat, GraphicsFormat.None)
            {
                enableRandomWrite = true,
            })
            {
                name = "DeformableTerrainHeightmap",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            heightmap.Create();
            heightUploadBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, UploadBufferSize, sizeof(float)) { name = "DeformableTerrainHeightUpload" };
            heightUpload = new NativeArray<float>(UploadBufferSize, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);

            var normalmapFormat = SystemInfo.IsFormatSupported(GraphicsFormat.A2B10G10R10_UNormPack32, GraphicsFormatUsage.LoadStore)
                ? GraphicsFormat.A2B10G10R10_UNormPack32
                : GraphicsFormat.R8G8B8A8_UNorm;
            normalmap = new RenderTexture(new RenderTextureDescriptor(resolution, resolution, normalmapFormat, GraphicsFormat.None)
            {
                useMipMap = true,
                autoGenerateMips = false,
                enableRandomWrite = true,
            })
            {
                name = "DeformableTerrainNormalmap",
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            normalmap.Create();

            computeShader = Resources.Load<ComputeShader>("Shaders/Terrain/DeformableTerrain");
            uploadHeightsKernel = computeShader.FindKernel("UploadHeights");
            generateNormalsKernel = computeShader.FindKernel("GenerateNormals");
            downsampleNormalsKernel = computeShader.FindKernel("DownsampleNormals");

            patchMesh = CreateGridMesh(DeformableTerrainQuadtree.PatchQuads);
            quarterPatchMesh = CreateGridMesh(DeformableTerrainQuadtree.PatchQuads / 2);

            lodRanges = new NativeArray<float>(quadtree.levelCount, Allocator.Persistent);

            var wholeTerrain = new RectInt(0, 0, resolution, resolution);
            UploadHeights(wholeTerrain);
            GenerateNormals(wholeTerrain);
            normalmap.GenerateMips();

            tileQuadtree = quadtree;
            tileQuadtree.minMaxHeights = new NativeArray<float2>(quadtree.minMaxHeights, Allocator.Persistent);
            tileQuadtree.levelHeightSpans = new NativeArray<float>(quadtree.levelHeightSpans, Allocator.Persistent);
            tileHeightmap = new RenderTexture(heightmap.descriptor)
            {
                name = "DeformableTerrainTileHeightmap",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            tileHeightmap.Create();
            Graphics.CopyTexture(heightmap, tileHeightmap);
            tileNormalmap = new RenderTexture(normalmap.descriptor)
            {
                name = "DeformableTerrainTileNormalmap",
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            tileNormalmap.Create();
            Graphics.CopyTexture(normalmap, tileNormalmap);

            Shader.SetGlobalTexture(TerrainHeightmapTextureID, heightmap);
            Shader.SetGlobalTexture(TerrainNormalmapTextureID, normalmap);
            Shader.SetGlobalTexture(DeformableTerrainTileHeightmapTextureID, tileHeightmap);
            Shader.SetGlobalTexture(DeformableTerrainTileNormalmapTextureID, tileNormalmap);
            Shader.SetGlobalVector(TerrainHeightmapScaleID, heightmapScale);
            Shader.SetGlobalVector(TerrainHeightmapRecipSizeID, new Vector4(1f / resolution, 1f / resolution, 1f / (resolution - 1), 1f / (resolution - 1)));
            Shader.SetGlobalVector(DeformableTerrainPositionID, terrain.GetPosition());

            terrain.drawHeightmap = false;
        }

        public JobHandle ScheduleSelectPatches(Camera camera, NativeList<DeformableTerrainPatch> patches, NativeList<DeformableTerrainPatch> quarterPatches)
        {
            var cameraPosition = (float3)camera.transform.position - (float3)terrain.GetPosition();
            var pixelsPerUnitAtUnitDistance = camera.pixelHeight / (2f * math.tan(math.radians(camera.fieldOfView) * 0.5f));
            var quadSize = math.cmax(quadtree.sampleSpacing);
            var baseRange = DeformableTerrainQuadtree.ComputeBaseRange(pixelsPerUnitAtUnitDistance, quadSize, pixelsPerQuad, quadtree.levelHeightSpans, 0f, quadtree.leafNodesPerAxis);
            if (drawInfiniteTerrain)
            {
                var tileRootMinMax = tileQuadtree.minMaxHeights[quadtree.GetNodeIndex(quadtree.levelCount - 1, int2.zero)];
                var flattenDeviation = math.max(tileRootMinMax.y - flattenHeight, flattenHeight - tileRootMinMax.x);
                baseRange = math.max(baseRange, DeformableTerrainQuadtree.ComputeBaseRange(pixelsPerUnitAtUnitDistance, quadSize, pixelsPerQuad, tileQuadtree.levelHeightSpans, flattenDeviation, quadtree.leafNodesPerAxis));
            }
            DeformableTerrainQuadtree.ComputeLodRanges(baseRange, lodRanges);

            for (var level = 0; level < quadtree.levelCount; level++)
                morphConstants[level] = DeformableTerrainQuadtree.ComputeMorphConstants(lodRanges, level);

            Shader.SetGlobalVector(DeformableTerrainCameraPositionID, new Vector4(cameraPosition.x, cameraPosition.y, cameraPosition.z, 0f));
            Shader.SetGlobalVectorArray(DeformableTerrainMorphConstantsID, morphConstants);
            Shader.SetGlobalFloat(DeformableTerrainFlattenHeightID, flattenHeight);

            var selection = default(JobHandle);
            for (var tileZ = -1; tileZ <= 1; tileZ++)
            {
                for (var tileX = -1; tileX <= 1; tileX++)
                {
                    var isMap = tileX == 0 && tileZ == 0;
                    if (!isMap && !drawInfiniteTerrain)
                        continue;

                    selection = new AddTerrainPatchesForRenderingJob
                    {
                        quadtree = isMap ? quadtree : tileQuadtree,
                        lodRanges = lodRanges,
                        patches = patches,
                        quarterPatches = quarterPatches,
                        cameraPosition = cameraPosition,
                        tileOffset = new int2(tileX, tileZ),
                        flattenHeight = flattenHeight,
                    }.Schedule(selection);
                }
            }
            return selection;
        }

        public void ApplyHeightChanges(in NativeArray<float> heights, in NativeList<int> changedChunkIndices, int chunkSize)
        {
            var chunksPerAxis = (quadtree.resolution + chunkSize - 1) / chunkSize;
            for (var i = 0; i < changedChunkIndices.Length; i++)
            {
                var minSample = new int2(changedChunkIndices[i] % chunksPerAxis, changedChunkIndices[i] / chunksPerAxis) * chunkSize;
                var maxSample = math.min(minSample + chunkSize, quadtree.resolution) - 1;
                for (var y = minSample.y; y <= maxSample.y; y++)
                {
                    var rowStart = y * quadtree.resolution + minSample.x;
                    NativeArray<float>.Copy(heights, rowStart, quadtree.heights, rowStart, maxSample.x - minSample.x + 1);
                }
                UploadHeights(new RectInt(minSample.x, minSample.y, maxSample.x - minSample.x + 1, maxSample.y - minSample.y + 1));
            }
            quadtree.RebuildMinMax(changedChunkIndices, chunkSize);

            for (var i = 0; i < changedChunkIndices.Length; i++)
            {
                var chunkMin = new int2(changedChunkIndices[i] % chunksPerAxis, changedChunkIndices[i] / chunksPerAxis) * chunkSize;
                var minSample = math.max(chunkMin - 1, 0);
                var maxSample = math.min(chunkMin + chunkSize + 1, quadtree.resolution) - 1;
                GenerateNormals(new RectInt(minSample.x, minSample.y, maxSample.x - minSample.x + 1, maxSample.y - minSample.y + 1));
                DownsampleNormals(minSample, maxSample);
            }
        }

        unsafe void UploadHeights(RectInt region)
        {
            computeShader.SetBuffer(uploadHeightsKernel, UploadedHeightsID, heightUploadBuffer);
            computeShader.SetTexture(uploadHeightsKernel, HeightmapTargetID, heightmap);
            computeShader.SetFloat(HeightRangeID, terrain.terrainData.heightmapScale.y);
            computeShader.SetInt(HeightmapIsR8G8ID, heightmap.graphicsFormat == GraphicsFormat.R16_UNorm ? 0 : 1);

            var rowsPerBand = UploadBufferSize / region.width;
            var heights = (float*)quadtree.heights.GetUnsafeReadOnlyPtr();
            for (var bandY = region.yMin; bandY < region.yMax; bandY += rowsPerBand)
            {
                var bandRows = math.min(rowsPerBand, region.yMax - bandY);
                UnsafeUtility.MemCpyStride(heightUpload.GetUnsafePtr(), region.width * sizeof(float), heights + bandY * quadtree.resolution + region.xMin, quadtree.resolution * sizeof(float), region.width * sizeof(float), bandRows);
                heightUploadBuffer.SetData(heightUpload, 0, 0, region.width * bandRows);
                computeShader.SetInts(RegionID, region.xMin, bandY, region.width, bandRows);
                computeShader.Dispatch(uploadHeightsKernel, (region.width + 7) / 8, (bandRows + 7) / 8, 1);
            }
        }

        void GenerateNormals(RectInt region)
        {
            computeShader.SetTexture(generateNormalsKernel, HeightmapID, heightmap);
            computeShader.SetTexture(generateNormalsKernel, NormalmapID, normalmap, 0);
            computeShader.SetVector(HeightmapScaleID, heightmapScale);
            computeShader.SetInts(RegionID, region.x, region.y, region.width, region.height);
            computeShader.SetInts(ResolutionID, quadtree.resolution, quadtree.resolution);
            computeShader.SetInt(HeightmapIsR8G8ID, heightmap.graphicsFormat == GraphicsFormat.R16_UNorm ? 0 : 1);
            computeShader.Dispatch(generateNormalsKernel, (region.width + 7) / 8, (region.height + 7) / 8, 1);
        }

        void DownsampleNormals(int2 minTexel, int2 maxTexel)
        {
            var sourceSize = quadtree.resolution;
            for (var mip = 1; mip < normalmap.mipmapCount; mip++)
            {
                var targetSize = math.max(1, quadtree.resolution >> mip);
                minTexel = math.max(minTexel * targetSize / sourceSize - 1, 0);
                maxTexel = math.min((maxTexel + 1) * targetSize / sourceSize + 1, targetSize - 1);
                computeShader.SetTexture(downsampleNormalsKernel, NormalmapSourceID, normalmap, mip - 1);
                computeShader.SetTexture(downsampleNormalsKernel, NormalmapTargetID, normalmap, mip);
                computeShader.SetInts(SourceSizeID, sourceSize, sourceSize);
                computeShader.SetInts(TargetSizeID, targetSize, targetSize);
                computeShader.SetInts(RegionID, minTexel.x, minTexel.y, maxTexel.x - minTexel.x + 1, maxTexel.y - minTexel.y + 1);
                computeShader.Dispatch(downsampleNormalsKernel, (maxTexel.x - minTexel.x + 8) / 8, (maxTexel.y - minTexel.y + 8) / 8, 1);
                sourceSize = targetSize;
            }
        }

        // quads x quads grid in the xy plane
        static Mesh CreateGridMesh(int quads)
        {
            var verticesPerAxis = quads + 1;
            var vertices = new Vector3[verticesPerAxis * verticesPerAxis];
            var normals = new Vector3[vertices.Length];
            for (var y = 0; y < verticesPerAxis; y++)
            {
                for (var x = 0; x < verticesPerAxis; x++)
                {
                    vertices[y * verticesPerAxis + x] = new Vector3(x, y, 0f);
                    normals[y * verticesPerAxis + x] = Vector3.up;
                }
            }

            var indices = new int[quads * quads * 6];
            var nextIndex = 0;
            for (var y = 0; y < quads; y++)
            {
                for (var x = 0; x < quads; x++)
                {
                    var bottomLeft = y * verticesPerAxis + x;
                    var topLeft = bottomLeft + verticesPerAxis;
                    indices[nextIndex++] = bottomLeft;
                    indices[nextIndex++] = topLeft;
                    indices[nextIndex++] = topLeft + 1;
                    indices[nextIndex++] = bottomLeft;
                    indices[nextIndex++] = topLeft + 1;
                    indices[nextIndex++] = bottomLeft + 1;
                }
            }

            var mesh = new Mesh { name = "DeformableTerrainPatch" + quads };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetIndices(indices, MeshTopology.Triangles, 0);
            return mesh;
        }

        void OnDestroy()
        {
            quadtree.Dispose();
            tileQuadtree.minMaxHeights.Dispose();
            tileQuadtree.levelHeightSpans.Dispose();
            heightUploadBuffer.Dispose();
            heightUpload.Dispose();
            lodRanges.Dispose();
            heightmap.Release();
            Destroy(heightmap);
            normalmap.Release();
            Destroy(normalmap);
            tileHeightmap.Release();
            Destroy(tileHeightmap);
            tileNormalmap.Release();
            Destroy(tileNormalmap);
            Destroy(patchMesh);
            Destroy(quarterPatchMesh);
        }
    }
}
