using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using EditMap;

namespace UndoHistory
{
	public class HistoryStratumChange : HistoryObject
	{


		private StratumChangeHistoryParameter parameter;
		public class StratumChangeHistoryParameter : HistoryParameter
		{
			public int StratumId;

			public StratumChangeHistoryParameter(int StratumId)
			{
				this.StratumId = StratumId;
			}
		}

		public int i = 0;
		public MapScene.TerrainTexture Textures;



		public override void Register(HistoryParameter Param)
		{
			UndoCommandName = "Stratum change";
			parameter = (Param as StratumChangeHistoryParameter);

			Textures = new MapScene.TerrainTexture();

			i = parameter.StratumId;

			Textures.Albedo = MapScene.Current.Textures[i].Albedo;
			Textures.AlbedoPath = MapScene.Current.Textures[i].AlbedoPath;
			Textures.AlbedoScale = MapScene.Current.Textures[i].AlbedoScale;

			Textures.Normal = MapScene.Current.Textures[i].Normal;
			Textures.NormalPath = MapScene.Current.Textures[i].NormalPath;
			Textures.NormalScale = MapScene.Current.Textures[i].NormalScale;

			Textures.Tilling = MapScene.Current.Textures[i].Tilling;
		}


		public override void DoUndo()
		{
			if (!RedoGenerated)
				Undo.RegisterRedo(new HistoryStratumChange(), new StratumChangeHistoryParameter(parameter.StratumId));
			RedoGenerated = true;
			DoRedo();
		}

		public override void DoRedo()
		{
			Undo.Current.EditMenu.SetState(Editing.EditStates.TexturesStat);

			MapScene.Current.Textures[i].Albedo = Textures.Albedo;
			MapScene.Current.Textures[i].AlbedoPath = Textures.AlbedoPath;
			MapScene.Current.Textures[i].AlbedoScale = Textures.AlbedoScale;

			MapScene.Current.Textures[i].Normal = Textures.Normal;
			MapScene.Current.Textures[i].NormalPath = Textures.NormalPath;
			MapScene.Current.Textures[i].NormalScale = Textures.NormalScale;

			MapScene.Current.map.Layers[i].PathTexture = Textures.AlbedoPath;
			MapScene.Current.map.Layers[i].PathNormalmap = Textures.NormalPath;

			MapScene.Current.Textures[i].Tilling = Textures.Tilling;

			if(MapScene.Current.Textures[i].Albedo == null)
			{
				GetGamedataFile.LoadTextureFromGamedata(Textures.AlbedoPath, i, false);
			}

			if (MapScene.Current.Textures[i].Normal == null)
			{
				GetGamedataFile.LoadTextureFromGamedata(Textures.NormalPath, i, true);
			}

			MapScene.Current.SetTextures(i);

			Undo.Current.EditMenu.EditStratum.ReloadStratums();
			Undo.Current.EditMenu.EditStratum.SelectStratum(i);


		}
	}
}