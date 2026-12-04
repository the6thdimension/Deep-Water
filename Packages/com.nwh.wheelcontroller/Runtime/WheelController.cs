// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using System.Collections.Generic;
using NWH.Common.Vehicles;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Assertions;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.WheelController3D
{
    /// <summary>
    /// WheelCollider replacement with synchronous width-aware ground detection, configurable
    /// suspension and Pacejka friction, and automatic wheel visuals. Place it directly under the
    /// vehicle Rigidbody; its transform is the full-compression suspension origin.
    /// Ground detection covers the bottom half of the wheel only; the top half is handled by a
    /// native MeshCollider. Run Time.fixedDeltaTime at 0.01 (100Hz) or lower, 0.02 (50Hz) on mobile.
    /// </summary>
    /// <seealso cref="FrictionPreset"/>
    /// <seealso cref="Spring"/>
    /// <seealso cref="Damper"/>
    /// <seealso cref="Wheel"/>
    /// <seealso cref="WheelHit"/>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)] // Must happen before the WheelController manager
    public partial class WheelController : MonoBehaviour
    {
        /// <summary>
        /// Value above which the wheel is considered as slipping.
        /// </summary>
        public const float SLIP_THRESHOLD          = 0.4f;
        
        /// <summary>
        /// Constant for converting angular velocity in rad/s to RPM.
        /// </summary>
        public const float ANGULAR_VELOCITY_TO_RPM = 9.55f;

        /// <summary>
        /// Current active friction preset containing tire friction properties.
        /// FrictionPreset is a ScriptableObject that defines the friction curve parameters.
        /// Different presets can be used for different surfaces (asphalt, gravel, ice, etc.).
        /// </summary>
        [SerializeField]
        [Tooltip("Current active friction preset containing tire friction properties. Different presets can be used for different surfaces.")]
        public FrictionPreset activeFrictionPreset;

        /// <summary>
        /// Enable to show debug gizmos in the scene view when the wheel is selected.
        /// Includes suspension visualization, contact points, friction vectors, and wheel geometry.
        /// </summary>
        [Tooltip("Show debug gizmos in scene view (suspension, contact points, friction vectors).")]
        public bool showGizmos = true;

        /// <summary>
        /// Brake torque applied to the wheel in Newton-meters [Nm]. Must be positive.
        /// This value directly opposes wheel rotation and brings the vehicle to a stop.
        /// Higher values provide stronger braking force but may cause wheel lock-up if excessive.
        /// Typical values range from 500-3000 Nm for passenger cars.
        /// </summary>
        [ShowInTelemetry(min: 0f, max: 1000f, format: "0", unit: "Nm")]
        [NonSerialized]
        [Tooltip("Brake torque applied to the wheel in Newton-meters. Must be positive. Higher values provide stronger braking.")]
        public float brakeTorque;

        /// <summary>
        /// Current camber angle in degrees. Negative values tilt the top of the wheel towards the vehicle.
        /// Camber affects tire contact patch and cornering characteristics.
        /// Typical values: 0 to -3 degrees for road vehicles, -5 to -10 for race cars.
        /// Use camberCurve for dynamic camber that changes with suspension compression.
        /// </summary>
        [SerializeField]
        [ShowInTelemetry]
        [Tooltip("Current camber angle in degrees. Negative tilts top of wheel inward. Affects cornering grip.")]
        public float camber;

        /// <summary> Curve representing spring compression on X-axis and camber angle on Y-axis. </summary>
        [Tooltip("Curve representing spring compression on X-axis and camber angle on Y-axis.")]
        public AnimationCurve camberCurve = new(
            new Keyframe(0, 0),
            new Keyframe(1, 0)
        );

        /// <summary>
        /// If true, the camber curve will be used to calculate camber based on suspension compression.
        /// If false, camber can be set manually or by external systems (e.g., solid axle in VehiclePhysics2).
        /// </summary>
        [Tooltip("Enable to use camber curve. Disable if using external camber control (e.g., solid axle).")]
        public bool useCamberCurve;

        /// <summary> Wheel cast direction </summary>
        [NonSerialized]
        [Tooltip("Wheel cast direction")]
        public Vector3 castDirection;

        /// <summary> Wheel cast origin </summary>
        [NonSerialized]
        [Tooltip("Wheel cast origin")]
        public Vector3 castOrigin;

        /// <summary>
        /// Reaction torque the wheel returns to the powertrain: longitudinal friction force times
        /// radius, negated, plus the applied brake torque. Zero while the wheel is not grounded.
        /// Used by the powertrain solver to calculate engine load.
        /// </summary>
        [ShowInTelemetry]
        [Tooltip("Reaction torque returned to the powertrain. Longitudinal friction times radius plus brake torque. Zero while airborne.")]
        [NonSerialized]
        public float counterTorque;

        /// <summary> Current damage in range of [0,1] of this wheel </summary>
        [NonSerialized]
        [Tooltip("Current damage in range of [0,1] of this wheel")]
        public float damage;

        /// <summary>
        /// Wheel wobble at full damage. The wobble axis is the local up axis
        /// carried around by the wheel spin, so the tilt travels with the wheel. Part of the damage
        /// visualization. It does not affect handling.
        /// </summary>
        [Range(0f, 90f)]
        [Tooltip(
            "The amount of wobble the wheel will have when fully damaged. Tilts about the spinning wheel's up axis.\r\nPart of the damage visualization and does not affect handling.")]
        public float damageMaxWobbleAngle = 30f;

        /// <summary>
        /// Maximum grip reduction at full damage (0-1). 0.5 = 50% grip loss when damage=1.
        /// </summary>
        [Range(0f, 1f)]
        [Tooltip("Maximum grip reduction at full damage (0-1). 0.5 = 50% grip loss at damage=1.")]
        public float damageGripReduction = 0.5f;

        /// <summary>
        /// Rolling resistance multiplier at full damage. 3 = 3x rolling resistance at damage=1.
        /// </summary>
        [Range(1f, 5f)]
        [Tooltip("Rolling resistance multiplier at full damage. 3 = 3x rolling resistance when damage=1.")]
        public float damageRollingResistanceMultiplier = 3f;

        /// <summary>
        /// Maximum camber drift in degrees at full damage. Simulates bent wheel/suspension.
        /// </summary>
        [Range(0f, 10f)]
        [Tooltip("Maximum camber drift in degrees at full damage. Simulates bent wheel/suspension.")]
        public float damageCamberDrift = 5f;

        /// <summary>
        /// Gets the grip multiplier based on current damage. Used by friction calculations.
        /// </summary>
        public float DamageGripMultiplier => 1f - (damage * damageGripReduction);

        /// <summary>
        /// Gets the effective rolling resistance including damage effects.
        /// </summary>
        public float EffectiveRollingResistanceTorque => rollingResistanceTorque * (1f + damage * (damageRollingResistanceMultiplier - 1f));

        /// <summary>
        /// Suspension damper configuration controlling bump and rebound behavior.
        /// Typical values: 5-20% of spring max force.
        /// </summary>
        [SerializeField]
        [Tooltip("Suspension damper settings. Controls bump (compression) and rebound (extension) damping.")]
        public Damper damper = new();

        /// <summary>
        /// Bump stop configuration providing additional forces at suspension travel limits.
        /// Prevents harsh impacts when suspension bottoms out or over-extends.
        /// </summary>
        [SerializeField]
        [Tooltip("Bump stop settings for suspension travel limits (compression and extension).")]
        public BumpStop bumpStop = new();

        /// <summary>
        /// Applies implicit damper integration to prevent oscillation at low physics rates.
        /// When enabled, damper forces are scaled to prevent numerical overshoot.
        /// Recommended: Always on unless debugging specific damper behavior.
        /// </summary>
        [Tooltip("Enable implicit damping to prevent jitter at low physics rates (40-50Hz).")]
        public bool implicitDamping = true;

        /// <summary>
        /// Caps total suspension force at this multiple of the spring's configured force capacity
        /// (maxForce plus the configured bump-stop force). Clips the peak spring+damper+bump-stop force on a
        /// hard bottom-out so the unclamped force can't spike into the chassis. Bounds the peak, not the
        /// integrated landing impulse - moment-arm removal (applySuspensionAtContactPoint) does the main
        /// anti-pitch work. Inert in normal driving and aggressive jump landings; only bites on bottom-out
        /// impacts. Raise it for stiff custom dampers run with the compression bump stop disabled. Zero or
        /// less disables the cap.
        /// </summary>
        [Tooltip("Cap on suspension force as a multiple of spring capacity. Clips the bottom-out force peak. 0 disables.")]
        public float maxSuspensionForceScale = 2f;

        /// <summary>
        /// On the first substep a wheel re-contacts ground after being airborne, take the compression
        /// velocity from the wheel's physical closing speed instead of the geometric length jump, which
        /// on a hard landing is a teleport-into-travel artifact. Avoids a spurious damper spike on landing.
        /// </summary>
        [Tooltip("Seed first-contact compression velocity from real closing speed, not the geometric length jump.")]
        public bool seedCompressionVelocityFromContact = true;

        /// <summary>
        /// Applies suspension force at the ground contact point instead of the wheel center, matching
        /// friction. Removes the moment arm that flips/launches the car when it bottoms out with forward
        /// velocity (the wheel pitches so the center and contact no longer line up with the normal).
        /// </summary>
        [Tooltip("Apply suspension force at the contact patch (like friction), not the wheel center. Stops bottom-out launches at speed.")]
        public bool applySuspensionAtContactPoint = true;

        /// <summary>
        /// When true, loadSmoothingFactor is automatically calculated based on CoM height.
        /// Higher CoM results in lower smoothing factor for better stability.
        /// </summary>
        [SerializeField]
        [Tooltip("Automatically calculate load smoothing factor from CoM height. Disable to set manually.")]
        public bool autoCalculateLoadSmoothingFactor = true;

        /// <summary>
        /// Load smoothing factor (0-1). Higher values = more responsive but potentially unstable.
        /// Lower values = smoother but may cause friction phase lag.
        /// Default 0.6 works for most vehicles. High CoM vehicles benefit from 0.4-0.5.
        /// When autoCalculateLoadSmoothingFactor is enabled, this is set automatically based on CoM height.
        /// </summary>
        [SerializeField]
        [Range(0.3f, 0.9f)]
        [Tooltip("Load smoothing factor. Lower = smoother (high CoM), Higher = responsive (low CoM).")]
        public float loadSmoothingFactor = 0.6f;

        /// <summary>
        /// Per-wheel stability control settings for ABS and TCS.
        /// These features are integrated directly into the friction calculation.
        /// Can be coordinated by higher-level modules (ABSModule, TCSModule) or set directly.
        /// </summary>
        [Serializable]
        public class StabilityControlSettings
        {
            /// <summary> Enable ABS for this wheel. Brake torque is modulated to prevent wheel lock. </summary>
            [Tooltip("Enable ABS for this wheel. When enabled, brake torque is modulated to prevent wheel lock.")]
            public bool absEnabled = false;

            /// <summary> Longitudinal slip threshold at which ABS begins intervention. Typical: 0.12-0.20. </summary>
            [Range(0.05f, 0.5f)]
            [Tooltip("Longitudinal slip threshold at which ABS begins intervention. Typical: 0.12-0.20")]
            public float absSlipThreshold = 0.15f;

            /// <summary> Slip range over which brake reduction occurs. Lower = more aggressive ABS. </summary>
            [Range(0.05f, 0.5f)]
            [Tooltip("Slip range over which brake reduction occurs. Lower = more aggressive ABS.")]
            public float absSlipRange = 0.15f;

            /// <summary> Enable TCS for this wheel. Drive slip is limited to tcsSlipThreshold. </summary>
            [Tooltip("Enable TCS for this wheel. Drive slip is limited to the slip threshold below.")]
            public bool tcsEnabled = false;

            /// <summary> Longitudinal slip threshold at which TCS begins intervention. Typical: 0.08-0.15. </summary>
            [Range(0.05f, 0.5f)]
            [Tooltip("Longitudinal slip threshold at which TCS begins intervention. Typical: 0.08-0.15")]
            public float tcsSlipThreshold = 0.10f;

            /// <summary> Not read. TCS limits slip and nothing writes tcsCounterTorque. </summary>
            [Range(0f, 1f)]
            [Tooltip("Not read. TCS limits slip rather than applying counter-torque.")]
            public float tcsMaxCounterTorqueRatio = 0.8f;

            /// <summary> Not read. See <see cref="tcsMaxCounterTorqueRatio" />. </summary>
            [Range(0f, 5000f)]
            [Tooltip("Not read. TCS limits slip rather than applying counter-torque.")]
            public float tcsMaxCounterTorque = 3000f;
        }

        /// <summary>
        /// Per-wheel ABS and TCS settings. Can be coordinated by vehicle-level modules.
        /// </summary>
        [SerializeField]
        [Tooltip("Per-wheel ABS and TCS settings. Can be coordinated by vehicle-level modules.")]
        public StabilityControlSettings stabilityControl = new StabilityControlSettings();

        /// <summary>
        /// Disables motion vectors on the wheel visual to prevent rotation artifacts in PostProcessing.
        /// </summary>
        [Tooltip(
            "Disables the motion vectors on the wheel visual to prevent artefacts due to \r\nthe wheel rotation when using PostProcessing.")]
        public bool disableMotionVectors = true;

        /// <summary> Cached forward vector </summary>
        [NonSerialized]
        [Tooltip("Cached forward vector")]
        public Vector3 forward = Vector3.forward;

        /// <summary> Friction force vector </summary>
        [NonSerialized]
        [Tooltip("Friction force vector")]
        public Vector3 frictionForce;

        /// <summary> Current force in friction direction. </summary>
        [ShowInTelemetry(min: 0f, max: 10000f, format: "0", unit: "N")]
        [Tooltip("Current force in friction direction.")]
        public Vector2 frictionForceMagnitude;

        /// <summary>
        /// Self-aligning torque (Mz) from tire deformation in Newton-meters [Nm].
        /// Calculated from lateral force and pneumatic trail. Positive values create
        /// clockwise rotation (viewed from above) when wheel is steered right.
        /// Used for force feedback steering calculations.
        /// </summary>
        [ShowInTelemetry(min: -100f, max: 100f, format: "0.0", unit: "Nm")]
        [NonSerialized]
        [Tooltip("Self-aligning torque from tire deformation. Used for FFB steering.")]
        public float aligningMoment;

        /// <summary>
        /// Reserved for FFB scrub intensity (0-1). Not written by StandardFriction; stays 0 unless set externally.
        /// </summary>
        [NonSerialized]
        [Tooltip("Reserved for FFB scrub intensity. Not currently produced by the friction model.")]
        public float tireScrub;

        /// <summary>
        /// True when ABS is actively reducing brake torque this frame.
        /// </summary>
        [ShowInTelemetry]
        [NonSerialized]
        [Tooltip("True when ABS is actively reducing brake torque.")]
        public bool absActive;

        /// <summary>
        /// True while TCS is capping drive slip at tcsSlipThreshold. Read by TCSModule.
        /// </summary>
        [ShowInTelemetry]
        [NonSerialized]
        [Tooltip("True while TCS is capping drive slip.")]
        public bool tcsActive;

        /// <summary>
        /// Always 0. TCS limits slip and applies no counter-torque.
        /// </summary>
        [ShowInTelemetry(min: 0f, max: 3000f, format: "0", unit: "Nm")]
        [NonSerialized]
        [Tooltip("Always 0. TCS limits slip rather than applying counter-torque.")]
        public float tcsCounterTorque;

        /// <summary> Current slip in friction direction. </summary>
        [ShowInTelemetry(min: 0f, max: 1f, format: "0.00")]
        [Tooltip("Current slip in friction direction.")]
        public Vector2 frictionSlip;

        /// <summary> True when wheel is in static friction mode (anchored). </summary>
        [ShowInTelemetry]
        public bool IsStaticFriction => friction != null && friction.isStaticActive;

        /// <summary> Current abs slip in friction direction. </summary>
        [Tooltip("Current slip in friction direction.")]
        public Vector2 absFrictionSlip;

        /// <summary> Speed at the point of contact with the surface. </summary>
        [ShowInTelemetry(min: 0f, max: 10f, format: "0.0", unit: "m/s")]
        [Tooltip("Speed at the point of contact with the surface.")]
        public Vector2 frictionSpeed;
        
        /// <summary> Abs speed at the point of contact with the surface. </summary>
        [Tooltip("Speed at the point of contact with the surface.")]
        public Vector2 absFrictionSpeed;

        /// <summary> Force applied to the hit Rigidbody if any is hit. </summary>
        [NonSerialized]
        [Tooltip("Force applied to the hit Rigidbody if any is hit.")]
        public Vector3 hitRigidbodyForce;

        /// <summary> Point on the hit Rigidbody that the wheel is in contact with. </summary>
        [NonSerialized]
        [Tooltip("Point on the hit Rigidbody that the wheel is in contact with.")]
        public Vector3 hitRigidbodyForcePosition;

        /// <summary>
        /// True when the WheelController has been initialized and is ready for simulation.
        /// Set to true after Initialize() completes successfully. The wheel will not update physics until this is true.
        /// </summary>
        [NonSerialized]
        public bool initialized;

        /// <summary>
        /// Indicates whether the wheel is currently in contact with the ground.
        /// When true, friction and suspension forces are calculated and applied.
        /// When false (airborne), only gravity and wheel inertia affect rotation.
        /// Used for determining when to play skid sounds, particle effects, etc.
        /// </summary>
        [ShowInTelemetry]
        [NonSerialized]
        [Tooltip("True when wheel is touching ground. False when airborne.")]
        public bool isGrounded;

        /// <summary> Is the wheel skidding laterally (sideways)? </summary>
        [Tooltip("Is the wheel skidding laterally (sideways)?")]
        public bool isSkiddingLaterally;

        /// <summary> Is the wheel skidding longitudinally (forward)? </summary>
        [Tooltip("Is the wheel skidding longitudinally (forward)?")]
        public bool isSkiddingLongitudinally;

        /// <summary> Frame on which the last step happened </summary>
        [Tooltip("Frame on which the last step happened")]
        public int lastStepFrame = -1;

        /// <summary> Substep index on which the last substep happened </summary>
        [NonSerialized]
        public int lastSubstep = -1;

        /// <summary> Physics frame on which the last substep occurred </summary>
        [NonSerialized]
        public int lastSubstepFrame = -1;

        /// <summary> True if wheel was already stepped during current substep (prevents double-stepping by powertrain) </summary>
        [NonSerialized]
        public bool steppedThisSubstep;

        /// <summary> Reference to the rigidbody group this wheel belongs to for substepping </summary>
        [NonSerialized]
        public WheelControllerGroup rigidbodyGroup;

        /// <summary>
        /// Layer mask determining which collision layers the wheel will detect during ground casting.
        /// Typically includes ground/terrain layers while excluding the vehicle itself.
        /// Default is layer 0 (Default layer). Adjust to exclude water, triggers, or other non-solid layers.
        /// </summary>
        [Tooltip("Layers that will be detected by wheel ground casting. Exclude vehicle and trigger layers.")]
        public LayerMask layerMask = 1 << 0;

        /// <summary>
        /// Current tire load in Newtons [N]. Represents the vertical force on the tire.
        /// Calculated from spring force plus damper force when grounded.
        /// Affects available friction - higher load generally provides more grip up to the tire's limit.
        /// Compare with loadRating to determine if tire is overloaded.
        /// </summary>
        [Tooltip("Current tire load in Newtons. Higher load provides more grip up to tire limits.")]
        [ShowInTelemetry(min: 0f, max: 10000f, format: "0", unit: "N")]
        [NonSerialized]
        public float load;

        /// <summary>
        /// Vertical load (N) transferred to this wheel by axle coupling - ARB force plus geometric
        /// roll-center transfer. Written by WheelControllerGroup.CalculateARB each substep,
        /// consumed by TickSuspension the following substep.
        /// </summary>
        [NonSerialized]
        public float axleLoadTransfer;

        // Spring+damper load filter state; axleLoadTransfer is added after filtering so it
        // does not recirculate through the smoothing.
        private float _smoothedRawLoad;

        /// <summary>
        /// When true, loadRating is automatically calculated from vehicle mass and wheel count.
        /// Calculation: ((vehicleMass + jointedSprungMass) * gravity / wheelCount) * 2, floored at spring.maxForce / 3.
        /// </summary>
        /// <remarks>
        /// Defaults off. Pre-14.0 data has no key for this, so an on-by-default would recalculate
        /// over the authored load rating on import, rewriting the whole grip curve.
        /// </remarks>
        [SerializeField]
        [Tooltip("Automatically calculate load rating from vehicle mass. Disable to set manually.")]
        public bool autoCalculateLoadRating;

        /// <summary>
        /// Maximum load the tire is rated for in Newtons [N]. Used to calculate friction coefficients.
        /// Should be approximately 1.5-2x the static load on the wheel for optimal behavior.
        /// Too low: Vehicle will slide excessively. Too high: Friction calculations become unrealistic.
        /// Typical values: 3000-6000 N for passenger cars, 10000-20000 N for trucks.
        /// Can be calculated from tire load index or set to 2x the resting spring force.
        /// </summary>
        [ShowInTelemetry]
        [SerializeField]
        [Tooltip(
            "Maximum load the tire is rated for in [N]. Used to calculate friction. The default value is adequate for most cars\r\nexcept for larger and heavier vehicles such as semi-trucks. A good rule of the thumb is that this\r\nvalue should be 1.5x the Load (Debug tab) while the vehicle is stationary.")]
        public float loadRating = 5400;

        /// <summary>
        /// Local rotation of the wheel around the wheel axle.
        /// </summary>
        [NonSerialized]
        public Quaternion localAxleRotation = Quaternion.identity;

        /// <summary>
        /// Local rotation of the wheel around the camber (forward) axis.
        /// </summary>
        [NonSerialized]
        public Quaternion localCamberRotation = Quaternion.identity;
        
        /// <summary>
        /// Suspension forward direction vector in vehicle local space with steering applied.
        /// Updated each physics step after applying steer rotation to the suspension.
        /// </summary>
        [NonSerialized]
        public Vector3 localForward = Vector3.forward;

        /// <summary>
        /// Initial suspension matrix without steer rotation, relative to the vehicle.
        /// Chain: [LOCAL] - transforms from wheel mount local space to vehicle space (no steer).
        /// Contains initial position and orientation from camber/toe/caster setup.
        /// </summary>
        [NonSerialized]
        public Matrix4x4 localMatrix = Matrix4x4.identity;

        [NonSerialized]
        private bool _localMatrixInitialized;

        /// <summary>
        /// Suspension matrix with steer rotation applied, relative to the vehicle.
        /// Chain: [STEER] * [LOCAL] - localMatrix rotated by steerAngle around localUp.
        /// Used for suspension world position and orientation calculations.
        /// </summary>
        [NonSerialized]
        public Matrix4x4 localMatrixWithRotation = Matrix4x4.identity;

        /// <summary>
        /// Relative position of the wheel.
        /// </summary>
        [NonSerialized]
        public Vector3 localPosition = Vector3.zero;
        
        /// <summary>
        /// Suspension right direction vector in vehicle local space with steering applied.
        /// Points along the wheel axle direction. Updated each physics step.
        /// </summary>
        [NonSerialized]
        public Vector3 localRight = Vector3.right;

        /// <summary>
        /// Suspension rotation quaternion in vehicle local space with steering applied.
        /// Represents the orientation of the suspension after steer angle is applied.
        /// </summary>
        [NonSerialized]
        public Quaternion localRotation = Quaternion.identity;

        /// <summary>
        /// Transformation matrix from suspension local space to world space.
        /// Chain: [VEHICLE] * [STEER] * [LOCAL] = vehicleLocalToWorldMatrix * localMatrixWithRotation.
        /// This already includes steering rotation. Do not multiply with localMatrixWithRotation
        /// again or steering will be applied twice.
        /// </summary>
        [NonSerialized]
        public Matrix4x4 localToWorldMatrix = Matrix4x4.identity;

        /// <summary>
        /// Position of the tire contact point (bottom of the wheel) in vehicle local space.
        /// Calculated as wheel position minus wheel radius in the up direction.
        /// </summary>
        [NonSerialized]
        public Vector3 localTreadPosition = Vector3.zero;

        /// <summary>
        /// Suspension up direction vector in vehicle local space (without steering applied).
        /// Points along the suspension travel direction. Remains constant relative to vehicle.
        /// </summary>
        [NonSerialized]
        public Vector3 localUp = Vector3.up;

        /// <summary>
        /// Local rotation quaternion for damage wobble effect applied to the wheel visual.
        /// Rotates around the wheel up axis based on damage value and axle rotation.
        /// Used purely for visual damage effect and does not affect physics.
        /// </summary>
        [NonSerialized]
        public Quaternion localWobbleRotation = Quaternion.identity;

        /// <summary> Layer the mesh collider of the wheel is on. </summary>
        [Tooltip("Layer the mesh collider of the wheel is on.")]
        public int meshColliderLayer = 2;

        /// <summary>
        /// Motor torque applied to the wheel in Newton-meters [Nm]. Can be positive (acceleration) or negative (engine braking).
        /// In NWH Vehicle Physics 2, this value is readonly and calculated by the powertrain solver.
        /// Do not set directly - use the vehicle's powertrain components instead.
        /// </summary>
        [ShowInTelemetry(min: 0f, max: 1000f, format: "0", unit: "Nm")]
        [Tooltip(
            "Motor torque applied to the wheel. Since NWH Vehicle Physics 2 the value is readonly and setting it will have no effect\r\nsince torque calculation is done inside powertrain solver.")]
        [NonSerialized]
        public float motorTorque;

        /// <summary> Slip normalized to [-1, 1] X = longitudinal/forward Y = lateral/sideways </summary>
        [NonSerialized]
        [Tooltip("Slip normalized to [-1, 1] X = longitudinal/forward Y = lateral/sideways")]
        public Vector2 normalizedSlip;

        /// <summary>
        /// Scales forces applied to other Rigidbodies that the wheel contacts.
        /// Values below 1.0 reduce forces to prevent lightweight objects from being launched.
        /// Set to 0 to disable forces on other bodies entirely.
        /// Useful for preventing physics instability when driving over small props.
        /// Typical values: 0.1-0.5 for arcade games, 0.5-1.0 for simulations.
        /// </summary>
        [Tooltip(
            "Scales the forces applied to other Rigidbodies. Useful for interacting\r\nwith lightweight objects and prevents them from flying away or glitching out.")]
        public float otherBodyForceScale = 1f;

        /// <summary>
        /// Suspension right direction vector in world space with steering applied.
        /// Points along the wheel axle direction. Updated every physics step.
        /// </summary>
        [NonSerialized]
        public Vector3 right = Vector3.right;

        /// <summary>
        /// Constant resistance torque in [Nm] that opposes wheel rotation, simulating rolling resistance.
        /// Applied continuously like a light brake to simulate tire deformation and bearing friction.
        /// Higher values make the vehicle slow down faster when coasting.
        /// Typical values: 10-30 Nm for cars, 50-200 Nm for trucks.
        /// Set to 0 for frictionless rolling (unrealistic but useful for testing).
        /// </summary>
        [Range(0, 500)]
        [Tooltip("Rolling resistance torque in Nm. Higher values increase coasting deceleration.")]
        public float rollingResistanceTorque = 30f;

        /// <summary>
        /// Anti-roll bar torsional stiffness in Nm/rad.
        /// Controls resistance to body roll when paired with opposite wheel.
        /// Wheels are auto-paired by position (similar Z, opposite X).
        /// Set to 0 to disable ARB for this wheel.
        /// Higher values reduce roll but increase load transfer.
        /// Typical: 500-5000 for road cars, 10000+ for race vehicles.
        /// </summary>
        [Range(0f, 20000f)]
        [Tooltip("ARB stiffness in Nm/rad. 0 disables. Typical: 500-5000 for road cars.")]
        public float arbStiffness = 0f;

        /// <summary>
        /// Anti-roll bar damping coefficient in Nm*s/rad.
        /// Prevents oscillation in ARB response.
        /// Typical: 5-20% of stiffness value.
        /// </summary>
        [Range(0f, 2000f)]
        [Tooltip("ARB damping in Nm*s/rad. Typical: 5-20% of stiffness.")]
        public float arbDamping = 0f;

        /// <summary>
        /// Suspension roll center height in meters above the contact patch. Lateral friction force
        /// is applied to the body at this height and the geometric share of lateral load transfer
        /// (Fy * h / track) reaches the wheel loads instantly instead of waiting for body roll.
        /// 0 keeps legacy behavior. Typical: 0.03-0.12 front, 0.08-0.25 rear.
        /// </summary>
        [Range(0f, 0.5f)]
        [Tooltip("Roll center height (m) above the contact patch. 0 = legacy behavior. Typical: 0.03-0.12 front, 0.08-0.25 rear.")]
        public float rollCenterHeight = 0f;

        /// <summary>
        /// Suspension spring configuration controlling vertical wheel movement.
        /// Max Force: Maximum force at full compression (should support ~3x static wheel load).
        /// Max Length: Total suspension travel in meters (typically 0.1-0.3m for cars).
        /// Force Curve: Allows progressive or digressive spring rates.
        /// Spring should rest at ~30% compression under static load for optimal behavior.
        /// </summary>
        [SerializeField]
        public Spring spring = new();

        /// <summary>
        /// Current steering angle of the wheel in degrees.
        /// Positive values steer right, negative values steer left.
        /// Typically limited to ±30-45 degrees for front wheels.
        /// Can be negative for rear-wheel steering (improves turning radius).
        /// Applied around the local up axis of the suspension.
        /// </summary>
        [ShowInTelemetry]
        [NonSerialized]
        [Tooltip("Current steer angle of the wheel, in deg.")]
        public float steerAngle;

        /// <summary>
        /// Rotation matrix representing the steering angle transformation in vehicle local space.
        /// Rotates the suspension around its up axis by the steer angle. Updated each physics step.
        /// </summary>
        [NonSerialized]
        public Matrix4x4 steerRotationMatrix = Matrix4x4.identity;

        // Cache for steering rotation - avoids recalculating when steer angle hasn't changed
        private float _cachedSteerAngle = float.NaN;

        // Determinant validity is checked once per frame, not once per substep
        private int _determinantCacheFrame = -1;
        private bool _vehicleMatrixValid;

        // Cached quaternions for ApplyTransforms - avoids temporary allocations
        private Quaternion _cachedNonRotatingQuaternion;
        private Quaternion _cachedMeshColliderQuaternion;

        /// <summary>
        /// Total suspension force vector applied to the vehicle from spring and damper.
        /// Calculated as (spring force + damper force) * hit normal when grounded.
        /// Zero when airborne.
        /// </summary>
        [NonSerialized]
        public Vector3 suspensionForce;

        /// <summary>
        /// The parent Rigidbody that receives all forces from this wheel.
        /// Must be the vehicle's main Rigidbody. Automatically found if not set.
        /// All suspension, friction, and torque forces are applied to this body.
        /// The WheelController must be a child of this Rigidbody's GameObject.
        /// </summary>
        [SerializeField]
        [Tooltip("The Rigidbody to which the forces will be applied.")]
        public Rigidbody targetRigidbody;

        /// <summary>
        /// Position of the tire contact point (bottom of the wheel) in world space.
        /// Calculated as wheel position minus wheel radius in the wheel up direction.
        /// Used for friction force calculations and determining contact point.
        /// </summary>
        [NonSerialized]
        public Vector3 treadPosition = Vector3.zero;

        /// <summary>
        /// Suspension up direction vector in world space with steering applied.
        /// Points along the suspension travel direction. Updated every physics step.
        /// </summary>
        [NonSerialized]
        public Vector3 up = Vector3.up;

        /// <summary>
        /// Experimental feature using Unity's contact modification API to reduce impact forces.
        /// Softens collisions in the wheel's forward direction to prevent harsh impacts when hitting curbs or obstacles.
        /// Helps vehicles drive over small obstacles more smoothly.
        /// May cause wheels to clip through thin objects if not configured properly.
        /// </summary>
        [Tooltip(
            "Experimental! Uses contacts modification API to soften or ignore collisions in the wheel forward direction.")]
        public bool useContactModification = true;

        /// <summary>
        /// Vehicle colliders for cast filtering. Updated each time Initialize() is called. Add colliders manually
        /// or call Initialize() after adding or removing colliders from the vehicle.
        /// </summary>
        [NonSerialized]
        [Tooltip(
            "Vehicle colliders for cast filtering. Updated each time Initialize() is called. Add colliders manually\r\nor call Initialize() after adding or removing colliders from the vehicle.")]
        public HashSet<Collider> vehicleColliders;

        /// <summary>
        /// Transformation matrix from vehicle local space to world space.
        /// Cached from the parent Rigidbody transform each physics step for performance.
        /// </summary>
        [NonSerialized]
        public Matrix4x4 vehicleLocalToWorldMatrix = Matrix4x4.identity;

        /// <summary>
        /// Reference to the vehicle's root Transform (parent Rigidbody's transform).
        /// The WheelController must be a direct child of this transform.
        /// Cached during initialization for performance.
        /// </summary>
        [NonSerialized]
        public Transform vehicleTransform;

        /// <summary>
        /// Transformation matrix from world space to vehicle local space.
        /// Inverse of vehicleLocalToWorldMatrix. Updated each physics step.
        /// </summary>
        [NonSerialized]
        public Matrix4x4 vehicleWorldToLocalMatrix = Matrix4x4.identity;

        /// <summary>
        /// Wheel configuration containing physical properties and visual references.
        /// Radius: Wheel radius in meters (typically 0.3-0.5m for cars).
        /// Width: Wheel width in meters (typically 0.15-0.3m for cars).
        /// Mass: Affects rotational inertia only, not vehicle weight.
        /// Visual containers: References to rotating (wheel mesh) and non-rotating (brake caliper) parts.
        /// </summary>
        [Tooltip("Wheel physical properties and visual references.")]
        [SerializeField]
        public Wheel wheel = new();

        /// <summary>
        /// Wheel's forward direction vector in world space after suspension compression and steering.
        /// Points in the rolling direction of the wheel. Updated each physics step.
        /// </summary>
        [NonSerialized]
        public Vector3 wheelForward = Vector3.forward;

        /// <summary>
        /// Contains detailed information about the current ground contact point.
        /// Only valid when isGrounded is true. Includes hit point, normal, collider,
        /// and surface friction properties. Used for surface-specific effects and sounds.
        /// Updated every physics frame during ground detection.
        /// </summary>
        [NonSerialized]
        [Tooltip("Contains data about the ground contact point. Not valid if !_isGrounded.")]
        public WheelHit wheelHit;

        /// <summary>
        /// Wheel's transformation matrix for positioning only (identity rotation + spring offset).
        /// Chain: [IDENTITY rotation] + position offset from spring length and scrub radius.
        /// Rotation is identity because steering is already in localToWorldMatrix.
        /// wheelWorldMatrix = localToWorldMatrix * wheelLocalMatrix applies steer exactly once.
        /// </summary>
        [NonSerialized]
        public Matrix4x4 wheelLocalMatrix = Matrix4x4.identity;

        /// <summary>
        /// Wheel's position in vehicle local space after suspension compression is applied.
        /// Y component changes with suspension travel. Used for visual positioning.
        /// </summary>
        [NonSerialized]
        public Vector3 wheelLocalPosition = Vector3.zero;

        /// <summary>
        /// Wheel's rotation quaternion in vehicle local space, extracted from wheelLocalMatrix each
        /// physics step. That matrix carries position only - its rotation block is set to identity
        /// before the extraction - so this is always identity. Read wheelWorldRotation, or
        /// steerRotationMatrix, for an orientation that includes steering.
        /// </summary>
        [NonSerialized]
        public Quaternion wheelLocalRotation = Quaternion.identity;

        /// <summary>
        /// Wheel's right direction vector in world space after suspension compression and steering.
        /// Points along the wheel axle. Updated each physics step.
        /// </summary>
        [NonSerialized]
        public Vector3 wheelRight = Vector3.right;

        /// <summary>
        /// Wheel's up direction vector in world space after suspension compression and steering.
        /// Points perpendicular to the wheel's rolling plane. Updated each physics step.
        /// </summary>
        [NonSerialized]
        public Vector3 wheelUp = Vector3.up;

        /// <summary>
        /// Wheel's transformation matrix in world space including suspension compression.
        /// Chain: [VEHICLE] * [STEER] * [LOCAL] = localToWorldMatrix * wheelLocalMatrix.
        /// Since wheelLocalMatrix has identity rotation, this equals localToWorldMatrix
        /// with position offset for spring compression and scrub radius.
        /// wheelForward, wheelRight, wheelUp are extracted from this matrix.
        /// </summary>
        [NonSerialized]
        public Matrix4x4 wheelWorldMatrix = Matrix4x4.identity;

        /// <summary>
        /// Wheel center position in world space after suspension compression.
        /// </summary>
        [NonSerialized]
        public Vector3 wheelWorldPosition = Vector3.zero;

        /// <summary>
        /// Wheel's rotation quaternion in world space with steering applied.
        /// Extracted from wheelWorldMatrix each physics step.
        /// </summary>
        [NonSerialized]
        public Quaternion wheelWorldRotation = Quaternion.identity;

        /// <summary>
        /// Suspension transformation matrix in world space with steering rotation applied.
        /// Combines vehicle transform, suspension local matrix, and steering rotation.
        /// </summary>
        [NonSerialized]
        public Matrix4x4 worldMatrix = Matrix4x4.identity;

        /// <summary>
        /// Suspension origin position in world space (not the wheel position).
        /// The suspension pivot point from which the wheel travels up and down.
        /// </summary>
        [NonSerialized]
        public Vector3 worldPosition = Vector3.zero;

        /// <summary>
        /// Suspension rotation quaternion in world space with steering applied.
        /// Extracted from worldMatrix each physics step.
        /// </summary>
        [NonSerialized]
        public Quaternion worldRotation = Quaternion.identity;

        /// <summary>
        /// Transformation matrix from world space to suspension local space.
        /// Inverse of localToWorldMatrix. Used for coordinate conversions.
        /// </summary>
        [NonSerialized]
        public Matrix4x4 worldToLocalMatrix = Matrix4x4.identity;

        private Vector3                _forwardVector;
        [NonSerialized] public FrictionBase friction;
        private GroundDetectionBase    _groundDetection;
        private bool                   _hasBeenGrounded;
        private float                  _localAxleRotation;
        private float                  _localDamageRotation;
        private Vector3                _rightVector;
#if UNITY_6000_4_OR_NEWER
        private EntityId               _meshColliderId;
#else
        private int                    _meshColliderId;
#endif
        private Vector3                _tempVector3 = Vector3.zero;
        private Vector3                _upVector;
        private Vector3                _zeroVector;
        // 0 until resolved, so the component-count fallback in CalculateLoadRatingFromMass stays
        // reachable in the editor where there is no WheelControllerGroup yet
        private int                    _cachedWheelCount;
        private int                    _camberSign = 1;
        private Mesh                   _generatedColliderMesh;
        private bool                   _contactModifySubscribed;

        // Mount frame inverses, for expressing child poses in the parent's frame
        private Matrix4x4              _localMatrixInverse   = Matrix4x4.identity;
        private Quaternion             _mountRotationInverse = Quaternion.identity;
        private Quaternion             _cachedRotatingQuaternion;

        // Tyre axes resolved into the contact plane. Valid while grounded.
        private Vector3                _contactForward = Vector3.forward;
        private Vector3                _contactRight   = Vector3.right;

        // Reaction on the contacted body, accumulated across the frame's substeps
        private Vector3                _hitImpulse;
        private Vector3                _hitImpulsePosition;
        private float                  _hitImpulseTime;


        /// <summary>
        /// Estimated sprung mass per wheel for stability calculations.
        /// Accounts for CoM height to improve stability with elevated center of mass.
        /// </summary>
        private float EffectiveSprungMass
        {
            get
            {
                if (targetRigidbody == null) return 400f;

                // Read per substep, so take mass and CoM from the group snapshot BeginFrame already
                // filled rather than going back to the Rigidbody.
                float rigidbodyMass;
                Vector3 localCoM;
                if (rigidbodyGroup != null)
                {
                    rigidbodyMass = rigidbodyGroup.state.mass;
                    localCoM      = rigidbodyGroup.state.centerOfMass;
                }
                else
                {
                    rigidbodyMass = targetRigidbody.mass;
                    localCoM      = targetRigidbody.centerOfMass;
                }

                float baseMass = rigidbodyMass / Mathf.Max(1, _cachedWheelCount);

                // Wheel-to-CoM vertical offset: taller offset couples more rotational inertia
                float verticalOffset = localCoM.y - localPosition.y;

                // Coupling factor: 1.0 at CoM height up to ~1.5 at 1m offset
                float heightFactor = 1f + Mathf.Abs(verticalOffset) * 0.5f;

                return baseMass * heightFactor;
            }
        }

        /// <summary>
        /// Initializes or reinitializes the WheelController after configuration changes.
        /// Must be called after:
        /// - Changing wheel radius, width, or mass
        /// - Moving or rotating the WheelController transform
        /// - Changing the parent Rigidbody
        /// - Adding or removing vehicle colliders
        /// Automatically called on Start() but can be called manually when making runtime changes.
        /// </summary>
        public void Initialize()
        {
            // Initialize is the documented re-entry point after reparenting, so always resolve the
            // current parent instead of retaining the body captured by Awake or a previous call.
            Rigidbody parentRigidbody = GetComponentInParent<Rigidbody>();
            if (parentRigidbody == null)
            {
                Debug.LogError($"WheelController {name}: No parent Rigidbody found. Cannot initialize.");
                return;
            }

            bool registrationChanged = Application.isPlaying && isActiveAndEnabled &&
                                       (rigidbodyGroup == null || rigidbodyGroup.rigidbody != parentRigidbody);
            WheelControllerManager manager = registrationChanged ? WheelControllerManager.Instance : null;
            if (registrationChanged && rigidbodyGroup != null)
            {
                manager?.Deregister(this);
            }

            targetRigidbody = parentRigidbody;

            if (registrationChanged)
            {
                manager?.Register(this);
            }

            vehicleTransform = targetRigidbody.transform;
            if (transform.parent != vehicleTransform)
            {
                Debug.LogWarning(
                    $"WheelController transform needs to be a direct child of the vehicle transform on {vehicleTransform.name}! " +
                    "No multi-level nesting is supported!");
            }

            // Wheel data is read by the transform updates below, so it has to exist first
            if (wheel == null)
            {
                wheel = new Wheel();
                Debug.LogWarning($"WheelController {name}: Wheel was null, created new instance.");
            }

            SeedSuspensionTransforms();
            UpdateWheelTransforms(0f);

            // Update physical properties
            if (wheel.radius < Vehicle.KINDA_SMALL_NUMBER)
            {
                wheel.radius = Vehicle.KINDA_SMALL_NUMBER;
            }

            if (wheel.autoCalculateMass)
            {
                wheel.mass = wheel.CalculateMass();
            }
            if (wheel.mass < Vehicle.KINDA_SMALL_NUMBER)
            {
                wheel.mass = Vehicle.KINDA_SMALL_NUMBER;
            }

            wheel.inertia = wheel.CalculateInertia();
            if (wheel.inertia < Vehicle.SMALL_NUMBER)
            {
                wheel.inertia = Vehicle.SMALL_NUMBER;
            }

            if (spring.maxLength < Vehicle.KINDA_SMALL_NUMBER)
            {
                spring.maxLength = Vehicle.KINDA_SMALL_NUMBER;
            }

            SetupWheelCollider();

            // Hit filtering needs the wheel colliders too, so collect after SetupWheelCollider
            vehicleColliders = new HashSet<Collider>(
                targetRigidbody.transform.GetComponentsInChildren<Collider>(true));

            // Reset first-ground-contact flag to prevent spawn jump
            _hasBeenGrounded = false;

            // Read by EffectiveSprungMass every substep
            _cachedWheelCount = rigidbodyGroup?.WheelCount ?? ResolveWheelCount();

            if (autoCalculateLoadRating)
            {
                CalculateLoadRatingFromMass();
            }

            if (autoCalculateLoadSmoothingFactor)
            {
                CalculateLoadSmoothingFactorFromCoM();
            }

            // Camber side sign: right wheels mirror, a centreline wheel has no side so it keeps the
            // curve as authored (threshold guards float noise)
            const float centerThreshold = 0.01f;
            _camberSign = localPosition.x > centerThreshold ? -1 : 1;

            // ARB pairing depends on wheel positions; Initialize is the documented re-entry
            // point after moving a wheel or changing the parent Rigidbody.
            rigidbodyGroup?.RebuildARBPairs();

            initialized = true;
        }


        // Group membership changes outside Initialize (enable, disable, add, destroy), so the group
        // pushes its current count to every remaining wheel. Recalculate authored automatic capacity
        // only after initialization; a newly added component will do that itself from Start.
        internal void RefreshRegisteredWheelCount(int wheelCount)
        {
            int resolvedCount = Mathf.Max(1, wheelCount);
            if (_cachedWheelCount == resolvedCount) return;

            _cachedWheelCount = resolvedCount;
            if (initialized && autoCalculateLoadRating)
            {
                CalculateLoadRatingFromMass();
            }
        }


        private void Awake()
        {
            targetRigidbody = GetComponentInParent<Rigidbody>();
            Debug.Assert(targetRigidbody != null, $"Parent Rigidbody not found on {name}.");

            friction = GetComponent<FrictionBase>();
            if (friction == null)
            {
                friction = gameObject.AddComponent<StandardFriction>();
                Debug.Log($"{name}: No friction component found. Added StandardFriction automatically.");
            }

            _zeroVector    = Vector3.zero;
            _upVector      = Vector3.up;
            _rightVector   = Vector3.right;
            _forwardVector = Vector3.forward;

            // worldPosition is read by other components from their own Start (VP2 Steering measures
            // the wheelbase off it), and every Awake runs before the first Start.
            SeedSuspensionTransforms();
        }


        private void Start()
        {
            SetRuntimeDefaultsIfNeeded();

            FindOrSpawnVisualContainers();

            Initialize();

            // Seed the spring and clear leftover runtime state
            ResetState();

            _groundDetection = GetComponent<GroundDetectionBase>();
            if (_groundDetection == null)
            {
                _groundDetection = gameObject.AddComponent<StandardGroundDetection>();
            }

            wheelHit = new WheelHit();

            DisableMotionVectors();
        }


        private void OnDestroy()
        {
            if (_contactModifySubscribed)
            {
                Physics.ContactModifyEvent -= OnContactModifyEvent;
                _contactModifySubscribed = false;
            }
        }


        private void OnEnable()
        {
            // A disabled wheel keeps its spring length, spin and contact state, which describe the
            // pose it was disabled in
            ResetState();

            WheelControllerManager.Instance.Register(this);
            SyncContactModifySubscription();
        }


        private void OnDisable()
        {
            WheelControllerManager.Instance?.Deregister(this);
            SyncContactModifySubscription();
        }


        /// <summary>
        /// Clears runtime wheel state and reseeds the spring to its rest length. Call after a
        /// teleport, respawn or any other discontinuous change of the vehicle pose - otherwise the
        /// spring length and wheel spin still describe the old pose and speed, and the wheel dumps
        /// saturated slip force into the chassis on the first substep.
        /// </summary>
        public void ResetState()
        {
            if (spring != null)
            {
                spring.length              = spring.maxLength > 0f ? spring.maxLength * 0.7f : 0f;
                spring.prevLength          = spring.length;
                spring.compressionVelocity = 0f;
            }

            if (wheel != null)
            {
                wheel.angularVelocity = 0f;
                wheel.rpm             = 0f;
            }

            load                   = 0f;
            _smoothedRawLoad       = 0f;
            axleLoadTransfer       = 0f;
            suspensionForce        = Vector3.zero;
            frictionForce          = Vector3.zero;
            frictionForceMagnitude = Vector2.zero;
            frictionSlip           = Vector2.zero;
            absFrictionSlip        = Vector2.zero;
            frictionSpeed          = Vector2.zero;
            absFrictionSpeed       = Vector2.zero;
            normalizedSlip         = Vector2.zero;
            counterTorque          = 0f;

            hitRigidbodyForce   = Vector3.zero;
            _hitImpulse         = Vector3.zero;
            _hitImpulsePosition = Vector3.zero;
            _hitImpulseTime     = 0f;

            isGrounded       = false;
            _hasBeenGrounded = false;
        }


        // Physics.ContactModifyEvent is global, so subscription has to follow the enabled state or a
        // disabled wheel keeps rescaling separations with the matrices it froze at.
        private void SyncContactModifySubscription()
        {
            bool wanted = useContactModification && isActiveAndEnabled;
            if (wanted == _contactModifySubscribed) return;

            if (wanted)
            {
                Physics.ContactModifyEvent += OnContactModifyEvent;
            }
            else
            {
                Physics.ContactModifyEvent -= OnContactModifyEvent;
            }

            _contactModifySubscribed = wanted;
        }


        /// <summary>
        /// Builds the mount matrix and the suspension world transforms from the current Transform.
        /// </summary>
        private void SeedSuspensionTransforms()
        {
            if (targetRigidbody == null) return;
            if (wheel == null) wheel = new Wheel();

            vehicleTransform = targetRigidbody.transform;

            localMatrix = Matrix4x4.TRS(transform.localPosition, transform.localRotation, transform.localScale);
            WheelMathUtility.InvertAffineNoScale(in localMatrix, ref _localMatrixInverse);
            _mountRotationInverse   = Quaternion.Inverse(transform.localRotation);
            _localMatrixInitialized = true;

            // localMatrix changed, the steered local matrix has to be rebuilt even at an unchanged steer angle
            _cachedSteerAngle = float.NaN;

            UpdateVehicleTransforms(vehicleTransform.localToWorldMatrix);
            UpdateSuspensionTransforms();
        }


        // Wheel count from the actual components. The group is only available in play mode, so the
        // editor paths (Reset, OnValidate) need this.
        private int ResolveWheelCount()
        {
            Rigidbody rb = targetRigidbody != null ? targetRigidbody : GetComponentInParent<Rigidbody>();
            int count = rb != null ? rb.GetComponentsInChildren<WheelController>(true).Length : 0;
            return count > 0 ? count : 1;
        }


        /// <summary>
        /// Retained for source and binary compatibility with integrations that stepped a wheel manually.
        /// </summary>
        /// <param name="deltaTime">Ignored. The manager owns the fixed-step duration.</param>
        /// <param name="inVehicleLocalToWorldMatrix">Ignored. The manager caches the Rigidbody state once per substep.</param>
        /// <remarks>
        /// WheelControllerManager automatically steps every enabled wheel as a Rigidbody group. Calling this
        /// compatibility method performs no additional simulation, which prevents legacy callers from applying
        /// wheel forces twice. Remove manual Step calls and configure WheelControllerManager instead.
        /// </remarks>
        [Obsolete("WheelControllerManager steps enabled wheels automatically. Remove manual Step calls; this compatibility method is a no-op.")]
        public void Step(float deltaTime, Matrix4x4 inVehicleLocalToWorldMatrix)
        {
        }


        /// <summary>
        /// Execute a single physics substep using cached rigidbody state.
        /// Called by WheelControllerManager during substepping.
        /// </summary>
        /// <param name="substepDt">Substep delta time</param>
        /// <param name="rbState">Cached rigidbody state</param>
        /// <param name="group">Rigidbody group for force accumulation</param>
        public void SubStep(float substepDt, WheelControllerState rbState, WheelControllerGroup group)
        {
            steppedThisSubstep = true;
            lastSubstepFrame = WheelControllerManager.physicsFrameCount;
            lastSubstep = WheelControllerManager.currentSubstep;
            lastStepFrame = WheelControllerManager.physicsFrameCount;

            UpdateVehicleTransformsFromState(rbState);

            if (!initialized || !isActiveAndEnabled)
            {
                return;
            }

            // Clamp dt - tighter bounds for substeps
            if (substepDt < Vehicle.SMALL_NUMBER)
            {
                substepDt = Vehicle.SMALL_NUMBER;
            }
            else if (substepDt > 0.05f)
            {
                substepDt = 0.05f;
            }

            UpdateSuspensionTransforms();

            PerformWheelCastFromState(rbState);

            TickSuspension(substepDt);
            UpdateWheelTransforms(substepDt);

            if (friction && friction.enabled)
            {
                friction.UpdateFriction(this, substepDt);

                // The tyre patch can only push in the contact plane. The friction component builds the
                // force on the suspension axes, and `right` is the axle direction, which tilts out of
                // the plane with camber and lean - on a leaned motorcycle sin(lean) of the lateral
                // force would go into the suspension instead.
                if (isGrounded)
                {
                    frictionForce.x = _contactRight.x * frictionForceMagnitude.y + _contactForward.x * frictionForceMagnitude.x;
                    frictionForce.y = _contactRight.y * frictionForceMagnitude.y + _contactForward.y * frictionForceMagnitude.x;
                    frictionForce.z = _contactRight.z * frictionForceMagnitude.y + _contactForward.z * frictionForceMagnitude.x;
                }
            }
            else
            {
                IntegrateFreeWheelSpin(substepDt);
                frictionForce = Vector3.zero;
                frictionForceMagnitude = Vector2.zero;
                counterTorque = 0f;
                frictionSlip = Vector2.zero;
                absFrictionSlip = Vector2.zero;
                aligningMoment = 0f;
                absActive = false;
                tcsActive = false;
                tcsCounterTorque = 0f;

                if (friction)
                {
                    friction.BreakStaticFriction(clearFilterHistory: true);
                    friction.brokeStaticThisFrame = false;
                }
            }

            CalculateHitBodyForce(substepDt);
            // ApplyTransforms runs once after all substeps, in WheelControllerGroup.ApplyWheelTransforms

            if (group != null && isGrounded)
            {
                if (rollCenterHeight > 0.001f)
                {
                    // Lateral force acts on the body at roll-center height, so only the
                    // (hCoM - hRC) share of the roll moment loads the springs. The geometric
                    // share is fed to wheel loads in WheelControllerGroup.CalculateARB.
                    Vector3 longForce = _contactForward * frictionForceMagnitude.x;
                    Vector3 latForce = _contactRight * frictionForceMagnitude.y;
                    Vector3 rollCenterPoint = wheelHit.point + wheelHit.normal * rollCenterHeight;
                    group.AccumulateFrictionForce(longForce, wheelHit.point);
                    group.AccumulateFrictionForce(latForce, rollCenterPoint);
                }
                else
                {
                    group.AccumulateFrictionForce(frictionForce, wheelHit.point);
                }
                group.AccumulateSuspensionForce(suspensionForce, applySuspensionAtContactPoint ? wheelHit.point : wheelWorldPosition);
            }

            wheel.rpm = wheel.angularVelocity * ANGULAR_VELOCITY_TO_RPM;

            float lngSlip = frictionSlip.x;
            float absLngSlip = lngSlip < 0f ? -lngSlip : lngSlip;
            normalizedSlip.x = absLngSlip > 1f ? 1f : absLngSlip;

            float latSlip = frictionSlip.y;
            float absLatSlip = latSlip < 0f ? -latSlip : latSlip;
            normalizedSlip.y = absLatSlip > 1f ? 1f : absLatSlip;

            isSkiddingLongitudinally = normalizedSlip.x > SLIP_THRESHOLD;
            isSkiddingLaterally = normalizedSlip.y > SLIP_THRESHOLD;
        }


        // With no tyre force the applied torques still accelerate and brake the wheel itself.
        // Shared with StandardFriction's airborne path so both free-wheel states stay identical.
        internal void IntegrateFreeWheelSpin(float deltaTime)
        {
            const float minInertia = 1e-6f;
            float inertia = wheel.inertia > minInertia ? wheel.inertia : minInertia;
            float omega = wheel.angularVelocity;

            omega += motorTorque * deltaTime / inertia;

            float absBrakeTorque = brakeTorque < 0f ? -brakeTorque : brakeTorque;
            if (absBrakeTorque > 0f)
            {
                float brakeDecel = absBrakeTorque * deltaTime / inertia;
                float absOmega = omega < 0f ? -omega : omega;
                if (brakeDecel >= absOmega) omega = 0f;
                else omega -= omega >= 0f ? brakeDecel : -brakeDecel;
            }

            wheel.angularVelocity = omega;
        }


        /// <summary>
        /// Update vehicle transforms from cached rigidbody state.
        /// </summary>
        private void UpdateVehicleTransformsFromState(WheelControllerState rbState)
        {
            vehicleLocalToWorldMatrix = rbState.localToWorldMatrix;

            // Cache determinant validity per frame - TRS matrices are always valid unless corrupted
            int currentFrame = Time.frameCount;
            if (_determinantCacheFrame != currentFrame)
            {
                _determinantCacheFrame = currentFrame;
                float det = vehicleLocalToWorldMatrix.determinant;
                _vehicleMatrixValid = WheelMathUtility.Abs(det) > 0.0001f;
            }

            if (_vehicleMatrixValid)
            {
                vehicleWorldToLocalMatrix = rbState.worldToLocalMatrix;
            }
            else
            {
                vehicleWorldToLocalMatrix = Matrix4x4.identity;
            }

            WheelMathUtility.MultiplyMatricesNoAlloc(ref vehicleLocalToWorldMatrix, ref localMatrixWithRotation, ref localToWorldMatrix);

            // Local matrix validity follows vehicle matrix (multiply doesn't corrupt valid matrices)
            if (_vehicleMatrixValid)
            {
                WheelMathUtility.InvertAffineNoScale(in localToWorldMatrix, ref worldToLocalMatrix);
            }
            else
            {
                worldToLocalMatrix = Matrix4x4.identity;
            }
        }


        /// <summary>
        /// Perform wheel cast using cached state for velocity calculation.
        /// </summary>
        private void PerformWheelCastFromState(WheelControllerState rbState)
        {
            float castOriginOffset = wheel.radius * 0.01f;
            float castLength = wheel.radius * 0.02f + spring.maxLength + castOriginOffset;

            // Cast from above the wheel centre, not the mount; rimOffset moves the wheel along right
            float rimOffsetX = SideSign() * wheel.rimOffset;
            castOrigin.x = worldPosition.x + up.x * castOriginOffset + right.x * rimOffsetX;
            castOrigin.y = worldPosition.y + up.y * castOriginOffset + right.y * rimOffsetX;
            castOrigin.z = worldPosition.z + up.z * castOriginOffset + right.z * rimOffsetX;

            castDirection.x = -up.x;
            castDirection.y = -up.y;
            castDirection.z = -up.z;

            if (_groundDetection.WheelCast(castOrigin, castDirection, castLength, wheel.radius, wheel.width,
                                           ref wheelHit, layerMask))
            {
                isGrounded = true;

                // Use cached state for velocity instead of live Rigidbody
                wheelHit.contactVelocity = rbState.GetPointVelocity(wheelHit.point);
                wheelHit.hitRigidbody = wheelHit.collider?.attachedRigidbody;

                if (wheelHit.hitRigidbody)
                {
                    wheelHit.hitRigidbodyVelocity = wheelHit.hitRigidbody.GetPointVelocity(wheelHit.point);
                    wheelHit.contactVelocity -= wheelHit.hitRigidbodyVelocity;
                }
                else
                {
                    wheelHit.hitRigidbodyVelocity = _zeroVector;
                }

                UpdateFrictionSpeed();
            }
            else
            {
                isGrounded = false;
                wheelHit.hitRigidbodyVelocity = _zeroVector;
                wheelHit.contactVelocity = _zeroVector;
                frictionSpeed = Vector2.zero;
                absFrictionSpeed = Vector2.zero;
                frictionSlip = Vector2.zero;
                absFrictionSlip = Vector2.zero;
            }
        }


        private void UpdateFrictionSpeed()
        {
            UpdateContactPlaneAxes();

            frictionSpeed.x = Vector3.Dot(wheelHit.contactVelocity, _contactForward);
            frictionSpeed.y = Vector3.Dot(wheelHit.contactVelocity, _contactRight);

            absFrictionSpeed.x = frictionSpeed.x < 0 ? -frictionSpeed.x : frictionSpeed.x;
            absFrictionSpeed.y = frictionSpeed.y < 0 ? -frictionSpeed.y : frictionSpeed.y;
        }


        // Tyre axes for the contact patch: the suspension forward with its contact-normal component
        // removed, lateral from the normal. Built from `forward`, which is written this substep, so
        // slip and force share one basis. Keeps a vertical contact velocity out of the lateral slip
        // channel on a leaned or heavily cambered wheel.
        private void UpdateContactPlaneAxes()
        {
            Vector3 n = wheelHit.normal;
            float   d = forward.x * n.x + forward.y * n.y + forward.z * n.z;

            float fx = forward.x - n.x * d;
            float fy = forward.y - n.y * d;
            float fz = forward.z - n.z * d;

            float lenSqr = fx * fx + fy * fy + fz * fz;
            if (lenSqr < 0.01f)
            {
                // Wheel axis nearly along the normal, no meaningful contact plane
                _contactForward = forward;
                _contactRight   = right;
                return;
            }

            float invLen = 1f / Mathf.Sqrt(lenSqr);
            _contactForward.x = fx * invLen;
            _contactForward.y = fy * invLen;
            _contactForward.z = fz * invLen;

            _contactRight.x = n.y * _contactForward.z - n.z * _contactForward.y;
            _contactRight.y = n.z * _contactForward.x - n.x * _contactForward.z;
            _contactRight.z = n.x * _contactForward.y - n.y * _contactForward.x;
        }


        private void TickSuspension(float deltaTime)
        {
            spring.prevLength = spring.length;

            // First substep back in contact after being airborne: the length jump below is a teleport
            // into travel, not a real shock speed, so the compression velocity is reseeded from the
            // physical closing speed further down.
            bool freshContact = isGrounded && !_hasBeenGrounded;

            // Max droop speed, spring natural frequency ω = sqrt(k/m), k ≈ maxForce/maxLength
            float effectiveMass = EffectiveSprungMass;
            float springStiffness = spring.maxForce / Mathf.Max(spring.maxLength, 0.01f);
            float naturalFreq = Mathf.Sqrt(springStiffness / effectiveMass);
            float naturalExtensionRate = spring.maxLength * naturalFreq * 0.5f;

            // maxForce 0 is a supported "no suspension" config and collapses the rate to zero, which
            // turns spring.length into a ratchet that compresses but never droops. Floor at full
            // travel per second - only reachable below ω = 2 rad/s, well under any real spring.
            if (naturalExtensionRate < spring.maxLength)
            {
                naturalExtensionRate = spring.maxLength;
            }

            if (isGrounded)
            {
                // cos(asin(x)) = sqrt(1 - x²)
                float sinVal = Mathf.Clamp(wheelHit.localPoint.z / wheel.radius, -1f, 1f);
                float cosVal = Mathf.Sqrt(1f - sinVal * sinVal);
                float localGroundedYPosition = wheelHit.localPoint.y + wheel.radius * cosVal;
                float targetLength = Mathf.Clamp(-localGroundedYPosition, 0f, spring.maxLength);

                // Compression is instant; extension is capped to droop speed so a one-frame loss of the
                // higher contact (curb edge) can't drop the wheel before the next cast re-finds it.
                if (targetLength > spring.prevLength)
                {
                    float maxExtended = spring.prevLength + naturalExtensionRate * deltaTime;
                    spring.length = targetLength < maxExtended ? targetLength : maxExtended;
                }
                else
                {
                    spring.length = targetLength;
                }

                // Seed prevLength on first contact to avoid spawn jump
                if (!_hasBeenGrounded)
                {
                    spring.prevLength = spring.length;
                    _hasBeenGrounded = true;
                }
            }
            else
            {
                spring.length = Mathf.Min(spring.length + naturalExtensionRate * deltaTime, spring.maxLength);

                // re-arm the fresh-contact seed so the next landing reseeds compression velocity
                if (seedCompressionVelocityFromContact) _hasBeenGrounded = false;
            }

            // Clamp spring length to avoid invalid compression / extension
            spring.length = Mathf.Clamp(spring.length, 0.0f, spring.maxLength);

            // Calculate compression and compression velocity even if in air
            float rawCompressionVelocity = (spring.prevLength - spring.length) / deltaTime;

            // Clamp velocity against frame-hitch/grounding spikes; floor at 10 m/s for bump impacts
            const float minAllowedVelocity = 10f;
            float travelBasedLimit = spring.maxLength / (deltaTime * 2.0f);
            float maxSafeVelocity = travelBasedLimit > minAllowedVelocity ? travelBasedLimit : minAllowedVelocity;
            rawCompressionVelocity = Mathf.Clamp(rawCompressionVelocity, -maxSafeVelocity, maxSafeVelocity);

            // One-pole smoothing of velocity noise, dt-normalized so substep count doesn't
            // change the response (~0.7 alpha at the default 5 ms substep)
            const float COMPRESSION_VEL_TAU = 0.00214f;
            float velAlpha = deltaTime / (deltaTime + COMPRESSION_VEL_TAU);
            spring.compressionVelocity += (rawCompressionVelocity - spring.compressionVelocity) * velAlpha;

            // On the landing substep use the wheel's real closing speed instead of the geometric jump,
            // so the damper sees the actual impact velocity rather than a teleport-into-travel artifact.
            if (freshContact && seedCompressionVelocityFromContact)
            {
                float closingSpeed = -(wheelHit.contactVelocity.x * up.x
                                     + wheelHit.contactVelocity.y * up.y
                                     + wheelHit.contactVelocity.z * up.z);
                // bound by the same ceiling the geometric path uses so a hitch or fast platform
                // can't seed an unbounded velocity into the damper
                spring.compressionVelocity = Mathf.Clamp(closingSpeed, 0f, maxSafeVelocity);
            }

            spring.compression = spring.maxLength < Vehicle.KINDA_SMALL_NUMBER
                ? 1f
                : WheelMathUtility.Clamp01((spring.maxLength - spring.length) / spring.maxLength);
            spring.extension = 1f - spring.compression;

            if (isGrounded)
            {
                spring.forceMagnitude = spring.compression > 0f
                    ? spring.maxForce * WheelMathUtility.FastPow(spring.compression, spring.progressiveness)
                    : 0f;

                float rawDamperForce = damper.CalculateDamperForce(spring.compressionVelocity);

                // Apply implicit damping to prevent oscillation at low physics rates
                if (implicitDamping)
                {
                    // Match dual-slope damper logic from Damper.CalculateDamperForce
                    float damperCoeff;
                    if (spring.compressionVelocity > 0)
                    {
                        float absVel = spring.compressionVelocity;
                        damperCoeff = absVel < damper.bumpDivisionVelocity
                            ? damper.bumpRate * damper.slowBump
                            : damper.bumpRate * damper.fastBump;
                    }
                    else
                    {
                        float absVel = -spring.compressionVelocity;
                        damperCoeff = absVel < damper.reboundDivisionVelocity
                            ? damper.reboundRate * damper.slowRebound
                            : damper.reboundRate * damper.fastRebound;
                    }
                    // Exact linearised-implicit factor. Unbounded coefficients stay stable only while
                    // it is applied as-is, so it carries no floor - a vanishing factor is the right
                    // answer for an over-specified damper.
                    float implicitFactor = 1.0f / (1.0f + damperCoeff * deltaTime / effectiveMass);
                    damper.forceMagnitude = rawDamperForce * implicitFactor;
                }
                else
                {
                    damper.forceMagnitude = rawDamperForce;
                }

                // Has suspension
                if (spring.maxLength > 0f && spring.maxForce > 0f)
                {
                    // Calculate bump stop force at suspension travel limits. Pass the implicit-damping
                    // context so the bump-stop damping gets the same overshoot correction as the main damper.
                    float bumpStopForce = bumpStop != null
                        ? bumpStop.Calculate(spring.compression, spring.compressionVelocity, effectiveMass, deltaTime, implicitDamping)
                        : 0f;

                    float rawLoad   = Mathf.Max(spring.forceMagnitude + damper.forceMagnitude + bumpStopForce, 0.0f);

                    // Travel is along the strut but the reaction acts along the contact normal, and
                    // only its cos(theta) share reaches the strut, so the reaction is rawLoad /
                    // cos(theta). An obtuse normal is no support contact at all (an overhang cannot
                    // hold the corner up), and the floor stops a curb face dividing by almost zero.
                    const float MIN_SUPPORT_NORMAL_DOT = 0.3f;
                    float normalDotUp = wheelHit.normal.x * up.x + wheelHit.normal.y * up.y + wheelHit.normal.z * up.z;
                    rawLoad = normalDotUp < MIN_SUPPORT_NORMAL_DOT ? 0f : rawLoad / normalDotUp;

                    // Clip the assembled force at a multiple of the spring's own capacity. suspensionForce
                    // reaches the chassis unclamped (only the friction load below is bounded), so this bounds
                    // the bottom-out peak. Capacity uses the configured bump-stop force (not its momentary
                    // engagement) so a stiff damper below the activation point keeps full headroom.
                    if (maxSuspensionForceScale > 0f)
                    {
                        float capacity = spring.maxForce;
                        if (bumpStop != null && bumpStop.compressionEnabled) capacity += bumpStop.compressionMaxForce;
                        float forceCap = maxSuspensionForceScale * capacity;
                        if (rawLoad > forceCap) rawLoad = forceCap;
                    }

                    suspensionForce = rawLoad * wheelHit.normal;

                    // Smooth load so oscillation does not leak into friction; filter harder at low speed
                    float speedMag = Mathf.Sqrt(absFrictionSpeed.x * absFrictionSpeed.x + absFrictionSpeed.y * absFrictionSpeed.y);
                    const float LOW_SPEED_THRESHOLD = 1.5f;
                    const float MIN_FACTOR = 0.5f;
                    float lowSpeedBoost;
                    if (speedMag < LOW_SPEED_THRESHOLD)
                    {
                        float t = speedMag / LOW_SPEED_THRESHOLD;
                        float smooth = t * t * t * (t * (6f * t - 15f) + 10f);
                        lowSpeedBoost = MIN_FACTOR + (1f - MIN_FACTOR) * smooth;
                    }
                    else
                    {
                        lowSpeedBoost = 1f;
                    }
                    // loadSmoothingFactor is calibrated as a per-substep alpha at the 5 ms (200 Hz)
                    // reference; convert to a dt-normalized one-pole so substep count doesn't shift it
                    const float LOAD_SMOOTHING_REF_DT = 0.005f;
                    // [Range] only constrains the inspector; a script write of 0 would give an
                    // infinite tau and a permanently zero tyre load, and above 1 a negative one
                    float effectiveFactor = Mathf.Clamp(loadSmoothingFactor * lowSpeedBoost, 0.01f, 1f);
                    float loadTau = LOAD_SMOOTHING_REF_DT * (1f - effectiveFactor) / effectiveFactor;
                    float loadAlpha = deltaTime / (deltaTime + loadTau);
                    _smoothedRawLoad += (rawLoad - _smoothedRawLoad) * loadAlpha;

                    // Clamped after suspensionForce is stored: the suspension force is allowed to
                    // exceed the maximum tyre load, the friction load is not.
                    load = Mathf.Clamp(_smoothedRawLoad + axleLoadTransfer, 0.0f, loadRating);
                }
                // No suspension, stick to the full load
                else
                {
                    load = loadRating;
                    // Nothing writes suspensionForce on this path, and SubStep accumulates it every
                    // substep, so a value left over from a working spring would keep being applied
                    suspensionForce = _zeroVector;
                    bumpStop?.ResetState();
                }
            }
            // In the air, reset forces
            else
            {
                spring.forceMagnitude = 0.0f;
                damper.forceMagnitude = 0.0f;
                load                  = 0.0f;
                _smoothedRawLoad      = 0.0f;
                suspensionForce       = _zeroVector;
                bumpStop?.ResetState();
            }
        }


        // Matrix hierarchy:
        //   localMatrix              = [LOCAL]           Wheel mount to Vehicle (no steer)
        //   steerRotationMatrix      = [STEER]           Rotation by steerAngle around localUp
        //   localMatrixWithRotation  = [STEER] * [LOCAL] Wheel mount to Vehicle (with steer)
        //   vehicleLocalToWorldMatrix= [VEHICLE]         Vehicle to World
        //   localToWorldMatrix       = [VEHICLE] * [STEER] * [LOCAL]  Wheel to World (WITH steer)
        //   wheelLocalMatrix         = [IDENTITY] + pos  Spring travel and rim offset only (NO rotation!)
        //   wheelWorldMatrix         = localToWorldMatrix * wheelLocalMatrix (steer applied ONCE)
        // wheelLocalMatrix rotation is identity: steer already lives in localToWorldMatrix, so a
        // rotating wheelLocalMatrix would apply steer twice and skew the friction direction.
        private void UpdateVehicleTransforms(Matrix4x4 inVehicleLocalToWorldMatrix)
        {
            vehicleLocalToWorldMatrix = inVehicleLocalToWorldMatrix;

            // Validate matrix before inversion (check for singular matrix)
            float det = vehicleLocalToWorldMatrix.determinant;
            if (WheelMathUtility.Abs(det) > 0.0001f)
            {
                WheelMathUtility.InvertAffineNoScale(in vehicleLocalToWorldMatrix, ref vehicleWorldToLocalMatrix);
            }
            else
            {
                Debug.LogWarning($"WheelController: Singular vehicle transform matrix detected (det={det}). Using identity.");
                vehicleWorldToLocalMatrix = Matrix4x4.identity;
            }

            WheelMathUtility.MultiplyMatricesNoAlloc(ref vehicleLocalToWorldMatrix, ref localMatrixWithRotation, ref localToWorldMatrix);

            // Validate matrix before inversion
            det = localToWorldMatrix.determinant;
            if (WheelMathUtility.Abs(det) > 0.0001f)
            {
                WheelMathUtility.InvertAffineNoScale(in localToWorldMatrix, ref worldToLocalMatrix);
            }
            else
            {
                Debug.LogWarning($"WheelController: Singular local transform matrix detected (det={det}). Using identity.");
                worldToLocalMatrix = Matrix4x4.identity;
            }
        }


        private void UpdateSuspensionTransforms()
        {
            localUp.x = localMatrix.m01;
            localUp.y = localMatrix.m11;
            localUp.z = localMatrix.m21;

            localPosition.x = localMatrix.m03;
            localPosition.y = localMatrix.m13;
            localPosition.z = localMatrix.m23;

            // Only recalculate steering rotation when steer angle changes (cached across substeps)
            bool steerMatrixRebuilt = steerAngle != _cachedSteerAngle;
            if (steerMatrixRebuilt)
            {
                WheelMathUtility.CreateAngleAxisRotationMatrix(steerAngle, ref localUp, ref steerRotationMatrix);

                // Steer about the mount. The wheel centre sits rimOffset outboard of it
                // (wheelLocalMatrix), so that offset is the scrub radius.
                steerRotationMatrix.m03 = localPosition.x * (1 - steerRotationMatrix.m00)
                                          + localPosition.y * -steerRotationMatrix.m01 +
                                          localPosition.z * -steerRotationMatrix.m02;
                steerRotationMatrix.m13 = localPosition.x * -steerRotationMatrix.m10
                                          + localPosition.y * (1 - steerRotationMatrix.m11) +
                                          localPosition.z * -steerRotationMatrix.m12;
                steerRotationMatrix.m23 = localPosition.x * -steerRotationMatrix.m20
                                          + localPosition.y * -steerRotationMatrix.m21 +
                                          localPosition.z * (1 - steerRotationMatrix.m22);

                WheelMathUtility.MultiplyMatricesNoAlloc(ref steerRotationMatrix, ref localMatrix, ref localMatrixWithRotation);
                _cachedSteerAngle = steerAngle;

                // Update local forward and right (only changes with steer)
                localForward.x = localMatrixWithRotation.m02;
                localForward.y = localMatrixWithRotation.m12;
                localForward.z = localMatrixWithRotation.m22;

                localRight.x = localMatrixWithRotation.m00;
                localRight.y = localMatrixWithRotation.m10;
                localRight.z = localMatrixWithRotation.m20;

                // Suspension local rotation (only changes with steer)
                WheelMathUtility.ExtractRotationFromMatrix(ref localMatrixWithRotation, out localRotation);
            }

            WheelMathUtility.MultiplyMatricesNoAlloc(ref vehicleLocalToWorldMatrix, ref localMatrixWithRotation,
                                                ref worldMatrix);

            // localToWorldMatrix is the same product but was composed before the steer refresh above.
            // Resync it or the wheel frame, tread position and static-friction anchor lag the steer
            // angle while the friction force direction has already picked it up.
            if (steerMatrixRebuilt)
            {
                WheelMathUtility.CopyMatrix(ref worldMatrix, ref localToWorldMatrix);

                if (WheelMathUtility.Abs(localToWorldMatrix.determinant) > 0.0001f)
                {
                    WheelMathUtility.InvertAffineNoScale(in localToWorldMatrix, ref worldToLocalMatrix);
                }
                else
                {
                    worldToLocalMatrix = Matrix4x4.identity;
                }
            }

            // Suspension world position
            worldPosition.x = worldMatrix.m03;
            worldPosition.y = worldMatrix.m13;
            worldPosition.z = worldMatrix.m23;

            // Suspension world rotation
            WheelMathUtility.ExtractRotationFromMatrix(ref worldMatrix, out worldRotation);

            // Suspension directions
            up.x = worldMatrix.m01;
            up.y = worldMatrix.m11;
            up.z = worldMatrix.m21;

            forward.x = worldMatrix.m02;
            forward.y = worldMatrix.m12;
            forward.z = worldMatrix.m22;

            right.x = worldMatrix.m00;
            right.y = worldMatrix.m10;
            right.z = worldMatrix.m20;
        }


        private void UpdateWheelTransforms(float deltaTime)
        {
            // Identity rotation for position offset only - steering rotation is in localToWorldMatrix
            wheelLocalMatrix.m00 = 1f; wheelLocalMatrix.m01 = 0f; wheelLocalMatrix.m02 = 0f;
            wheelLocalMatrix.m10 = 0f; wheelLocalMatrix.m11 = 1f; wheelLocalMatrix.m12 = 0f;
            wheelLocalMatrix.m20 = 0f; wheelLocalMatrix.m21 = 0f; wheelLocalMatrix.m22 = 1f;
            wheelLocalMatrix.m33 = 1f;

            // Suspension travel plus the rim offset, in the already-steered mount frame. Steer lives
            // in localToWorldMatrix, so the offset swings about the mount with it.
            wheelLocalMatrix.m03 = SideSign() * wheel.rimOffset;
            wheelLocalMatrix.m13 = -spring.length;
            wheelLocalMatrix.m23 = 0f;

            // Wheel world matrix
            WheelMathUtility.MultiplyMatricesNoAlloc(ref localToWorldMatrix, ref wheelLocalMatrix, ref wheelWorldMatrix);

            // Wheel world position
            wheelWorldPosition.x = wheelWorldMatrix.m03;
            wheelWorldPosition.y = wheelWorldMatrix.m13;
            wheelWorldPosition.z = wheelWorldMatrix.m23;

            // Wheel world rotation
            WheelMathUtility.ExtractRotationFromMatrix(ref wheelWorldMatrix, out wheelWorldRotation);

            // Wheel local position
            wheelLocalPosition.x = wheelLocalMatrix.m03;
            wheelLocalPosition.y = wheelLocalMatrix.m13;
            wheelLocalPosition.z = wheelLocalMatrix.m23;

            // Wheel local rotation
            WheelMathUtility.ExtractRotationFromMatrix(ref wheelLocalMatrix, out wheelLocalRotation);

            // Wheel directions
            wheelUp.x = wheelWorldMatrix.m01;
            wheelUp.y = wheelWorldMatrix.m11;
            wheelUp.z = wheelWorldMatrix.m21;

            wheelForward.x = wheelWorldMatrix.m02;
            wheelForward.y = wheelWorldMatrix.m12;
            wheelForward.z = wheelWorldMatrix.m22;

            wheelRight.x = wheelWorldMatrix.m00;
            wheelRight.y = wheelWorldMatrix.m10;
            wheelRight.z = wheelWorldMatrix.m20;

            // Tread/friction position
            treadPosition.x = wheelWorldPosition.x - wheelUp.x * wheel.radius;
            treadPosition.y = wheelWorldPosition.y - wheelUp.y * wheel.radius;
            treadPosition.z = wheelWorldPosition.z - wheelUp.z * wheel.radius;

            localTreadPosition.x = wheelLocalPosition.x - localUp.x * wheel.radius;
            localTreadPosition.y = wheelLocalPosition.y - localUp.y * wheel.radius;
            localTreadPosition.z = wheelLocalPosition.z - localUp.z * wheel.radius;

            // Update visual rotations
            wheel.axleAngle = Mathf.Repeat(wheel.axleAngle + wheel.angularVelocity * Mathf.Rad2Deg * deltaTime, 360.0f);

            WheelMathUtility.UpdateAngleAxisQuaternion(wheel.axleAngle, ref _rightVector, ref localAxleRotation);

            // Curve drives camber only when enabled; otherwise it is set externally (e.g. solid axle)
            if (useCamberCurve)
            {
                camber = camberCurve.Evaluate(spring.compression) * _camberSign;
            }
            // Damage adds a camber drift (bent wheel/suspension)
            float effectiveCamber = camber + (damage * damageCamberDrift * _camberSign);
            WheelMathUtility.UpdateAngleAxisQuaternion(effectiveCamber, ref _forwardVector, ref localCamberRotation);

            // Calculate wobble axis
            _tempVector3 = _upVector;
            WheelMathUtility.ApplyRotationToVector(ref localAxleRotation, ref _tempVector3);
            WheelMathUtility.UpdateAngleAxisQuaternion(damage * damageMaxWobbleAngle, ref _tempVector3,
                                                  ref localWobbleRotation);

            // Combine rotations
            wheel.localAxleRotation = localRotation;
            wheel.localAxleRotation =
                WheelMathUtility.MultiplyQuaternions(ref wheel.localAxleRotation, ref localCamberRotation);
            wheel.localAxleRotation =
                WheelMathUtility.MultiplyQuaternions(ref wheel.localAxleRotation, ref localWobbleRotation);
            wheel.localAxleRotation =
                WheelMathUtility.MultiplyQuaternions(ref wheel.localAxleRotation, ref localAxleRotation);
        }


        internal void ApplyTransforms()
        {
            // meshCollider and visual containers exist only after Initialize(); the manager's
            // write phase can reach an OnEnable-registered wheel before its Start runs.
            if (!initialized || !isActiveAndEnabled)
            {
                return;
            }

            // The containers and the collider are children of this Transform, so they need a pose in
            // the mount frame. wheelLocalPosition and localRotation are vehicle-space and already
            // carry the mount's own rotation, which the parent applies again.
            Vector3 containerPosition = localMatrixWithRotation.MultiplyPoint3x4(wheelLocalPosition);
            containerPosition = _localMatrixInverse.MultiplyPoint3x4(containerPosition);

            // Collider stays at mount height but follows the rim offset sideways
            _tempVector3.x = wheelLocalPosition.x;
            _tempVector3.y = 0f;
            _tempVector3.z = 0f;
            Vector3 colliderPosition = localMatrixWithRotation.MultiplyPoint3x4(_tempVector3);
            colliderPosition = _localMatrixInverse.MultiplyPoint3x4(colliderPosition);

            WheelMathUtility.MultiplyQuaternionsNoAlloc(ref _mountRotationInverse, ref wheel.localAxleRotation,
                                                  ref _cachedRotatingQuaternion);
            wheel.rotatingContainer.SetLocalPositionAndRotation(containerPosition, _cachedRotatingQuaternion);

            // Combine camber with steered local rotation for non-rotating visual (caliper, etc.)
            Quaternion steeredCamber = WheelMathUtility.MultiplyQuaternions(ref localCamberRotation, ref localRotation);
            WheelMathUtility.MultiplyQuaternionsNoAlloc(ref _mountRotationInverse, ref steeredCamber,
                                                  ref _cachedNonRotatingQuaternion);
            wheel.nonRotatingContainer.SetLocalPositionAndRotation(containerPosition, _cachedNonRotatingQuaternion);

            _cachedMeshColliderQuaternion = _cachedNonRotatingQuaternion;
            wheel.meshCollider.transform.SetLocalPositionAndRotation(colliderPosition, _cachedMeshColliderQuaternion);
        }


        private void CalculateHitBodyForce(float deltaTime)
        {
            // Restart the accumulation on the frame's first substep
            if (WheelControllerManager.currentSubstep == 0)
            {
                _hitImpulse         = _zeroVector;
                _hitImpulsePosition = _zeroVector;
                _hitImpulseTime     = 0f;
            }

            if (isGrounded && wheelHit.hitRigidbody != null)
            {
                float scale = deltaTime * otherBodyForceScale;
                _hitImpulse.x -= (frictionForce.x + suspensionForce.x) * scale;
                _hitImpulse.y -= (frictionForce.y + suspensionForce.y) * scale;
                _hitImpulse.z -= (frictionForce.z + suspensionForce.z) * scale;

                _hitImpulsePosition.x += wheelHit.point.x * deltaTime;
                _hitImpulsePosition.y += wheelHit.point.y * deltaTime;
                _hitImpulsePosition.z += wheelHit.point.z * deltaTime;

                _hitImpulseTime += deltaTime;
            }

            // The group applies this once per FixedUpdate as a force, so publish the frame mean:
            // the impulse the contacted body receives then matches what the ego body took out of the
            // contact substep by substep, instead of the last substep's value held for a whole frame.
            float fixedDt = WheelControllerManager.FixedDeltaTime;
            if (_hitImpulseTime > 0f && fixedDt > Vehicle.SMALL_NUMBER)
            {
                float invFixedDt = 1f / fixedDt;
                hitRigidbodyForce.x = _hitImpulse.x * invFixedDt;
                hitRigidbodyForce.y = _hitImpulse.y * invFixedDt;
                hitRigidbodyForce.z = _hitImpulse.z * invFixedDt;

                float invTime = 1f / _hitImpulseTime;
                hitRigidbodyForcePosition.x = _hitImpulsePosition.x * invTime;
                hitRigidbodyForcePosition.y = _hitImpulsePosition.y * invTime;
                hitRigidbodyForcePosition.z = _hitImpulsePosition.z * invTime;
            }
            else
            {
                hitRigidbodyForce = _zeroVector;
            }
        }


        // Wheel side from its mount position: +1 right, -1 left, 0 on the centreline. The threshold
        // guards float noise.
        private float SideSign()
        {
            return SideSign(localPosition.x);
        }


        public static float SideSign(float vehicleLocalX)
        {
            const float centerThreshold = 0.01f;
            if (vehicleLocalX > centerThreshold) return 1f;
            if (vehicleLocalX < -centerThreshold) return -1f;
            return 0f;
        }


        private void SetupWheelCollider()
        {
            // Check for any existing colliders and remove them as they might be out of date
            GameObject colliderGameObject = transform.Find("Collider")?.gameObject;
            if (colliderGameObject != null)
            {
                Destroy(colliderGameObject);
            }

            // The generated cylinder mesh is not owned by the collider GameObject and has to go with it
            if (_generatedColliderMesh != null)
            {
                Destroy(_generatedColliderMesh);
                _generatedColliderMesh = null;
            }

            // Add wheel mesh collider
            GameObject newColliderGameObject = new("Collider");
            Transform colliderTransform = newColliderGameObject.transform;
            colliderTransform.SetParent(transform);
            colliderTransform.localPosition = Vector3.zero;
            colliderTransform.localRotation = Quaternion.identity;

            wheel.meshCollider = newColliderGameObject.AddComponent<MeshCollider>();
            if (wheel.meshCollider == null)
            {
                Debug.LogError("Failed to add a MeshCollider to the Collider object!");
                return;
            }

            wheel.meshCollider.convex                   = true;
            wheel.meshCollider.gameObject.layer         = meshColliderLayer; // Ignore self
            wheel.meshCollider.material.bounceCombine   = PhysicsMaterialCombine.Minimum;
            wheel.meshCollider.material.frictionCombine = PhysicsMaterialCombine.Minimum;
            wheel.meshCollider.material.bounciness      = 0;
            wheel.meshCollider.material.staticFriction  = 0;
            wheel.meshCollider.material.dynamicFriction = 0;
            wheel.meshCollider.hasModifiableContacts    = true;

            if (wheel.meshCollider.sharedMesh != null)
            {
                Destroy(wheel.meshCollider.sharedMesh);
            }
            _generatedColliderMesh = WheelControllerUtility.CreateCylinderMesh(
                12,
                wheel.width * 1.05f,
                wheel.radius * 0.95f
            );
            wheel.meshCollider.sharedMesh = _generatedColliderMesh;

            // OnContactModifyEvent filters pairs by this collider
#if UNITY_6000_4_OR_NEWER
            _meshColliderId = wheel.meshCollider.GetEntityId();
#else
            _meshColliderId = wheel.meshCollider.GetInstanceID();
#endif
        }


        private void CalculateLoadRatingFromMass()
        {
            if (targetRigidbody == null) return;

            int wheelCount = _cachedWheelCount;
            if (wheelCount < 1)
            {
                wheelCount = ResolveWheelCount();
            }

            float gravity = -Physics.gravity.y;
            float weightPerWheel = (targetRigidbody.mass + JointedSprungMass()) * gravity / wheelCount;
            loadRating = weightPerWheel * 2f;

            // The mass estimate assumes an even split and no external download, so it misses hitch
            // and kingpin load. An oversized spring states the same corner load: maxForce/3 is the
            // rating the Reset defaults pair with that rate. Take the larger of the two: load is
            // hard-clamped to loadRating in TickSuspension, so under-rating is the harmful side.
            if (spring != null)
            {
                float springDerivedRating = spring.maxForce / 3f;
                if (springDerivedRating > loadRating) loadRating = springDerivedRating;
            }
        }


        // Mass of sprung bodies jointed to the vehicle that carry no wheels of their own - a truck
        // cab on a ConfigurableJoint rides on this vehicle's suspension but is invisible to
        // targetRigidbody.mass.
        private float JointedSprungMass()
        {
            if (targetRigidbody == null) return 0f;

            float total = 0f;
            Joint[] joints = targetRigidbody.transform.GetComponentsInChildren<Joint>(true);
            for (int i = 0; i < joints.Length; i++)
            {
                Joint joint = joints[i];
                if (joint == null || joint.connectedBody != targetRigidbody) continue;

                Rigidbody jointedBody = joint.GetComponent<Rigidbody>();
                if (jointedBody == null || jointedBody == targetRigidbody) continue;

                // A jointed body with its own wheels carries itself
                if (jointedBody.GetComponentInChildren<WheelController>(true) != null) continue;

                total += jointedBody.mass;
            }

            return total;
        }


        private void CalculateLoadSmoothingFactorFromCoM()
        {
            if (targetRigidbody == null) return;

            WheelController[] wheels = targetRigidbody.GetComponentsInChildren<WheelController>();
            if (wheels.Length == 0) return;

            // Mean ground line: the mount is the spring top, so drop a rest length and a tyre radius
            // to get there. The table below is written in ground-referenced heights.
            float avgGroundY = 0f;
            foreach (var wc in wheels)
            {
                float restLength = wc.spring != null && wc.spring.maxLength > 0f ? wc.spring.maxLength * 0.7f : 0f;
                float radius     = wc.wheel != null ? wc.wheel.radius : 0f;
                avgGroundY += wc.transform.localPosition.y - restLength - radius;
            }
            avgGroundY /= wheels.Length;

            // CoM height above the ground line
            float comHeight = targetRigidbody.centerOfMass.y - avgGroundY;

            // Lerp CoM height to smoothing factor:
            //   <=0.0m -> 0.7 (sports cars)   0.5m -> 0.6 (sedans)
            //   1.0m   -> 0.5 (SUVs)          1.5m+ -> 0.4 (trucks, vans)
            const float minHeight = 0.0f;
            const float maxHeight = 1.5f;
            const float maxFactor = 0.7f; // Low CoM = high factor (responsive)
            const float minFactor = 0.4f; // High CoM = low factor (stable)

            float t = Mathf.Clamp01((comHeight - minHeight) / (maxHeight - minHeight));
            loadSmoothingFactor = Mathf.Lerp(maxFactor, minFactor, t);
        }


        private void OnValidate()
        {
            // Check scale
            Debug.Assert(transform.localScale == Vector3.one,
                         $"{name}: WheelController scale is not 1. WheelController scale should be [1,1,1].");

            // Check the visual
            if (wheel.rotatingContainer == gameObject.transform)
            {
                Debug.LogError(
                    $"{name}: Visual and WheelController are the same GameObject. This will result in unknown behaviour." +
                    "The controller and the visual should be separate GameObjects.");
            }

            // Check for existing colliders
            if (!Application.isPlaying && wheel.rotatingContainer != null &&
                wheel.rotatingContainer.GetComponentsInChildren<Collider>().Length > 0)
            {
                Debug.LogWarning(
                    $"{name}: Visual object already contains a Collider. Visual should have no colliders attached to it or its children" +
                    " as they can prevent the wheel from functioning properly.");
            }

            if (targetRigidbody == null)
            {
                targetRigidbody = GetComponentInParent<Rigidbody>();
            }

            // mass and inertia are derived from radius/width at init. Keep the serialized values
            // matching what the runtime uses so the inspector and the prefab are not stale data.
            if (!Application.isPlaying && wheel != null && wheel.radius > 0f && wheel.width > 0f)
            {
                if (wheel.autoCalculateMass)
                {
                    wheel.mass = wheel.CalculateMass();
                }
                wheel.inertia = wheel.CalculateInertia();
            }

            if (targetRigidbody != null)
            {
                string prefix = $"{targetRigidbody.name} > {name}:";

                if (autoCalculateLoadRating)
                {
                    CalculateLoadRatingFromMass();
                }

                if (autoCalculateLoadSmoothingFactor)
                {
                    CalculateLoadSmoothingFactorFromCoM();
                }

                // Load rating validation
                float minLoadRating = targetRigidbody.mass * -Physics.gravity.y * 0.05f;
                float maxLoadRating = targetRigidbody.mass * -Physics.gravity.y * 4f;
                float absoluteMinLoadRating = 0.1f; // Prevent division by zero in friction calculations

                if (loadRating < absoluteMinLoadRating)
                {
                    Debug.LogError(
                        $"{prefix} Load rating is too low and will cause physics errors. Setting to minimum safe value. Current: {loadRating}, minimum: {absoluteMinLoadRating}");
                    loadRating = absoluteMinLoadRating;
                }
                else if (loadRating < minLoadRating)
                {
                    Debug.LogWarning(
                        $"{prefix} Load rating of the tyre might be too low. This can cause the vehicle to slide around. Current: {loadRating}, min. recommended: {minLoadRating}.");
                }
                else if (loadRating > maxLoadRating)
                {
                    Debug.LogWarning(
                        $"{prefix} Load rating of the tyre might be too high. This can cause the vehicle friction to not work properly. Current: {loadRating}, max. recommended: {maxLoadRating}.");
                }

                // Has suspension. maxLength, not length - length is runtime state and always 0 in edit mode.
                if (spring.maxLength > 0)
                {
                    float minForce = targetRigidbody.mass * -Physics.gravity.y * 0.25f;
                    if (spring.maxForce < minForce)
                    {
                        Debug.LogWarning(
                            $"{prefix} spring.maxForce is most likely too low for the given Rigidbody mass. Current: {spring.maxForce}, min. recommended: {minForce}, recommended: {minForce * 3f}" +
                            "With the current values the suspension might not be strong enough to support the weight of the vehicle and might bottom out.");
                    }

                    // The spring is integrated explicitly, so the corner is stable while omega*dt
                    // stays well under 2. k_eff is the full-compression tangent and dt the worst case
                    // of one substep per fixed step.
                    float cornerMass = targetRigidbody.mass / Mathf.Max(1, ResolveWheelCount());
                    float springRate = spring.maxForce * spring.progressiveness / spring.maxLength;
                    float omegaDt    = Mathf.Sqrt(springRate / Mathf.Max(cornerMass, 1f)) * Time.fixedDeltaTime;
                    if (omegaDt > 0.5f)
                    {
                        Debug.LogWarning(
                            $"{prefix} spring rate is high for the physics timestep and the corner may oscillate. omega*dt: {omegaDt:F2}, max. recommended: 0.5. " +
                            "Lower spring.maxForce, increase spring.maxLength, or raise the physics rate.");
                    }
                }
            }
            else
            {
                Debug.LogWarning($"Target Rigidbody on {name} is null!");
            }
        }


        /// <summary>
        /// Runs the configuration checks Unity runs through OnValidate. Public so a script can
        /// re-validate a wheel it just reconfigured.
        /// </summary>
        public void Validate()
        {
            OnValidate();
        }


        private void DisableMotionVectors()
        {
            // Disable motion vectors as these can cause issues with PP when the wheel is rotating
            if (disableMotionVectors && wheel.rotatingContainer != null)
            {
                MeshRenderer[] meshRenderers = wheel.rotatingContainer.GetComponentsInChildren<MeshRenderer>();
                foreach (MeshRenderer mr in meshRenderers)
                {
                    mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                }
            }
        }


        private void Reset()
        {
            // Editor-time setup: a wheel needs a friction component
            if (GetComponent<FrictionBase>() == null)
            {
                #if UNITY_EDITOR
                Undo.AddComponent<StandardFriction>(gameObject);
                #else
                gameObject.AddComponent<StandardFriction>();
                #endif
                Debug.Log($"{name}: Added StandardFriction component automatically.");
            }

            // Editor-time setup: a wheel needs a ground detection component
            if (GetComponent<GroundDetectionBase>() == null)
            {
                #if UNITY_EDITOR
                Undo.AddComponent<StandardGroundDetection>(gameObject);
                #else
                gameObject.AddComponent<StandardGroundDetection>();
                #endif
                Debug.Log($"{name}: Added StandardGroundDetection component automatically.");
            }

            SetRuntimeDefaultsIfNeeded();

            #if UNITY_EDITOR
            Transform _oldRotating    = wheel.rotatingContainer;
            Transform _oldNonRotating = wheel.nonRotatingContainer;
            #endif
            FindOrSpawnVisualContainers();
            #if UNITY_EDITOR
            // Containers spawned here have to join the undo group or Ctrl+Z leaves them behind.
            if (_oldRotating == null && wheel.rotatingContainer != null)
            {
                Undo.RegisterCreatedObjectUndo(wheel.rotatingContainer.gameObject, "Add WheelController");
            }

            if (_oldNonRotating == null && wheel.nonRotatingContainer != null)
            {
                Undo.RegisterCreatedObjectUndo(wheel.nonRotatingContainer.gameObject, "Add WheelController");
            }
            #endif

            if (targetRigidbody == null)
            {
                Debug.LogError(
                    $"{name}: No Rigidbody found in parents. Spring, damper and load rating defaults were not set.");
                return;
            }

            // Assume 4 as the component count might be wrong at this
            // point and wheels added at a later time.
            int wheelCount = 4;

            float gravity        = -Physics.gravity.y;
            float weightPerWheel = targetRigidbody.mass * gravity / wheelCount;

            spring.maxForce    = weightPerWheel * 6f;
            damper.bumpRate    = weightPerWheel * 0.15f;
            damper.reboundRate = weightPerWheel * 0.15f;
            loadRating         = weightPerWheel * 2f;
        }


        /// <summary>
        /// Locates or creates the required child containers for wheel visuals.
        /// Creates two containers:
        /// - "Rotating": For the wheel mesh and any parts that spin with the wheel
        /// - "NonRotating": For brake calipers, suspension arms, or other static parts
        /// Automatically called during initialization but can be called manually if needed.
        /// </summary>
        public void FindOrSpawnVisualContainers()
        {
            Vector3 _wheelLocalPosition = new(0f, -spring.maxLength * 0.5f, 0f);

            wheel.rotatingContainer = transform.Find("Rotating");
            if (wheel.rotatingContainer == null)
            {
                GameObject visualGameObject = new("Rotating")
                {
                    transform =
                    {
                        parent        = transform,
                        localPosition = _wheelLocalPosition,
                        localRotation = Quaternion.identity,
                    },
                };
                wheel.rotatingContainer = visualGameObject.transform;
            }

            wheel.nonRotatingContainer = transform.Find("NonRotating");
            if (wheel.nonRotatingContainer == null)
            {
                GameObject nonRotatingGameObject = new("NonRotating")
                {
                    transform =
                    {
                        parent        = transform,
                        localPosition = _wheelLocalPosition,
                        localRotation = Quaternion.identity,
                    },
                };
                wheel.nonRotatingContainer = nonRotatingGameObject.transform;
            }
        }


        /// <summary>
        /// Sets default values for wheel configuration if not already set.
        /// Automatically called when component is added or reset.
        /// Configures spring, damper, and friction values based on vehicle mass.
        /// </summary>
        /// <param name="reset">Force reset all values even if already configured</param>
        public void SetRuntimeDefaultsIfNeeded(bool reset = false)
        {
            if (targetRigidbody == null)
            {
                targetRigidbody = gameObject.GetComponentInParent<Rigidbody>();
            }

            Debug.Assert(targetRigidbody != null, "Parent does not contain a Rigidbody.");

            if (wheel == null || reset)
            {
                wheel = new Wheel();
            }

            if (spring == null || reset)
            {
                spring = new Spring();
            }

            if (damper == null || reset)
            {
                damper = new Damper();
            }

            if (!activeFrictionPreset || reset)
            {
                activeFrictionPreset =
                    Resources.Load<FrictionPreset>("Wheel Controller 3D/Defaults/DefaultFrictionPreset");
            }
        }


        /// <summary>
        /// Automatically positions the WheelController transform above the wheel visual.
        /// Calculates the suspension origin from:
        /// - Current spring settings and expected compression under load
        /// - Vehicle mass and estimated static load distribution
        /// - Visual mesh position
        /// Used to position suspension points during initial setup.
        /// The wheel visual should be at its desired rest position before calling.
        /// </summary>
        public void PositionToVisual()
        {
            if (wheel.rotatingContainer == null)
            {
                Debug.LogError("Wheel visual not assigned.");
                return;
            }

            if (wheel.rotatingContainer.childCount == 0)
            {
                Debug.LogWarning(
                    "Rotating container does not have any children assigned. Cannot position the WheelController as there is nothing to position to.");
                return;
            }

            Rigidbody rb = GetComponentInParent<Rigidbody>();
            if (rb == null)
            {
                Debug.LogError("Rigidbody not found in parent.");
                return;
            }

            int wheelCount = GetComponentInParent<Rigidbody>().GetComponentsInChildren<WheelController>().Length;
            if (wheelCount == 0)
            {
                return;
            }

            // Approximate the static load on the wheel.
            float approxStaticLoad = rb.mass * -Physics.gravity.y / wheelCount;

            // Approximate the spring travel, not taking spring curve into account.
            float approxSpringTravel = spring.maxForce > 0 ?
                                           WheelMathUtility.Clamp01(approxStaticLoad / spring.maxForce) * spring.maxLength : 0.0f;

            // Position the WheelController transform above the wheel, inboard by the rim offset
            Vector3 initPosition = transform.position;
            float   side         = SideSign(rb.transform.InverseTransformPoint(initPosition).x);
            transform.position = wheel.rotatingContainer.GetChild(0).position +
                                 rb.transform.up * (spring.maxLength - approxSpringTravel) -
                                 rb.transform.right * (side * wheel.rimOffset);

            // Offset the positions of the child transforms so that they stay in place
            Vector3 offset = transform.position - initPosition;
            foreach (Transform child in wheel.rotatingContainer)
            {
                child.position -= offset;
            }

            foreach (Transform child in wheel.nonRotatingContainer)
            {
                child.position -= offset;
            }
        }


        private void OnContactModifyEvent(PhysicsScene scene, NativeArray<ModifiableContactPair> pairs)
        {
            // Guard against calls before initialization or when disabled
            if (!initialized || !useContactModification || !isActiveAndEnabled)
            {
                return;
            }

            if (!_localMatrixInitialized)
            {
                Debug.LogWarning("Suspension Local Matrix is not initialized.");
                return;
            }

            foreach (ModifiableContactPair pair in pairs)
            {
                // Only this wheel's own collider. A body-level check would also match the other
                // wheels' pairs and their handlers would stack the separation scaling.
#if UNITY_6000_4_OR_NEWER
                if (pair.colliderEntityId != _meshColliderId
                    && pair.otherColliderEntityId != _meshColliderId)
#else
                if (pair.colliderInstanceID != _meshColliderId
                    && pair.otherColliderInstanceID != _meshColliderId)
#endif
                {
                    continue;
                }

                for (int contactIdx = 0; contactIdx < pair.contactCount; contactIdx++)
                {
                    Vector3 localContactPoint = worldToLocalMatrix.MultiplyPoint3x4(pair.GetPoint(contactIdx));
                    if (localContactPoint.y >= 0)
                    {
                        continue;
                    }

                    Vector3 contactNormal      = pair.GetNormal(contactIdx);
                    Vector3 localContactNormal = worldToLocalMatrix.MultiplyVector(contactNormal);
                    float   dot                = WheelMathUtility.Abs(Vector3.Dot(localContactNormal, localForward));
                    if (dot <= 0.3f)
                    {
                        continue;
                    }

                    float separation = pair.GetSeparation(contactIdx);
                    if (separation >= 0)
                    {
                        continue;
                    }

                    // 1 at the suspension origin, 0 one radius below it (y direction), so the impact
                    // force falls off towards the bottom of the collider. Smoothstep keeps the
                    // derivative continuous at the boundaries, which stops the ramp oscillating.
                    float t = WheelMathUtility.Clamp01(-localContactPoint.y / wheel.radius);
                    float gradient = 1f - t * t * (3f - 2f * t);
                    pair.SetSeparation(contactIdx, separation * gradient);
                }
            }
        }
    }
}
