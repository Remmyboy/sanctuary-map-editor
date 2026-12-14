Shader "Hidden/Sanctuary/FogOfWar"
{
    HLSLINCLUDE

    #pragma target 4.5
    #pragma only_renderers d3d11 playstation xboxone vulkan metal switch

    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/PostProcessing/Shaders/FXAA.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/PostProcessing/Shaders/RTUpscale.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/NormalBuffer.hlsl"
	#include "FowSampleUtils.hlsl"
    #include "RangeRingsSampleUtils.hlsl"

    struct Attributes
    {
        uint vertexID : SV_VertexID;
        UNITY_VERTEX_INPUT_INSTANCE_ID
    };

    struct Varyings
    {
        float4 positionCS : SV_POSITION;
        float2 texcoord   : TEXCOORD0;
        UNITY_VERTEX_OUTPUT_STEREO
    };

    Varyings Vert(Attributes input)
    {
        Varyings output;
        UNITY_SETUP_INSTANCE_ID(input);
        UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
        output.positionCS = GetFullScreenTriangleVertexPosition(input.vertexID);
        output.texcoord = GetFullScreenTriangleTexCoord(input.vertexID);
        return output;
    }

	PositionInputs posInput;

    float3 GetWorldPosition(float2 positionCS, float depth) {
        //float depth = LoadCameraDepth(positionCS);
        posInput = GetPositionInput(positionCS, _ScreenSize.zw, depth, UNITY_MATRIX_I_VP, UNITY_MATRIX_V);
        //return posInput.positionWS + _WorldSpaceCameraPos.xyz;
        return posInput.positionWS;
    }

    // List of properties to control your post process effect
    TEXTURE2D_X(_InputTexture);

    TEXTURE2D(_TerrainHeightmap);
    //SAMPLER(sampler_BuildRangeBuffer);
    float _TerrainHeightmapR8G8;
    float4 _TerrainSize;
    float4 _TerrainPosition;
    SamplerState my_linear_mirror_sampler;
    float4 _WaterLevel;

	float _FowIntensity;
	float _FowSaturation;
	float4 _FowColor;

    void DecodeHeightmap(float4 heightMap, float R8G8, out float height)
    {
        if (R8G8 > 0)
        {
            float2 kDecodeDot = float2(1.0, 1 / 255.0);
            height = dot(heightMap.gr, kDecodeDot);
        }
        else
        {
            height = heightMap.r;
        }
    }

    float SampleHeightmap(float3 positionABS)
    {
        float2 uv = float2(positionABS.x / _TerrainSize.x, positionABS.z / _TerrainSize.z);
        // Sanctuary: _TerrainSize.z is -length (the terrain spans -z), so uv.y
        // runs from the north edge; the heightmap's row 0 is south.
        uv.y = 1.0 - uv.y;
        float height = 0;
        DecodeHeightmap(SAMPLE_TEXTURE2D(_TerrainHeightmap, my_linear_mirror_sampler, uv), _TerrainHeightmapR8G8, height);
        return height * _TerrainSize.y * 2.0 - _TerrainPosition.y;
    }

    void Unity_InverseLerp_float4(float A, float B, float T, out float Out)
    {
        Out = (T - A) / (B - A);
    }

    float4 CustomPostProcess(Varyings input) : SV_Target
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

        uint2 positionSS = input.texcoord * _ScreenSize.xy;
        float3 outColor = LOAD_TEXTURE2D_X(_InputTexture, positionSS).xyz;

		float luma = max(max(outColor.r, outColor.g), outColor.b);
		float emissionLerp = (1.0 - saturate((luma - 4.0) / 10.0 ));
        

        float depth = LoadCameraDepth(input.positionCS.xy);
        float3 worldPos = GetWorldPosition(input.positionCS.xy, depth);
        float3 positionABS = GetAbsolutePositionWS(worldPos);

        float waterHeight = _WaterLevel.x;
        float3 cameraPos = _WorldSpaceCameraPos.xyz;

        if (positionABS.y < waterHeight && cameraPos.y > waterHeight)
        {
            float3 ray = positionABS - cameraPos;
            float t = (waterHeight - cameraPos.y) / ray.y;

            positionABS = cameraPos + ray * t;
        }

		float depthLerp = saturate(depth * 100000);

        NormalData normalData;
        DecodeFromNormalBuffer(positionSS, normalData);
        float3 N = normalData.normalWS;
        float normalMask = 1.0 - saturate(dot(N, float3(0, -1, 0)));

        //float4 rings = 0.0;
        //SampleRangeRings_float(worldPos, positionABS, rings);

		float fow = 0;
		SampleFogOfWar_float(positionABS - _WorldSpaceCameraPos, fow);
	
        //create a new color and use that as the fog of war color.
        float greyscaleValue = 0.3 * outColor.r + 0.59 * outColor.g + 0.11 * outColor.b; //weighted average to match human perception of color channels

        float3  newColor = lerp(greyscaleValue.rrr, outColor, _FowSaturation);
        newColor *= _FowColor.rgb;

        outColor = lerp(outColor, newColor, saturate((1.0 - fow) * depthLerp * emissionLerp) * normalMask * _FowIntensity * _FowColor.a);
        //outColor = lerp(outColor, rings.rgb, rings.a * waterMask);

        return float4(outColor, 1);
    }

    ENDHLSL

    SubShader
    {
        Pass
        {
            Name "FogOfWar"

            ZWrite Off
            ZTest Always
            Blend Off
            Cull Off

            HLSLPROGRAM
                #pragma fragment CustomPostProcess
                #pragma vertex Vert
            ENDHLSL
        }
    }
    Fallback Off
}
