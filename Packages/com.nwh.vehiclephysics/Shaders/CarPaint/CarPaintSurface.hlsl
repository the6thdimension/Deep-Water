#ifndef NWH_CAR_PAINT_SURFACE_INCLUDED
#define NWH_CAR_PAINT_SURFACE_INCLUDED

// Procedural paint detail: metallic flakes and clear coat orange peel.
// Everything is evaluated in object space so the pattern stays welded to the bodywork
// while the vehicle drives.

#define CAR_PAINT_FLAKE_TILT 0.35
#define CAR_PAINT_PEEL_SLOPE 0.15

// Hash without Sine (Dave Hoskins). The previous p.x*p.y*p.z form clumped along the axes.
float CarPaintHash13(float3 p)
{
    p = frac(p * 0.1031);
    p += dot(p, p.zyx + 31.32);
    return frac((p.x + p.y) * p.z);
}

float3 CarPaintHash33(float3 p)
{
    p = frac(p * float3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yxz + 33.33);
    return frac((p.xxy + p.yxx) * p.zyx);
}

float CarPaintValueNoise(float3 p)
{
    float3 i = floor(p);
    float3 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);

    float n000 = CarPaintHash13(i);
    float n100 = CarPaintHash13(i + float3(1, 0, 0));
    float n010 = CarPaintHash13(i + float3(0, 1, 0));
    float n110 = CarPaintHash13(i + float3(1, 1, 0));
    float n001 = CarPaintHash13(i + float3(0, 0, 1));
    float n101 = CarPaintHash13(i + float3(1, 0, 1));
    float n011 = CarPaintHash13(i + float3(0, 1, 1));
    float n111 = CarPaintHash13(i + float3(1, 1, 1));

    return lerp(lerp(lerp(n000, n100, f.x), lerp(n010, n110, f.x), f.y),
                lerp(lerp(n001, n101, f.x), lerp(n011, n111, f.x), f.y), f.z);
}

// Fades procedural detail out once one screen pixel covers more than about a cell,
// which is where the pattern would otherwise alias into crawling noise.
half CarPaintDetailFade(float3 scaledPositionOS, half nearCells, half farCells)
{
    half footprint = (half)length(fwidth(scaledPositionOS));
    return 1.0h - smoothstep(nearCells, farCells, footprint);
}

struct CarPaintFlakeData
{
    half3 normalWS;
    half  coverage;
};

CarPaintFlakeData SampleCarPaintFlakes(float3 positionOS, half3x3 tangentToWorld, half scale, half density, half fade)
{
    CarPaintFlakeData flakes;
    flakes.normalWS = half3(tangentToWorld[2]);
    flakes.coverage = 0.0h;

    float3 scaledPos = positionOS * scale;
    float3 cellPos = floor(scaledPos);
    float3 localPos = frac(scaledPos);

    float minDist = 1.0;
    half3 facetTS = half3(0.0h, 0.0h, 1.0h);

    for (int x = -1; x <= 1; x++)
    {
        for (int y = -1; y <= 1; y++)
        {
            for (int z = -1; z <= 1; z++)
            {
                float3 offset = float3(x, y, z);
                float3 cell = cellPos + offset;

                float3 flakeOffset = CarPaintHash33(cell);
                float dist = length(offset + flakeOffset - localPos);

                float3 flakeRandom = CarPaintHash33(cell + 17.0);

                if (flakeRandom.x < density && dist < minDist)
                {
                    minDist = dist;
                    facetTS = half3(half2(flakeRandom.yz) * 2.0h - 1.0h, 1.0h) * half3(CAR_PAINT_FLAKE_TILT, CAR_PAINT_FLAKE_TILT, 1.0h);
                }
            }
        }
    }

    flakes.coverage = (1.0h - smoothstep(0.0h, 0.5h, (half)minDist)) * fade;
    flakes.normalWS = half3(TransformTangentToWorld(normalize(facetTS), tangentToWorld));
    return flakes;
}

// Surface-gradient bump (Mikkelsen). Height is expressed in object-space units so the
// slope stays the same whatever _OrangePeelScale is set to, and no extra tangent frame is needed.
half3 CarPaintOrangePeelNormal(float3 positionOS, half3 normalWS, half scale, half strength, half fade)
{
    float amplitude = strength * CAR_PAINT_PEEL_SLOPE * fade / max(scale, 0.001h);

    float3 p = positionOS * scale;
    float height = (CarPaintValueNoise(p) + 0.5 * CarPaintValueNoise(p * 2.03)) * amplitude;

    float3 dpdx = ddx(positionOS);
    float3 dpdy = ddy(positionOS);
    float dhdx = ddx(height);
    float dhdy = ddy(height);

    float3 normalOS = TransformWorldToObjectNormal(normalWS);
    float3 r1 = cross(dpdy, normalOS);
    float3 r2 = cross(normalOS, dpdx);
    float det = dot(dpdx, r1);
    float3 surfGrad = sign(det) * (dhdx * r1 + dhdy * r2);

    float3 bumpedOS = abs(det) * normalOS - surfGrad;
    return half3(SafeNormalize(TransformObjectToWorldNormal(bumpedOS, false)));
}

// Flip-flop paint: the second tone takes over towards grazing angles.
half3 CarPaintTwoTone(half3 baseColor, half3 shiftColor, half3 normalWS, half3 viewDirectionWS, half amount, half power)
{
    half NdotV = saturate(dot(normalWS, viewDirectionWS));
    half fresnel = PositivePow(1.0h - NdotV, power);
    return lerp(baseColor, shiftColor, fresnel * amount);
}

#endif
