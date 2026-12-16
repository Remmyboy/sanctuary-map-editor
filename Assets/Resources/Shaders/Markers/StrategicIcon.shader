// A game strategic icon (Gameplay/StrategicIcons/*.png, from the game's
// bundles) on an editor marker: a quad turned to face the camera, drawn over
// the terrain. The game draws these icons with its own engine renderer
// (Shaders/StrategicIcons/StrategicIcon_Default and _Resource, fed by the
// engine's icon atlas), which a mesh renderer can't drive; this decodes the
// icon images the same way:
// - unit icons (Default): magenta (1, 0, 1) is the team colour key, every
//   other texel is the icon's own colour (GetStrategicIconColor in
//   StrategicIconUtils.hlsl);
// - resource icons (Resource): red is the body, green the glow, coloured
//   between _ColorNormal and _ColorGlow (read from the game's
//   Icon_Resource material).
Shader "Hidden/Sanctuary/StrategicIcon"
{
	Properties
	{
		_MainTex ("Icon", 2D) = "white" {}
		_TeamColor ("Team colour", Color) = (1, 1, 1, 1)
		_ColorNormal ("Glow colour", Color) = (1, 1, 1, 1)
		_ColorGlow ("Glow colour (pulse)", Color) = (1, 1, 1, 1)
		_GlowSpeed ("Glow speed", Float) = 0
		_Resource ("Resource icon", Float) = 0
		_Opacity ("Opacity (0 hides the icon)", Float) = 1
	}
	SubShader
	{
		Tags { "RenderType"="Transparent" "Queue"="Transparent+100" "RenderPipeline"="HDRenderPipeline" }
		Pass
		{
			ZTest Always ZWrite Off Cull Off
			Blend SrcAlpha OneMinusSrcAlpha
			HLSLPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 4.5
			#include "../../../GFX/Shaders/HdrpLegacy.hlsl"

			TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
			CBUFFER_START(UnityPerMaterial)
			float4 _MainTex_ST, _TeamColor, _ColorNormal, _ColorGlow;
			float _GlowSpeed, _Resource, _Opacity;
			CBUFFER_END

			struct A { float3 vertex : POSITION; float2 uv : TEXCOORD0; };
			struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

			V vert (A v)
			{
				V o;
				// The quad's corners spread along the camera's right and up,
				// sized by the object's scale (Marker2D keeps it on screen).
				float3 centre = TransformObjectToWorld(float3(0, 0, 0));
				float size = length(float3(UNITY_MATRIX_M[0].x, UNITY_MATRIX_M[1].x, UNITY_MATRIX_M[2].x));
				float3 right = UNITY_MATRIX_V[0].xyz, up = UNITY_MATRIX_V[1].xyz;
				o.pos = TransformWorldToHClip(centre + (right * v.vertex.x + up * v.vertex.y) * size);
				o.uv = v.uv;
				return o;
			}

			float4 frag (V i) : SV_Target
			{
				float4 t = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
				if (_Resource > 0.5)
				{
					float pulse = saturate(sin(_Time.y * _GlowSpeed) * 0.5 + 0.5);
					float3 glow = lerp(_ColorNormal.rgb, _ColorGlow.rgb, pulse);
					return float4(t.r * t.rgb + t.g * glow * (1 - t.r), saturate(t.r + t.g) * _Opacity);
				}
				// The key is exact in the source; compression blurs it a little.
				if (t.r > 0.9 && t.g < 0.1 && t.b > 0.9) t.rgb = _TeamColor.rgb;
				t.a *= _Opacity;
				return t;
			}
			ENDHLSL
		}
	}
}
