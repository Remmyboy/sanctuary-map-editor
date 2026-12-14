// Ported from the game (Assets/Scripts/EM/Map/WaterPass/WaterPass.cs). The
// game's water draws only through this custom pass (WaterPass.prefab: a global
// CustomPassVolume, Before Transparent, layer mask = Water (4)). It also
// clears and fills the shore-wave buffer and copies the scene colour for
// refraction. SanctuaryHdrpWater creates the volume at runtime.
// Sanctuary changes: the class is public so the editor can add it from code,
// and the #if UNITY_EDITOR Tools.visibleLayers lines are removed.
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.Rendering;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.RendererUtils;

[System.Serializable]
public class WaterPass : CustomPass
{
    public LayerMask layerMask = 4;
    public LayerMask shoreLayerMask = 8;

    RTHandle customSceneColor;

    static readonly int SHADER_ShoreWaveBufor = Shader.PropertyToID("_ShoreWaveBufor");
    static readonly int SHADER_CustomSceneColor = Shader.PropertyToID("_CustomSceneColor");
    static readonly int SHADER_CustomSceneColorRect = Shader.PropertyToID("_CustomSceneColorRect");

    static ShaderTagId[] _forwardShaderTags;
    static RenderStateBlock _stateBlock;


    protected override bool executeInSceneView => true;

    static readonly Vector2 scale = Vector2.one * 1.0f;

    protected override void Setup(ScriptableRenderContext renderContext, CommandBuffer cmd)
    {
        _forwardShaderTags = new[]
{
                    new ShaderTagId("Forward"), // HD Lit shader
                    new ShaderTagId("ForwardOnly"), // HD Unlit shader
                    new ShaderTagId("SRPDefaultUnlit"), // Cross SRP Unlit shader
                    new ShaderTagId("FirstPass"),
                    new ShaderTagId(""), // Add an empty slot for the override material
                };

        _stateBlock = new RenderStateBlock(RenderStateMask.Depth) { depthState = new DepthState(false, CompareFunction.LessEqual) };

        customSceneColor = RTHandles.Alloc(
            scale,
            1,
            dimension: TextureDimension.Tex2D,
            //colorFormat: GraphicsFormat.R8G8B8A8_SRGB, // SDR
            colorFormat: GraphicsFormat.B10G11R11_UFloatPack32, // HDR
            useDynamicScale: true,
            name: "Custom Scene Color",
            filterMode: FilterMode.Bilinear,
            wrapMode: TextureWrapMode.Clamp
        );

        Shader.SetGlobalTexture(SHADER_ShoreWaveBufor, customSceneColor);
        Shader.SetGlobalTexture(SHADER_CustomSceneColor, customSceneColor);

        // Sanctuary: the game's UNITY_EDITOR Tools.visibleLayers lines are removed.
    }

    static RendererListDesc CreateRenderListDesc(CustomPassContext ctx, LayerMask layerMask)
    {
        PerObjectData renderConfig = HDUtils.GetRendererConfiguration(ctx.hdCamera.frameSettings.IsEnabled(FrameSettingsField.AdaptiveProbeVolume), ctx.hdCamera.frameSettings.IsEnabled(FrameSettingsField.Shadowmask));

        return new RendererListDesc(_forwardShaderTags, ctx.cullingResults, ctx.hdCamera.camera)
        {
            rendererConfiguration = renderConfig,
            renderQueueRange = RenderQueueRange.all,
            sortingCriteria = SortingCriteria.BackToFront,
            excludeObjectMotionVectors = false,
            //overrideMaterial = material,
            //overrideMaterialPassIndex = _pass,
            stateBlock = _stateBlock,
            layerMask = layerMask,
        };
    }

    public static readonly int _WaterLevel = Shader.PropertyToID("_WaterLevel");
    protected override void Execute(CustomPassContext ctx)
    {
        RendererList rendererList;
        bool hasWater = Shader.GetGlobalVector(_WaterLevel).w > 0;

        if (hasWater)
        {
            //Shore waves
            CoreUtils.SetRenderTarget(ctx.cmd, customSceneColor, ClearFlag.Color);
            rendererList = ctx.renderContext.CreateRendererList(CreateRenderListDesc(ctx, shoreLayerMask));
            CoreUtils.DrawRendererList(ctx.cmd, rendererList);
            CoreUtils.SetRenderTarget(ctx.cmd, ctx.cameraColorBuffer, ClearFlag.None);


            // Draw water
            rendererList = ctx.renderContext.CreateRendererList(CreateRenderListDesc(ctx, layerMask));
            CoreUtils.DrawRendererList(ctx.cmd, rendererList);
        }

        // Refraction pass
        CustomPassUtils.Copy(ctx, ctx.cameraColorBuffer, customSceneColor, 0, 0);
        var res = new Vector2Int(ctx.hdCamera.camera.pixelWidth, ctx.hdCamera.camera.pixelHeight);
        var scaledSize = customSceneColor.GetScaledSize(res);
        var rtSize = new Vector2Int(customSceneColor.rt.width, customSceneColor.rt.height);
        Shader.SetGlobalVector(SHADER_CustomSceneColorRect, new Vector4(scaledSize.x, scaledSize.y, rtSize.x, rtSize.y));
    }


    protected override void AggregateCullingParameters(ref ScriptableCullingParameters cullingParameters, HDCamera hdCamera)
     => cullingParameters.cullingMask |= (uint)layerMask.value | (uint)shoreLayerMask.value;

    protected override void Cleanup()
    {
        customSceneColor.Release();
        customSceneColor = null;
    }
}
