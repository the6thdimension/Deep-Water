#ifndef NWH_CAR_PAINT_FORWARD_PASS_INCLUDED
#define NWH_CAR_PAINT_FORWARD_PASS_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#if defined(LOD_FADE_CROSSFADE)
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
#endif
#include "CarPaintSurface.hlsl"

struct Attributes
{
    float4 positionOS         : POSITION;
    float3 normalOS           : NORMAL;
    float4 tangentOS          : TANGENT;
    float2 texcoord           : TEXCOORD0;
    float2 staticLightmapUV   : TEXCOORD1;
    float2 dynamicLightmapUV  : TEXCOORD2;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float2 uv                       : TEXCOORD0;
    float3 positionWS               : TEXCOORD1;
    float3 positionOS               : TEXCOORD2;
    half3  normalWS                 : TEXCOORD3;
    half4  tangentWS                : TEXCOORD4;    // xyz: tangent, w: sign

#ifdef _ADDITIONAL_LIGHTS_VERTEX
    half4  fogFactorAndVertexLight  : TEXCOORD5;
#else
    half   fogFactor                : TEXCOORD5;
#endif

#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
    float4 shadowCoord              : TEXCOORD6;
#endif

    DECLARE_LIGHTMAP_OR_SH(staticLightmapUV, vertexSH, 7);
#ifdef DYNAMICLIGHTMAP_ON
    float2 dynamicLightmapUV        : TEXCOORD8;
#endif
#ifdef USE_APV_PROBE_OCCLUSION
    float4 probeOcclusion           : TEXCOORD9;
#endif

    float4 positionCS               : SV_POSITION;
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

///////////////////////////////////////////////////////////////////////////////
//                        Two-normal clear coat                              //
///////////////////////////////////////////////////////////////////////////////
// URP shares one normal between the coat and the paint underneath, which leaves nowhere to put
// orange peel. These two mirror the glTF blend URP uses but take the coat normal separately, so
// the coat keeps its own N.L, reflection vector and Fresnel.

half3 CarPaintLighting(BRDFData brdfData, BRDFData coatBRDFData, Light light,
    half3 normalWS, half3 coatNormalWS, half3 viewDirectionWS, half coatMask, half coatFresnel)
{
    half attenuation = light.distanceAttenuation * light.shadowAttenuation;

    half NdotL = saturate(dot(normalWS, light.direction));
    half3 baseBRDF = brdfData.diffuse + brdfData.specular * DirectBRDFSpecular(brdfData, normalWS, light.direction, viewDirectionWS);
    half3 color = baseBRDF * (light.color * (attenuation * NdotL)) * (1.0h - coatMask * coatFresnel);

    half coatNdotL = saturate(dot(coatNormalWS, light.direction));
    half coatSpecular = kDielectricSpec.r * DirectBRDFSpecular(coatBRDFData, coatNormalWS, light.direction, viewDirectionWS);
    color += coatSpecular * coatMask * (light.color * (attenuation * coatNdotL));

    return color;
}

half3 CarPaintGlobalIllumination(BRDFData brdfData, BRDFData coatBRDFData, half coatMask,
    half3 bakedGI, half occlusion, float3 positionWS,
    half3 normalWS, half3 coatNormalWS, half3 viewDirectionWS,
    half coatFresnelTerm, half coatFresnel, float2 normalizedScreenSpaceUV)
{
    half3 reflectVector = reflect(-viewDirectionWS, normalWS);
    half fresnelTerm = Pow4(1.0h - saturate(dot(normalWS, viewDirectionWS)));

    half3 indirectSpecular = GlossyEnvironmentReflection(reflectVector, positionWS, brdfData.perceptualRoughness, 1.0h, normalizedScreenSpaceUV);
    half3 color = EnvironmentBRDF(brdfData, bakedGI, indirectSpecular, fresnelTerm);

    half3 coatReflectVector = reflect(-viewDirectionWS, coatNormalWS);
    half3 coatIndirectSpecular = GlossyEnvironmentReflection(coatReflectVector, positionWS, coatBRDFData.perceptualRoughness, 1.0h, normalizedScreenSpaceUV);
    half3 coatColor = EnvironmentBRDFClearCoat(coatBRDFData, coatMask, coatIndirectSpecular, coatFresnelTerm);

    return (color * (1.0h - coatMask * coatFresnel) + coatColor) * occlusion;
}

///////////////////////////////////////////////////////////////////////////////
//                        Vertex and Fragment                                //
///////////////////////////////////////////////////////////////////////////////

Varyings CarPaintPassVertex(Attributes input)
{
    Varyings output = (Varyings)0;

    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);
    VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS);

    output.positionCS = vertexInput.positionCS;
    output.positionWS = vertexInput.positionWS;
    output.positionOS = input.positionOS.xyz;
    output.uv = input.texcoord; // untransformed, each map applies its own ST in the fragment
    output.normalWS = half3(normalInput.normalWS);
    output.tangentWS = half4(normalInput.tangentWS, input.tangentOS.w * GetOddNegativeScale());

    half fogFactor = 0;
#if !defined(_FOG_FRAGMENT)
    fogFactor = ComputeFogFactor(vertexInput.positionCS.z);
#endif
#ifdef _ADDITIONAL_LIGHTS_VERTEX
    output.fogFactorAndVertexLight = half4(fogFactor, VertexLighting(vertexInput.positionWS, normalInput.normalWS));
#else
    output.fogFactor = fogFactor;
#endif

    OUTPUT_LIGHTMAP_UV(input.staticLightmapUV, unity_LightmapST, output.staticLightmapUV);
#ifdef DYNAMICLIGHTMAP_ON
    output.dynamicLightmapUV = input.dynamicLightmapUV.xy * unity_DynamicLightmapST.xy + unity_DynamicLightmapST.zw;
#endif
    OUTPUT_SH4(vertexInput.positionWS, output.normalWS.xyz, GetWorldSpaceNormalizeViewDir(vertexInput.positionWS), output.vertexSH, output.probeOcclusion);

#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
    output.shadowCoord = GetShadowCoord(vertexInput);
#endif

    return output;
}

void CarPaintPassFragment(
    Varyings input
    , out half4 outColor : SV_Target0
#ifdef _WRITE_RENDERING_LAYERS
    , out float4 outRenderingLayers : SV_Target1
#endif
)
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

#ifdef LOD_FADE_CROSSFADE
    LODFadeCrossFade(input.positionCS);
#endif

    half3 viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS);

    float sgn = input.tangentWS.w;
    float3 bitangent = sgn * cross(input.normalWS.xyz, input.tangentWS.xyz);
    half3x3 tangentToWorld = half3x3(input.tangentWS.xyz, half3(bitangent), input.normalWS.xyz);

    // Paint surface below the coat.
    half3 paintNormalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, TRANSFORM_TEX(input.uv, _NormalMap)), _NormalStrength);
    half3 paintNormalWS = NormalizeNormalPerPixel(TransformTangentToWorld(paintNormalTS, tangentToWorld));

    // Coat surface: optional normal map on its own tiling, procedural orange peel on top.
    half3 coatNormalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_ClearCoatNormalMap, sampler_ClearCoatNormalMap, TRANSFORM_TEX(input.uv, _ClearCoatNormalMap)), _ClearCoatNormalStrength);
    half3 coatNormalWS = NormalizeNormalPerPixel(TransformTangentToWorld(coatNormalTS, tangentToWorld));

    // Branch on the uniform only - the fade is per pixel and the peel takes screen-space
    // derivatives, which are undefined under divergent flow.
    [branch] if (_OrangePeelStrength > 0.0h)
    {
        half peelFade = CarPaintDetailFade(input.positionOS * _OrangePeelScale, 1.0h, 3.0h);
        coatNormalWS = CarPaintOrangePeelNormal(input.positionOS, coatNormalWS, _OrangePeelScale, _OrangePeelStrength, peelFade);
    }

    // Metallic flakes suspended in the paint.
    CarPaintFlakeData flakes;
    flakes.normalWS = paintNormalWS;
    flakes.coverage = 0.0h;

    half flakeFade = CarPaintDetailFade(input.positionOS * _FlakeScale, 0.75h, 2.5h);
    [branch] if (_FlakeIntensity > 0.0h && _FlakeDensity > 0.0h && flakeFade > 0.0h)
    {
        flakes = SampleCarPaintFlakes(input.positionOS, tangentToWorld, _FlakeScale, _FlakeDensity, flakeFade);
    }

    half3 shadedNormalWS = NormalizeNormalPerPixel(lerp(paintNormalWS, flakes.normalWS, flakes.coverage * 0.25h * saturate(_FlakeIntensity)));

    float2 baseUV = TRANSFORM_TEX(input.uv, _BaseMap);
    half4 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, baseUV);
    half4 mask = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, baseUV);
    half occlusionSample = SAMPLE_TEXTURE2D(_OcclusionMap, sampler_OcclusionMap, baseUV).g;

    half3 paintColor = CarPaintTwoTone(albedo.rgb * _BaseColor.rgb, albedo.rgb * _ShiftColor.rgb,
                                       paintNormalWS, viewDirWS, _ColorShiftAmount, _ColorShiftPower);

    SurfaceData surfaceData = (SurfaceData)0;
    surfaceData.albedo = paintColor;
    surfaceData.metallic = _Metallic * mask.r;
    surfaceData.smoothness = _Smoothness * mask.a;
    surfaceData.occlusion = LerpWhiteTo(occlusionSample, _OcclusionStrength);
    surfaceData.alpha = 1.0h;

    InputData inputData = (InputData)0;
    inputData.positionWS = input.positionWS;
    inputData.positionCS = input.positionCS;
    inputData.normalWS = shadedNormalWS;
    inputData.viewDirectionWS = viewDirWS;
    inputData.tangentToWorld = tangentToWorld;
    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);

#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
    inputData.shadowCoord = input.shadowCoord;
#elif defined(MAIN_LIGHT_CALCULATE_SHADOWS)
    inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
#else
    inputData.shadowCoord = float4(0, 0, 0, 0);
#endif

#ifdef _ADDITIONAL_LIGHTS_VERTEX
    inputData.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1.0), input.fogFactorAndVertexLight.x);
    inputData.vertexLighting = input.fogFactorAndVertexLight.yzw;
#else
    inputData.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1.0), input.fogFactor);
#endif

#if defined(DYNAMICLIGHTMAP_ON)
    inputData.bakedGI = SAMPLE_GI(input.staticLightmapUV, input.dynamicLightmapUV, input.vertexSH, inputData.normalWS);
    inputData.shadowMask = SAMPLE_SHADOWMASK(input.staticLightmapUV);
#elif !defined(LIGHTMAP_ON) && (defined(PROBE_VOLUMES_L1) || defined(PROBE_VOLUMES_L2))
    inputData.bakedGI = SAMPLE_GI(input.vertexSH, GetAbsolutePositionWS(inputData.positionWS), inputData.normalWS,
                                  inputData.viewDirectionWS, input.positionCS.xy, input.probeOcclusion, inputData.shadowMask);
#else
    inputData.bakedGI = SAMPLE_GI(input.staticLightmapUV, input.vertexSH, inputData.normalWS);
    inputData.shadowMask = SAMPLE_SHADOWMASK(input.staticLightmapUV);
#endif

    // InitializeBRDFDataClearCoat also remaps the paint layer: roughness through the coat IOR in
    // variance space, and F0 converted from an air interface to a coat interface.
    half coatMask = _ClearCoat;
    half coatSmoothness = 1.0h - _ClearCoatRoughness;

    BRDFData brdfData;
    InitializeBRDFData(surfaceData, brdfData);

    BRDFData coatBRDFData;
    InitializeBRDFDataClearCoat(coatMask, coatSmoothness, brdfData, coatBRDFData);

    half coatNoV = saturate(dot(coatNormalWS, viewDirWS));
    half coatFresnelTerm = Pow4(1.0h - coatNoV);
    half coatFresnel = kDielectricSpec.x + kDielectricSpec.a * coatFresnelTerm;
    half baseAttenuation = 1.0h - coatMask * coatFresnel;

    half4 shadowMask = CalculateShadowMask(inputData);
    AmbientOcclusionFactor aoFactor = CreateAmbientOcclusionFactor(inputData, surfaceData);
    uint meshRenderingLayers = GetMeshRenderingLayer();
    Light mainLight = GetMainLight(inputData, shadowMask, aoFactor);

    MixRealtimeAndBakedGI(mainLight, inputData.normalWS, inputData.bakedGI);

    half3 color = CarPaintGlobalIllumination(brdfData, coatBRDFData, coatMask, inputData.bakedGI,
        aoFactor.indirectAmbientOcclusion, inputData.positionWS, inputData.normalWS, coatNormalWS,
        viewDirWS, coatFresnelTerm, coatFresnel, inputData.normalizedScreenSpaceUV);

#ifdef _LIGHT_LAYERS
    if (IsMatchingLightLayer(mainLight.layerMask, meshRenderingLayers))
#endif
    {
        color += CarPaintLighting(brdfData, coatBRDFData, mainLight, inputData.normalWS, coatNormalWS,
                                  viewDirWS, coatMask, coatFresnel);
    }

#if defined(_ADDITIONAL_LIGHTS)
    uint pixelLightCount = GetAdditionalLightsCount();

    // Forward+ keeps extra directional lights outside the cluster list.
    #if USE_FORWARD_PLUS
    [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
    {
        FORWARD_PLUS_SUBTRACTIVE_LIGHT_CHECK

        Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, aoFactor);
    #ifdef _LIGHT_LAYERS
        if (IsMatchingLightLayer(light.layerMask, meshRenderingLayers))
    #endif
        {
            color += CarPaintLighting(brdfData, coatBRDFData, light, inputData.normalWS, coatNormalWS,
                                      viewDirWS, coatMask, coatFresnel);
        }
    }
    #endif

    LIGHT_LOOP_BEGIN(pixelLightCount)
        Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, aoFactor);
    #ifdef _LIGHT_LAYERS
        if (IsMatchingLightLayer(light.layerMask, meshRenderingLayers))
    #endif
        {
            color += CarPaintLighting(brdfData, coatBRDFData, light, inputData.normalWS, coatNormalWS,
                                      viewDirWS, coatMask, coatFresnel);
        }
    LIGHT_LOOP_END
#endif

#if defined(_ADDITIONAL_LIGHTS_VERTEX)
    color += inputData.vertexLighting * brdfData.diffuse * baseAttenuation;
#endif

    // Flakes sit in the paint, so the coat attenuates their glint like the rest of the base layer.
    [branch] if (flakes.coverage > 0.0h)
    {
        half3 flakeReflect = reflect(-viewDirWS, flakes.normalWS);
        half3 flakeLight = GlossyEnvironmentReflection(flakeReflect, inputData.positionWS, 0.06h, aoFactor.indirectAmbientOcclusion, inputData.normalizedScreenSpaceUV);

    #ifdef _LIGHT_LAYERS
        if (IsMatchingLightLayer(mainLight.layerMask, meshRenderingLayers))
    #endif
        {
            float3 flakeHalfDir = SafeNormalize(float3(mainLight.direction) + float3(viewDirWS));
            half glint = half(pow(saturate(dot(float3(flakes.normalWS), flakeHalfDir)), 256.0));
            flakeLight += mainLight.color * (mainLight.distanceAttenuation * mainLight.shadowAttenuation * glint * 4.0h);
        }

        color += flakeLight * (flakes.coverage * _FlakeIntensity) * baseAttenuation;
    }

    color = MixFog(color, inputData.fogCoord);

    outColor = half4(color, 1.0h);

#ifdef _WRITE_RENDERING_LAYERS
    outRenderingLayers = float4(EncodeMeshRenderingLayer(meshRenderingLayers), 0, 0, 0);
#endif
}

#endif
