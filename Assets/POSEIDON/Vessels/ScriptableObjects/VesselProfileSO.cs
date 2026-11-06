using UnityEngine;

namespace POSEIDON.Vessels.Authoring
{
    /// <summary>
    /// One hull's tuning. A number is either copied from a named source or AUTHORED, and the
    /// provenance text says which, field by field.
    /// </summary>
    [CreateAssetMenu(menuName = "POSEIDON/Vessels/Vessel Profile", fileName = "VesselProfile")]
    public sealed class VesselProfileSO : ScriptableObject
    {
        [TextArea(3, 12)]
        [Tooltip("Where each number came from. AUTHORED marks a number chosen, not sourced.")]
        public string provenance;

        [Header("Size, m")]
        [Min(0.1f)] public float lengthM = 100f;
        [Min(0.1f)] public float beamM = 10f;
        [Tooltip("Keel to deck.")]
        [Min(0.1f)] public float heightM = 10f;
        [Min(0.01f)] public float designDraftM = 4f;

        [Header("Mass")]
        [Min(1f)] public float massKg = 1000000f;
        [Tooltip("Stability height, m. The centre of mass is placed to give it.")]
        public float metacentricHeightM = 1f;
        [Tooltip("Radius of gyration about x (pitch), y (yaw), z (roll), m.")]
        public Vector3 gyradiusM = new Vector3(25f, 25f, 4f);

        [Header("Added mass and inertia, as fractions")]
        [Tooltip("x sway, y heave, z surge.")]
        public Vector3 addedMassFraction = new Vector3(0.5f, 0.8f, 0.05f);
        [Tooltip("x pitch, y yaw, z roll.")]
        public Vector3 addedInertiaFraction = new Vector3(0.8f, 0.5f, 0.15f);

        [Header("Probes")]
        [Min(2)] public int probesAcross = 5;
        [Min(1)] public int probesAlong = 16;

        [Header("Damping")]
        [Min(0f)] public float heaveDampingRatio = 0.2f;
        [Min(0f)] public float quadraticDragCd = 0.5f;
        [Tooltip("Probe drag scale: x sway, y heave, z surge. Probe drag is sized for heave, so sway and surge are cut back.")]
        public Vector3 dragAxisScale = new Vector3(0.2f, 1f, 0.05f);

        [Header("Drive")]
        [Min(0f)] public float maxThrustN = 1000000f;
        [Min(0f)] public float maxYawMomentNm = 10000000f;

        public BoxHullSpec ToSpec() => new BoxHullSpec
        {
            LengthM = lengthM,
            BeamM = beamM,
            HeightM = heightM,
            DraftM = designDraftM,
            MassKg = massKg,
            MetacentricHeightM = metacentricHeightM,
            GyradiusM = gyradiusM,
            AddedMassFraction = addedMassFraction,
            AddedInertiaFraction = addedInertiaFraction,
            ProbesAcross = probesAcross,
            ProbesAlong = probesAlong,
            HeaveDampingRatio = heaveDampingRatio,
            QuadraticDragCd = quadraticDragCd,
            DragAxisScale = dragAxisScale,
            MaxThrustN = maxThrustN,
            MaxYawMomentNm = maxYawMomentNm,
        };

        public VesselDefinition Bake(float waterDensity, float gravity)
            => VesselHullBuilder.Box(name, ToSpec(), waterDensity, gravity);
    }
}
