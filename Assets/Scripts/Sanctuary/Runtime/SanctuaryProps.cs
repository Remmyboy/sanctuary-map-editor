// Sanctuary props in the editor: drawn with GPU instancing (no GameObject per
// prop - The Forge has 63,538), painted and erased with a brush, saved back
// as the map's prop groups.
//
// Coordinates: a prop's .sanmap position is Sanctuary world metres (x east,
// z north, origin south-west). The editor shows the map at 1/10 scale with
// world z = (sanZ - Size) / 10, so a prop's display matrix is
// T(x/10, y/10, (z-Size)/10) * R(rotation) * S(scale/10).
using System;
using System.Collections.Generic;
using System.Linq;
using Sanctuary.MapFormat;
using UnityEngine;

namespace Sanctuary
{
	public class SanctuaryProps : MonoBehaviour
	{
		sealed class PropType
		{
			public string BlueprintPath;
			public SanPropBlueprint Blueprint;
			public Mesh Mesh;
			public bool BundleMesh; // owned by a game bundle: never destroyed here
			public Material Material;
			public bool BundleMaterial; // the game's own material: never destroyed here
			public int Handle; // in Renderer
			public readonly List<SanTransform> Transforms = new List<SanTransform>();
			public List<Matrix4x4> Matrices;
			public bool Failed;
		}

		static SanctuaryProps current;
		static readonly Dictionary<string, PropType> types = new Dictionary<string, PropType>(StringComparer.OrdinalIgnoreCase);
		static readonly List<string> order = new List<string>();

		/// True when the props differ from the last load or save; the saver
		/// writes props only then, so an unedited map's prop list is never
		/// rewritten. Each edit gets a new version number and undo puts the
		/// old one back, so undoing to the saved state is clean again.
		public static bool Dirty => version != savedVersion;
		static int version, savedVersion, nextVersion;
		static void Edited() => version = ++nextVersion;
		public static bool Visible = true;

		public static void MarkSaved() => savedVersion = version;
		public static int Count => types.Values.Sum(t => t.Transforms.Count);

		/// Draws every prop with the game's materials (BatchRendererGroup, as
		/// the game does).
		static InstancedBatchRenderer renderer;
		static InstancedBatchRenderer Renderer => renderer ??= new InstancedBatchRenderer();

		static SanctuaryProps Current
		{
			get
			{
				if (current == null) current = new GameObject("SanctuaryProps").AddComponent<SanctuaryProps>();
				return current;
			}
		}

		public static void Clear()
		{
			renderer?.Clear();
			foreach (var t in types.Values)
			{
				if (t.Mesh != null && !t.BundleMesh) Destroy(t.Mesh);
				if (t.Material != null && !t.BundleMaterial) Destroy(t.Material);
			}
			types.Clear();
			order.Clear();
			version = savedVersion = ++nextVersion;
		}

		/// For undo: the lists as they are now (props are never changed in
		/// place, only replaced, so copying the lists is enough).
		public static Action Snapshot()
		{
			var lists = types.ToDictionary(kv => kv.Key, kv => kv.Value.Transforms.ToList(), StringComparer.OrdinalIgnoreCase);
			int v = version;
			return () =>
			{
				foreach (var kv in types)
				{
					var t = kv.Value;
					var want = lists.TryGetValue(kv.Key, out var l) ? l : new List<SanTransform>();
					if (t.Transforms.Count == want.Count && t.Transforms.SequenceEqual(want)) continue;
					t.Transforms.Clear();
					t.Transforms.AddRange(want);
					Rebuild(t);
				}
				version = v;
			};
		}

		/// The prop nearest (x, z) within `maxDistance` metres, if any.
		public static bool Pick(float x, float z, float maxDistance, out string type, out SanTransform prop)
		{
			type = null; prop = null;
			double best = maxDistance * maxDistance;
			foreach (var kv in types)
			{
				if (kv.Value.Failed) continue;
				foreach (var s in kv.Value.Transforms)
				{
					double d = (s.Position.X - x) * (s.Position.X - x) + (s.Position.Z - z) * (s.Position.Z - z);
					if (d < best) { best = d; type = kv.Key; prop = s; }
				}
			}
			return prop != null;
		}

		/// Swaps `old` for `replacement` (same type); false if `old` is gone.
		public static bool Replace(string type, SanTransform old, SanTransform replacement)
		{
			if (!types.TryGetValue(type, out var t)) return false;
			int i = t.Transforms.IndexOf(old);
			if (i < 0) return false;
			t.Transforms[i] = replacement;
			Rebuild(t);
			Edited();
			return true;
		}

		public static bool Remove(string type, SanTransform prop)
		{
			if (!types.TryGetValue(type, out var t) || !t.Transforms.Remove(prop)) return false;
			Rebuild(t);
			Edited();
			return true;
		}

		public static bool Contains(string type, SanTransform prop) =>
			type != null && types.TryGetValue(type, out var t) && t.Transforms.Contains(prop);

		/// Ground height in metres at Sanctuary (x, z).
		public static double GroundAt(double x, double z)
		{
			var terrain = MapScene.Current.Teren;
			var world = new Vector3((float)x / 10f, 0, ((float)z - SanctuaryMapLoader.Size) / 10f);
			return (terrain.SampleHeight(world) + terrain.transform.position.y) * 10.0;
		}

		public static void LoadFromMap(SanMapDocument doc)
		{
			Clear();
			int failed = 0;
			foreach (var g in doc.GetProps())
			{
				var t = Type(g.BlueprintPath);
				t.Transforms.AddRange(g.Transforms);
				if (t.Failed) failed++;
				Rebuild(t);
			}
			Current.enabled = true;
			Debug.Log($"Sanctuary props: {Count} instances of {types.Count} types" + (failed > 0 ? $" ({failed} types could not be loaded and are kept unseen)" : ""));
		}

		/// The groups to save, in the map's original order, new types after.
		public static List<SanMapDocument.PropGroup> Groups() =>
			order.Select(k => types[k]).Where(t => t.Transforms.Count > 0)
				.Select(t => new SanMapDocument.PropGroup { BlueprintPath = t.BlueprintPath, Transforms = t.Transforms.ToList() }).ToList();

		static PropType Type(string blueprintPath)
		{
			if (types.TryGetValue(blueprintPath, out var t)) return t;
			t = new PropType { BlueprintPath = blueprintPath };
			types[blueprintPath] = t;
			order.Add(blueprintPath);
			try { LoadAssets(t); }
			catch (Exception e)
			{
				t.Failed = true;
				Debug.LogWarning("Sanctuary prop " + blueprintPath + ": " + e.Message);
			}
			return t;
		}

		static void LoadAssets(PropType t)
		{
			var bpBytes = SanGamedata.ReadExact(t.BlueprintPath) ?? throw new Exception("blueprint not found");
			t.Blueprint = SanPropBlueprint.Parse(System.Text.Encoding.UTF8.GetString(bpBytes));
			// From the December 2026 builds a blueprint names a Unity model in
			// the game's bundles ("x.fbx#mesh") and a Unity .mat. The mesh's
			// vertices are the ones the old .sanmodel held (same space, same
			// scale), so they draw with the same transforms.
			var bundleMesh = SanGamedata.LoadBundleMesh(t.Blueprint.ModelPath);
			if (bundleMesh != null)
			{
				t.Mesh = bundleMesh;
				t.BundleMesh = true;
				// The game's own material, drawn as the game draws it.
				var game = SanGamedata.LoadGameAsset<Material>(t.Blueprint.MaterialPath);
				if (game != null)
				{
					t.Material = game;
					t.BundleMaterial = true;
					return;
				}
				var bmat = new Material(Shader.Find("Sanctuary/Prop")) { enableInstancing = true, name = t.Blueprint.TpId };
				var baseColor = SanGamedata.LoadBundleMaterialTexture(t.Blueprint.MaterialPath, "_BaseColorMap", out bool alphaTest);
				if (baseColor != null) bmat.SetTexture("_MainTex", baseColor);
				else bmat.SetColor("_Color", new Color(0.42f, 0.40f, 0.37f));
				bmat.SetFloat("_AlphaTest", alphaTest ? 1f : 0f);
				t.Material = bmat;
				return;
			}
			if (t.Blueprint.ModelPath != null && t.Blueprint.ModelPath.Contains("#")) throw new Exception("model not found: " + t.Blueprint.ModelPath);
			var model = SanModel.Read(SanGamedata.ReadExact(t.Blueprint.ModelPath) ?? throw new Exception("model not found: " + t.Blueprint.ModelPath), t.Blueprint.ModelPath);

			var mesh = new Mesh { name = model.Name };
			if (model.VertexCount > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
			var v = new Vector3[model.VertexCount];
			for (int i = 0; i < v.Length; i++) v[i] = new Vector3(model.Vertices[i * 3], model.Vertices[i * 3 + 1], model.Vertices[i * 3 + 2]);
			mesh.vertices = v;
			if (model.Normals.Length == model.Vertices.Length)
			{
				var n = new Vector3[v.Length];
				for (int i = 0; i < n.Length; i++) n[i] = new Vector3(model.Normals[i * 3], model.Normals[i * 3 + 1], model.Normals[i * 3 + 2]);
				mesh.normals = n;
			}
			if (model.Uv.Length == v.Length * 2)
			{
				var uv = new Vector2[v.Length];
				for (int i = 0; i < uv.Length; i++) uv[i] = new Vector2(model.Uv[i * 2], model.Uv[i * 2 + 1]);
				mesh.uv = uv;
			}
			mesh.triangles = model.Triangles;
			if (model.Normals.Length != model.Vertices.Length) mesh.RecalculateNormals();
			mesh.RecalculateBounds();
			t.Mesh = mesh;

			var shader = Shader.Find("Sanctuary/Prop");
			var mat = new Material(shader) { enableInstancing = true, name = t.Blueprint.TpId };
			SanMaterial sm = null;
			var matBytes = SanGamedata.ReadExact(t.Blueprint.MaterialPath);
			if (matBytes != null) sm = SanMaterial.Parse(System.Text.Encoding.UTF8.GetString(matBytes));
			var albedo = sm?.BaseColorMap != null ? SanGamedata.LoadTexture(sm.BaseColorMap, false) : null;
			if (albedo != null) mat.SetTexture("_MainTex", albedo);
			else mat.SetColor("_Color", new Color(0.42f, 0.40f, 0.37f)); // wrecks: the unit shader's maps are not read
			mat.SetFloat("_AlphaTest", sm != null && sm.AlphaTest ? 1f : 0f);
			t.Material = mat;
		}

		static Matrix4x4 Display(SanTransform s)
		{
			float size = SanctuaryMapLoader.Size;
			var pos = new Vector3((float)s.Position.X / 10f, (float)s.Position.Y / 10f, ((float)s.Position.Z - size) / 10f);
			var rot = new Quaternion((float)s.Rotation.X, (float)s.Rotation.Y, (float)s.Rotation.Z, (float)s.Rotation.W);
			if (rot.x == 0 && rot.y == 0 && rot.z == 0 && rot.w == 0) rot = Quaternion.identity;
			var scl = new Vector3((float)s.Scale.X, (float)s.Scale.Y, (float)s.Scale.Z) / 10f;
			return Matrix4x4.TRS(pos, rot.normalized, scl);
		}

		static void Rebuild(PropType t)
		{
			t.Matrices = new List<Matrix4x4>(t.Transforms.Count);
			foreach (var s in t.Transforms) t.Matrices.Add(Display(s));
			if (t.Failed || t.Mesh == null || t.Material == null) return;
			if (t.Handle == 0) t.Handle = Renderer.Add(t.Mesh, new[] { t.Material }, 0, UnityEngine.Rendering.ShadowCastingMode.On);
			Renderer.SetInstances(t.Handle, t.Matrices);
		}

		void Update()
		{
			if (renderer != null) renderer.Visible = Visible && SanctuaryMapLoader.IsActive;
		}

		// ---- editing ----------------------------------------------------

		/// Every prop blueprint in the game's packs, by biome folder.
		public static SortedDictionary<string, List<string>> Catalog()
		{
			var by = new SortedDictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
			foreach (var stem in SanGamedata.StemsWithExtension(".santp"))
			{
				var parts = stem.Split('/');
				string group = parts.Length > 1 ? parts[1] : "Other";
				if (!by.TryGetValue(group, out var l)) by[group] = l = new List<string>();
				l.Add(stem + ".santp");
			}
			foreach (var l in by.Values) l.Sort(StringComparer.OrdinalIgnoreCase);
			return by;
		}

		/// Places `count` props of a type at random within `radius` metres of
		/// (x, z), on the ground, with random heading and the blueprint's
		/// random scale range. With `symmetric`, each one is also placed at
		/// its images under the Symmetry menu (counted once).
		public static int Paint(string blueprintPath, float x, float z, float radius, int count, System.Random rng, bool symmetric = false)
		{
			var t = Type(blueprintPath);
			if (t.Failed) return 0;
			int placed = 0;
			for (int i = 0; i < count; i++)
			{
				double a = rng.NextDouble() * Math.PI * 2, r = radius * Math.Sqrt(rng.NextDouble());
				double px = x + Math.Cos(a) * r, pz = z + Math.Sin(a) * r;
				if (px < 0 || pz < 0 || px > SanctuaryMapLoader.Size || pz > SanctuaryMapLoader.Size) continue;
				double yaw = rng.NextDouble() * 360;
				double s = t.Blueprint.ScaleMin + rng.NextDouble() * (t.Blueprint.ScaleMax - t.Blueprint.ScaleMin);
				var prop = Make(px, pz, yaw, s);
				if (symmetric) t.Transforms.AddRange(WithSymmetry(prop));
				else t.Transforms.Add(prop);
				placed++;
			}
			if (placed > 0) { Rebuild(t); Edited(); }
			return placed;
		}

		/// Places one prop at (x, z) on the ground, heading `yaw` degrees and
		/// uniform `scale`, and its images under the Symmetry menu when
		/// `symmetric`; returns the one at (x, z), or null.
		public static SanTransform Place(string blueprintPath, double x, double z, double yaw, double scale, bool symmetric)
		{
			var t = Type(blueprintPath);
			if (t.Failed || x < 0 || z < 0 || x > SanctuaryMapLoader.Size || z > SanctuaryMapLoader.Size) return null;
			var prop = Make(x, z, yaw, scale);
			if (symmetric) t.Transforms.AddRange(WithSymmetry(prop));
			else t.Transforms.Add(prop);
			Rebuild(t);
			Edited();
			return prop;
		}

		static SanTransform Make(double x, double z, double yawDegrees, double scale)
		{
			double half = yawDegrees * Math.PI / 360;
			return new SanTransform
			{
				Position = new SanVec3(Math.Round(x, 3), Math.Round(GroundAt(x, z), 3), Math.Round(z, 3)),
				Rotation = new SanQuat(0, Math.Round(Math.Sin(half), 7), 0, Math.Round(Math.Cos(half), 7)),
				Scale = new SanVec3(Math.Round(scale, 4), Math.Round(scale, 4), Math.Round(scale, 4)),
			};
		}

		/// `prop` and its images under the Symmetry menu, `prop` first, each
		/// on the ground there. An image that lands on one already in the list
		/// (on a mirror line) or off the map is left out. A mirrored image is
		/// turned to match, not flipped: props are never drawn inside out.
		public static List<SanTransform> WithSymmetry(SanTransform prop)
		{
			var list = new List<SanTransform> { prop };
			var p = new Vector2((float)prop.Position.X, (float)prop.Position.Z);
			var rot = new Quaternion((float)prop.Rotation.X, (float)prop.Rotation.Y, (float)prop.Rotation.Z, (float)prop.Rotation.W);
			if (rot.x == 0 && rot.y == 0 && rot.z == 0 && rot.w == 0) rot = Quaternion.identity;
			var fwd = rot.normalized * Vector3.forward;
			var images = SanctuarySculpt.Images();
			for (int i = 1; i < images.Count; i++)
			{
				var q = SanctuarySculpt.ToImage(images[i], p);
				if (q.x < 0 || q.y < 0 || q.x > SanctuaryMapLoader.Size || q.y > SanctuaryMapLoader.Size) continue;
				if (list.Any(o => (o.Position.X - q.x) * (o.Position.X - q.x) + (o.Position.Z - q.y) * (o.Position.Z - q.y) < 0.25)) continue;
				var f = images[i].Apply(new Vector2(fwd.x, fwd.z));
				double yaw = Math.Atan2(f.x, f.y) * 180 / Math.PI;
				list.Add(Make(q.x, q.y, yaw, prop.Scale.Y));
			}
			return list;
		}

		/// The blueprint's scale range, and the mesh's height and footprint
		/// radius in metres at scale 1; false if the type can't be loaded.
		public static bool Info(string blueprintPath, out float scaleMin, out float scaleMax, out float height, out float radius)
		{
			scaleMin = scaleMax = 1; height = radius = 0;
			var t = Type(blueprintPath);
			if (t.Failed || t.Blueprint == null) return false;
			scaleMin = (float)t.Blueprint.ScaleMin; scaleMax = (float)t.Blueprint.ScaleMax;
			if (scaleMax < scaleMin) scaleMax = scaleMin;
			if (t.Mesh != null)
			{
				var b = t.Mesh.bounds;
				height = b.max.y;
				radius = Mathf.Max(Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x)), Mathf.Max(Mathf.Abs(b.min.z), Mathf.Abs(b.max.z)));
			}
			return true;
		}

		/// The mesh and material a type draws with (for its thumbnail).
		public static bool Assets(string blueprintPath, out Mesh mesh, out Material material)
		{
			var t = Type(blueprintPath);
			mesh = t.Mesh; material = t.Material;
			return !t.Failed && mesh != null && material != null;
		}

		/// Removes every prop (of any type, or only `onlyType`) within
		/// `radius` metres of (x, z), and with `symmetric` within `radius`
		/// of each image of (x, z) under the Symmetry menu.
		public static int Erase(float x, float z, float radius, string onlyType = null, bool symmetric = false)
		{
			var centres = new List<Vector2> { new Vector2(x, z) };
			if (symmetric)
			{
				var images = SanctuarySculpt.Images();
				for (int i = 1; i < images.Count; i++) centres.Add(SanctuarySculpt.ToImage(images[i], centres[0]));
			}
			int removed = 0;
			double r2 = radius * radius;
			foreach (var t in types.Values)
			{
				if (onlyType != null && !string.Equals(onlyType, t.BlueprintPath, StringComparison.OrdinalIgnoreCase)) continue;
				int before = t.Transforms.Count;
				t.Transforms.RemoveAll(s => centres.Any(c => (s.Position.X - c.x) * (s.Position.X - c.x) + (s.Position.Z - c.y) * (s.Position.Z - c.y) <= r2));
				if (t.Transforms.Count != before) { removed += before - t.Transforms.Count; Rebuild(t); }
			}
			if (removed > 0) Edited();
			return removed;
		}

		/// Removes every prop (x, z) for which `inside` is true; returns how many.
		public static int RemoveWhere(Func<double, double, bool> inside)
		{
			int removed = 0;
			foreach (var t in types.Values)
			{
				int before = t.Transforms.Count;
				t.Transforms.RemoveAll(s => inside(s.Position.X, s.Position.Z));
				if (t.Transforms.Count != before) { removed += before - t.Transforms.Count; Rebuild(t); }
			}
			if (removed > 0) Edited();
			return removed;
		}

		/// Adds props of one type as they are (positions already on the ground).
		public static int AddMany(string blueprintPath, IEnumerable<SanTransform> transforms)
		{
			var t = Type(blueprintPath);
			if (t.Failed) return 0;
			int before = t.Transforms.Count;
			t.Transforms.AddRange(transforms);
			int added = t.Transforms.Count - before;
			if (added > 0) { Rebuild(t); Edited(); }
			return added;
		}

		/// Puts every prop (x, z) for which `inside` is true back on the ground,
		/// after the ground under it moved. Props are replaced, not changed in
		/// place, so an undo snapshot taken earlier keeps the old ones.
		public static int Reseat(Func<double, double, bool> inside)
		{
			int moved = 0;
			foreach (var t in types.Values)
			{
				bool any = false;
				for (int i = 0; i < t.Transforms.Count; i++)
				{
					var s = t.Transforms[i];
					if (!inside(s.Position.X, s.Position.Z)) continue;
					double y = Math.Round(GroundAt(s.Position.X, s.Position.Z), 3);
					if (Math.Abs(y - s.Position.Y) < 0.001) continue;
					t.Transforms[i] = new SanTransform { Position = new SanVec3(s.Position.X, y, s.Position.Z), Rotation = s.Rotation, Scale = s.Scale };
					any = true; moved++;
				}
				if (any) Rebuild(t);
			}
			if (moved > 0) Edited();
			return moved;
		}
	}
}
