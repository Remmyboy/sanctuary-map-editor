using UnityEngine;
using System.Collections;
using UndoHistory;
using EditMap;

namespace UndoHistory
{
	public class HistoryWaterSettings : HistoryObject
	{

		public Vector2 ColorLerp;
		public Vector3 SurfaceColor;
		public Vector3 SunColor;
		public float SunStrength;
		public float SunShininess;
		public float SunReflection;
		public float FresnelPower;
		public float FresnelBias;
		public float UnitReflection;
		public float SkyReflection;
		public float RefractionScale;


		public override void Register(HistoryParameter Param)
		{
			ColorLerp = MapScene.Current.map.Water.ColorLerp;
			SurfaceColor = MapScene.Current.map.Water.SurfaceColor;
			SunColor = MapScene.Current.map.Water.SunColor;

			SunStrength = MapScene.Current.map.Water.SunStrength;
			SunShininess = MapScene.Current.map.Water.SunShininess;
			SunReflection = MapScene.Current.map.Water.SunReflection;

			FresnelPower = MapScene.Current.map.Water.FresnelPower;
			FresnelBias = MapScene.Current.map.Water.FresnelBias;

			UnitReflection = MapScene.Current.map.Water.UnitReflection;
			SkyReflection = MapScene.Current.map.Water.SkyReflection;
			RefractionScale = MapScene.Current.map.Water.RefractionScale;
		}


		public override void DoUndo()
		{
			if (!RedoGenerated)
			{
				Undo.RegisterRedo(new HistoryWaterSettings());
			}
			RedoGenerated = true;
			DoRedo();

		}

		public override void DoRedo()
		{
			if (Undo.Current.EditMenu.State != Editing.EditStates.TerrainStat)
			{
				Undo.Current.EditMenu.State = Editing.EditStates.TerrainStat;
				Undo.Current.EditMenu.ChangeCategory(1);
			}

			Undo.Current.EditMenu.EditTerrain.ChangePage(1);

			MapScene.Current.map.Water.ColorLerp = ColorLerp;
			MapScene.Current.map.Water.SurfaceColor = SurfaceColor;
			MapScene.Current.map.Water.SunColor = SunColor;

			MapScene.Current.map.Water.SunStrength = SunStrength;
			MapScene.Current.map.Water.SunShininess = SunShininess;
			MapScene.Current.map.Water.SunReflection = SunReflection;

			MapScene.Current.map.Water.FresnelPower = FresnelPower;
			MapScene.Current.map.Water.FresnelBias = FresnelBias;

			MapScene.Current.map.Water.UnitReflection = UnitReflection;
			MapScene.Current.map.Water.SkyReflection = SkyReflection;
			MapScene.Current.map.Water.RefractionScale = RefractionScale;

			WaterInfo.Current.ReloadValues(true);
		}
	}
}