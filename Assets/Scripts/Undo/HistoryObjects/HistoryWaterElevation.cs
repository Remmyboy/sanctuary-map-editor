using UnityEngine;
using System.Collections;
using UndoHistory;
using EditMap;

namespace UndoHistory
{
	public class HistoryWaterElevation : HistoryObject
	{

		public bool HasWater;
		public float Elevation;
		public float ElevationDeep;
		public float ElevationAbyss;

		public override void Register(HistoryParameter Param)
		{

			HasWater = MapScene.Current.map.Water.HasWater;
			Elevation = MapScene.Current.map.Water.Elevation;
			ElevationDeep = MapScene.Current.map.Water.ElevationDeep;
			ElevationAbyss = MapScene.Current.map.Water.ElevationAbyss;
		}


		public override void DoUndo()
		{
			if (!RedoGenerated)
			{
				Undo.RegisterRedo(new HistoryWaterElevation());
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

			MapScene.Current.map.Water.HasWater = HasWater;
			MapScene.Current.map.Water.Elevation = Elevation;
			MapScene.Current.map.Water.ElevationDeep = ElevationDeep;
			MapScene.Current.map.Water.ElevationAbyss = ElevationAbyss;

			WaterInfo.Current.ReloadValues(true);
		}
	}
}