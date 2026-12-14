using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using System;


[Serializable, VolumeComponentMenu("Post-processing/Custom/PlayableAreaFog")]
public sealed class PlayableAreaFog : CustomPostProcessVolumeComponent, IPostProcessComponent
{
    [Tooltip("Controls the intensity of the effect.")]
    public ClampedFloatParameter intensity = new ClampedFloatParameter(0f, 0f, 1f);

	[Tooltip("Controls the intensity of the effect.")]
	public NoInterpVector4Parameter rect = new NoInterpVector4Parameter(new Vector4(-500, 0, 1000, 1700));
	[Tooltip("Rotation of the rect.")]
	public FloatParameter rotation = new FloatParameter(0f);
	[Tooltip("Pivot world position to rotate rect around.")]
	public NoInterpVector3Parameter rotationPivot = new NoInterpVector3Parameter(new Vector3(0, 0, 0));
	[Tooltip("Controls the intensity of the effect.")]
	public FloatParameter range = new FloatParameter(60f);
    [Tooltip("Minimum fog strength outside playable area, good to better show border between gameplay area.")]
    public ClampedFloatParameter minimum = new ClampedFloatParameter(0f, 0f, 1f);
    public ClampedFloatParameter saturation = new ClampedFloatParameter(1f, 0f, 1f);
	[Tooltip("SkyColor.")]
	public ClampedFloatParameter skyColor = new ClampedFloatParameter(0f, 0f, 1f);
	[Tooltip("Controls the intensity of the effect.")]
	public ColorParameter color = new ColorParameter(Color.black, hdr: true, showAlpha: true, showEyeDropper: true);
    [Tooltip("Controls the intensity of the effect.")]
    public ClampedFloatParameter colorFadeout = new ClampedFloatParameter(1f, 0f, 1f);
    [Tooltip("Controls the intensity of the effect.")]
    public MinFloatParameter colorFadeoutRange = new MinFloatParameter(1024f, 0f);
    [Tooltip("Controls the intensity of the effect.")]
    public MinFloatParameter colorFadeoutPower = new MinFloatParameter(0.3f, 0.001f);

    [Header("Height Fog")]
    public ClampedFloatParameter heightFogIntensity = new ClampedFloatParameter(0f, 0f, 1f);
    public FloatRangeParameter heightFogRange = new FloatRangeParameter(new Vector2(0, 20), -256, 2048);
    public FloatParameter heightFogStart = new FloatParameter(-10f);
    public FloatParameter heightFogEnd = new FloatParameter(40f);
    public ClampedFloatParameter heightFogPower = new ClampedFloatParameter(1f, 0.001f, 6f);

    [Header("Linear Fog")]
    public ClampedFloatParameter linearFogIntensity = new ClampedFloatParameter(0f, 0f, 1f);
    public MinFloatParameter linearFogStart = new MinFloatParameter(100, 0f);
    public MinFloatParameter linearFogEnd = new MinFloatParameter(5000f, 0.001f);
    public ClampedFloatParameter linearFogPower = new ClampedFloatParameter(1f, 0.001f, 6f);
    public ClampedFloatParameter linearFogCameraIntensity = new ClampedFloatParameter(0f, 0f, 1f);
    public MinFloatParameter linearFogCameraStart = new MinFloatParameter(500, 0f);
    public MinFloatParameter linearFogCameraEnd = new MinFloatParameter(5000f, 0.001f);

    Material m_Material;

    public bool IsActive()
    {
        if (intensity.value <= 0f)
            return false;
        Shader shader = GameAssets.Load<Shader>(kShaderPath);
        if (shader == null || m_Material == null || m_Material.shader != shader)
        {
            CoreUtils.Destroy(m_Material);
            m_Material = shader == null ? null : new Material(shader);
        }
        return m_Material != null;
    }

    // Do not forget to add this post process in the Custom Post Process Orders list (Project Settings > HDRP Default Settings).
    public override CustomPostProcessInjectionPoint injectionPoint => CustomPostProcessInjectionPoint.AfterOpaqueAndSky;

    const string kShaderPath = "Shaders/PlayableArea/PlayableAreaFog.shader";

	static readonly int Shader_Intensity = Shader.PropertyToID("_AreaFogIntensity");
	static readonly int Shader_Rect = Shader.PropertyToID("_AreaFogRect");
	static readonly int Shader_Rotation = Shader.PropertyToID("_AreaFogRotation");
	static readonly int Shader_Range = Shader.PropertyToID("_AreaFogRange");
	static readonly int Shader_Minimum = Shader.PropertyToID("_AreaFogMinimum");
	static readonly int Shader_Saturation = Shader.PropertyToID("_Saturation");
	static readonly int Shader_SkyColor = Shader.PropertyToID("_SkyColor");
	static readonly int Shader_Color = Shader.PropertyToID("_Color");
	static readonly int Shader_ColorFadeOut = Shader.PropertyToID("_ColorFadeOut");
	static readonly int Shader_InputTexture = Shader.PropertyToID("_InputTexture");
	static readonly int Shader_LinearFog = Shader.PropertyToID("_LinearFog");
	static readonly int Shader_LinearFogCamera = Shader.PropertyToID("_LinearFogCamera");
	static readonly int Shader_HeightFog = Shader.PropertyToID("_HeightFog");
	static readonly int Shader_HeightFogDistance = Shader.PropertyToID("_HeightFogDistance");

	public static float cloudsStartHeight = 125;
	public static Plane cloudsPlane = new Plane(Vector3.up, 125);

	public override void Render(CommandBuffer cmd, HDCamera camera, RTHandle source, RTHandle destination)
    {
        if (m_Material == null)
            return;

        Shader.SetGlobalFloat(Shader_Intensity, intensity.value);
        Shader.SetGlobalVector(Shader_Rect, rect.value);
        Shader.SetGlobalVector(Shader_Rotation, new Vector4(rotationPivot.value.x, rotationPivot.value.y, rotationPivot.value.z, rotation.value * Mathf.Deg2Rad));
		Shader.SetGlobalFloat(Shader_Range, range.value);
        Shader.SetGlobalFloat(Shader_Minimum, minimum.value);
		m_Material.SetFloat(Shader_Saturation, saturation.value);
		m_Material.SetFloat(Shader_SkyColor, skyColor.value);

		m_Material.SetColor(Shader_Color, color.value);
		m_Material.SetVector(Shader_ColorFadeOut, new Vector4(colorFadeoutRange.value, colorFadeoutPower.value, 0f, colorFadeout.value));
		m_Material.SetTexture(Shader_InputTexture, source);

		m_Material.SetVector(Shader_LinearFog, new Vector4(linearFogStart.value, linearFogEnd.value, linearFogPower.value, linearFogIntensity.value));
		m_Material.SetVector(Shader_LinearFogCamera, new Vector4(linearFogCameraStart.value, linearFogCameraEnd.value, 0, linearFogCameraIntensity.value));
		m_Material.SetVector(Shader_HeightFog, new Vector4(heightFogRange.value.x, heightFogRange.value.y, heightFogPower.value, heightFogIntensity.value));
		m_Material.SetVector(Shader_HeightFogDistance, new Vector4(heightFogStart.value, heightFogEnd.value, 0, 0));
        HDUtils.DrawFullScreen(cmd, m_Material, destination);
    }

    public override void Cleanup()
    {
        CoreUtils.Destroy(m_Material);
    }
}
