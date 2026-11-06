using Unity.Mathematics;
using DeepWater.Sea.Core;

namespace POSEIDON.Vessels
{
    /// <summary>One hull's reckoned state: centre of mass in world, orientation, world velocities.</summary>
    public struct VesselState
    {
        public float3 Position;
        public quaternion Rotation;
        public float3 LinearVelocity;
        public float3 AngularVelocity;
    }

    /// <summary>What the helm last ordered. Throttle and rudder run from -1 to 1.</summary>
    public struct VesselDrive
    {
        public float Throttle;
        public float Rudder;
    }

    /// <summary>
    /// A hull's fixed numbers, baked once and read by the Burst jobs. Body axes: x starboard (sway,
    /// pitch axis), y up (heave, yaw axis), z forward (surge, roll axis). Everything is relative to
    /// the centre of mass, because that is the point the integrator moves.
    /// </summary>
    public struct VesselHull
    {
        public float MassKg;
        /// <summary>Rigid-body principal inertia about body x (pitch), y (yaw), z (roll), kg m^2.</summary>
        public float3 Inertia;
        /// <summary>Mass including added mass, per body axis (sway, heave, surge), kg.</summary>
        public float3 EffectiveMass;
        /// <summary>Inertia including added inertia, per body axis (pitch, yaw, roll), kg m^2.</summary>
        public float3 EffectiveInertia;
        public BuoyancyDamping Damping;
        public float MaxThrustN;
        public float MaxYawMomentNm;
        /// <summary>Box hull size: x beam, y keel to deck, z length, m.</summary>
        public float3 BoxSize;
        /// <summary>Centre of the box from the centre of mass, in body axes, m.</summary>
        public float3 BoxCentreFromCom;
        /// <summary>Radius of a sphere about the centre of mass that holds the whole box, m. Pair prefilter.</summary>
        public float BoundRadiusM;
        public int ProbeStart;
        public int ProbeCount;

        /// <summary>Lowest point of the hull's box from the centre of mass, in body axes.</summary>
        public float3 KeelFromCom => BoxCentreFromCom - new float3(0f, 0.5f * BoxSize.y, 0f);
    }

    /// <summary>The contact rule's tuning, in plain numbers for the jobs. Authored in VesselRulesSO.</summary>
    public struct ContactSettings
    {
        /// <summary>Hulls closer than this get a contact, so they are stopped before they touch, m.</summary>
        public float SpeculativeBandM;
        /// <summary>Overlap left alone, so resting hulls do not jitter, m.</summary>
        public float SlopM;
        /// <summary>Share of the overlap beyond slop removed per tick.</summary>
        public float OverlapCorrectionPerTick;
        /// <summary>Fastest separation the overlap correction may ask for, m/s.</summary>
        public float MaxCorrectionSpeedMs;
        public float Restitution;
        /// <summary>Below this closing speed a contact does not bounce, m/s.</summary>
        public float RestitutionMinSpeedMs;
        public float Friction;
        public int SolverIterations;
    }

    /// <summary>Running contact numbers, part of the state: they are saved and in the Fix.</summary>
    public struct ContactStats
    {
        /// <summary>Ticks on which the solver pushed hulls apart.</summary>
        public int ContactTicks;
        /// <summary>Separate touches: a pair going from not pushing to pushing.</summary>
        public int Episodes;
        /// <summary>Tick of the first push, or -1 if none yet.</summary>
        public long FirstContactTick;
        /// <summary>Deepest overlap seen at the start of any tick, m.</summary>
        public float MaxOverlapM;
        /// <summary>Largest normal impulse on one pair in one tick, N s.</summary>
        public float MaxImpulseNs;
    }

    /// <summary>Where a vessel starts. The rotation is given exactly, so no trig runs at setup.</summary>
    public struct VesselSpawn
    {
        public float3 Position;
        public quaternion Rotation;
        public float3 LinearVelocity;
        public float3 AngularVelocity;
    }
}
