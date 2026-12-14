using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class RenderAreas : MonoBehaviour {

	public Camera RenderCamera;
	public Material Mat;
	void OnEnable() { OverlayGL.Draw += OnRenderObject; }
	void OnDisable() { OverlayGL.Draw -= OnRenderObject; }


	public void OnRenderObject()
	{
		if (PreviewTex.IsPreview)
			return;

		if (OverlayGL.CurrentCamera == null || MapScene.Current == null || MapScene.Current.Teren == null)
			return;

		if (MapLuaParser.Current.SaveLuaFile.Data.areas.Length == 0)
			return;
		float Height = MapScene.GetWaterLevel();

		OverlayGL.PushMatrix();
		// Set transformation matrix for drawing to
		// match our transform
		OverlayGL.MultMatrix(transform.localToWorldMatrix);

		OverlayGL.SetPass(Mat);

		for (int a = 0; a < MapLuaParser.Current.SaveLuaFile.Data.areas.Length; a++)
		{
			if (MapLuaParser.Current.SaveLuaFile.Data.areas[a] == AreaInfo.SelectedArea)
				continue;

			OverlayGL.Begin(OverlayGL.LINES);

			Vector3 Pos0 = MapScene.ScmapPosToWorld(new Vector3(MapLuaParser.Current.SaveLuaFile.Data.areas[a].rectangle.x, 0, MapLuaParser.Current.SaveLuaFile.Data.areas[a].rectangle.y));
			Pos0.y = MapScene.Current.Teren.SampleHeight(Pos0);
			Vector3 Pos1 = MapScene.ScmapPosToWorld(new Vector3(MapLuaParser.Current.SaveLuaFile.Data.areas[a].rectangle.width, 10, MapLuaParser.Current.SaveLuaFile.Data.areas[a].rectangle.height));
			Pos1.y = MapScene.Current.Teren.SampleHeight(Pos1);

			Pos0.y = Mathf.Lerp(Pos0.y, Pos1.y, 0.5f);
			if (Pos0.y < Height)
				Pos0.y = Height;
			Pos1.y = Pos0.y;

			OverlayGL.Vertex(Pos0);
			OverlayGL.Vertex3(Pos0.x, Pos0.y, Pos1.z);

			OverlayGL.Vertex3(Pos0.x, Pos0.y, Pos1.z);
			OverlayGL.Vertex(Pos1);

			OverlayGL.Vertex(Pos1);
			OverlayGL.Vertex3(Pos1.x, Pos0.y, Pos0.z);

			OverlayGL.Vertex3(Pos1.x, Pos0.y, Pos0.z);
			OverlayGL.Vertex(Pos0);

			OverlayGL.End();
		}

		OverlayGL.PopMatrix();

	}


}
