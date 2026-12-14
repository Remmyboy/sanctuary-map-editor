// Debug: shows HDRP's camera depth as greyscale (-hdrpdepth). Near = white.
Shader "Hidden/Sanctuary/DepthDebug"
{
    HLSLINCLUDE
    #pragma vertex Vert
    #pragma target 4.5
    #pragma only_renderers d3d11 vulkan metal
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RenderPass/CustomPass/CustomPassCommon.hlsl"

    float _Gain;
    float4 FullScreenPass(Varyings varyings) : SV_Target
    {
        float depth = LoadCameraDepth(varyings.positionCS.xy);
        float d = LinearEyeDepth(depth, _ZBufferParams);
        float v = depth <= 0 ? 0 : saturate(1 - log2(max(d, 1e-3)) / 11);
        return float4(v, depth <= 0 ? 0.4 : v, v, 1) * max(_Gain, 1);
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" }
        Pass
        {
            Name "DepthDebug"
            ZWrite Off ZTest Always Blend Off Cull Off
            HLSLPROGRAM
            #pragma fragment FullScreenPass
            ENDHLSL
        }
    }
    Fallback Off
}
