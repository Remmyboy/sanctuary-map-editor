// Fallback for props whose mesh isn't in the game's bundles (their own
// textures, no game material). HDRP version, drawn through the props'
// BatchRendererGroup (DOTS instancing): textured, lit by the map's sun and a
// flat ambient (SanctuaryHdrpLighting sets _SanHdrpSun*), unshadowed.
Shader "Sanctuary/Prop"
{
	Properties
	{
		_MainTex ("Albedo", 2D) = "white" {}
		_Color ("Tint", Color) = (1,1,1,1)
		_Cutoff ("Alpha cutoff", Range(0,1)) = 0.5
		[Toggle] _AlphaTest ("Alpha test", Float) = 0
	}
	SubShader
	{
		Tags { "RenderType"="TransparentCutout" "Queue"="AlphaTest" "RenderPipeline"="HDRenderPipeline" }
		Cull Off

		Pass
		{
			HLSLPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 4.5
			#pragma multi_compile_instancing
			#pragma multi_compile _ DOTS_INSTANCING_ON
			#include "../GFX/Shaders/HdrpLegacy.hlsl"

			TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
			CBUFFER_START(UnityPerMaterial)
			float4 _MainTex_ST;
			float4 _Color;
			float _Cutoff;
			float _AlphaTest;
			CBUFFER_END

			float4 _SanHdrpSunDir;   // towards the sun
			float4 _SanHdrpSunLux;   // sun colour x illuminance, linear
			float4 _SanHdrpAmbient;  // flat ambient illuminance, linear

			struct A { float3 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
			struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 n : TEXCOORD1; };

			V vert (A v)
			{
				V o;
				UNITY_SETUP_INSTANCE_ID(v);
				o.pos = ObjectToClip(v.vertex);
				o.uv = v.uv;
				o.n = TransformObjectToWorldNormal(v.normal);
				return o;
			}

			float4 frag (V i, bool front : SV_IsFrontFace) : SV_Target
			{
				float4 c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv) * _Color;
				if (_AlphaTest > 0.5) clip(c.a - _Cutoff);
				float3 n = normalize(i.n) * (front ? 1 : -1);
				float ndl = saturate(dot(n, normalize(_SanHdrpSunDir.xyz)));
				float3 e = _SanHdrpSunLux.rgb * ndl + _SanHdrpAmbient.rgb;
				return float4(c.rgb * e * (INV_PI * GetCurrentExposureMultiplier()), 1);
			}
			ENDHLSL
		}
	}
}
