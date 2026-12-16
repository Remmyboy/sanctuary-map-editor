// Thumbnails of prop types for the Props panel: each type's mesh, with the
// game's material, rendered once by a camera of its own (the map's lights
// and exposure, nothing else in view) and kept. At most one is rendered a
// frame, so opening a long list doesn't stall the editor.
//
// The model is shown for an instant high above the middle of the map: inside
// the playable area, so the map's look applies as it does to the map itself,
// and on a layer no other camera draws.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace Sanctuary
{
	public class SanctuaryPropPreview : MonoBehaviour
	{
		public const int Px = 96;
		const int Layer = 30;

		static SanctuaryPropPreview current;
		static readonly Dictionary<string, RenderTexture> done = new Dictionary<string, RenderTexture>(System.StringComparer.OrdinalIgnoreCase);
		static readonly HashSet<string> failed = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
		static readonly List<string> queue = new List<string>();

		Camera cam;
		GameObject model;
		MeshFilter filter;
		MeshRenderer meshRenderer;

		/// The thumbnail of a prop type, or null while it waits its turn (or
		/// if the type can't be drawn: then `Failed`).
		public static Texture Get(string blueprintPath)
		{
			if (done.TryGetValue(blueprintPath, out var rt) && rt != null && rt.IsCreated()) return rt;
			if (failed.Contains(blueprintPath)) return null;
			if (current == null) current = new GameObject("SanctuaryPropPreview").AddComponent<SanctuaryPropPreview>();
			if (!queue.Contains(blueprintPath)) queue.Add(blueprintPath);
			return null;
		}

		public static bool Failed(string blueprintPath) => failed.Contains(blueprintPath);

		/// Asks for the newest requests first (the rows on screen now).
		public static void Forget(string blueprintPath) => queue.Remove(blueprintPath);

		void LateUpdate()
		{
			if (queue.Count == 0 || !SanctuaryMapLoader.IsActive) return;
			string bp = queue[queue.Count - 1];
			queue.RemoveAt(queue.Count - 1);
			try
			{
				if (!Render(bp)) failed.Add(bp);
			}
			catch (System.Exception e)
			{
				failed.Add(bp);
				Debug.LogWarning("Sanctuary prop preview " + bp + ": " + e.Message);
			}
		}

		bool Render(string bp)
		{
			if (!SanctuaryProps.Assets(bp, out var mesh, out var material)) return false;
			Setup();

			var rt = new RenderTexture(Px, Px, 24, RenderTextureFormat.ARGB32) { name = "prop preview", antiAliasing = 1 };
			rt.Create();

			// Mesh units are metres; the map is drawn at 1/10 scale.
			const float scale = 0.1f;
			var b = mesh.bounds;
			float half = scale * 0.5f * b.size.magnitude;
			if (half <= 0) half = 0.1f;
			var centre = new Vector3(SanctuaryMapLoader.Size / 20f, 150f, -SanctuaryMapLoader.Size / 20f);
			model.transform.SetPositionAndRotation(centre - b.center * scale, Quaternion.identity);
			model.transform.localScale = Vector3.one * scale;
			filter.sharedMesh = mesh;
			var mats = new Material[Mathf.Max(1, mesh.subMeshCount)];
			for (int i = 0; i < mats.Length; i++) mats[i] = material;
			meshRenderer.sharedMaterials = mats;

			// From the south-east, a little above: how props are seen in game.
			float fov = 30f;
			float dist = half / Mathf.Sin(fov * 0.5f * Mathf.Deg2Rad) * 1.05f;
			var dir = Quaternion.Euler(28f, -35f, 0) * Vector3.forward;
			cam.fieldOfView = fov;
			cam.nearClipPlane = Mathf.Max(0.001f, dist - half * 1.5f);
			cam.farClipPlane = dist + half * 1.5f;
			cam.transform.SetPositionAndRotation(centre - dir * dist, Quaternion.LookRotation(dir));
			cam.targetTexture = rt;

			model.SetActive(true);
			try
			{
				var request = new RenderPipeline.StandardRequest { destination = rt };
				if (RenderPipeline.SupportsRenderRequest(cam, request)) RenderPipeline.SubmitRenderRequest(cam, request);
				else cam.Render();
			}
			finally
			{
				model.SetActive(false);
				cam.targetTexture = null;
			}
			if (done.TryGetValue(bp, out var old) && old != null) old.Release();
			done[bp] = rt;
			return true;
		}

		void Setup()
		{
			if (cam != null) return;
			var go = new GameObject("prop preview camera");
			go.transform.SetParent(transform, false);
			cam = go.AddComponent<Camera>();
			cam.enabled = false;
			cam.cullingMask = 1 << Layer;
			cam.clearFlags = CameraClearFlags.SolidColor;
			cam.allowHDR = true;
			var hd = go.AddComponent<HDAdditionalCameraData>();
			hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
			hd.backgroundColorHDR = new Color(0.16f, 0.17f, 0.19f, 1f);
			hd.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
			hd.volumeLayerMask = -1;

			model = new GameObject("prop preview model") { layer = Layer };
			model.transform.SetParent(transform, false);
			filter = model.AddComponent<MeshFilter>();
			meshRenderer = model.AddComponent<MeshRenderer>();
			meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
			meshRenderer.receiveShadows = false;
			model.SetActive(false);
		}

		/// Meshes and materials change with the game data, not the map, so
		/// thumbnails are kept across map loads.
		void OnDestroy()
		{
			foreach (var rt in done.Values) if (rt != null) rt.Release();
			done.Clear();
		}
	}
}
