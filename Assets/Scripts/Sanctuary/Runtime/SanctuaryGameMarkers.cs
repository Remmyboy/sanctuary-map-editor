// Alloy spots, spawn points and the map's decals drawn with the game's own
// assets, named by the game's own data (SanctuaryGameTemplates) and loaded
// from its bundles:
// - Alloy and spawn markers show the game's strategic icons (the alloy
//   spot's "alloy_spot", the commander's) as the editor's selectable marker,
//   kept the same size on screen as before (Marker2D).
// - Each alloy marker also gets the game's resource spot as the game builds
//   it (ResourceSpotTemplateLoader.CreateResourceSpotPrefab): the alloy
//   marker template's meshes and the alloy_spot decal, at the game's scale
//   (mapUtils.lua creates spots at scale 2).
// - Every decal in the map's "decals" list is drawn as the game draws it
//   (TxRenderSystem_UpdateDecals): an HDRP DecalProjector with the
//   .sandecal's material, size times the absolute scale, scale invariant.
// Positions are read from the markers and the map every frame, so drags,
// new markers, deletions and decal edits show at once.
using System.Collections.Generic;
using MapLua;
using Markers;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace Sanctuary
{
	public class SanctuaryGameMarkers : MonoBehaviour
	{
		/// The game's own scale for a resource spot (mapUtils.lua).
		const float SpotScale = 2f;
		/// Spawn icons' team colour: maps have no fixed colour per army (the
		/// lobby picks them), so one editor colour.
		static readonly Color SpawnColour = new Color(0.85f, 0.12f, 0.1f);

		static SanctuaryGameMarkers current;

		const string AlloyIconsPref = "SanctuaryAlloyIcons";
		static Material alloyIcon;

		/// Whether the alloy markers' floating icons are drawn (the top bar's
		/// Icons switch). Hidden icons can still be clicked to select.
		public static bool AlloyIcons
		{
			get => PlayerPrefs.GetInt(AlloyIconsPref, 1) == 1;
			set
			{
				PlayerPrefs.SetInt(AlloyIconsPref, value ? 1 : 0);
				if (alloyIcon != null) alloyIcon.SetFloat("_Opacity", value ? 1 : 0);
			}
		}
		static bool applied;

		struct Part { public Mesh Mesh; public Material Material; public Matrix4x4 Local; }
		readonly List<Part> spotParts = new List<Part>();
		SanctuaryGameTemplates.DecalInfo spotDecal;
		readonly List<DecalProjector> projectors = new List<DecalProjector>();
		Transform projectorRoot;

		/// Swaps the alloy and spawn marker graphics for the game's icons and
		/// starts drawing spots and decals. Call before the markers are
		/// created. Leaves the editor's own graphics when the game's data or
		/// assets can't be found.
		public static void Apply()
		{
			if (current == null)
			{
				current = new GameObject("SanctuaryGameMarkers").AddComponent<SanctuaryGameMarkers>();
				DontDestroyOnLoad(current.gameObject);
				current.LoadSpot();
			}
			if (!applied && MarkersControler.Current != null)
			{
				applied = true;
				var alloys = SanctuaryGameTemplates.Alloys;
				var mass = MarkersControler.GetPropByType(SaveLua.Marker.MarkerTypes.Mass);
				if (alloys?.StrategicIcon != null && mass != null && mass.mType == SaveLua.Marker.MarkerTypes.Mass)
					UseIcon(mass, SanctuaryGameTemplates.StrategicIconsFolder + alloys.StrategicIcon + ".png", true);
				var commander = SanctuaryGameTemplates.CommanderIcon;
				if (commander != null && MarkersControler.Current.SpawnGraphic != null)
					UseIcon(MarkersControler.Current.SpawnGraphic, commander, false);
			}
		}

		static Mesh quad;

		/// A unit quad (corners at ±0.5) whose bounds are a unit cube, so the
		/// marker's box collider (sized from the mesh bounds) can be clicked
		/// from any side; the shader turns it to the camera.
		static Mesh Quad
		{
			get
			{
				if (quad != null) return quad;
				quad = new Mesh { name = "StrategicIconQuad", hideFlags = HideFlags.HideAndDontSave };
				quad.vertices = new[] { new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f), new Vector3(0.5f, 0.5f), new Vector3(-0.5f, 0.5f) };
				quad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
				quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
				quad.bounds = new Bounds(Vector3.zero, Vector3.one);
				return quad;
			}
		}

		static void UseIcon(MarkersControler.MarkerPropGraphic graphic, string iconPath, bool resource)
		{
			var tex = SanGamedata.LoadGameAsset<Texture2D>(iconPath);
			var shader = Shader.Find("Hidden/Sanctuary/StrategicIcon");
			if (tex == null || shader == null) { Debug.LogWarning("Strategic icon " + iconPath + " not found; keeping the editor's marker"); return; }
			var mat = new Material(shader) { name = "StrategicIcon " + Path(iconPath), hideFlags = HideFlags.HideAndDontSave };
			mat.SetTexture("_MainTex", tex);
			mat.SetColor("_TeamColor", SpawnColour);
			mat.SetFloat("_Resource", resource ? 1 : 0);
			if (resource) { alloyIcon = mat; mat.SetFloat("_Opacity", AlloyIcons ? 1 : 0); }
			if (resource)
			{
				// The glow colours of the game's resource icon material.
				var game = SanGamedata.LoadGameAsset<Material>("Shaders/StrategicIcons/Materials/Icon_Resource.mat");
				if (game != null)
				{
					if (game.HasProperty("_ColorNormal")) mat.SetColor("_ColorNormal", game.GetColor("_ColorNormal"));
					if (game.HasProperty("_ColorGlow")) mat.SetColor("_ColorGlow", game.GetColor("_ColorGlow"));
					if (game.HasProperty("_GlowSpeed")) mat.SetFloat("_GlowSpeed", game.GetFloat("_GlowSpeed"));
				}
			}
			graphic.SharedMesh = Quad;
			graphic.SharedMaterial = mat;
			UseUiIcon(graphic, tex, resource ? mat.GetColor("_ColorNormal") : SpawnColour);
		}

		/// The Markers panel's create buttons and marker lists show the same
		/// game icon. The lists read graphic.Icon when they fill; the buttons
		/// are fixed scene images, so every image showing the old sprite gets
		/// the new one. The game's icons are white shapes its shader colours,
		/// so the image is coloured the same way.
		static void UseUiIcon(MarkersControler.MarkerPropGraphic graphic, Texture2D tex, Color colour)
		{
			var old = graphic.Icon;
			var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
			sprite.name = tex.name;
			graphic.Icon = sprite;
			if (old == null) return;
			colour.a = 1;
			foreach (var img in Object.FindObjectsByType<UnityEngine.UI.Image>(FindObjectsInactive.Include, FindObjectsSortMode.None))
				if (img.sprite == old) { img.sprite = sprite; img.color = colour; img.preserveAspect = true; }
		}

		static string Path(string p) => System.IO.Path.GetFileNameWithoutExtension(p);

		void LoadSpot()
		{
			var alloys = SanctuaryGameTemplates.Alloys;
			if (alloys == null) { Debug.LogWarning("The game's resource spot data (lua/common/resourceSpot.lua) was not found"); return; }
			foreach (var r in SanctuaryGameTemplates.MarkerTemplate(alloys.MarkerTemplate))
			{
				var mesh = SanGamedata.LoadBundleMesh(r.Mesh);
				var mat = SanGamedata.LoadGameAsset<Material>(r.Material);
				if (mesh == null || mat == null) { Debug.LogWarning($"Alloy marker part {r.Mesh} / {r.Material} not in the game's bundles"); continue; }
				spotParts.Add(new Part { Mesh = mesh, Material = mat, Local = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(r.LocalRotation), Vector3.one * r.LocalScale) });
			}
			spotDecal = SanctuaryGameTemplates.Decal(alloys.Decal);
		}

		DecalProjector Projector(int i)
		{
			if (projectorRoot == null) { projectorRoot = new GameObject("Decals (game)").transform; projectorRoot.SetParent(transform, false); }
			while (projectors.Count <= i)
			{
				var go = new GameObject("Decal");
				go.SetActive(false); // enabled by Set, once it has a material
				go.transform.SetParent(projectorRoot, false);
				var p = go.AddComponent<DecalProjector>();
				p.scaleMode = DecalScaleMode.ScaleInvariant;
				p.pivot = Vector3.zero;
				projectors.Add(p);
			}
			return projectors[i];
		}

		static void Set(DecalProjector p, SanctuaryGameTemplates.DecalInfo d, Vector3 position, Quaternion rotation, Vector3 size)
		{
			if (p.material != d.Material) p.material = d.Material;
			p.transform.SetPositionAndRotation(position, rotation);
			p.size = size;
			p.fadeFactor = d.FadeFactor;
			p.fadeScale = d.FadeStart;
			p.drawDistance = d.DrawDistance * SanctuaryHdrpTerrain.WorldScale;
			if (!p.gameObject.activeSelf) p.gameObject.SetActive(true);
		}

		void LateUpdate()
		{
			int used = 0;
			if (SanctuaryMapLoader.IsActive && MapLuaParser.Current != null)
			{
				float s = SanctuaryHdrpTerrain.WorldScale;
				var cam = CameraControler.Current != null ? CameraControler.Current.Cam : Camera.main;

				// Resource spots on the alloy markers. They are part of the map as
				// the game draws it, so they show even when the marker layer doesn't.
				var chains = MapLuaParser.Current.SaveLuaFile?.Data?.MasterChains;
				if (chains != null && chains.Length > 0 && chains[0].Markers != null)
					foreach (var mk in chains[0].Markers)
					{
						if (mk.MarkerType != SaveLua.Marker.MarkerTypes.Mass || mk.MarkerObj == null) continue;
						var p = mk.MarkerObj.Tr.position;
						var world = Matrix4x4.TRS(p, Quaternion.identity, Vector3.one * (SpotScale * s));
						foreach (var part in spotParts)
							Graphics.DrawMesh(part.Mesh, world * part.Local, part.Material, 0, cam, 0, null, false, false);
						if (spotDecal != null)
							Set(Projector(used++), spotDecal, p, Quaternion.LookRotation(Vector3.down, Vector3.forward), Vector3.one * (SpotScale * s));
					}

				// The map's own decals.
				float length = SanctuaryMapLoader.Size;
				foreach (var (path, pos, rot, scale) in SanctuaryDecals.Transforms())
				{
					var d = SanctuaryGameTemplates.Decal(path);
					if (d == null) continue;
					var at = new Vector3(pos.x * s, pos.y * s, (pos.z - length) * s);
					var size = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)) * s;
					Set(Projector(used++), d, at, rot, size);
				}
			}
			for (int i = used; i < projectors.Count; i++)
				if (projectors[i].gameObject.activeSelf) projectors[i].gameObject.SetActive(false);
		}
	}
}
