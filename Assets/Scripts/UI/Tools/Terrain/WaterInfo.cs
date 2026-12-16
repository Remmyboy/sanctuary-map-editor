using UnityEngine;
using UnityEngine.UI;
using Ozone.UI;
using System.IO;
using SFB;

namespace EditMap
{
	public partial class WaterInfo : MonoBehaviour
	{

		public static WaterInfo Current;

		public TerrainInfo TerrainMenu;

		public Toggle HasWater;
		public CanvasGroup WaterSettings;
		public CanvasGroup LightSettings;

		public UiTextField WaterElevation;
		public UiTextField DepthElevation;
		public UiTextField AbyssElevation;
		public Toggle AdvancedWaterToggle;

		public UiTextField ColorLerpXElevation;
		public UiTextField ColorLerpYElevation;
		public UiColor WaterColor;
		public UiColor SunColor;
		public Toggle UseLightingSettings;
		public Vector3 SunDirection;

		public UiTextField SunShininess;
		public UiTextField UnitReflection;
		public UiTextField SkyReflection;
		public UiTextField SunReflection;
		public UiTextField RefractionScale;

		public InputField WaterRamp;
		public InputField Cubemap;

		public UiWaves Waves0;
		public UiWaves Waves1;
		public UiWaves Waves2;
		public UiWaves Waves3;

		bool Loading = false;
		private void OnEnable()
		{
			Current = this;
			ReloadValues();
			// Sanctuary water has one level: no FA depth and abyss
			if (Sanctuary.SanctuaryMapLoader.IsActive)
			{
				if (DepthElevation != null) DepthElevation.gameObject.SetActive(false);
				if (AbyssElevation != null) AbyssElevation.gameObject.SetActive(false);
			}
			//WavesRenderer.GenerateShoreline();
		}


		public void ResetUi()
		{
			AdvancedWaterToggle.isOn = false;
			UseLightingSettings.isOn = false;
		}

		public void OnWaterTogglePressed()
		{
			if (AdvancedWaterToggle.isOn)
			{
            } 
			else
			{
            }
		}

		public void ReloadValues(bool Undo = false)
		{
			Loading = true;
			HasWater.isOn = MapScene.Current.map.Water.HasWater;

			WaterElevation.SetValue(MapScene.Current.map.Water.Elevation);
			DepthElevation.SetValue(MapScene.Current.map.Water.ElevationDeep);
			AbyssElevation.SetValue(MapScene.Current.map.Water.ElevationAbyss);

			ColorLerpXElevation.SetValue(MapScene.Current.map.Water.ColorLerp.x);
			ColorLerpYElevation.SetValue(MapScene.Current.map.Water.ColorLerp.y);

			WaterColor.SetColorField(MapScene.Current.map.Water.SurfaceColor.x, MapScene.Current.map.Water.SurfaceColor.y, MapScene.Current.map.Water.SurfaceColor.z);
            SunColor.SetColorField(MapScene.Current.map.Water.SunColor.x, MapScene.Current.map.Water.SunColor.y, MapScene.Current.map.Water.SunColor.z);
            SunDirection.Set(MapScene.Current.map.Water.SunDirection.x, MapScene.Current.map.Water.SunDirection.y, MapScene.Current.map.Water.SunDirection.z);

			SunShininess.SetValue(MapScene.Current.map.Water.SunShininess);
			UnitReflection.SetValue(MapScene.Current.map.Water.UnitReflection);
			SkyReflection.SetValue(MapScene.Current.map.Water.SkyReflection);
			SunReflection.SetValue(MapScene.Current.map.Water.SunReflection);
			RefractionScale.SetValue(MapScene.Current.map.Water.RefractionScale);

			WaterRamp.text = MapScene.Current.map.Water.TexPathWaterRamp;
			Cubemap.text = MapScene.Current.map.Water.TexPathCubemap;

			WaterSettings.interactable = HasWater.isOn;
			LightSettings.interactable = !UseLightingSettings.isOn;
			
			SetWaves();

			Loading = false;

			if (Undo)
			{
				UpdateScmap(true);
			}
		}

		private void SetWaves()
		{
			Waves0.SetTexPath(MapScene.Current.map.Water.WaveTextures[0].TexPath);
			Waves0.SetFrequency(MapScene.Current.map.Water.WaveTextures[0].NormalRepeat);
			Waves0.SetMovement(MapScene.Current.map.Water.WaveTextures[0].NormalMovement);
			Waves1.SetTexPath(MapScene.Current.map.Water.WaveTextures[1].TexPath);
			Waves1.SetFrequency(MapScene.Current.map.Water.WaveTextures[1].NormalRepeat);
			Waves1.SetMovement(MapScene.Current.map.Water.WaveTextures[1].NormalMovement);
			Waves2.SetTexPath(MapScene.Current.map.Water.WaveTextures[2].TexPath);
			Waves2.SetFrequency(MapScene.Current.map.Water.WaveTextures[2].NormalRepeat);
			Waves2.SetMovement(MapScene.Current.map.Water.WaveTextures[2].NormalMovement);
			Waves3.SetTexPath(MapScene.Current.map.Water.WaveTextures[3].TexPath);
			Waves3.SetFrequency(MapScene.Current.map.Water.WaveTextures[3].NormalRepeat);
			Waves3.SetMovement(MapScene.Current.map.Water.WaveTextures[3].NormalMovement);
		}

		void UpdateScmap(bool Maps)
		{
			MapScene.Current.SetWaterTextures();
			MapScene.Current.SetWater();

			if (Maps)
			{
				GenerateControlTex.StopAllTasks();
				TerrainMenu.RegenerateMaps();
			}
		}

		bool UndoRegistered = false;
		public void ElevationChangeBegin()
		{
			if (Loading || UndoRegistered)
				return;
			//Undo.Current.RegisterWaterElevationChange();
			//UndoRegistered = true;
			//Debug.Log("Begin");
		}

		public void ElevationChanged()
		{
			if (Loading)
				return;



			float water = WaterElevation.value;
			float depth = DepthElevation.value;
			float abyss = AbyssElevation.value;

			if (water < 1)
				water = 1;
			else if (water > 256)
				water = 256;

			if (depth > water)
				depth = water;
			else if (depth < 0)
				depth = 0;

			if (abyss > depth)
				abyss = depth;
			else if (abyss < 0)
				abyss = 0;

			bool AnyChanged = MapScene.Current.map.Water.HasWater != HasWater.isOn
				|| !Mathf.Approximately(MapScene.Current.map.Water.Elevation, water)
				|| !Mathf.Approximately(MapScene.Current.map.Water.ElevationDeep, depth)
				|| !Mathf.Approximately(MapScene.Current.map.Water.ElevationAbyss, abyss)
				;

			if (!AnyChanged)
			{
				return;
			}

			Undo.RegisterUndo(new UndoHistory.HistoryWaterElevation());
			if (!UndoRegistered)
				ElevationChangeBegin();
			UndoRegistered = false;

			MapScene.Current.map.Water.HasWater = HasWater.isOn;
			MapScene.Current.map.Water.Elevation = water;
			MapScene.Current.map.Water.ElevationDeep = depth;
			MapScene.Current.map.Water.ElevationAbyss = abyss;

			Loading = true;
			WaterElevation.SetValue(water);
			DepthElevation.SetValue(depth);
			AbyssElevation.SetValue(abyss);
			WaterSettings.interactable = HasWater.isOn;
			Loading = false;

			UpdateScmap(true);

		}

		public void WaterSettingsChangedBegin()
		{
			if (Loading || UndoRegistered)
				return;
			//Undo.Current.RegisterWaterSettingsChange();
			//UndoRegistered = true;
		}

		public void WaterSettingsChanged(bool Slider)
		{
			if (Loading)
				return;

			if (!AnyChanged())
				return;

			if (!UndoRegistered)
			{
				Undo.RegisterUndo(new UndoHistory.HistoryWaterSettings());
				UndoRegistered = true;
				WaterSettingsChangedBegin();

			}

			if(!Slider)
				UndoRegistered = false;

			MapScene.Current.map.Water.ColorLerp.x = ColorLerpXElevation.value;
			MapScene.Current.map.Water.ColorLerp.y = ColorLerpYElevation.value;

			MapScene.Current.map.Water.SurfaceColor = WaterColor.GetVectorValue();
			MapScene.Current.map.Water.SunColor = SunColor.GetVectorValue();
			MapScene.Current.map.Water.SunDirection = SunDirection;

			MapScene.Current.map.Water.SunShininess = SunShininess.value;
			MapScene.Current.map.Water.UnitReflection = UnitReflection.value;
			MapScene.Current.map.Water.SkyReflection = SkyReflection.value;
			MapScene.Current.map.Water.SunReflection = SunReflection.value;
			MapScene.Current.map.Water.RefractionScale = RefractionScale.value;
			
			MapScene.Current.map.Water.TexPathWaterRamp = WaterRamp.text;
			MapScene.Current.map.Water.TexPathCubemap = Cubemap.text;
			
			MapScene.Current.map.Water.WaveTextures[0].TexPath = Waves0.GetTexPath();
			MapScene.Current.map.Water.WaveTextures[0].NormalRepeat = Waves0.GetScale() ;
			MapScene.Current.map.Water.WaveTextures[0].NormalMovement = Waves0.GetMovement();
			MapScene.Current.map.Water.WaveTextures[1].TexPath = Waves1.GetTexPath() ;
			MapScene.Current.map.Water.WaveTextures[1].NormalRepeat = Waves1.GetScale() ;
			MapScene.Current.map.Water.WaveTextures[1].NormalMovement = Waves1.GetMovement();
			MapScene.Current.map.Water.WaveTextures[2].TexPath = Waves2.GetTexPath() ;
			MapScene.Current.map.Water.WaveTextures[2].NormalRepeat = Waves2.GetScale() ;
			MapScene.Current.map.Water.WaveTextures[2].NormalMovement = Waves2.GetMovement();
			MapScene.Current.map.Water.WaveTextures[3].TexPath = Waves3.GetTexPath() ;
			MapScene.Current.map.Water.WaveTextures[3].NormalRepeat = Waves3.GetScale() ;
			MapScene.Current.map.Water.WaveTextures[3].NormalMovement = Waves3.GetMovement();
			
			LightSettings.interactable = !UseLightingSettings.isOn;
			
			UpdateScmap(false);
		}

		private bool AnyChanged()
		{
			return !Mathf.Approximately(MapScene.Current.map.Water.ColorLerp.x, ColorLerpXElevation.value)
		        || !Mathf.Approximately(MapScene.Current.map.Water.ColorLerp.y, ColorLerpYElevation.value)
		        || MapScene.Current.map.Water.SurfaceColor != WaterColor.GetVectorValue()
		        || MapScene.Current.map.Water.SunColor != SunColor.GetVectorValue()
		        || MapScene.Current.map.Water.SunDirection != SunDirection
		        || !Mathf.Approximately(MapScene.Current.map.Water.SunShininess, SunShininess.value)
		        || !Mathf.Approximately(MapScene.Current.map.Water.UnitReflection, UnitReflection.value)
		        || !Mathf.Approximately(MapScene.Current.map.Water.SkyReflection, SkyReflection.value)
		        || !Mathf.Approximately(MapScene.Current.map.Water.SunReflection, SunReflection.value)
		        || !Mathf.Approximately(MapScene.Current.map.Water.RefractionScale, RefractionScale.value)
		        || MapScene.Current.map.Water.TexPathWaterRamp != WaterRamp.text
		        || MapScene.Current.map.Water.TexPathCubemap != Cubemap.text
		        || MapScene.Current.map.Water.WaveTextures[0].TexPath != Waves0.GetTexPath() 
		        || !Mathf.Approximately(MapScene.Current.map.Water.WaveTextures[0].NormalRepeat, Waves0.GetScale()) 
		        || MapScene.Current.map.Water.WaveTextures[0].NormalMovement != Waves0.GetMovement()
		        || MapScene.Current.map.Water.WaveTextures[1].TexPath != Waves1.GetTexPath() 
		        || !Mathf.Approximately(MapScene.Current.map.Water.WaveTextures[1].NormalRepeat, Waves1.GetScale()) 
		        || MapScene.Current.map.Water.WaveTextures[1].NormalMovement != Waves1.GetMovement()
		        || MapScene.Current.map.Water.WaveTextures[2].TexPath != Waves2.GetTexPath() 
		        || !Mathf.Approximately(MapScene.Current.map.Water.WaveTextures[2].NormalRepeat, Waves2.GetScale()) 
		        || MapScene.Current.map.Water.WaveTextures[2].NormalMovement != Waves2.GetMovement()
		        || MapScene.Current.map.Water.WaveTextures[3].TexPath != Waves3.GetTexPath() 
		        || !Mathf.Approximately(MapScene.Current.map.Water.WaveTextures[3].NormalRepeat, Waves3.GetScale()) 
		        || MapScene.Current.map.Water.WaveTextures[3].NormalMovement != Waves3.GetMovement()
				;
		}

		public void ClickLightSettingsToggle()
		{
			if (UseLightingSettings.isOn)
			{
				Map map = MapScene.Current.map;
				SunColor.SetColorField(map.SunColor.x * (map.LightingMultiplier - map.ShadowFillColor.x),
					map.SunColor.y * (map.LightingMultiplier - map.ShadowFillColor.y), 
					map.SunColor.z * (map.LightingMultiplier - map.ShadowFillColor.z));
				SunDirection = map.SunDirection;
			} else {
				SunDirection = new Vector3(0.09954818f, -0.9626309f, 0.2518569f);
			}
			WaterSettingsChanged(false);
		}
		
		public void ResetWaves()
		{
			Waves0.SetTexPath("/textures/engine/waves1_400m.dds");
			Waves0.SetFrequency(0.05f);
			Waves0.SetMovement(new Vector2(0f, -0.012f));
			Waves1.SetTexPath("/textures/engine/waves1_120m.dds");
			Waves1.SetFrequency(0.167f);
			Waves1.SetMovement(new Vector2(-0.00130236f, 0.00738606f));
			Waves2.SetTexPath("/textures/engine/waves1_40m.dds");
			Waves2.SetFrequency(0.5f);
			Waves2.SetMovement(new Vector2(-0.003f, 0.00519615f));
			Waves3.SetTexPath("/textures/engine/waves1_120m.dds");
			Waves3.SetFrequency(0.8f);
			Waves3.SetMovement(new Vector2(-0.00105f, -0.006f));
			
			WaterSettingsChanged(false);
		}

		#region Import/Export
		const string ExportPathKey = "WaterExport";
		static string DefaultPath
		{
			get
			{
				return EnvPaths.GetLastPath(ExportPathKey, EnvPaths.GetMapsPath() + MapLuaParser.Current.FolderName);
			}
		}
		public void ExportWater()
		{
			var extensions = new[]
			{
				new ExtensionFilter("Water settings", "scmwtr")
			};

			var path = StandaloneFileBrowser.SaveFilePanel("Export water", DefaultPath, "WaterSettings", extensions);

			if (string.IsNullOrEmpty(path))
				return;


			string data = JsonUtility.ToJson(MapScene.Current.map.Water, true);

			File.WriteAllText(path, data);
			EnvPaths.SetLastPath(ExportPathKey, System.IO.Path.GetDirectoryName(path));
		}

		public void ImportWater()
		{
			var extensions = new[]
			{
				new ExtensionFilter("Water settings", "scmwtr")
			};

			var paths = StandaloneFileBrowser.OpenFilePanel("Import water", DefaultPath, extensions, false);


			if (paths.Length <= 0 || string.IsNullOrEmpty(paths[0]))
				return;


			string data = File.ReadAllText(paths[0]);

			float WaterLevel = MapScene.Current.map.Water.Elevation;
			float AbyssLevel = MapScene.Current.map.Water.ElevationAbyss;
			float DeepLevel = MapScene.Current.map.Water.ElevationDeep;

			MapScene.Current.map.Water = JsonUtility.FromJson<WaterShader>(data);

			MapScene.Current.map.Water.Elevation = WaterLevel;
			MapScene.Current.map.Water.ElevationAbyss = AbyssLevel;
			MapScene.Current.map.Water.ElevationDeep = DeepLevel;

			ReloadValues();

			UpdateScmap(true);
			EnvPaths.SetLastPath(ExportPathKey, System.IO.Path.GetDirectoryName(paths[0]));

		}
		#endregion

	}
}
