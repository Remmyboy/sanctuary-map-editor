using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace EM.Map
{
    public struct DeformableTerrainNodeRange
    {
        public int2 min;
        public int2 max;
    }

    public struct DeformableTerrainPatch
    {
        public float4 instanceData; // (xBase, yBase, skipScale, level)
        public float3 boundsMin;
        public float3 boundsMax;
    }

    public struct DeformableTerrainQuadtree : IDisposable
    {
        public const int PatchQuads = 16;
        public const int MaxLevelCount = 16;
        public const float MorphStartRatio = 0.66f;
        public const float MorphEndRatio = 0.98f;

        // Metres, row-major [z * resolution + x].
        public NativeArray<float> heights;
        // x = lowest, y = highest height under each node.
        public NativeArray<float2> minMaxHeights;
        // Index of each level's first node in minMaxHeights.
        public NativeArray<int> levelStarts;
        // Largest highest - lowest of any node, per level.
        public NativeArray<float> levelHeightSpans;
        // World distance between neighbouring samples on x and z.
        public float2 sampleSpacing;
        public int resolution;
        public int leafNodesPerAxis;
        public int levelCount;

        public DeformableTerrainQuadtree(int resolution, float2 sampleSpacing, Allocator allocator)
        {
            this.resolution = resolution;
            this.sampleSpacing = sampleSpacing;
            leafNodesPerAxis = (resolution - 1) / PatchQuads;
            levelCount = math.tzcnt(leafNodesPerAxis) + 1;
            heights = new NativeArray<float>(resolution * resolution, allocator);
            levelStarts = new NativeArray<int>(levelCount, allocator);
            levelHeightSpans = new NativeArray<float>(levelCount, allocator);

            var nodeCount = 0;
            for (var level = 0; level < levelCount; level++)
            {
                levelStarts[level] = nodeCount;
                var nodesPerAxis = leafNodesPerAxis >> level;
                nodeCount += nodesPerAxis * nodesPerAxis;
            }
            minMaxHeights = new NativeArray<float2>(nodeCount, allocator);
        }

        // Recomputes the nodes whose samples overlap [minSample, maxSample], including their ancestors, and the level spans.
        public void RebuildMinMax(int2 minSample, int2 maxSample)
        {
            var leafNodeRanges = new NativeArray<DeformableTerrainNodeRange>(1, Allocator.TempJob);
            leafNodeRanges[0] = GetLeafNodeRange(minSample, maxSample);
            RebuildMinMax(leafNodeRanges);
            leafNodeRanges.Dispose();
        }

        public void RebuildMinMax(NativeList<int> changedChunkIndices, int chunkSize)
        {
            var chunksPerAxis = (resolution + chunkSize - 1) / chunkSize;
            var leafNodeRanges = new NativeArray<DeformableTerrainNodeRange>(changedChunkIndices.Length, Allocator.TempJob);
            for (var i = 0; i < changedChunkIndices.Length; i++)
            {
                var chunk = new int2(changedChunkIndices[i] % chunksPerAxis, changedChunkIndices[i] / chunksPerAxis);
                var minSample = chunk * chunkSize;
                var maxSample = math.min(minSample + chunkSize, resolution) - 1;
                leafNodeRanges[i] = GetLeafNodeRange(minSample, maxSample);
            }
            RebuildMinMax(leafNodeRanges);
            leafNodeRanges.Dispose();
        }

        DeformableTerrainNodeRange GetLeafNodeRange(int2 minSample, int2 maxSample)
        {
            return new DeformableTerrainNodeRange { min = math.max(0, (minSample - 1) / PatchQuads), max = math.min(leafNodesPerAxis - 1, maxSample / PatchQuads) };
        }

        void RebuildMinMax(NativeArray<DeformableTerrainNodeRange> leafNodeRanges)
        {
            var leafJobs = default(JobHandle);
            for (var i = 0; i < leafNodeRanges.Length; i++)
            {
                var range = leafNodeRanges[i];
                leafJobs = new RecomputeTerrainLeafMinMaxHeightsJob
                {
                    heights = heights,
                    minMaxHeights = minMaxHeights,
                    resolution = resolution,
                    leafNodesPerAxis = leafNodesPerAxis,
                    nodeMin = range.min,
                    nodeMax = range.max,
                }.Schedule(range.max.y - range.min.y + 1, 1, leafJobs);
            }
            leafJobs.Complete();
            new RecomputeTerrainAncestorMinMaxHeightsJob { quadtree = this, leafNodeRanges = leafNodeRanges }.Run();
        }

        public float SampleHeight(float2 position)
        {
            var sample = GetSampleCoords(position, out var lower);
            var blend = sample - lower;
            var bottom = math.lerp(heights[lower.y * resolution + lower.x], heights[lower.y * resolution + lower.x + 1], blend.x);
            var top = math.lerp(heights[(lower.y + 1) * resolution + lower.x], heights[(lower.y + 1) * resolution + lower.x + 1], blend.x);
            return math.lerp(bottom, top, blend.y);
        }

        public float3 SampleNormal(float2 position)
        {
            var sample = GetSampleCoords(position, out var lower);
            var blend = sample - lower;
            var bottom = math.lerp(GetSampleNormal(lower), GetSampleNormal(lower + new int2(1, 0)), blend.x);
            var top = math.lerp(GetSampleNormal(lower + new int2(0, 1)), GetSampleNormal(lower + 1), blend.x);
            return math.normalize(math.lerp(bottom, top, blend.y));
        }

        float2 GetSampleCoords(float2 position, out int2 lower)
        {
            var sample = math.clamp(position / sampleSpacing, 0f, resolution - 1);
            lower = math.min((int2)sample, resolution - 2);
            return sample;
        }

        float3 GetSampleNormal(int2 sample)
        {
            var left = math.max(sample.x - 1, 0);
            var right = math.min(sample.x + 1, resolution - 1);
            var down = math.max(sample.y - 1, 0);
            var up = math.min(sample.y + 1, resolution - 1);
            var slopeX = (heights[sample.y * resolution + right] - heights[sample.y * resolution + left]) / ((right - left) * sampleSpacing.x);
            var slopeZ = (heights[up * resolution + sample.x] - heights[down * resolution + sample.x]) / ((up - down) * sampleSpacing.y);
            return math.normalize(new float3(-slopeX, 1f, -slopeZ));
        }

        public int GetNodeIndex(int level, int2 node)
        {
            return levelStarts[level] + node.y * (leafNodesPerAxis >> level) + node.x;
        }

        // How far from the camera the most detailed patches are drawn; each coarser level reaches twice as far.
        // Starts from the distance that keeps quads at about pixelsPerQuad pixels on screen, then grows until no patch
        // is so wide or tall that it is still morphing where it meets a coarser neighbour, which would open cracks.
        public static float ComputeBaseRange(float pixelsPerUnitAtUnitDistance, float quadSize, float pixelsPerQuad, NativeArray<float> levelHeightSpans, float flattenDeviation, int leafNodesPerAxis)
        {
            var baseRange = pixelsPerUnitAtUnitDistance * 2f * quadSize / pixelsPerQuad;
            var morphGap = (2f * MorphEndRatio - 1f) * MorphStartRatio;
            for (var level = 0; level < levelHeightSpans.Length - 1; level++)
            {
                var nodeSize = PatchQuads * quadSize * (1 << level);
                var span = levelHeightSpans[level] + flattenDeviation * 3f * (1 << level) / leafNodesPerAxis;
                var diagonal = math.sqrt(2f * nodeSize * nodeSize + span * span);
                baseRange = math.max(baseRange, diagonal / (morphGap * (1 << level)));
            }
            return baseRange;
        }

        public static void ComputeLodRanges(float baseRange, NativeArray<float> lodRanges)
        {
            for (var level = 0; level < lodRanges.Length; level++)
                lodRanges[level] = level == lodRanges.Length - 1 ? float.MaxValue : baseRange * (1 << level);
        }

        public static float4 ComputeMorphConstants(NativeArray<float> lodRanges, int level)
        {
            if (level == lodRanges.Length - 1)
                return new float4(float.MaxValue, 0f, 0f, 0f);

            var previousRange = level == 0 ? 0f : lodRanges[level - 1];
            var morphEnd = lodRanges[level] * MorphEndRatio;
            var morphStart = previousRange + (morphEnd - previousRange) * MorphStartRatio;
            return new float4(morphStart, 1f / (morphEnd - morphStart), 0f, 0f);
        }

        // Infinite terrain tiles are offset by whole maps (-1, 0 or 1 per axis), with heights mirrored on each offset axis and flattened
        // towards a flatten height on the sides facing away from the map, as the old InfiniteTerrainBlit shader made them.
        // Returns, per axis at tileUV (0..1 across the tile), the share of a height's difference from the flatten height that the
        // tile keeps; the product of the two is kept. Same as the terrain vertex template.
        public static float2 GetKeptHeightShares(int2 tileOffset, float2 tileUV)
        {
            var towardsNegativeSide = math.pow(math.select(0f, 1f - tileUV, tileOffset < 0), 1.5f);
            var towardsPositiveSide = math.pow(math.select(0f, tileUV, tileOffset > 0), 1.5f);
            return (1f - towardsNegativeSide) * (1f - towardsPositiveSide);
        }

        // Patch level and tile packed into _TerrainPatchInstanceData.w: level + 16 * tile code, with each offset axis
        // stored as 0, 1, 2 for 0, 1, -1, so the map itself is code 0.
        public static int PackLevelAndTile(int level, int2 tileOffset)
        {
            var tileDigits = (tileOffset + 3) % 3;
            return level + 16 * (tileDigits.x + 3 * tileDigits.y);
        }

        public void Dispose()
        {
            heights.Dispose();
            minMaxHeights.Dispose();
            levelStarts.Dispose();
            levelHeightSpans.Dispose();
        }
    }

    [BurstCompile]
    public struct RecomputeTerrainLeafMinMaxHeightsJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<float> heights;
        [NativeDisableParallelForRestriction] public NativeArray<float2> minMaxHeights;
        public int resolution;
        public int leafNodesPerAxis;
        public int2 nodeMin;
        public int2 nodeMax;

        public void Execute(int rowIndex)
        {
            var nodeY = nodeMin.y + rowIndex;
            var columnCount = (nodeMax.x - nodeMin.x + 1) * DeformableTerrainQuadtree.PatchQuads + 1;
            var firstRowStart = nodeY * DeformableTerrainQuadtree.PatchQuads * resolution + nodeMin.x * DeformableTerrainQuadtree.PatchQuads;
            var columnLowest = new NativeArray<float>(columnCount, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var columnHighest = new NativeArray<float>(columnCount, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            NativeArray<float>.Copy(heights, firstRowStart, columnLowest, 0, columnCount);
            NativeArray<float>.Copy(heights, firstRowStart, columnHighest, 0, columnCount);

            for (var row = 1; row <= DeformableTerrainQuadtree.PatchQuads; row++)
            {
                var rowStart = firstRowStart + row * resolution;
                for (var column = 0; column < columnCount; column++)
                {
                    var height = heights[rowStart + column];
                    columnLowest[column] = math.min(columnLowest[column], height);
                    columnHighest[column] = math.max(columnHighest[column], height);
                }
            }

            for (var nodeX = nodeMin.x; nodeX <= nodeMax.x; nodeX++)
            {
                var nodeColumn = (nodeX - nodeMin.x) * DeformableTerrainQuadtree.PatchQuads;
                var lowest = columnLowest[nodeColumn];
                var highest = columnHighest[nodeColumn];
                for (var column = nodeColumn + 1; column <= nodeColumn + DeformableTerrainQuadtree.PatchQuads; column++)
                {
                    lowest = math.min(lowest, columnLowest[column]);
                    highest = math.max(highest, columnHighest[column]);
                }
                minMaxHeights[nodeY * leafNodesPerAxis + nodeX] = new float2(lowest, highest);
            }
        }
    }

    // Recomputes the ancestors of the leaf nodes in each range and the level spans.
    [BurstCompile]
    public struct RecomputeTerrainAncestorMinMaxHeightsJob : IJob
    {
        public DeformableTerrainQuadtree quadtree;
        [ReadOnly] public NativeArray<DeformableTerrainNodeRange> leafNodeRanges;

        public void Execute()
        {
            for (var level = 1; level < quadtree.levelCount; level++)
            {
                for (var rangeIndex = 0; rangeIndex < leafNodeRanges.Length; rangeIndex++)
                {
                    var nodeMin = leafNodeRanges[rangeIndex].min >> level;
                    var nodeMax = leafNodeRanges[rangeIndex].max >> level;
                    for (var nodeY = nodeMin.y; nodeY <= nodeMax.y; nodeY++)
                    {
                        for (var nodeX = nodeMin.x; nodeX <= nodeMax.x; nodeX++)
                        {
                            var child = new int2(nodeX, nodeY) * 2;
                            var bottomLeft = quadtree.minMaxHeights[quadtree.GetNodeIndex(level - 1, child)];
                            var bottomRight = quadtree.minMaxHeights[quadtree.GetNodeIndex(level - 1, child + new int2(1, 0))];
                            var topLeft = quadtree.minMaxHeights[quadtree.GetNodeIndex(level - 1, child + new int2(0, 1))];
                            var topRight = quadtree.minMaxHeights[quadtree.GetNodeIndex(level - 1, child + new int2(1, 1))];
                            quadtree.minMaxHeights[quadtree.GetNodeIndex(level, new int2(nodeX, nodeY))] = new float2(
                                math.min(math.min(bottomLeft.x, bottomRight.x), math.min(topLeft.x, topRight.x)),
                                math.max(math.max(bottomLeft.y, bottomRight.y), math.max(topLeft.y, topRight.y)));
                        }
                    }
                }
            }

            for (var level = 0; level < quadtree.levelCount; level++)
            {
                var nodesPerAxis = quadtree.leafNodesPerAxis >> level;
                var levelStart = quadtree.levelStarts[level];
                var span = 0f;
                for (var nodeIndex = 0; nodeIndex < nodesPerAxis * nodesPerAxis; nodeIndex++)
                {
                    var minMax = quadtree.minMaxHeights[levelStart + nodeIndex];
                    span = math.max(span, minMax.y - minMax.x);
                }
                quadtree.levelHeightSpans[level] = span;
            }
        }
    }

    [BurstCompile]
    public struct AddTerrainPatchesForRenderingJob : IJob
    {
        public DeformableTerrainQuadtree quadtree;
        [ReadOnly] public NativeArray<float> lodRanges;
        public NativeList<DeformableTerrainPatch> patches;
        public NativeList<DeformableTerrainPatch> quarterPatches;
        // Terrain space.
        public float3 cameraPosition;
        public int2 tileOffset; // Infinite terrain tile offset
        public float flattenHeight; // Height used for the infinite terrain

        public void Execute()
        {
            var packedTile = DeformableTerrainQuadtree.PackLevelAndTile(0, tileOffset);

            // (node x, node y, level)
            var pendingNodes = new NativeList<int3>(64, Allocator.Temp);
            pendingNodes.Add(new int3(0, 0, quadtree.levelCount - 1));

            while (pendingNodes.Length > 0)
            {
                var pendingNode = pendingNodes[pendingNodes.Length - 1];
                pendingNodes.RemoveAt(pendingNodes.Length - 1);
                var node = pendingNode.xy;
                var level = pendingNode.z;

                GetTileNodeBounds(level, node, out var boundsMin, out var boundsMax);
                var skipScale = 1 << level;
                if (level == 0 || !IsWithinRange(boundsMin, boundsMax, lodRanges[level - 1]))
                {
                    patches.Add(new DeformableTerrainPatch
                    {
                        instanceData = new float4((float2)(node * DeformableTerrainQuadtree.PatchQuads), skipScale, packedTile + level),
                        boundsMin = boundsMin,
                        boundsMax = boundsMax,
                    });
                    continue;
                }

                for (var childIndex = 0; childIndex < 4; childIndex++)
                {
                    var child = node * 2 + new int2(childIndex & 1, childIndex >> 1);
                    GetTileNodeBounds(level - 1, child, out var childMin, out var childMax);
                    if (IsWithinRange(childMin, childMax, lodRanges[level - 1]))
                    {
                        pendingNodes.Add(new int3(child, level - 1));
                    }
                    else
                    {
                        quarterPatches.Add(new DeformableTerrainPatch
                        {
                            instanceData = new float4((float2)(child * (DeformableTerrainQuadtree.PatchQuads / 2)), skipScale, packedTile + level),
                            boundsMin = childMin,
                            boundsMax = childMax,
                        });
                    }
                }
            }
        }

        void GetTileNodeBounds(int level, int2 node, out float3 boundsMin, out float3 boundsMax)
        {
            var nodesPerAxis = quadtree.leafNodesPerAxis >> level;
            var sourceNode = math.select(node, nodesPerAxis - 1 - node, tileOffset != 0);
            var minMax = quadtree.minMaxHeights[quadtree.GetNodeIndex(level, sourceNode)];

            var nodeSamples = DeformableTerrainQuadtree.PatchQuads << level;
            var sampleMin = node * nodeSamples;
            var sampleMax = (node + 1) * nodeSamples;
            var lastSample = quadtree.resolution - 1;
            if (math.any(tileOffset != 0))
            {
                var keptAtMin = DeformableTerrainQuadtree.GetKeptHeightShares(tileOffset, (float2)sampleMin / lastSample);
                var keptAtMax = DeformableTerrainQuadtree.GetKeptHeightShares(tileOffset, (float2)sampleMax / lastSample);
                var leastKeptPerAxis = math.min(keptAtMin, keptAtMax);
                var mostKeptPerAxis = math.max(keptAtMin, keptAtMax);
                var leastKept = leastKeptPerAxis.x * leastKeptPerAxis.y;
                var mostKept = mostKeptPerAxis.x * mostKeptPerAxis.y;
                minMax = new float2(
                    flattenHeight + (minMax.x - flattenHeight) * (minMax.x < flattenHeight ? mostKept : leastKept),
                    flattenHeight + (minMax.y - flattenHeight) * (minMax.y > flattenHeight ? mostKept : leastKept));
            }

            var tileSamples = tileOffset * lastSample;
            var cornerMin = (float2)(sampleMin + tileSamples) * quadtree.sampleSpacing;
            var cornerMax = (float2)(sampleMax + tileSamples) * quadtree.sampleSpacing;
            boundsMin = new float3(cornerMin.x, minMax.x, cornerMin.y);
            boundsMax = new float3(cornerMax.x, minMax.y, cornerMax.y);
        }

        bool IsWithinRange(float3 boundsMin, float3 boundsMax, float range)
        {
            var closestPoint = math.clamp(cameraPosition, boundsMin, boundsMax);
            return math.distancesq(closestPoint, cameraPosition) <= range * range;
        }
    }
}
