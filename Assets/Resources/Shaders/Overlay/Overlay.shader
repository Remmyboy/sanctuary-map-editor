// Editor overlay lines and quads (OverlayGL), drawn by OverlayPass after post-processing.
// World-space vertices with vertex colour; always on top, like the old LinesCamera.
Shader "Hidden/Sanctuary/Overlay"
{
    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" }
        Pass
        {
            Name "Overlay"
            ZWrite Off ZTest Always Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5
            #pragma only_renderers d3d11 vulkan metal
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            struct Attributes { float3 positionWS : POSITION; float4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; };

            Varyings Vert(Attributes a)
            {
                Varyings o;
                o.positionCS = TransformWorldToHClip(GetCameraRelativePositionWS(a.positionWS));
                o.color = a.color;
                return o;
            }

            float4 Frag(Varyings i) : SV_Target { return i.color; }
            ENDHLSL
        }
    }
    Fallback Off
}
