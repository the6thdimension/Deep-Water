using System;
using Unity.Mathematics;
using DeepWater.Sea.Core;

namespace POSEIDON.Vessels
{
    /// <summary>What a box hull is made from: the plain numbers a VesselProfileSO holds.</summary>
    public struct BoxHullSpec
    {
        public float LengthM, BeamM, HeightM, DraftM;
        public float MassKg;
        /// <summary>Stability height wanted, m. The builder places the centre of mass to give it.</summary>
        public float MetacentricHeightM;
        /// <summary>Radius of gyration about body x (pitch), y (yaw), z (roll), m.</summary>
        public float3 GyradiusM;
        /// <summary>Added mass as a fraction of mass along x (sway), y (heave), z (surge).</summary>
        public float3 AddedMassFraction;
        /// <summary>Added inertia as a fraction of inertia about x (pitch), y (yaw), z (roll).</summary>
        public float3 AddedInertiaFraction;
        public int ProbesAcross, ProbesAlong;
        public float HeaveDampingRatio;
        public float QuadraticDragCd;
        /// <summary>Probe drag scale along x (sway), y (heave), z (surge).</summary>
        public float3 DragAxisScale;
        public float MaxThrustN;
        public float MaxYawMomentNm;
    }

    /// <summary>A baked hull and its probes (probe positions relative to the centre of mass).</summary>
    public sealed class VesselDefinition
    {
        public string Name;
        public VesselHull Hull;
        public BuoyancyProbe[] Probes;
        /// <summary>Height of the centre of mass above the keel, m.</summary>
        public float KgM;
        /// <summary>Probes' lift per metre of draft as a share of the full box. Below 1 for a fine hull.</summary>
        public float FillFactor;
        public BoxHullSpec Spec;
    }

    /// <summary>
    /// Turns a spec into a hull that floats at its draft with its GM, whatever its mass.
    ///
    /// A real ship's underwater body is finer than the box around it: DDG-51 fills about half of
    /// 141 x 17.7 x 6.5 m. A plain box at that size would weigh twice what she does, and a box at
    /// her weight would float at half her draft. So each column stands for its share of the box
    /// times a fill factor, m / (rho L B d). Mass, draft, length and beam all stay true. BM stays
    /// B^2 / (12 d), since fill scales the waterplane and the volume alike.
    ///
    /// Columns span the whole height, as in Sea State's box grids. The centre of mass goes where it
    /// must for the GM asked for: KG = KB + BM - GM, with the probe model's BM, which has
    /// (n^2 - 1) / n^2 of the continuous one for n columns across.
    /// </summary>
    public static class VesselHullBuilder
    {
        public static VesselDefinition Box(string name, in BoxHullSpec s, float waterDensity, float gravity)
        {
            if (s.LengthM <= 0f || s.BeamM <= 0f || s.HeightM <= 0f || s.DraftM <= 0f || s.DraftM >= s.HeightM)
                throw new ArgumentException($"Hull '{name}': length, beam and height must be positive, with draft between 0 and the height.");
            if (s.ProbesAcross < 2 || s.ProbesAlong < 1)
                throw new ArgumentException($"Hull '{name}': needs at least 2 probes across and 1 along.");
            if (s.MassKg <= 0f)
                throw new ArgumentException($"Hull '{name}': mass must be positive.");

            float fill = s.MassKg / (waterDensity * s.LengthM * s.BeamM * s.DraftM);
            if (fill > 1f)
                throw new ArgumentException($"Hull '{name}': {s.MassKg} kg needs more than the whole box to float at {s.DraftM} m (fill {fill}).");

            float n = s.ProbesAcross;
            float kb = 0.5f * s.DraftM;
            float bm = s.BeamM * s.BeamM / (12f * s.DraftM) * ((n * n - 1f) / (n * n));
            float kg = kb + bm - s.MetacentricHeightM;

            float3 boxCentre = new float3(0f, 0.5f * s.HeightM - kg, 0f);
            float3 size = new float3(s.BeamM, s.HeightM, s.LengthM);
            float3 inertia = s.MassKg * s.GyradiusM * s.GyradiusM;

            var probes = new BuoyancyProbe[s.ProbesAcross * s.ProbesAlong];
            float area = s.LengthM * s.BeamM * fill / probes.Length;
            int i = 0;
            for (int iz = 0; iz < s.ProbesAlong; iz++)
            for (int ix = 0; ix < s.ProbesAcross; ix++)
            {
                probes[i++] = new BuoyancyProbe
                {
                    LocalPosition = new float3(((ix + 0.5f) / s.ProbesAcross - 0.5f) * s.BeamM, boxCentre.y,
                                               ((iz + 0.5f) / s.ProbesAlong - 0.5f) * s.LengthM),
                    AreaM2 = area,
                    HeightM = s.HeightM,
                };
            }

            var hull = new VesselHull
            {
                MassKg = s.MassKg,
                Inertia = inertia,
                EffectiveMass = s.MassKg * (1f + s.AddedMassFraction),
                EffectiveInertia = inertia * (1f + s.AddedInertiaFraction),
                Damping = new BuoyancyDamping
                {
                    // Same form as BuoyancyHullSO.BakeDamping, so the two hull models read alike.
                    LinearMs = 2f * s.HeaveDampingRatio * math.sqrt(gravity * s.DraftM),
                    QuadraticCd = s.QuadraticDragCd,
                    PerAxis = true,
                    AxisScale = s.DragAxisScale,
                },
                MaxThrustN = s.MaxThrustN,
                MaxYawMomentNm = s.MaxYawMomentNm,
                BoxSize = size,
                BoxCentreFromCom = boxCentre,
                BoundRadiusM = 0.5f * math.length(size) + math.length(boxCentre),
            };

            return new VesselDefinition { Name = name, Hull = hull, Probes = probes, KgM = kg, FillFactor = fill, Spec = s };
        }

        /// <summary>Height of the centre of mass when floating at the design draft, m.</summary>
        public static float RestHeightM(VesselDefinition d, float seaLevel = 0f) => seaLevel - d.Spec.DraftM + d.KgM;

        /// <summary>
        /// IMO weather-criterion roll period (2008 IS Code, Part A 2.3): T = 2 C B / sqrt(GM), with
        /// C = 0.373 + 0.023 B/d - 0.043 L/100. An empirical fit to real ships, so a yardstick.
        /// </summary>
        public static float ImoRollPeriodS(float lengthM, float beamM, float draftM, float gm)
        {
            float c = 0.373f + 0.023f * (beamM / draftM) - 0.043f * (lengthM / 100f);
            return 2f * c * beamM / math.sqrt(gm);
        }
    }
}
