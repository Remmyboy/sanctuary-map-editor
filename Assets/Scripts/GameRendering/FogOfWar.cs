using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using System;
using UnityEditor;

[Serializable, VolumeComponentMenu("Post-processing/Custom/FogOfWar")]
public sealed class FogOfWar : CustomPostProcessVolumeComponent, IPostProcessComponent
{
    [Tooltip("Controls the intensity of the effect.")]

    public ClampedFloatParameter intensity = new ClampedFloatParameter(0.0f, 0f, 1f);
    public ClampedFloatParameter saturation = new ClampedFloatParameter(0.7f, 0f, 1f);
    public ClampedFloatParameter blur = new ClampedFloatParameter(0.2f, 0f, 5f);
    public ClampedFloatParameter underwaterBlur = new ClampedFloatParameter(0.2f, 0f, 5f);
    public ColorParameter color = new ColorParameter(Color.black);

    Material m_Material;

    public bool IsActive()
    {
        if (intensity.value <= 0f || !IsFowEnabled)
            return false;
        // Built from the game's source (Resources/GameShaders/FoW): the copy
        // compiled into the game's bundle draws nothing here.
        Shader shader = Shader.Find(kShaderName);
        if (shader == null || m_Material == null || m_Material.shader != shader)
        {
            CoreUtils.Destroy(m_Material);
            m_Material = shader == null ? null : new Material(shader);
        }
        return m_Material != null;
    }

    // Do not forget to add this post process in the Custom Post Process Orders list (Project Settings > HDRP Default Settings).
    public override CustomPostProcessInjectionPoint injectionPoint => CustomPostProcessInjectionPoint.AfterOpaqueAndSky;

    const string kShaderName = "Hidden/Sanctuary/FogOfWar";

	static readonly int SHADER_InputTexture = Shader.PropertyToID("_InputTexture");
	static readonly int SHADER_Intensity = Shader.PropertyToID("_FowIntensity");
	static readonly int SHADER_Saturation = Shader.PropertyToID("_FowSaturation");
	static readonly int SHADER_FowBlur = Shader.PropertyToID("_FowBlur");
	static readonly int SHADER_WaterFowBlur = Shader.PropertyToID("_WaterFowBlur");
	static readonly int SHADER_FowColor = Shader.PropertyToID("_FowColor");

    public static bool IsFowEnabled = false;

	public override void Setup()
    {
#if UNITY_EDITOR
        EditorApplication.playModeStateChanged += PlayModeChanged;
#endif
    }

#if UNITY_EDITOR
    void PlayModeChanged(PlayModeStateChange playModeStateChange)
    {
        if(playModeStateChange == PlayModeStateChange.ExitingPlayMode)// || playModeStateChange == PlayModeStateChange.EnteredEditMode)
        {
            IsFowEnabled = false;
        }
    }
#endif

    public override void Render(CommandBuffer cmd, HDCamera camera, RTHandle source, RTHandle destination)
    {
        if (m_Material == null)
            return;
        //FOW_Color.value;
        m_Material.SetTexture(SHADER_InputTexture, source);
		Shader.SetGlobalFloat(SHADER_Intensity, intensity.value);
        Shader.SetGlobalFloat(SHADER_Saturation, saturation.value);
        Shader.SetGlobalColor(SHADER_FowColor, color.value);
		Shader.SetGlobalFloat(SHADER_FowBlur, blur.value * 0.1f);
		Shader.SetGlobalFloat(SHADER_WaterFowBlur, underwaterBlur.value * 0.1f);
		HDUtils.DrawFullScreen(cmd, m_Material, destination);
    }

    public override void Cleanup()
    {
        CoreUtils.Destroy(m_Material);
#if UNITY_EDITOR
        EditorApplication.playModeStateChanged -= PlayModeChanged;
#endif
    }
}
