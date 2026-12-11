// "Points": a solid beam rising from every alloy (yellow) and spawn (red)
// marker, so spots under water or among props are easy to find. Drawn each
// frame from the markers as they are now (Graphics.DrawMesh), so it follows
// drags, new markers and deletions with nothing to keep in step. Beams widen
// with distance to stay a few pixels wide when the whole map is in view;
// spawns are drawn wider so they stand out from the alloys around them.
using MapLua;
using UnityEngine;

namespace Sanctuary
{
	public class SanctuaryBeacons : MonoBehaviour
	{
		public static bool Shown { get; private set; }

		static SanctuaryBeacons current;
		Mesh mesh;
		Material alloy, spawn;

		public static void Show(bool on)
		{
			Shown = on;
			if (on && current == null) { current = new GameObject("SanctuaryBeacons").AddComponent<SanctuaryBeacons>(); DontDestroyOnLoad(current.gameObject); }
		}

		static Material Solid(Color c)
		{
			// Built in, so never stripped from a player build.
			var m = new Material(Shader.Find("Hidden/Internal-Colored")) { color = c, hideFlags = HideFlags.HideAndDontSave };
			m.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
			m.SetInt("_ZWrite", 1);
			return m;
		}

		void LateUpdate()
		{
			if (!Shown || !SanctuaryMapLoader.IsActive || MapLuaParser.Current == null) return;
			var chains = MapLuaParser.Current.SaveLuaFile?.Data?.MasterChains;
			if (chains == null || chains.Length == 0 || chains[0].Markers == null) return;
			var cam = CameraControler.Current != null ? CameraControler.Current.Cam : Camera.main;
			if (cam == null) return;

			if (mesh == null)
			{
				var tmp = GameObject.CreatePrimitive(PrimitiveType.Cylinder); // height 2, centred
				mesh = tmp.GetComponent<MeshFilter>().sharedMesh;
				Destroy(tmp);
			}
			if (alloy == null) alloy = Solid(new Color(1f, 0.85f, 0.05f));
			if (spawn == null) spawn = Solid(new Color(0.95f, 0.1f, 0.1f));

			// From the marker to 80 m above it, or above the water if it is under.
			float water = ScmapEditor.Current?.map?.Water != null && ScmapEditor.Current.map.Water.HasWater
				? ScmapEditor.Current.map.Water.Elevation * 0.1f : float.MinValue;
			foreach (var mk in chains[0].Markers)
			{
				Material mat;
				if (mk.MarkerType == SaveLua.Marker.MarkerTypes.Mass) mat = alloy;
				else if (mk.MarkerType == SaveLua.Marker.MarkerTypes.BlankMarker) mat = spawn;
				else continue;

				Vector3 p = mk.MarkerObj != null ? mk.MarkerObj.Tr.position : ScmapEditor.ScmapPosToWorld(mk.position);
				float h = Mathf.Max(p.y, water) + 8f - p.y;
				float r = Mathf.Max(0.15f, Vector3.Distance(cam.transform.position, p) * 0.002f) * (mat == spawn ? 1.8f : 1f);
				var m = Matrix4x4.TRS(p + Vector3.up * (h / 2f), Quaternion.identity, new Vector3(r * 2f, h / 2f, r * 2f));
				Graphics.DrawMesh(mesh, m, mat, 0, cam, 0, null, false, false);
			}
		}
	}
}
