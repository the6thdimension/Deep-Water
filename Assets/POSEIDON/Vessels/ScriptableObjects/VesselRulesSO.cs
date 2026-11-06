using UnityEngine;

namespace POSEIDON.Vessels.Authoring
{
    /// <summary>The vessels rule pack's world numbers and contact tuning. All AUTHORED except gravity.</summary>
    [CreateAssetMenu(menuName = "POSEIDON/Vessels/Vessel Rules", fileName = "VesselRules")]
    public sealed class VesselRulesSO : ScriptableObject
    {
        [Tooltip("m/s^2. Standard gravity rounded as the rest of Deep Water has it.")]
        public float gravity = 9.81f;

        [Header("Contact (AUTHORED)")]
        [Tooltip("Hulls closer than this get a contact, so they are stopped before they touch, m. Must exceed the fastest closing speed x 0.02 s.")]
        [Min(0f)] public float speculativeBandM = 1f;
        [Tooltip("Overlap left alone, so resting hulls do not jitter, m.")]
        [Min(0f)] public float slopM = 0.01f;
        [Tooltip("Share of the overlap beyond slop removed per tick.")]
        [Range(0f, 1f)] public float overlapCorrectionPerTick = 0.2f;
        [Tooltip("Fastest separation the overlap correction may ask for, m/s.")]
        [Min(0f)] public float maxCorrectionSpeedMs = 1f;
        [Range(0f, 1f)] public float restitution = 0.15f;
        [Tooltip("Below this closing speed a contact does not bounce, m/s.")]
        [Min(0f)] public float restitutionMinSpeedMs = 0.5f;
        [Min(0f)] public float friction = 0.3f;
        [Min(1)] public int solverIterations = 8;

        public ContactSettings ToContact() => new ContactSettings
        {
            SpeculativeBandM = speculativeBandM,
            SlopM = slopM,
            OverlapCorrectionPerTick = overlapCorrectionPerTick,
            MaxCorrectionSpeedMs = maxCorrectionSpeedMs,
            Restitution = restitution,
            RestitutionMinSpeedMs = restitutionMinSpeedMs,
            Friction = friction,
            SolverIterations = solverIterations,
        };
    }
}
