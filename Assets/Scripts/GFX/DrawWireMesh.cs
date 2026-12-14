using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class DrawWireMesh : MonoBehaviour {

	public Material lineMaterial;

	const float DownSize = 0.5f;
	const float UpperSize = 0.1f;
	const float Height = 0.5f;
	void OnEnable() { OverlayGL.Draw += OnRenderObject; }
	void OnDisable() { OverlayGL.Draw -= OnRenderObject; }


	void OnRenderObject() {

		if (PreviewTex.IsPreview)
			return;

		OverlayGL.SetPass(lineMaterial);
		OverlayGL.PushMatrix();
		// Set transformation matrix for drawing to
		// match our transform
		OverlayGL.MultMatrix(transform.localToWorldMatrix);

		OverlayGL.Begin(OverlayGL.LINES);

		// Walls
		OverlayGL.Vertex3(DownSize, 0, DownSize);
		OverlayGL.Vertex3(UpperSize, Height, UpperSize);

		OverlayGL.Vertex3(-DownSize, 0, DownSize);
		OverlayGL.Vertex3(-UpperSize, Height, UpperSize);

		OverlayGL.Vertex3(DownSize, 0, -DownSize);
		OverlayGL.Vertex3(UpperSize, Height, -UpperSize);

		OverlayGL.Vertex3(-DownSize, 0, -DownSize);
		OverlayGL.Vertex3(-UpperSize, Height, -UpperSize);


		// Up Floor
		OverlayGL.Vertex3(UpperSize, Height, UpperSize);
		OverlayGL.Vertex3(-UpperSize, Height, UpperSize);

		OverlayGL.Vertex3(UpperSize, Height, -UpperSize);
		OverlayGL.Vertex3(-UpperSize, Height, -UpperSize);

		OverlayGL.Vertex3(UpperSize, Height, UpperSize);
		OverlayGL.Vertex3(UpperSize, Height, -UpperSize);

		OverlayGL.Vertex3(-UpperSize, Height, UpperSize);
		OverlayGL.Vertex3(-UpperSize, Height, -UpperSize);

		// DownFloor
		OverlayGL.Vertex3(DownSize, 0, DownSize);
		OverlayGL.Vertex3(-DownSize, 0, DownSize);

		OverlayGL.Vertex3(DownSize, 0, -DownSize);
		OverlayGL.Vertex3(-DownSize, 0, -DownSize);

		OverlayGL.Vertex3(DownSize, 0, DownSize);
		OverlayGL.Vertex3(DownSize, 0, -DownSize);

		OverlayGL.Vertex3(-DownSize, 0, DownSize);
		OverlayGL.Vertex3(-DownSize, 0, -DownSize);

		OverlayGL.End();
		OverlayGL.PopMatrix();

	}
}
