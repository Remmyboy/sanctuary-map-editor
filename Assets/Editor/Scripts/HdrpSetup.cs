// -executeMethod HdrpSetup.Apply: points the project at the game's HDRP asset
// and global settings (Assets/Settings, copied from the game) for every
// quality level, in Linear colour space, as the game is set up.
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

public static class HdrpSetup
{
	[MenuItem("Sanctuary/Apply HDRP settings")]
	public static void Apply()
	{
		PlayerSettings.colorSpace = ColorSpace.Linear;
		var hdrp = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>("Assets/Settings/HDRenderPipelineAsset.asset");
		GraphicsSettings.defaultRenderPipeline = hdrp;
		int current = QualitySettings.GetQualityLevel();
		for (int q = 0; q < QualitySettings.names.Length; q++) { QualitySettings.SetQualityLevel(q, false); QualitySettings.renderPipeline = hdrp; }
		QualitySettings.SetQualityLevel(current, false);
		var gs = AssetDatabase.LoadAssetAtPath<RenderPipelineGlobalSettings>("Assets/Settings/HDRenderPipelineGlobalSettings.asset");
		EditorGraphicsSettings.SetRenderPipelineGlobalSettingsAsset<HDRenderPipeline>(gs);
		AssetDatabase.SaveAssets();
		Debug.Log($"HdrpSetup: colour {PlayerSettings.colorSpace}, pipeline {hdrp}, global {gs}");
	}
}
