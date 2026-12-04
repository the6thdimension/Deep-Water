#ifndef NWH_CAR_PAINT_INPUT_INCLUDED
#define NWH_CAR_PAINT_INPUT_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl"

// One shared UnityPerMaterial for every pass, otherwise the SRP Batcher rejects the shader.
CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    float4 _NormalMap_ST;
    float4 _ClearCoatNormalMap_ST;
    half4 _BaseColor;
    half4 _ShiftColor;
    half _Metallic;
    half _Smoothness;
    half _NormalStrength;
    half _FlakeScale;
    half _FlakeDensity;
    half _FlakeIntensity;
    half _ColorShiftAmount;
    half _ColorShiftPower;
    half _ClearCoat;
    half _ClearCoatRoughness;
    half _ClearCoatNormalStrength;
    half _OrangePeelScale;
    half _OrangePeelStrength;
    half _OcclusionStrength;
CBUFFER_END

TEXTURE2D(_NormalMap);
SAMPLER(sampler_NormalMap);
TEXTURE2D(_ClearCoatNormalMap);
SAMPLER(sampler_ClearCoatNormalMap);
// Both default to white, so _Metallic and _Smoothness act as plain values until a mask is bound.
TEXTURE2D(_MetallicGlossMap);
SAMPLER(sampler_MetallicGlossMap);
TEXTURE2D(_OcclusionMap);
SAMPLER(sampler_OcclusionMap);

#endif
