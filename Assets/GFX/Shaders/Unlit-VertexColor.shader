// HDRP version: opaque vertex colour, always on top.
Shader "Unlit/Vertex Color" {
Properties {
}
SubShader {
	Tags { "RenderType"="Opaque" "RenderPipeline"="HDRenderPipeline" }
	ZTest Always
	Pass {
		HLSLPROGRAM
		#pragma vertex vert
		#pragma fragment frag
		#pragma target 4.5
		#pragma multi_compile_instancing
		#include "HdrpLegacy.hlsl"
		struct A { float3 vertex : POSITION; float4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
		struct V { float4 pos : SV_POSITION; float4 color : COLOR; };
		V vert (A v) { V o; UNITY_SETUP_INSTANCE_ID(v); o.pos = ObjectToClip(v.vertex); o.color = v.color; return o; }
		float4 frag (V i) : SV_Target { return float4(i.color.rgb, 1); }
		ENDHLSL
	}
}
}
