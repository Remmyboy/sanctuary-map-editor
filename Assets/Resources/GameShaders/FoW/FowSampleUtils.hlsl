//UNITY_SHADER_NO_UPGRADE
//#ifndef MYHLSLINCLUDE_INCLUDED
//#define MYHLSLINCLUDE_INCLUDED
//#endif

//#ifdef MYHLSLINCLUDE_INCLUDED

float4 _FowProjection;
TEXTURE2D(_FowBuffer);
TEXTURE2D(_WaterFowBuffer);
//SAMPLER(sampler_FowBuffer);
//SAMPLER(sampler_WaterFowBuffer);
SamplerState sampler_linear_clamp;

float _FowBlur;
float _WaterFowBlur;

void SampleFogOfWar_float(float3 worldPosition, out float fow)
{
	float2 uv = (worldPosition.xz - _FowProjection.xy) / _FowProjection.zw;

	float uvMask = step(0.0, uv.x) * step(-1, -uv.x) * step(0.0, uv.y) * step(-1, -uv.y);

	float aa = length(worldPosition.xyz) * 0.0002;

    float4 fowMask = SAMPLE_TEXTURE2D(_FowBuffer, sampler_linear_clamp, uv);

    fow = smoothstep(0.5 + _FowBlur * 1000 + aa, 0.5 - _FowBlur * 1000 - aa, (fowMask.r) * 1000) * uvMask;// * saturate(fowMask.r * 10000);
}

void SampleFogOfWarTexture_float(float3 worldPosition, out float4 mask)
{
	float2 uv = (worldPosition.xz - _FowProjection.xy) / _FowProjection.zw;

    mask = SAMPLE_TEXTURE2D(_FowBuffer, sampler_linear_clamp, uv);
}

void SampleWaterFogOfWar_float(float3 worldPosition, out float fow)
{
    float2 uv = (worldPosition.xz - _FowProjection.xy) / _FowProjection.zw;

    float uvMask = step(0.0, uv.x) * step(-1, -uv.x) * step(0.0, uv.y) * step(-1, -uv.y);

    float aa = length(worldPosition.xyz) * 0.0002;

    float4 fowMask = SAMPLE_TEXTURE2D(_WaterFowBuffer, sampler_linear_clamp, uv);

    fow = smoothstep(0.5 + _WaterFowBlur * 1000 + aa, 0.5 - _WaterFowBlur * 1000 - aa, (fowMask.r) * 1000) * uvMask; // * saturate(fowMask.r * 10000);
}

//#endif