// HDRP version: vertex-coloured lines, always on top. Queue Transparent+110:
// HDRP draws nothing in the Overlay queue (4000), which left every outline
// (props brush, playable area, decal rings) invisible after the move.
Shader "Sanctuary/Line"
{
	SubShader
	{
		Tags { "Queue"="Transparent+110" "RenderType"="Transparent" "RenderPipeline"="HDRenderPipeline" }
		ZTest Always ZWrite Off Cull Off
		Blend SrcAlpha OneMinusSrcAlpha
		Pass
		{
			HLSLPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 4.5
			#include "../GFX/Shaders/HdrpLegacy.hlsl"
			struct A { float3 vertex : POSITION; float4 color : COLOR; };
			struct V { float4 pos : SV_POSITION; float4 color : COLOR; };
			V vert (A v) { V o; o.pos = ObjectToClip(v.vertex); o.color = v.color; return o; }
			float4 frag (V i) : SV_Target { return i.color; }
			ENDHLSL
		}
	}
}
