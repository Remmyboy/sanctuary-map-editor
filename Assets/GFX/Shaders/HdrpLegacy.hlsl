// Shared by the editor's own simple shaders after the move to HDRP: the HDRP
// transforms (camera-relative rendering) in place of UnityCG.cginc.
// Colours are written straight into HDRP's pre-exposed colour buffer.
#ifndef SANCTUARY_HDRP_LEGACY
#define SANCTUARY_HDRP_LEGACY
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

float4 ObjectToClip(float3 positionOS) { return TransformWorldToHClip(TransformObjectToWorld(positionOS)); }
#endif
