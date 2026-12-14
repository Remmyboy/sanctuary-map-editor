using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class Ruler : MonoBehaviour
{
	public static Ruler Instance;
	static bool Active;

	public Material lineMaterial;

	private void Awake()
	{
		Instance = this;
	}

	public static void Toggle(bool value)
	{
		Active = value;
	}

	bool Started = false;
	Vector3 Begin;
	Vector3 End;

	void Update()
    {
		//if (!Active)
		//	return;

		if(!Started && Input.GetMouseButtonDown(0) && Selection.SelectionManager.Current.IsPointerOnGameplay())
		{
			if (Active)
			{
				Begin = CameraControler.BufforedGameplayCursorPos;
				//Begin.y = 0;
				Started = true;
			}
		}

		if (!Started)
			return;

		if (Input.GetMouseButtonUp(0))
		{
			Started = false;
		}

		End = CameraControler.BufforedGameplayCursorPos;
		//End.y = 0;

		//Draw();
	}
	void OnEnable() { OverlayGL.Draw += OnRenderObject; }
	void OnDisable() { OverlayGL.Draw -= OnRenderObject; }


	void OnRenderObject()
	{
		if (!Started)
			return;

		OverlayGL.SetPass(lineMaterial);

		OverlayGL.PushMatrix();
		OverlayGL.MultMatrix(transform.localToWorldMatrix);

		OverlayGL.Begin(OverlayGL.LINES);

		OverlayGL.Color(LabelStyle.normal.textColor);

		OverlayGL.Vertex(Begin);
		OverlayGL.Vertex(End);

		OverlayGL.End();
		OverlayGL.PopMatrix();
	}

	private void Draw()
	{
		OverlayGL.SetPass(lineMaterial);

		OverlayGL.PushMatrix();
		OverlayGL.MultMatrix(transform.localToWorldMatrix);

		OverlayGL.Begin(OverlayGL.LINES);

		OverlayGL.Color(LabelStyle.normal.textColor);

		OverlayGL.Vertex(Begin);
		OverlayGL.Vertex(End);

		OverlayGL.End();
		OverlayGL.PopMatrix();
	}

	void OnGUI()
	{
		if (!Started)
			return;

		// Label
		Camera MainCam = CameraControler.Current.Cam;
		Rect CamRect = MainCam.pixelRect;
		Rect UiRect = new Rect(CamRect.x, CamRect.y + (Screen.height - CamRect.height), CamRect.width, CamRect.height);
		GUI.BeginScrollView(UiRect, Vector2.zero, new Rect(0, (Screen.height - CamRect.height), CamRect.width, CamRect.height), false, false);

		Vector3 Center = (Begin + End) / 2f;

		Vector3 ScBegin = MapScene.WorldPosToScmap(Begin);
		Vector3 ScEnd = MapScene.WorldPosToScmap(End);
		ScBegin.y = 0;
		ScEnd.y = 0;

		float Distance = Vector3.Distance(ScBegin, ScEnd);

		DrawGuiLabel(MainCam, CamRect, Center, Distance.ToString("N2"), LabelStyle);

		GUI.EndScrollView();
	}

	public GUIStyle LabelStyle;

	static void DrawGuiLabel(Camera Cam, Rect CamRect, Vector3 pos, string text, GUIStyle Style)
	{
		Vector3 position = Cam.WorldToScreenPoint(pos);
		if (position.z < 0)
			return;
		Vector2 textSize = GUI.skin.label.CalcSize(new GUIContent(text));
		GUI.Label(new Rect(position.x - CamRect.x, (Screen.height - position.y), textSize.x, textSize.y), text, Style);
	}
}
