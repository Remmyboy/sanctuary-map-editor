// HDRP version: textured cutout tinted by _Color, always on top.
Shader "MapEditor/Selection" {
Properties {
	_Color ("Main Color", Color) = (1,1,1,1)
	_MainTex ("Base (RGB) Trans (A)", 2D) = "white" {}
	_Cutoff ("Alpha cutoff", Range(0,1)) = 0.5
}
SubShader {
	Tags {"Queue"="Transparent+5" "IgnoreProjector"="True" "RenderType"="TransparentCutout" "RenderPipeline"="HDRenderPipeline"}
	ZTest Always
	Pass {
		HLSLPROGRAM
		#pragma vertex vert
		#pragma fragment frag
		#pragma target 4.5
		#pragma multi_compile_instancing
		#include "HdrpLegacy.hlsl"
		TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
		CBUFFER_START(UnityPerMaterial)
		float4 _Color;
		float4 _MainTex_ST;
		float _Cutoff;
		CBUFFER_END
		struct A { float3 vertex : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
		struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
		V vert (A v) {
			V o;
			UNITY_SETUP_INSTANCE_ID(v);
			o.pos = ObjectToClip(v.vertex);
			o.uv = v.uv * _MainTex_ST.xy + _MainTex_ST.zw;
			return o;
		}
		float4 frag (V i) : SV_Target {
			float4 col = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
			col.rgb *= _Color.rgb;
			clip(col.a - _Cutoff);
			return col;
		}
		ENDHLSL
	}
}
}
