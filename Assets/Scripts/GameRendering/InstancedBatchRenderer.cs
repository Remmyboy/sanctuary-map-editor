// Draws instanced meshes with the game's materials through a
// BatchRendererGroup, the way the game draws its props (EM.Rendering.
// BatchRenderer): the game's shaders are built for DOTS instancing, not
// Graphics.DrawMeshInstanced. Each entry is one mesh with its materials and
// a list of object-to-world matrices; every view (cameras, shadow
// cascades) gets every instance, so there is no culling here.
using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

public sealed unsafe class InstancedBatchRenderer : IDisposable
{
	const uint PerInstance = 0x80000000u;
	const int HeaderBytes = 64;
	const int MatrixBytes = 48; // float3x4

	sealed class Entry
	{
		public BatchMeshID mesh;
		public BatchMaterialID[] materials;
		public int subMeshCount;
		public BatchFilterSettings filter;
		public GraphicsBuffer buffer;
		public BatchID batch;
		public int count;
		public bool hasBatch;
	}

	readonly BatchRendererGroup brg;
	readonly Dictionary<int, Entry> entries = new Dictionary<int, Entry>();
	readonly List<Entry> drawList = new List<Entry>();
	int nextHandle = 1;

	static readonly int ObjectToWorld = Shader.PropertyToID("unity_ObjectToWorld");
	static readonly int WorldToObject = Shader.PropertyToID("unity_WorldToObject");
	static readonly int PreviousM = Shader.PropertyToID("unity_MatrixPreviousM");
	static readonly int PreviousMI = Shader.PropertyToID("unity_MatrixPreviousMI");

	/// Off: nothing is drawn (the editor's props toggle).
	public bool Visible = true;

	public InstancedBatchRenderer()
	{
		brg = new BatchRendererGroup(OnPerformCulling, IntPtr.Zero);
		brg.SetGlobalBounds(new Bounds(Vector3.zero, Vector3.one * 100000));
	}

	/// A mesh with one material per submesh (the last one repeats).
	public int Add(Mesh mesh, Material[] materials, int layer, ShadowCastingMode shadows)
	{
		var e = new Entry
		{
			mesh = brg.RegisterMesh(mesh),
			subMeshCount = Math.Max(1, mesh.subMeshCount),
			materials = new BatchMaterialID[materials.Length],
			filter = new BatchFilterSettings
			{
				renderingLayerMask = uint.MaxValue,
				layer = (byte)layer,
				shadowCastingMode = shadows,
				receiveShadows = true,
				motionMode = MotionVectorGenerationMode.Camera,
			},
		};
		for (int i = 0; i < materials.Length; i++) e.materials[i] = brg.RegisterMaterial(materials[i]);
		int h = nextHandle++;
		entries[h] = e;
		return h;
	}

	/// Replaces every instance of an entry.
	public void SetInstances(int handle, IReadOnlyList<Matrix4x4> matrices)
	{
		if (!entries.TryGetValue(handle, out var e)) return;
		int n = matrices.Count;
		if (e.hasBatch) { brg.RemoveBatch(e.batch); e.hasBatch = false; }
		e.buffer?.Dispose();
		e.buffer = null;
		e.count = n;
		if (n == 0) return;

		int o2w = HeaderBytes, w2o = HeaderBytes + n * MatrixBytes;
		int bytes = w2o + n * MatrixBytes;
		var data = new NativeArray<byte>(bytes, Allocator.Temp, NativeArrayOptions.ClearMemory);
		byte* p = (byte*)data.GetUnsafePtr();
		for (int i = 0; i < n; i++)
		{
			float4x4 m = matrices[i];
			var a = new float3x4(m.c0.xyz, m.c1.xyz, m.c2.xyz, m.c3.xyz);
			float4x4 inv = math.inverse(m);
			var b = new float3x4(inv.c0.xyz, inv.c1.xyz, inv.c2.xyz, inv.c3.xyz);
			UnsafeUtility.CopyStructureToPtr(ref a, p + o2w + i * MatrixBytes);
			UnsafeUtility.CopyStructureToPtr(ref b, p + w2o + i * MatrixBytes);
		}
		e.buffer = new GraphicsBuffer(GraphicsBuffer.Target.Raw, bytes / 4, 4);
		e.buffer.SetData(data);
		data.Dispose();

		var md = new NativeArray<MetadataValue>(4, Allocator.Temp);
		md[0] = new MetadataValue { NameID = ObjectToWorld, Value = PerInstance | (uint)o2w };
		md[1] = new MetadataValue { NameID = WorldToObject, Value = PerInstance | (uint)w2o };
		md[2] = new MetadataValue { NameID = PreviousM, Value = PerInstance | (uint)o2w };
		md[3] = new MetadataValue { NameID = PreviousMI, Value = PerInstance | (uint)w2o };
		e.batch = brg.AddBatch(md, e.buffer.bufferHandle);
		e.hasBatch = true;
		md.Dispose();
	}

	public void Remove(int handle)
	{
		if (!entries.TryGetValue(handle, out var e)) return;
		if (e.hasBatch) brg.RemoveBatch(e.batch);
		e.buffer?.Dispose();
		brg.UnregisterMesh(e.mesh);
		foreach (var m in e.materials) brg.UnregisterMaterial(m);
		entries.Remove(handle);
	}

	public void Clear()
	{
		foreach (var h in new List<int>(entries.Keys)) Remove(h);
	}

	public int InstanceCount
	{
		get { int n = 0; foreach (var e in entries.Values) n += e.count; return n; }
	}

	static T* Alloc<T>(int count) where T : unmanaged =>
		(T*)UnsafeUtility.Malloc(UnsafeUtility.SizeOf<T>() * math.max(1, count), UnsafeUtility.AlignOf<T>(), Allocator.TempJob);

	JobHandle OnPerformCulling(BatchRendererGroup group, BatchCullingContext ctx, BatchCullingOutput output, IntPtr user)
	{
		var cmds = (BatchCullingOutputDrawCommands*)output.drawCommands.GetUnsafePtr();
		*cmds = default;
		if (!Visible) return default;
		drawList.Clear();
		int instances = 0, commands = 0;
		foreach (var e in entries.Values)
			if (e.hasBatch && e.count > 0)
			{
				drawList.Add(e);
				instances = Math.Max(instances, e.count);
				commands += e.subMeshCount;
			}
		if (drawList.Count == 0) return default;

		// One visible-instance list 0..n-1, shared by every command.
		cmds->visibleInstances = Alloc<int>(instances);
		for (int i = 0; i < instances; i++) cmds->visibleInstances[i] = i;
		cmds->visibleInstanceCount = instances;
		cmds->drawCommands = Alloc<BatchDrawCommand>(commands);
		cmds->drawRanges = Alloc<BatchDrawRange>(drawList.Count);
		cmds->drawCommandCount = commands;
		cmds->drawRangeCount = drawList.Count;
		int c = 0;
		for (int r = 0; r < drawList.Count; r++)
		{
			var e = drawList[r];
			int begin = c;
			for (int s = 0; s < e.subMeshCount; s++)
			{
				cmds->drawCommands[c++] = new BatchDrawCommand
				{
					visibleOffset = 0,
					visibleCount = (uint)e.count,
					batchID = e.batch,
					materialID = e.materials[Math.Min(s, e.materials.Length - 1)],
					meshID = e.mesh,
					submeshIndex = (ushort)s,
					splitVisibilityMask = 0xff,
					flags = BatchDrawCommandFlags.None,
					sortingPosition = 0,
				};
			}
			cmds->drawRanges[r] = new BatchDrawRange
			{
				drawCommandsBegin = (uint)begin,
				drawCommandsCount = (uint)(c - begin),
				filterSettings = e.filter,
			};
		}
		return default;
	}

	public void Dispose()
	{
		Clear();
		brg.Dispose();
	}
}
