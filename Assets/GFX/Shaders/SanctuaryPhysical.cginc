// The game's lighting chain, for the terrain and props (set by
// SanctuaryLighting.Apply). The game renders with HDRP in linear light:
//   sun:  tint (linear) x lux x colour temperature, Lambert
//   sky:  irradiance of the map's HDRI at skyboxExposure, turned by -skyboxRotation
//   then: x 1 / (1.2 x 2^(exposure - exposureCompensation))
//   then: gain and lift from the game's HDRPDefaultSettings, in ACEScg
//   then: HDRP's approximate ACES tone mapper (Color.hlsl AcesTonemap,
//         useFullACES off), whose constants come from the Academy's ACES
//         reference implementation.
//   fog:  the game's PlayableAreaFog pass, its linear and height fog toward
//         the sky's colour (inside the playable area its area fog is zero)
//   fog of war (optional): the game's FogOfWar pass for ground nobody sees.
// Not modelled: specular, bloom, vignette, SSAO, contact shadows.
#ifndef SANCTUARY_PHYSICAL_INCLUDED
#define SANCTUARY_PHYSICAL_INCLUDED

float _SanPhysOn;        // 1 when the game's lighting is in use
float4 _SanPhysSun;      // sun irradiance at normal incidence, lux, linear RGB
float4 _SanPhysSH[9];    // sky irradiance, SH L2 with the cosine lobe folded in, lux
float4 _SanPhysSky;      // xy: cos/sin of -skyboxRotation
float4 _SanPhysParams;   // x: exposure multiplier, y: gain, z: lift, w: albedo scale
float _SanPhysFow;
float4 _SanPhysLinearFog;  // start, end, power, intensity (the map's linearFog*)
float4 _SanPhysHeightFog;  // range x, range y, power, intensity (heightFog*)
float4 _SanPhysHeightFogDist; // heightFogStart, heightFogEnd
float _SanPhysFogDist;        // >0: view distance for the fog (top-down preview), game metres
float4 _SanPhysLinearFogCam;  // linearFogCameraStart, End, -, Intensity       // 1: draw the whole map as unseen under fog of war

// n in the game's world (y up, z north).
float3 SanSkyIrradiance(float3 n)
{
	float2 cs = _SanPhysSky.xy;
	float3 d = float3(dot(float3(cs.x, 0, -cs.y), n), n.y, dot(float3(cs.y, 0, cs.x), n));
	float3 e = _SanPhysSH[0].rgb
		+ _SanPhysSH[1].rgb * d.y + _SanPhysSH[2].rgb * d.z + _SanPhysSH[3].rgb * d.x
		+ _SanPhysSH[4].rgb * (d.x * d.y) + _SanPhysSH[5].rgb * (d.y * d.z)
		+ _SanPhysSH[6].rgb * (3 * d.y * d.y - 1) + _SanPhysSH[7].rgb * (d.x * d.z)
		+ _SanPhysSH[8].rgb * (d.x * d.x - d.z * d.z);
	return max(e, 0);
}

static const float3x3 SanSRGB_2_AP1 = { 0.61319, 0.33951, 0.04737, 0.07021, 0.91634, 0.01345, 0.02062, 0.10957, 0.86961 };
static const float3x3 SanAP1_2_AP0 = { 0.6954522414, 0.1406786965, 0.1638690622, 0.0447945634, 0.8596711185, 0.0955343182, -0.0055258826, 0.0040252103, 1.0015006723 };
static const float3x3 SanAP0_2_AP1 = { 1.4514393161, -0.2365107469, -0.2149285693, -0.0765537734, 1.1762296998, -0.0996759264, 0.0083161484, -0.0060324498, 0.9977163014 };
static const float3x3 SanAP1_2_XYZ = { 0.6624541811, 0.1340042065, 0.1561876870, 0.2722287168, 0.6740817658, 0.0536895174, -0.0055746495, 0.0040607335, 1.0103391003 };
static const float3x3 SanXYZ_2_AP1 = { 1.6410233797, -0.3248032942, -0.2364246952, -0.6636628587, 1.6153315917, 0.0167563477, 0.0117218943, -0.0082844420, 0.9883948585 };
static const float3x3 SanD60_2_D65 = { 0.98722400, -0.00611327, 0.0159533, -0.00759836, 1.00186000, 0.0053302, 0.00307257, -0.00509595, 1.0816800 };
static const float3x3 SanXYZ_2_REC709 = { 3.2409699419, -1.5373831776, -0.4986107603, -0.9692436363, 1.8759675015, 0.0415550574, 0.0556300797, -0.2039769589, 1.0569715142 };
static const float3 SanAP1_RGB2Y = float3(0.272229, 0.674082, 0.0536895);

float SanAcesSaturation(float3 c)
{
	float mi = min(c.r, min(c.g, c.b)), ma = max(c.r, max(c.g, c.b));
	return (max(ma, 1e-4) - max(mi, 1e-4)) / max(ma, 1e-2);
}

float SanAcesYC(float3 c)
{
	float k = max(c.b * (c.b - c.g) + c.g * (c.g - c.r) + c.r * (c.r - c.b), 0);
	return (c.b + c.g + c.r + 1.75 * sqrt(k)) / 3.0;
}

float SanAcesSigmoid(float x)
{
	float t = max(1.0 - abs(x / 2.0), 0.0);
	return (1.0 + sign(x) * (1.0 - t * t)) / 2.0;
}

float SanAcesGlow(float yc, float gain, float mid)
{
	if (yc <= 2.0 / 3.0 * mid) return gain;
	if (yc >= 2.0 * mid) return 0;
	return gain * (mid / yc - 0.5);
}

float SanAcesHue(float3 c)
{
	if (c.r == c.g && c.g == c.b) return 0;
	float h = 57.2957795 * atan2(sqrt(3.0) * (c.g - c.b), 2.0 * c.r - c.g - c.b);
	return h < 0 ? h + 360 : h;
}

// ACES (AP0) in, linear Rec.709 display values out.
float3 SanAcesTonemap(float3 aces)
{
	float sat = SanAcesSaturation(aces);
	float s = SanAcesSigmoid((sat - 0.4) / 0.2);
	aces *= 1.0 + SanAcesGlow(SanAcesYC(aces), 0.05 * s, 0.08);

	float hue = SanAcesHue(aces);
	if (hue > 180) hue -= 360;
	float w = smoothstep(0.0, 1.0, 1.0 - abs(2.0 * hue / 135.0));
	w *= w;
	aces.r += w * sat * (0.03 - aces.r) * (1.0 - 0.82);

	float3 cg = max(0, mul(SanAP0_2_AP1, aces));
	cg = lerp(dot(cg, SanAP1_RGB2Y).xxx, cg, 0.96);
	float3 post = (cg * (cg + 0.0245786) - 0.000090537) / (cg * (0.983729 * cg + 0.4329510) + 0.238081);

	float3 xyz = mul(SanAP1_2_XYZ, post);
	float div = max(dot(xyz, 1.0), 1e-4);
	float3 xyY = float3(xyz.xy / div, pow(clamp(xyz.y, 0, 65504), 0.9811));
	float m = xyY.z / max(xyY.y, 1e-4);
	xyz = float3(xyY.x * m, xyY.z, (1.0 - xyY.x - xyY.y) * m);
	float3 lin = mul(SanXYZ_2_AP1, xyz);

	lin = lerp(dot(lin, SanAP1_RGB2Y).xxx, lin, 0.93);
	return mul(SanXYZ_2_REC709, mul(SanD60_2_D65, mul(SanAP1_2_XYZ, lin)));
}

float3 SanLinearToSRGB(float3 c)
{
	c = saturate(c);
	return c <= 0.0031308 ? c * 12.92 : 1.055 * pow(c, 1.0 / 2.4) - 0.055;
}

// Scene radiance (linear Rec.709) to the sRGB value the game would show.
float3 SanDisplay(float3 radiance)
{
	float3 cg = mul(SanSRGB_2_AP1, radiance * _SanPhysParams.x);
	cg = cg * _SanPhysParams.y + _SanPhysParams.z;
	return SanLinearToSRGB(SanAcesTonemap(mul(SanAP1_2_AP0, cg)));
}

// The editor works in gamma space; the terrain's baked layer colours are
// stored at 1 / albedo scale so the game's x2 remap fits in 8 bits.
float3 SanTerrainAlbedo(float3 albedoGamma)
{
	return pow(max(albedoGamma, 0), 2.2) * _SanPhysParams.w;
}

float SanInvLerp(float a, float b, float t) { return (t - a) / (b - a); }

// wpos: editor world position (a tenth of the game's units).
// ao: ambient occlusion, which HDRP applies to the sky (indirect) light
// only - for the terrain, its layers' mask green (RTS/TerrainLit).
float3 SanPhysicalShade(float3 albedo, float3 nGame, float3 toSunGame, float shadow, float3 wpos, float ao)
{
	float3 e = _SanPhysSun.rgb * saturate(dot(nGame, toSunGame)) * shadow + SanSkyIrradiance(nGame) * ao;
	float3 c = albedo * e / 3.14159265;

	// PlayableAreaFog.shader: fog colour is the baked sky looking back
	// along the view ray, blurred (a high mip of the GGX-convolved sky);
	// the sky's irradiance / pi stands in for that blur.
	float3 posG = wpos * 10.0, camG = _WorldSpaceCameraPos.xyz * 10.0;
	float dist = distance(posG, camG);
	float3 toCam = normalize(camG - posG);
	if (_SanPhysFogDist > 0)
	{
		// The orthographic preview camera sits far above the map; use the
		// game camera that would frame it, looking straight down.
		dist = _SanPhysFogDist;
		toCam = float3(0, 1, 0);
		camG = posG + float3(0, dist, 0);
	}
	float3 skyCol = SanSkyIrradiance(float3(-toCam.x, -toCam.y, toCam.z)) / 3.14159265;
	float lf = pow(saturate(SanInvLerp(_SanPhysLinearFog.x, _SanPhysLinearFog.y, dist)), _SanPhysLinearFog.z) * _SanPhysLinearFog.w;
	lf = lerp(lf, _SanPhysLinearFogCam.w, saturate(SanInvLerp(_SanPhysLinearFogCam.x, _SanPhysLinearFogCam.y, camG.y)));
	c = lerp(c, skyCol, lf);
	float hf = pow(saturate(SanInvLerp(_SanPhysHeightFog.y, _SanPhysHeightFog.x, posG.y)), _SanPhysHeightFog.z) * _SanPhysHeightFog.w
		* sqrt(saturate(SanInvLerp(_SanPhysHeightFogDist.x, _SanPhysHeightFogDist.y, dist)));
	c = lerp(c, skyCol, hf);
	// FogOfWar.shader with the game's MapProfile values (saturation 0.7,
	// colour 0.4/0.416/0.502 at alpha 0.8, intensity 1 while FoW is on),
	// fading out on surfaces facing down. Applied before exposure, which
	// it commutes with.
	if (_SanPhysFow > 0.5)
	{
		float grey = dot(c, float3(0.3, 0.59, 0.11));
		float3 fogged = lerp(grey.xxx, c, 0.7) * float3(0.4, 0.41568628, 0.5019608);
		c = lerp(c, fogged, 0.8 * (1.0 - saturate(-nGame.y)));
	}
	return SanDisplay(c);
}

#endif
