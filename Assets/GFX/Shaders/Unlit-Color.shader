// HDRP version: flat colour, always on top.
Shader "Unlit/Color 2" {
Properties {
	_Color ("Main Color", Color) = (1,1,1,1)
}
SubShader {
	Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="HDRenderPipeline" }
	ZTest Always ZWrite Off
	Blend SrcAlpha OneMinusSrcAlpha
	Cull Off
	Pass {
		HLSLPROGRAM
		#pragma vertex vert
		#pragma fragment frag
		#pragma target 4.5
		#pragma multi_compile_instancing
		#include "HdrpLegacy.hlsl"
		CBUFFER_START(UnityPerMaterial)
		float4 _Color;
		CBUFFER_END
		struct A { float3 vertex : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
		float4 vert (A v) : SV_POSITION { UNITY_SETUP_INSTANCE_ID(v); return ObjectToClip(v.vertex); }
		float4 frag () : SV_Target { return _Color; }
		ENDHLSL
	}
}
}
