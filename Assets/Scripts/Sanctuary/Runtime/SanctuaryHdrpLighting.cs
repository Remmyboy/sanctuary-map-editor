// The map's lighting as the game sets it up: the sun (MapManager.prefab's
// Sun, then SetLightToMap), the sky light, the MapProfile volume
// (SetMapVolume: fog, exposure, HDRI sky, PlayableAreaFog), the shadow
// volume (MapShadows), the reflection probe and fog of war.
//
// Distances are in the editor's units: the game's metres times
// SanctuaryHdrpTerrain.WorldScale. Exposure, light and sky values don't
// depend on scale and are used as they are.
using System;
using Newtonsoft.Json.Linq;
using Sanctuary.MapFormat;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace Sanctuary
{
	public static class SanctuaryHdrpLighting
	{
		const float S = SanctuaryHdrpTerrain.WorldScale;

		static Volume mapVolume, shadowVolume;
		static VolumeProfile mapProfile, shadowProfile;
		static Light skyLight, sunLight;

		/// The map's sun: a light made for HDRP (the scene's old sun is a
		/// built-in pipeline light, which HDRP doesn't light the terrain with).
		public static Light Sun => sunLight;
		static HDAdditionalReflectionData probe;
		static bool fogOfWar;
		static Vector4 fowProjection = new Vector4(0, 0, 1, 1); // (x0, z0, width, length) of the map, editor units

		public static bool FogOfWarOn => fogOfWar;

		/// Sets up the camera, sun and volumes once (the scene was made for
		/// the built-in pipeline).
		static void EnsureScene()
		{
			if (mapVolume != null) return;
			if (Array.IndexOf(Environment.GetCommandLineArgs(), "-hdrpdepth") >= 0)
			{
				var dbg = new GameObject("Sanctuary Depth Debug");
				var cpv = dbg.AddComponent<CustomPassVolume>();
				cpv.isGlobal = true;
				cpv.injectionPoint = CustomPassInjectionPoint.AfterPostProcess;
				cpv.targetCamera = Camera.main;
				var fs = (FullScreenCustomPass)cpv.AddPassOfType<FullScreenCustomPass>();
				fs.fullscreenPassMaterial = new Material(Resources.Load<Shader>("Shaders/Debug/DepthDebug"));
				fs.materialPassName = "DepthDebug";
				if (Array.IndexOf(Environment.GetCommandLineArgs(), "-hdrpdepthpre") >= 0)
				{
					cpv.injectionPoint = CustomPassInjectionPoint.BeforePostProcess;
					fs.fullscreenPassMaterial.SetFloat("_Gain", 1f);
				}
			}
			var cam = Camera.main;
			if (cam != null)
			{
				var hcd = cam.GetComponent<HDAdditionalCameraData>() ?? cam.gameObject.AddComponent<HDAdditionalCameraData>();
				hcd.antialiasing = HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing; // MainCamera.prefab
				hcd.SMAAQuality = HDAdditionalCameraData.SMAAQualityLevel.High;
				// HDRP can't stack cameras, so the lines the old LinesCamera drew go through OverlayPass.
				var ov = new GameObject("Sanctuary Overlay");
				UnityEngine.Object.DontDestroyOnLoad(ov);
				var ovv = ov.AddComponent<CustomPassVolume>();
				ovv.isGlobal = true;
				ovv.injectionPoint = CustomPassInjectionPoint.AfterPostProcess;
				ovv.targetCamera = cam;
				ovv.AddPassOfType<TerrainOverlayPass>();
				ovv.AddPassOfType<OverlayPass>();
			}

			var go = new GameObject("Sanctuary HDRP");
			UnityEngine.Object.DontDestroyOnLoad(go);
			var baseProfile = Resources.Load<VolumeProfile>("Volumes/MapProfile");
			mapProfile = UnityEngine.Object.Instantiate(baseProfile);
			mapVolume = go.AddComponent<Volume>();
			mapVolume.isGlobal = true;
			mapVolume.priority = 10; // MapManager.prefab's MapVolume
			mapVolume.sharedProfile = mapProfile;
			ScaleDefaults(mapProfile);
			if (mapProfile.TryGet(out Fog f0))
			{
				f0.depthExtent.Override(f0.depthExtent.value * S);
				f0.mipFogNear.Override(f0.mipFogNear.value * S);
				f0.mipFogFar.Override(f0.mipFogFar.value * S);
			}
			DisableFromArgs();

			var sgo = new GameObject("Shadows");
			sgo.transform.SetParent(go.transform);
			shadowProfile = UnityEngine.Object.Instantiate(Resources.Load<VolumeProfile>("Volumes/ShadowVolume"));
			shadowVolume = sgo.AddComponent<Volume>();
			shadowVolume.isGlobal = true;
			shadowVolume.priority = 1000;
			shadowVolume.sharedProfile = shadowProfile;

			var old = MapScene.Current != null ? MapScene.Current.Sun : null;
			if (old != null) old.enabled = false;
			// The old procedural sky dome: the map's HDRI sky replaces it, and
			// drawn from above it gave the fog the wrong depths.
			var dome = MapScene.Current != null && MapScene.Current.Skybox != null ? MapScene.Current.Skybox.GetComponent<Renderer>() : null;
			if (dome != null) dome.enabled = false;
			var sgo2 = new GameObject("Sun");
			sgo2.transform.SetParent(go.transform);
			sunLight = sgo2.AddComponent<Light>();
			sunLight.type = LightType.Directional;
			sgo2.AddComponent<HDAdditionalLightData>();

			var lgo = new GameObject("Sky Light");
			lgo.transform.SetParent(go.transform);
			lgo.transform.rotation = Quaternion.Euler(90, 0, 0);
			skyLight = lgo.AddComponent<Light>();
			skyLight.type = LightType.Point;
			skyLight.range = 8192 * S;
			skyLight.shadows = LightShadows.None;
			lgo.AddComponent<HDAdditionalLightData>();
			lgo.SetActive(false);

			var pgo = new GameObject("Reflection Probe");
			pgo.transform.SetParent(go.transform);
			pgo.AddComponent<ReflectionProbe>();
			probe = pgo.AddComponent<HDAdditionalReflectionData>();
			probe.mode = ProbeSettings.Mode.Realtime;
			probe.realtimeMode = ProbeSettings.RealtimeMode.OnDemand;
			probe.influenceVolume.shape = InfluenceShape.Box;
		}

		/// Debugging: -disable fog,paf,ao,contact,bloom,vignette,sun,sky,exposure
		/// turns those effects off, to measure what each adds.
		static void DisableFromArgs()
		{
			var args = Environment.GetCommandLineArgs();
			int i = Array.IndexOf(args, "-disable");
			if (i < 0 || i + 1 >= args.Length) return;
			foreach (var name in args[i + 1].Split(','))
			{
				switch (name.Trim().ToLowerInvariant())
				{
					case "fog": Off<Fog>(); break;
					case "paf": Off<PlayableAreaFog>(); break;
					case "ao": Off<ScreenSpaceAmbientOcclusion>(); break;
					case "contact": Off<ContactShadows>(); break;
					case "bloom": Off<Bloom>(); break;
					case "vignette": Off<Vignette>(); break;
					case "sky": Disabled.Add("sky"); break;
					case "sun": Disabled.Add("sun"); break;
					case "shadows": Disabled.Add("shadows"); break;
				}
			}
		}

		static readonly System.Collections.Generic.HashSet<string> Disabled = new System.Collections.Generic.HashSet<string>();

		static void Off<T>() where T : VolumeComponent
		{
			var c = mapProfile.TryGet(out T t) ? t : mapProfile.Add<T>();
			c.active = false;
			if (c is Fog fg) { fg.enabled.Override(false); c.active = true; }
			if (c is ScreenSpaceAmbientOcclusion ao) { ao.intensity.Override(0); c.active = true; }
			if (c is ContactShadows cs) { cs.enable.Override(false); c.active = true; }
			if (c is Bloom b) { b.intensity.Override(0); c.active = true; }
			if (c is Vignette v) { v.intensity.Override(0); c.active = true; }
		}

		/// The default profile's screen-space effects work in metres; the map
		/// volume overrides them at the editor's scale.
		static void ScaleDefaults(VolumeProfile p)
		{
			var defaults = Resources.Load<VolumeProfile>("Volumes/HDRPDefaultSettings");
			if (defaults == null) return;
			if (defaults.TryGet(out ScreenSpaceAmbientOcclusion dao))
			{
				var ao = p.TryGet(out ScreenSpaceAmbientOcclusion a) ? a : p.Add<ScreenSpaceAmbientOcclusion>();
				ao.radius.Override(dao.radius.value * S);
			}
			if (defaults.TryGet(out ContactShadows dcs))
			{
				var cs = p.TryGet(out ContactShadows c) ? c : p.Add<ContactShadows>();
				cs.length.Override(dcs.length.value * S);
				cs.maxDistance.Override(dcs.maxDistance.value * S);
				cs.fadeDistance.Override(dcs.fadeDistance.value * S);
				cs.minDistance.Override(dcs.minDistance.value * S);
				cs.fadeInDistance.Override(dcs.fadeInDistance.value * S);
			}
		}

		/// Re-applies every lighting value from the map (after load and after
		/// the Lighting window changes one).
		public static void Apply(SanMapDocument m)
		{
			if (m == null) return;
			EnsureScene();
			var J = m.Json;
			var ed = MapScene.Current;
			float width = m.Width, length = m.Length, height = m.Height;

			// ---- sun: MapManager.prefab's Sun, then SetLightToMap
			var sun = sunLight;
			if (sun != null)
			{
				var sd = sun.GetComponent<HDAdditionalLightData>() ?? sun.gameObject.AddComponent<HDAdditionalLightData>();
				sun.type = LightType.Directional;
				float da = F(J, "sunDA", 45);
				var args = Environment.GetCommandLineArgs();
				int ai = Array.IndexOf(args, "-sunda");
				if (ai >= 0 && ai + 1 < args.Length) float.TryParse(args[ai + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out da);
				float ra = F(J, "sunRA", 0);
				int ri = Array.IndexOf(args, "-sunra");
				if (ri >= 0 && ri + 1 < args.Length) float.TryParse(args[ri + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out ra);
				sun.transform.rotation = Quaternion.Euler(da, ra, 0);
				sun.lightUnit = LightUnit.Lux;
				sun.intensity = F(J, "sunIntensity", 80000);
				sun.useColorTemperature = true;
				sun.color = Col(J["sunTint"], Color.white);
				sun.colorTemperature = F(J, "sunTemperature", 6303);
				sd.angularDiameter = F(J, "sunAngularDiameter", 0.5f);
				sd.volumetricDimmer = F(J, "sunVolumetricsMultiplier", 6.7f);
				sd.volumetricShadowDimmer = F(J, "sunVolumetricsShadowDimer", 1);
				sun.shadows = Disabled.Contains("shadows") ? LightShadows.None : LightShadows.Soft;
				sd.SetShadowResolutionOverride(true);
				sd.SetShadowResolution(4096); // ClientEngine.SetShadowQuality, High
				sd.useContactShadow.useOverride = true;
				sd.useContactShadow.@override = true;
				sun.enabled = !Disabled.Contains("sun");
				sun.shadowNormalBias = 0.75f;
				sun.shadowBias = 0.5f;
				// for the editor's own fallback shaders (Sanctuary/Prop)
				var sunLin = (sun.color.linear * Mathf.CorrelatedColorTemperatureToRGB(sun.colorTemperature)) * sun.intensity;
				Shader.SetGlobalVector("_SanHdrpSunDir", -sun.transform.forward);
				Shader.SetGlobalVector("_SanHdrpSunLux", sunLin);
				Shader.SetGlobalVector("_SanHdrpAmbient", sunLin * 0.3f);
			}

			// ---- sky light: a point light, on from intensity 1
			float skyI = F(J, "skylightIntensity", 0);
			skyLight.gameObject.SetActive(skyI >= 1 && !Disabled.Contains("sky"));
			skyLight.transform.position = new Vector3(2048, 512, 2048 - length) * S;
			skyLight.lightUnit = LightUnit.Candela;
			skyLight.intensity = skyI;
			skyLight.useColorTemperature = true;
			skyLight.color = Col(J["skylightTint"], Color.white);
			skyLight.colorTemperature = F(J, "skylightTemperature", 9035);

			// ---- volume: SetMapVolume, UpdateSceneSkybox
			var p = mapProfile;
			if (p.TryGet(out Fog fog))
			{
				fog.meanFreePath.value = F(J, "fogAttenuationDistance", fog.meanFreePath.value / S) * S;
				fog.baseHeight.value = F(J, "fogBaseHeight", fog.baseHeight.value / S) * S;
				fog.maximumHeight.value = F(J, "fogMaximumHeight", fog.maximumHeight.value / S) * S;
				fog.maxFogDistance.value = F(J, "fogMaximumDistance", fog.maxFogDistance.value / S) * S;
				fog.anisotropy.value = F(J, "fogAnisotropy", fog.anisotropy.value);
			}
			if (p.TryGet(out Exposure exposure))
			{
				exposure.fixedExposure.value = F(J, "exposure", 12);
				exposure.compensation.value = F(J, "exposureCompensation", 0);
			}
			if (p.TryGet(out HDRISky sky))
			{
				string mode = J.Value<string>("skyboxIntensityMode") ?? "Exposure";
				if (Enum.TryParse(mode, out SkyIntensityMode sim)) sky.skyIntensityMode.value = sim;
				sky.exposure.value = F(J, "skyboxExposure", 12);
				sky.multiplier.value = F(J, "skyboxMultiplier", 1);
				sky.desiredLuxValue.value = F(J, "skyboxLuxValue", 20000);
				sky.rotation.value = F(J, "skyboxRotation", 0);
				var cube = SanGamedata.LoadGameAsset<Cubemap>(J["skybox"]?["path"]?.Value<string>());
				if (cube != null) { sky.hdriSky.value = cube; sky.hdriSky.overrideState = true; }
			}
			ApplyPlayableAreaFog(m);

			// ---- reflection probe: over the whole terrain
			var size = new Vector3(width, height, length) * S;
			probe.transform.position = new Vector3(width * 0.5f, height * 0.5f, -length * 0.5f) * S;
			probe.influenceVolume.boxSize = size;
			probe.GetComponent<ReflectionProbe>().size = size;
			probe.RequestRenderNextUpdate();

			fowProjection = new Vector4(0, -length * S, width * S, length * S);
			fogOfWar = SanctuaryLighting.FogOfWar;
			ApplyFogOfWar();
		}

		/// PlayableAreaFog over the map's playable area, in the editor's coordinates.
		public static void ApplyPlayableAreaFog(SanMapDocument m)
		{
			if (mapProfile == null || !mapProfile.TryGet(out PlayableAreaFog paf)) return;
			var J = m.Json;
			float length = m.Length;
			var pa = J["areas"]?["PlayableArea"];
			float x = F(pa, "x", 0), y = F(pa, "y", 0), w = F(pa, "width", m.Width), h = F(pa, "height", length);
			// game z -> editor z: (z - length) * S
			paf.rect.value = new Vector4(x * S, (y - length) * S, (x + w) * S, (y + h - length) * S);
			paf.intensity.value = F(J, "backgroundFogIntensity", 0);
			paf.range.value = F(J, "backgroundFogRange", 60) * S;
			paf.minimum.value = F(J, "backgroundFogMinimum", 0);
			paf.skyColor.value = F(J, "backgroundSkyColorIntensity", 0);
			paf.color.value = Col(J["backgroundColor"], Color.black);
			paf.colorFadeout.value = F(J, "backgroundColorIntensity", 1);
			paf.colorFadeoutRange.value = F(J, "backgroundColorFadeoutRange", 1024) * S;
			paf.colorFadeoutPower.value = F(J, "backgroundColorFadeoutPower", 0.3f);
			paf.heightFogIntensity.value = F(J, "heightFogIntensity", 0);
			var hr = J["heightFogRange"];
			if (hr != null) paf.heightFogRange.value = new Vector2(F(hr, "x", 0), F(hr, "y", 20)) * S;
			paf.heightFogStart.value = F(J, "heightFogStart", -10) * S;
			paf.heightFogEnd.value = F(J, "heightFogEnd", 40) * S;
			paf.heightFogPower.value = F(J, "heightFogPower", 1);
			paf.linearFogIntensity.value = F(J, "linearFogIntensity", 0);
			paf.linearFogStart.value = F(J, "linearFogStart", 100) * S;
			paf.linearFogEnd.value = F(J, "linearFogEnd", 5000) * S;
			paf.linearFogPower.value = F(J, "linearFogPower", 1);
			paf.linearFogCameraIntensity.value = F(J, "linearFogCameraIntensity", 0);
			paf.linearFogCameraStart.value = F(J, "linearFogCameraStart", 500) * S;
			paf.linearFogCameraEnd.value = F(J, "linearFogCameraEnd", 5000) * S;
		}

		// ---- fog of war (FowRenderer.SetFogOfWarActive, MapManager.ChangeFowBlend)

		/// With no units there is no vision: on, the whole map shows as
		/// unseen, the look of the parts of a match nobody can see.
		public static void SetFogOfWar(bool on)
		{
			fogOfWar = on;
			ApplyFogOfWar();
		}

		static void ApplyFogOfWar()
		{
			FogOfWar.IsFowEnabled = fogOfWar;
			if (mapProfile != null)
				foreach (var c in mapProfile.components)
					if (c is FogOfWar f) { f.intensity.overrideState = true; f.intensity.value = fogOfWar ? 1f : 0f; }
			// No units in the editor: with fog of war on, the whole map is unseen,
			// as the old editor drew it. In FowSampleUtils red 0 is visible and
			// anything else (or outside the buffer) is fogged, so a white buffer
			// fogs everything. The game's projection is camera-relative
			// (FowRenderer: -camPos, resolution); this one only has to miss.
			Shader.SetGlobalTexture("_FowBuffer", Texture2D.whiteTexture);
			Shader.SetGlobalTexture("_WaterFowBuffer", Texture2D.whiteTexture);
			Shader.SetGlobalVector("_FowProjection", fowProjection);
		}

		// ---- shadows: MapShadows

		/// Shadows.prefab's boundSizeToShadowDistance curve and MapShadows'
		/// power-of-two quantising, in metres.
		static float ShadowDistance(float boundMetres)
		{
			var curve = new AnimationCurve(new Keyframe(45, 35), new Keyframe(1632.272f, 1359.5686f), new Keyframe(2500, 2095));
			float v = Mathf.FloorToInt(curve.Evaluate(boundMetres));
			if (v <= 1) return 1;
			return Mathf.Pow(2f, Mathf.Ceil(Mathf.Log(v, 2f) * 4 - 0.00001f) / 4);
		}

		/// Called every frame with the camera's ground footprint (editor units).
		/// `reach` is the distance to the farthest ground the camera sees: the
		/// editor's camera can sit far higher than the game's, and the game's
		/// curve alone would leave the ground beyond the shadows.
		public static void UpdateShadowDistance(float boundSize, float reach)
		{
			if (shadowProfile == null || !shadowProfile.TryGet(out HDShadowSettings shs)) return;
			shs.maxShadowDistance.overrideState = true;
			shs.maxShadowDistance.value = Mathf.Max(ShadowDistance(boundSize / S), ShadowDistance(reach / S) , reach / S * 1.05f) * S;
			shs.cascadeShadowSplitCount.overrideState = true;
			shs.cascadeShadowSplitCount.value = 1; // ClientEngine.SetShadowQuality, High
		}

		static bool previewFogWas;

		/// For preview.png, rendered from far above: no fog (the lobby image
		/// shows the ground as a player close to it sees it, not through
		/// kilometres of haze) and shadows out to the camera's distance (editor
		/// units). UpdateShadowDistance puts the shadows back next frame.
		public static void BeginPreview(float reach)
		{
			if (mapProfile != null && mapProfile.TryGet(out Fog fog))
			{
				previewFogWas = fog.enabled.value;
				fog.enabled.value = false;
			}
			if (shadowProfile != null && shadowProfile.TryGet(out HDShadowSettings shs))
			{
				shs.maxShadowDistance.overrideState = true;
				shs.maxShadowDistance.value = reach * 1.05f;
			}
		}

		public static void EndPreview()
		{
			if (mapProfile != null && mapProfile.TryGet(out Fog fog)) fog.enabled.value = previewFogWas;
		}

		/// -hdrpdebug: logs the resolved lighting state once.
		public static void LogState(Camera cam)
		{
			if (Array.IndexOf(Environment.GetCommandLineArgs(), "-hdrpsphere") >= 0)
			{
				var sp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
				sp.transform.position = new Vector3(102.4f, 40, -102.4f);
				sp.transform.localScale = Vector3.one * 40;
				sp.GetComponent<Renderer>().sharedMaterial = GraphicsSettings.currentRenderPipeline.defaultMaterial;
			}
			foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
				if (r.enabled && r.gameObject.activeInHierarchy)
					Debug.Log($"HDRP renderer: {r.name} ({r.GetType().Name}) layer={r.gameObject.layer} bounds={r.bounds.center}/{r.bounds.size} shader={(r.sharedMaterial != null ? r.sharedMaterial.shader.name : "none")} supported={(r.sharedMaterial != null && r.sharedMaterial.shader.isSupported)}");
			var st = VolumeManager.instance.CreateStack();
			var hcd = cam.GetComponent<HDAdditionalCameraData>();
			VolumeManager.instance.Update(st, cam.transform, hcd != null ? hcd.volumeLayerMask : (LayerMask)(-1));
			var ex = st.GetComponent<Exposure>(); var fg = st.GetComponent<Fog>(); var ao = st.GetComponent<ScreenSpaceAmbientOcclusion>();
			var tm = st.GetComponent<Tonemapping>(); var hs = st.GetComponent<HDRISky>(); var ve = st.GetComponent<VisualEnvironment>();
			var ilc = st.GetComponent<IndirectLightingController>(); var shs = st.GetComponent<HDShadowSettings>();
			Debug.Log($"HDRP stack: exposure {ex.mode.value} fixed={ex.fixedExposure.value} comp={ex.compensation.value} | fog {fg.enabled.value} mfp={fg.meanFreePath.value} | ao={ao.intensity.value} | tonemap={tm.mode.value} | sky {ve.skyType.value} hdri={(hs.hdriSky.value != null ? hs.hdriSky.value.name : "none")} exp={hs.exposure.value} | indirect={ilc.indirectDiffuseLightingMultiplier.value} | shadowDist={shs.maxShadowDistance.value} cascades={shs.cascadeShadowSplitCount.value}");
			if (mapProfile != null && mapProfile.TryGet(out PlayableAreaFog pf))
				Debug.Log($"HDRP paf: active={pf.active} rect={pf.rect.value} intensity={pf.intensity.value} range={pf.range.value} min={pf.minimum.value} color={pf.color.value} fade={pf.colorFadeout.value}/{pf.colorFadeoutRange.value}/{pf.colorFadeoutPower.value} heightFog={pf.heightFogIntensity.value} fow={fogOfWar} fowProj={fowProjection}");
			Debug.Log($"HDRP fog: vol={fg.enableVolumetricFog.value} mfp={fg.meanFreePath.value} base={fg.baseHeight.value} max={fg.maximumHeight.value} maxDist={fg.maxFogDistance.value} extent={fg.depthExtent.value} mipNear={fg.mipFogNear.value} mipFar={fg.mipFogFar.value} mipMax={fg.mipFogMaxMip.value} albedo={fg.albedo.value} colorMode={fg.colorMode.value} tint={fg.tint.value} uniformity={fg.sliceDistributionUniformity.value} quality={fg.quality.value} denoise={fg.denoisingMode.value} anis={fg.anisotropy.value} probeDimmer={fg.globalLightProbeDimmer.value}");
			var sun = sunLight;
			if (sun != null)
			{
				var sd = sun.GetComponent<HDAdditionalLightData>();
				Debug.Log($"HDRP sun: enabled={sun.enabled} active={sun.gameObject.activeInHierarchy} type={sun.type} I={sun.intensity} {sun.lightUnit} T={sun.colorTemperature} useT={sun.useColorTemperature} color={sun.color} rot={sun.transform.eulerAngles} fwd={sun.transform.forward} mask={sun.cullingMask} rl={sun.renderingLayerMask} shadows={sun.shadows} layer={sun.gameObject.layer}");
			}
			Debug.Log($"HDRP camera: {cam.name} hdr={cam.allowHDR} near={cam.nearClipPlane} far={cam.farClipPlane} fov={cam.fieldOfView} mask={cam.cullingMask} rect={cam.rect} pos={cam.transform.position} custom={(hcd != null && hcd.customRenderingSettings)}");
			var m = SanctuaryHdrpTerrain.Material;
			if (m != null)
				for (int i = 0; i < 9; i++)
					foreach (var slot in new[] { "_LayerAlbedo", "_LayerNormal", "_LayerMask" })
					{
						var t = m.GetTexture(slot + i);
						Debug.Log($"HDRP {slot}{i}: {(t == null ? "null" : $"{t.name} {t.graphicsFormat} srgb={t.isDataSRGB} {t.width}x{t.height}")}");
					}
			if (m != null) Debug.Log($"HDRP terrain material: {m.shader.name} keywords={string.Join(" ", m.shaderKeywords)} layer0={m.GetTexture("_LayerAlbedo0")?.name} tile0={m.GetVector("_LayerTilling0")} remap0={m.GetVector("_LayerDiffuseRemapScale0")} alpha0={m.GetTexture("_Alphamap0")?.name}");
			if (m != null)
			{
				var ps = new System.Text.StringBuilder();
				for (int i = 0; i < m.passCount; i++) ps.Append(m.GetPassName(i)).Append(m.GetShaderPassEnabled(m.GetPassName(i)) ? "" : "(off)").Append(' ');
				string fl(string n) => m.HasProperty(n) ? m.GetFloat(n).ToString() : "-";
				foreach (var c in Camera.allCameras) Debug.Log($"HDRP cam: {c.name} enabled={c.enabled} depth={c.depth} rect={c.rect} target={(c.targetTexture ? c.targetTexture.name : "screen")} clear={c.clearFlags} mask={c.cullingMask}");
				Debug.Log($"HDRP terrain passes: {ps} queue={m.renderQueue} ZWrite={fl("_ZWrite")} ZTestGBuffer={fl("_ZTestGBuffer")} ZTestDepthEqualForOpaque={fl("_ZTestDepthEqualForOpaque")} StencilRefDepth={fl("_StencilRefDepth")} SurfaceType={fl("_SurfaceType")}");
				var hd = cam != null ? cam.GetComponent<HDAdditionalCameraData>() : null;
				if (hd != null)
				{
					var fs = hd.renderingPathCustomFrameSettings;
					Debug.Log($"HDRP frame: custom={hd.customRenderingSettings} litMode={fs.litShaderMode} depthPrepassDeferred={fs.IsEnabled(FrameSettingsField.DepthPrepassWithDeferredRendering)}");
				}
				var asset = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as HDRenderPipelineAsset;
				if (asset != null) Debug.Log($"HDRP asset: {asset.name} litMode={asset.currentPlatformRenderPipelineSettings.supportedLitShaderMode}");
			}
		}

		static float F(JToken t, string k, float d) => t?[k] != null && t[k].Type != JTokenType.Null ? t[k].Value<float>() : d;
		static Color Col(JToken t, Color d) => t == null ? d : new Color(F(t, "r", d.r), F(t, "g", d.g), F(t, "b", d.b), F(t, "a", d.a));
	}
}
