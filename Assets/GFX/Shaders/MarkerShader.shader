// Editor markers. HDRP version (was a Standard surface shader): flat colour
// with a fixed soft light, plus emission.
Shader "Ozone/MarkerShader" {
	Properties {
		_Color ("Color", Color) = (1,1,1,1)
		_Glossiness ("Smoothness", Range(0,1)) = 0.5
		[Gamma]_Metallic ("Metallic", Range(0,1)) = 0.0
		_EmissionColor("Color", Color) = (0,0,0)
	}
	SubShader {
		Tags { "RenderType"="Opaque" "RenderPipeline"="HDRenderPipeline" }
		Pass {
			HLSLPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 4.5
			#pragma multi_compile_instancing
			#include "HdrpLegacy.hlsl"

			CBUFFER_START(UnityPerMaterial)
			float4 _Color, _EmissionColor;
			float _Glossiness, _Metallic;
			CBUFFER_END

			struct A { float3 vertex : POSITION; float3 normal : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
			struct V { float4 pos : SV_POSITION; float3 n : TEXCOORD0; };

			V vert (A v) {
				V o;
				UNITY_SETUP_INSTANCE_ID(v);
				o.pos = ObjectToClip(v.vertex);
				o.n = TransformObjectToWorldNormal(v.normal);
				return o;
			}
			float4 frag (V i) : SV_Target {
				float l = 0.6 + 0.4 * saturate(dot(normalize(i.n), normalize(float3(0.35, 0.85, -0.4))));
				return float4(_Color.rgb * l + _EmissionColor.rgb, _Color.a);
			}
			ENDHLSL
		}
	}
}
