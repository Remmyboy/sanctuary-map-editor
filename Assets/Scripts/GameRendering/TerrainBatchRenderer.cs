// Draws a DeformableTerrain the way the game's TxRenderSystem_TerrainRenderingSystem
// and BatchRenderer do: one BatchRendererGroup batch whose matrices all point
// at a shared identity (byte 64) and whose one per-instance property is
// _TerrainPatchInstanceData (float4: xBase, yBase, skipScale, level), with
// the patch and quarter-patch meshes drawn for every view (camera and shadow
// splits) without culling.
using System;
using EM.Map;

namespace EM.Map {
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

public unsafe class TerrainBatchRenderer : MonoBehaviour
{
	const int HeaderSize = 64, IdentityAddress = 64, MatrixSize = 48, PropertyAddress = 112, Capacity = 16384;
	const uint PerInstance = 0x80000000u;

	public DeformableTerrain terrain;
	public Camera cam;
	BatchRendererGroup brg;
	GraphicsBuffer buffer;
	BatchID batchID;
	BatchMeshID patchMesh, quarterMesh;
	BatchMaterialID material;
	NativeList<DeformableTerrainPatch> patches, quarters;
	NativeArray<float> words;
	int patchCount, quarterCount;
	ShadowCastingMode shadowMode;
	byte layer;

	public void Init(DeformableTerrain t, Camera c)
	{
		terrain = t; cam = c;
		shadowMode = t.terrain.shadowCastingMode;
		layer = (byte)t.terrain.gameObject.layer;
		brg = new BatchRendererGroup(OnPerformCulling, IntPtr.Zero);
		var size = t.terrain.terrainData.size;
		brg.SetGlobalBounds(new Bounds(t.terrain.GetPosition() + size * 0.5f, size * 4 + Vector3.one * 1000));
		patchMesh = brg.RegisterMesh(t.patchMesh);
		quarterMesh = brg.RegisterMesh(t.quarterPatchMesh);
		material = brg.RegisterMaterial(t.material);

		int totalWords = (PropertyAddress + 16 * Capacity) / 4;
		buffer = new GraphicsBuffer(GraphicsBuffer.Target.Raw, totalWords, 4);
		words = new NativeArray<float>(totalWords, Allocator.Persistent);
		// identity float3x4 (columns), as BatchRenderer.RebuildInstanceBuffer writes it
		var id = new float3x4(math.right(), math.up(), math.forward(), float3.zero);
		UnsafeUtility.CopyStructureToPtr(ref id, (byte*)words.GetUnsafePtr() + IdentityAddress);
		buffer.SetData(words);

		var md = new NativeArray<MetadataValue>(5, Allocator.Temp);
		md[0] = new MetadataValue { NameID = Shader.PropertyToID("unity_ObjectToWorld"), Value = IdentityAddress };
		md[1] = new MetadataValue { NameID = Shader.PropertyToID("unity_WorldToObject"), Value = IdentityAddress };
		md[2] = new MetadataValue { NameID = Shader.PropertyToID("unity_MatrixPreviousM"), Value = IdentityAddress };
		md[3] = new MetadataValue { NameID = Shader.PropertyToID("unity_MatrixPreviousMI"), Value = IdentityAddress };
		md[4] = new MetadataValue { NameID = Shader.PropertyToID("_TerrainPatchInstanceData"), Value = PerInstance | PropertyAddress };
		batchID = brg.AddBatch(md, buffer.bufferHandle);
		md.Dispose();

		patches = new NativeList<DeformableTerrainPatch>(1024, Allocator.Persistent);
		quarters = new NativeList<DeformableTerrainPatch>(1024, Allocator.Persistent);
	}

	void LateUpdate()
	{
		if (brg == null) return;
		patches.Clear(); quarters.Clear();
		terrain.ScheduleSelectPatches(cam, patches, quarters).Complete();
		patchCount = math.min(patches.Length, Capacity);
		quarterCount = math.min(quarters.Length, Capacity - patchCount);
		var inst = (float4*)((byte*)words.GetUnsafePtr() + PropertyAddress);
		for (int i = 0; i < patchCount; i++) inst[i] = patches[i].instanceData;
		for (int i = 0; i < quarterCount; i++) inst[patchCount + i] = quarters[i].instanceData;
		int n = patchCount + quarterCount;
		if (n > 0) buffer.SetData(words, PropertyAddress / 4, PropertyAddress / 4, n * 4);
	}

	static T* Alloc<T>(int count) where T : unmanaged =>
		(T*)UnsafeUtility.Malloc(UnsafeUtility.SizeOf<T>() * math.max(1, count), UnsafeUtility.AlignOf<T>(), Allocator.TempJob);

	JobHandle OnPerformCulling(BatchRendererGroup group, BatchCullingContext ctx, BatchCullingOutput output, IntPtr user)
	{
		int n = patchCount + quarterCount;
		var cmds = (BatchCullingOutputDrawCommands*)output.drawCommands.GetUnsafePtr();
		*cmds = default;
		if (n == 0) return default;
		int cmdCount = (patchCount > 0 ? 1 : 0) + (quarterCount > 0 ? 1 : 0);
		cmds->drawCommands = Alloc<BatchDrawCommand>(cmdCount);
		cmds->drawRanges = Alloc<BatchDrawRange>(1);
		cmds->visibleInstances = Alloc<int>(n);
		cmds->drawCommandCount = cmdCount;
		cmds->drawRangeCount = 1;
		cmds->visibleInstanceCount = n;
		for (int i = 0; i < n; i++) cmds->visibleInstances[i] = i;
		int c = 0;
		if (patchCount > 0)
			cmds->drawCommands[c++] = new BatchDrawCommand { visibleOffset = 0, visibleCount = (uint)patchCount, batchID = batchID, materialID = material, meshID = patchMesh, submeshIndex = 0, splitVisibilityMask = 0xff, flags = BatchDrawCommandFlags.None, sortingPosition = 0 };
		if (quarterCount > 0)
			cmds->drawCommands[c++] = new BatchDrawCommand { visibleOffset = (uint)patchCount, visibleCount = (uint)quarterCount, batchID = batchID, materialID = material, meshID = quarterMesh, submeshIndex = 0, splitVisibilityMask = 0xff, flags = BatchDrawCommandFlags.None, sortingPosition = 0 };
		cmds->drawRanges[0] = new BatchDrawRange
		{
			drawCommandsType = BatchDrawCommandType.Direct,
			drawCommandsBegin = 0,
			drawCommandsCount = (uint)cmdCount,
			filterSettings = new BatchFilterSettings
			{
				// Every light and decal layer: the game's terrain renders on the defaults, and a
				// project without rendering layers set up would give 0 (unlit).
				renderingLayerMask = uint.MaxValue,
				layer = layer,
				shadowCastingMode = shadowMode,
				receiveShadows = shadowMode != ShadowCastingMode.Off,
				motionMode = MotionVectorGenerationMode.Object,
			},
		};
		return default;
	}

	void OnDestroy()
	{
		brg?.Dispose();
		buffer?.Dispose();
		if (words.IsCreated) words.Dispose();
		if (patches.IsCreated) patches.Dispose();
		if (quarters.IsCreated) quarters.Dispose();
	}
}
}
