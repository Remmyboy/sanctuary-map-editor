// Immediate-mode line drawing for HDRP. The editor's line scripts used GL from
// OnRenderObject on a stacked LinesCamera; HDRP has neither camera stacking nor
// OnRenderObject. They now register a draw callback here and call the same
// GL-style API; OverlayPass (a custom pass after post-processing on the main
// camera) records the calls into a mesh and draws it on top of the frame.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UColor = UnityEngine.Color;

public static class OverlayGL
{
	public const int LINES = 1, QUADS = 7;

	/// Called once per frame while the overlay is recorded.
	public static event Action Draw;

	/// The camera the overlay is being drawn for (null outside Draw).
	public static Camera CurrentCamera { get; private set; }

	static readonly List<Vector3> verts = new List<Vector3>();
	static readonly List<UColor> cols = new List<UColor>();
	static readonly List<int> lineIdx = new List<int>(), triIdx = new List<int>();
	static readonly Stack<Matrix4x4> stack = new Stack<Matrix4x4>();
	static Matrix4x4 matrix = Matrix4x4.identity;
	static UColor color = UColor.white, tint = UColor.white;
	static int mode, begin;
	static Mesh mesh;
	static Material material;

	public static void SetPass(Material m)
	{
		tint = UColor.white;
		if (m != null)
		{
			if (m.HasProperty("_Color")) tint = m.GetColor("_Color");
			else if (m.HasProperty("_TintColor")) tint = m.GetColor("_TintColor");
		}
		color = UColor.white;
	}

	public static void PushMatrix() => stack.Push(matrix);
	public static void PopMatrix() => matrix = stack.Count > 0 ? stack.Pop() : Matrix4x4.identity;
	public static void MultMatrix(Matrix4x4 m) => matrix = matrix * m;
	public static void LoadIdentity() => matrix = Matrix4x4.identity;
	public static void Color(UColor c) => color = c;
	public static void Begin(int m) { mode = m; begin = verts.Count; }
	public static void Vertex3(float x, float y, float z) => Vertex(new Vector3(x, y, z));

	public static void Vertex(Vector3 v)
	{
		verts.Add(matrix.MultiplyPoint3x4(v));
		cols.Add((color * tint).linear);
	}

	public static void End()
	{
		int n = verts.Count - begin;
		if (mode == LINES)
			for (int i = 0; i + 1 < n; i += 2) { lineIdx.Add(begin + i); lineIdx.Add(begin + i + 1); }
		else if (mode == QUADS)
			for (int i = 0; i + 3 < n; i += 4)
			{
				int b = begin + i;
				triIdx.Add(b); triIdx.Add(b + 1); triIdx.Add(b + 2);
				triIdx.Add(b); triIdx.Add(b + 2); triIdx.Add(b + 3);
			}
		begin = verts.Count;
	}

	/// Records every registered drawer and queues the result on cmd.
	public static void Render(CommandBuffer cmd, Camera cam)
	{
		verts.Clear(); cols.Clear(); lineIdx.Clear(); triIdx.Clear(); stack.Clear();
		matrix = Matrix4x4.identity; color = tint = UColor.white;
		CurrentCamera = cam;
		if (Draw != null)
			foreach (Action d in Draw.GetInvocationList())
			{
				try { d(); }
				catch (Exception e) { Debug.LogException(e); }
				stack.Clear(); matrix = Matrix4x4.identity;
			}
		CurrentCamera = null;
		if (verts.Count == 0) return;

		if (material == null)
		{
			var sh = Resources.Load<Shader>("Shaders/Overlay/Overlay");
			if (sh == null) return;
			material = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
		}
		if (mesh == null) mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
		mesh.Clear();
		mesh.SetVertices(verts);
		mesh.SetColors(cols);
		mesh.subMeshCount = 2;
		mesh.SetIndices(lineIdx, MeshTopology.Lines, 0, false);
		mesh.SetIndices(triIdx, MeshTopology.Triangles, 1, false);
		mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
		if (triIdx.Count > 0) cmd.DrawMesh(mesh, Matrix4x4.identity, material, 1, 0);
		if (lineIdx.Count > 0) cmd.DrawMesh(mesh, Matrix4x4.identity, material, 0, 0);
	}
}

/// Draws OverlayGL on the main camera after post-processing.
[Serializable]
public class OverlayPass : CustomPass
{
	protected override void Execute(CustomPassContext ctx)
	{
		var cam = ctx.hdCamera.camera;
		if (cam == null || cam != Camera.main) return;
		OverlayGL.Render(ctx.cmd, cam);
	}
}
