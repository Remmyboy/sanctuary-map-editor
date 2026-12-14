/*float mod(float a, float b)
{
	return a - (b * floor(a / b));
}

float4 SampleRangeRing_Stroke(float4 inputBuffer, float aa)
{
	float radius = inputBuffer.r;
	float distToCenter = inputBuffer.g;
	float dist = distToCenter - radius;

	float angle = inputBuffer.b;

	float stepAngle = (1.0 / (floor(40.0 * radius)));
	float StrokeToEmptyProp = 0.25;
	float thickness = 0.002;
	//float strokeStep = step(mod(angle, stepAngle), stepAngle * StrokeToEmptyProp);

	float angleMod = mod(angle, stepAngle) / stepAngle;
	angleMod -= 0.5;

	float strokeStep = smoothstep(StrokeToEmptyProp - 0.005 - aa, StrokeToEmptyProp + 0.005 + aa, abs(angleMod) * 2.0);
	//float strokeStep = abs(angleMod);

	//vec2 circleUv = vec2(strokeStep, clamp(abs(dist) / (thickness + aa) * 2.0, 0.0, 1.0));
	float2 circleUv = float2(strokeStep, clamp(abs(dist) / (thickness) * 2.0, 0.0, 1.0));

	float alpha = 1.0 - smoothstep(0.48 * (thickness - aa), 0.52 * (thickness + aa), abs(dist));
	float mask = alpha * strokeStep;

	return mask.rrrr;
}*/

float SampleRangeRing(float inputBuffer, float aa, float thickness)
{
	return 1.0 - smoothstep(0.48 * (thickness - aa), 0.5 * (thickness + aa), abs(inputBuffer));
}

void SampleRangeRing_float(float inputBuffer, float aa, float thickness, float4 Color, out float4 value) 
{
    value = float4(Color.r, Color.g, Color.b, Color.a * SampleRangeRing(inputBuffer, aa, thickness));
}


float _RangeRingsActive;

float4 _RangeProjection;
TEXTURE2D(_RangeRingsBuffer);
SAMPLER(sampler_RangeRingsBuffer);


void SampleRangeRings_float(float3 worldPosition, float3 absWorldPosition, out float4 color)
{
	float2 uv = (absWorldPosition.xz - _RangeProjection.xy) / _RangeProjection.zw;
	float uvMask = saturate(uv.x * 1000) * saturate(uv.y * 1000) * saturate((1.0 - uv.x) * 1000) * saturate((1.0 - uv.y) * 1000);

	color = SAMPLE_TEXTURE2D(_RangeRingsBuffer, sampler_RangeRingsBuffer, uv);
	color.a *= uvMask * _RangeRingsActive;
}

TEXTURE2D(_HoleBuffer);
SAMPLER(sampler_HoleBuffer);
void SampleHoles_float(float3 absWorldPosition, out float holes)
{
	float2 uv = (absWorldPosition.xz - _RangeProjection.xy) / _RangeProjection.zw;

	float uvMask = step(0.0, uv.x) * step(-1, -uv.x) * step(0.0, uv.y) * step(-1, -uv.y);
	
    float buffer = SAMPLE_TEXTURE2D(_HoleBuffer, sampler_HoleBuffer, uv).r;

    holes = 1.0 - buffer * uvMask * _RangeRingsActive;
}
