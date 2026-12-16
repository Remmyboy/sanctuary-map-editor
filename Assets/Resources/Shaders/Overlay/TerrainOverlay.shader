// Editor terrain overlays (brush, slope, terrain types, mask view, pathing,
// grids, centre lines), ported from the old SanctuaryTerrain.shader
// (renderBrush, renderSlope, renderTerrainType, renderMask,
// renderGridOverlay, renderCenterLines and the _SanPath block).
// Under HDRP the terrain is drawn by the game's own shader, so these are
// applied after post-processing: each pixel's world position comes from the
// depth buffer and only pixels on the terrain surface are touched.
Shader "Hidden/Sanctuary/TerrainOverlay"
{
    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" }
        Pass
        {
            Name "TerrainOverlay"
            ZWrite Off ZTest Always Cull Off Blend Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5
            #pragma only_renderers d3d11 vulkan metal
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RenderPass/CustomPass/CustomPassCommon.hlsl"

            TEXTURE2D_X(_OvSource);

            // Deformable terrain globals (DeformableTerrain.cs)
            TEXTURE2D(_TerrainHeightmapTexture);
            float4 _TerrainHeightmapScale;      // (spacing x, sample to height, spacing z, 0)
            float4 _TerrainHeightmapRecipSize;  // (1/res, 1/res, 1/(res-1), 1/(res-1))
            float4 _DeformableTerrainPosition;

            float4 _OvTerrain; // (x0, z0, width, length) of the editor terrain, editor units

            // The old terrain material's properties, copied each frame
            float TerrainScale;
            int _Grid, _Lines, _GridType, _Slope, _Brush, _BrushPainting, _HideTerrainType;
            float _GridScale, _GridCamDist, _TerrainTypeCapacity;
            float _BrushSize, _BrushUvX, _BrushUvY;
            int _SelectedStratum;
            TEXTURE2D(_GridTexture); SAMPLER(sampler_GridTexture);
            TEXTURE2D(_SlopeTex);
            TEXTURE2D(_BrushTex);
            TEXTURE2D(_TerrainTypeAlbedo);
            TEXTURE2D(UtilitySamplerA);
            TEXTURE2D(UtilitySamplerB);

            // Globals
            int _ShowMask, _HideTextures, _ShowNormals;
            float _SanPathOn;
            float WaterElevation;
            TEXTURE2D(_SanPath);


            float TerrainHeightAt(float2 xz)
            {
                float2 texel = (xz - _DeformableTerrainPosition.xz) / _TerrainHeightmapScale.xz;
                float2 uv = (texel + 0.5) * _TerrainHeightmapRecipSize.xy;
                float h = SAMPLE_TEXTURE2D_LOD(_TerrainHeightmapTexture, s_linear_clamp_sampler, uv, 0).r;
                return h * _TerrainHeightmapScale.y + _DeformableTerrainPosition.y;
            }

            // The ground's normal from the heightmap, one cell either side.
            float3 TerrainNormal(float2 xz)
            {
                float2 d = _TerrainHeightmapScale.xz;
                float hx = TerrainHeightAt(xz + float2(d.x, 0)) - TerrainHeightAt(xz - float2(d.x, 0));
                float hz = TerrainHeightAt(xz + float2(0, d.y)) - TerrainHeightAt(xz - float2(0, d.y));
                return normalize(float3(-hx / (2 * d.x), 1, -hz / (2 * d.y)));
            }

            float3 Brush(float2 uv)
            {
                float3 emit = 0;
                if (_Brush > 0)
                {
                    uv.y = 1 - uv.y;
                    float2 buv = ((uv - float2(_BrushUvX, _BrushUvY)) * _GridScale) / (_BrushSize * _GridScale * 0.002);
                    float4 bc = SAMPLE_TEXTURE2D_LOD(_BrushTex, s_linear_clamp_sampler, buv, 0);
                    if (all(buv >= 0) && all(buv <= 1))
                    {
                        float l = saturate(_BrushSize / 20);
                        float from = 0.1, to = lerp(0.2, 0.13, l), range = lerp(0.015, 0.008, l);
                        if (bc.r >= from && bc.r <= to)
                        {
                            float aa = 1;
                            if (bc.r < from + range) aa = (bc.r - from) / range;
                            else if (bc.r > to - range) aa = 1 - (bc.r - (to - range)) / range;
                            emit += float3(0, 0.3, 1) * (saturate(aa) * 0.8);
                        }
                        emit += float3(0, bc.r * 0.1, bc.r * 0.2) * (_BrushPainting <= 0 ? 1 : 0.2);
                    }
                }
                return emit;
            }

            float3 Grid(float2 uv)
            {
                float3 emit = 0;
                float cells = 1 / max(TerrainScale, 1e-6);
                if (_Grid > 0)
                {
                    #define G(s) SAMPLE_TEXTURE2D(_GridTexture, sampler_GridTexture, uv * (s))
                    if (_GridType == 0)
                    {
                        emit += G(cells / 2).b * smoothstep(1.5, 0, _GridCamDist);
                        emit = lerp(emit, float3(0, 1, 0), G(cells / 8).b);
                    }
                    else if (_GridType == 1)
                    {
                        emit += G(cells).b * smoothstep(1, 0, _GridCamDist);
                        emit = lerp(emit, float3(1, 0, 0), G(cells / 16).b * smoothstep(10, 3, _GridCamDist));
                        emit += float3(0, 0, 1) * G(cells / 128).g;
                    }
                    else if (_GridType == 2)
                    {
                        float2 u = cells <= 256 ? uv * 0.5 : uv;
                        emit += float3(0, 1, 0) * SAMPLE_TEXTURE2D(_GridTexture, sampler_GridTexture, u * 16).g;
                    }
                    #undef G
                }
                if (_Lines > 0)
                {
                    float c = lerp(0.05, 0.15, _GridCamDist) * TerrainScale;
                    if (abs(uv.x - 0.5) < c || abs(uv.y - 0.5) < c) emit = float3(0.4, 1, 0);
                }
                return emit;
            }

            float4 Frag(Varyings v) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(v);
                float depth = LoadCameraDepth(v.positionCS.xy);
                float4 col = LOAD_TEXTURE2D_X(_OvSource, v.positionCS.xy);
                if (depth <= 0) return col;

                PositionInputs pi = GetPositionInput(v.positionCS.xy, _ScreenSize.zw, depth, UNITY_MATRIX_I_VP, UNITY_MATRIX_V);
                float3 ws = GetAbsolutePositionWS(pi.positionWS);
                // north-up map UV, as the old shader's position.xy
                float2 uv = float2((ws.x - _OvTerrain.x) / _OvTerrain.z, 1 - (ws.z - _OvTerrain.y) / _OvTerrain.w);
                if (any(uv < 0) || any(uv > 1)) return col;
                float h = TerrainHeightAt(ws.xz);
                if (abs(ws.y - h) > 0.25 + 0.002 * pi.linearDepth) return col; // props, water, markers

                // composed in gamma, as the old (gamma-space) editor did
                float3 c = LinearToSRGB(saturate(col.rgb));
                // View > Untextured: plain clay lit from the north-west; View > Normals.
                if (_HideTextures == 1 || _ShowNormals == 1)
                {
                    float3 n = TerrainNormal(ws.xz);
                    if (_ShowNormals == 1) c = n * 0.5 + 0.5;
                    else
                    {
                        float lit = saturate(dot(n, normalize(float3(-0.45, 0.8, 0.4))));
                        c = float3(0.62, 0.6, 0.57) * (0.28 + 0.72 * lit);
                    }
                }
                if (_SanPathOn > 0.5)
                {
                    float blocked = SAMPLE_TEXTURE2D_LOD(_SanPath, s_linear_clamp_sampler, uv, 0).r;
                    if (_SanPathOn > 1.5)
                        c = lerp(c, blocked > 0.5 ? float3(0.9, 0.1, 0.1) : float3(0.1, 0.85, 0.2), blocked > 0.5 ? 0.35 : 0.45);
                    else
                        c = lerp(c, float3(0.9, 0.1, 0.1), blocked * 0.55);
                }
                if (_Slope > 0)
                {
                    float3 s = SAMPLE_TEXTURE2D_LOD(_SlopeTex, s_linear_clamp_sampler, float2(uv.x, 1 - uv.y), 0).rgb * 0.8;
                    if (ws.y < WaterElevation) s += float3(0, 0, 0.1);
                    c = lerp(c, s, 0.8);
                }
                if (_HideTerrainType == 0)
                {
                    float4 t = SAMPLE_TEXTURE2D_LOD(_TerrainTypeAlbedo, s_linear_clamp_sampler, uv, 0);
                    c = lerp(c, t.rgb, t.a * _TerrainTypeCapacity);
                }
                if (_ShowMask == 1 && _SelectedStratum >= 1 && _SelectedStratum <= 8)
                {
                    float4 m = _SelectedStratum <= 4 ? SAMPLE_TEXTURE2D_LOD(UtilitySamplerA, s_linear_clamp_sampler, uv, 0)
                                                     : SAMPLE_TEXTURE2D_LOD(UtilitySamplerB, s_linear_clamp_sampler, uv, 0);
                    int i = (_SelectedStratum - 1) % 4;
                    c = m[i].xxx;
                }
                c += Brush(uv) + Grid(uv);
                return float4(SRGBToLinear(saturate(c)), col.a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
