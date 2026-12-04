// // ╔════════════════════════════════════════════════════════════════╗
// // ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// // ║    Licensed under Unity Asset Store Terms of Service:          ║
// // ║        https://unity.com/legal/as-terms                        ║
// // ║    Use permitted only in compliance with the License.          ║
// // ║    Distributed "AS IS", without warranty of any kind.          ║
// // ╚════════════════════════════════════════════════════════════════╝

using NWH.Common.Vehicles;
using UnityEngine;

namespace NWH.WheelController3D
{
    /// <summary>
    /// How drive (throttle) input releases static friction.
    /// </summary>
    public enum StaticDriveBreakMode
    {
        /// <summary>Any net drive torque breaks the static hold (original behaviour).</summary>
        InputGated,
        /// <summary>Drive does not break the hold while the rig is stationary and a brake/handbrake is applied.</summary>
        DemandGated
    }

    /// <summary>
    /// Default friction implementation using Pacejka-based curves for tire force calculations.
    /// Uses a semi-implicit Newton-Raphson solver for stable equilibrium convergence, typically in 2-3
    /// iterations and capped at maxSolverIterations.
    /// Includes static friction anchoring with critical damping for low-speed stability.
    /// </summary>
    [DisallowMultipleComponent]
    public class StandardFriction : FrictionBase
    {
        /// <summary>
        /// Per-axis friction force multiplier (X = longitudinal, Y = lateral). Scales the Y of the friction curve.
        /// </summary>
        [Tooltip("Multiplies the calculated friction force (Y-axis of curve). X=Longitudinal, Y=Lateral.")]
        public Vector2 grip = new Vector2(1.0f, 1.0f);

        /// <summary>
        /// Per-axis slip stiffness (X = longitudinal, Y = lateral). Scales the slip input; higher = sharper, more responsive tire.
        /// </summary>
        [Tooltip("Multiplies the input slip (X-axis of curve). Higher values make tires more responsive/stiff.")]
        public Vector2 stiffness = new Vector2(1.0f, 0.8f);

        /// <summary>
        /// How grip scales with load, per axis. 1 = linear; below 1 gives diminishing returns with load (realistic).
        /// </summary>
        [Tooltip("How much friction increases with load. 1.0 = Linear. <1.0 = Diminishing returns (realistic).")]
        public Vector2 loadSensitivity = new Vector2(0.85f, 0.8f);

        /// <summary>
        /// How much the slip at peak grip grows with load. Loaded tires peak later and softer; 0 = load-independent.
        /// </summary>
        [Range(0f, 1f)]
        [Tooltip("How much the slip needed for peak grip grows with load. Loaded tires peak later and respond softer, light tires sharper. 0 = off.")]
        public float loadPeakSlipShift = 0.2f;

        /// <summary>
        /// Camber angle (deg) at which grip peaks. Typically 0 to -2.
        /// </summary>
        [Tooltip("Camber angle (deg) at which grip is highest. Usually 0 to -2.")]
        public float optimalCamber = 0f;

        /// <summary>
        /// Grip lost per squared degree of camber away from optimal. 0 = off; keep 0 for motorcycles.
        /// </summary>
        [Range(0f, 0.05f)]
        [Tooltip("Grip lost per squared degree of camber away from optimal. 0 = off. Keep 0 for motorcycles.")]
        public float camberGripFalloff = 0f;

        /// <summary>
        /// Friction-ellipse shape for combined slip. 1 = circle; above 1 degrades lateral grip faster under combined load.
        /// Only the mixed term is weighted, so a pure-longitudinal or pure-lateral peak is unchanged by this.
        /// </summary>
        [Range(0.5f, 2.0f)]
        [Tooltip("Friction ellipse shape. 1.0 = circle (default). >1.0 = lateral forces degrade faster under combined loading (realistic). <1.0 = more forgiving.")]
        public float frictionEllipticity = 1.0f;

        /// <summary>
        /// On ellipse overflow at very low speed / brake-lock, how much lateral force is preserved before longitudinal.
        /// 0 = symmetric clamp; 1 = lateral keeps full capacity, longitudinal takes the remainder. Keeps a
        /// handbrake-locked wheel holding sideways on a cross-slope instead of trading lateral grip for brake reaction.
        /// </summary>
        [Range(0f, 1f)]
        [Tooltip("On ellipse overflow at low speed / brake-lock, how much lateral grip is preserved before longitudinal. 0 = symmetric (default model). 1 = full lateral priority. Helps a locked wheel hold across a slope.")]
        public float ellipseLateralPriority = 0.5f;

        /// <summary>
        /// Master toggle for static friction. When off the holding force is bypassed and only dynamic friction is used (debug).
        /// </summary>
        [Tooltip("When disabled, static friction is bypassed and only dynamic friction is used. For debugging.")]
        public bool staticFrictionEnabled = true;

        /// <summary>
        /// Master scale for the low-speed static holding force. 0 = off, 1 = full static friction.
        /// </summary>
        [Range(0f, 1f)]
        [Tooltip("Master switch for the static holding force. 1.0 = Full Static Friction.")]
        public float staticFrictionStrength = 1f;

        /// <summary>
        /// Static-anchor damping ratio. 1 = critical (no overshoot); lower if springy, higher if sluggish.
        /// </summary>
        [Range(0f, 2f)]
        [Tooltip("Damping ratio. 1.0 = Critical Damping (No Overshoot). Lower <1.0 if slightly springy, Raise >1.0 if sluggish.")]
        public float staticFrictionDamping = 1.0f;

        /// <summary>
        /// Surface speed (m/s) below which the tire tries to enter static (holding) mode.
        /// </summary>
        [Range(0.05f, 1.0f)]
        [Tooltip("Velocity (m/s) under which the tire attempts to enter 'Static' mode.")]
        public float staticFrictionSpeedThreshold = 0.4f;

        /// <summary>
        /// Hysteresis: multiplies the speed threshold for exiting static mode so entry and exit do not chatter.
        /// </summary>
        [Range(1.0f, 3.0f)]
        [Tooltip("Multiplier for the speed threshold to EXIT static mode (Hysteresis).")]
        public float staticFrictionHysteresis = 1.5f;

        /// <summary>
        /// Demand, as a multiple of available grip, needed to break static friction. Models static-over-kinetic stiction.
        /// </summary>
        [Range(1.0f, 3.0f)]
        [Tooltip("The multiplier of max grip required to break static friction.")]
        public float staticBreakThreshold = 1.15f;

        /// <summary>
        /// Demand (as a multiple of grip) needed to break static on an unpowered, unbraked wheel pushed by its
        /// neighbours (e.g. trailer wheels). Lower than the powered break threshold; raise toward it for stronger
        /// trailer/cross-slope hold.
        /// </summary>
        [Range(0.5f, 3.0f)]
        [Tooltip("Demand multiplier to break static on an unpowered, unbraked wheel pushed by other wheels (e.g. a trailer). Raise toward Break Threshold for stronger trailer hold on slopes.")]
        public float unpoweredBreakThreshold = 0.8f;

        /// <summary>
        /// How drive input releases static friction. InputGated: any net drive breaks the hold.
        /// DemandGated: while the rig is at rest AND a brake/handbrake is applied, drive does NOT break static, so the
        /// vehicle (and unbraked driven wheels) hold still under handbrake+throttle on a slope. Releasing the brake or
        /// moving falls back to the input-gated break so the vehicle launches normally.
        /// </summary>
        [Tooltip("How throttle releases static friction. DemandGated keeps the hold while stationary AND braked (handbrake+throttle holds on a slope). InputGated = original behaviour (any drive breaks the hold).")]
        public StaticDriveBreakMode staticDriveBreakMode = StaticDriveBreakMode.DemandGated;

        /// <summary>
        /// Re-entry delay after static friction breaks, counted in 5 ms reference substeps. Held in
        /// seconds at runtime, so the wall-clock delay does not move with the substep rate.
        /// </summary>
        [Tooltip("Re-entry delay after static friction breaks, in 5 ms reference substeps. " +
                 "2 = 10 ms of wall clock at any substep rate.")]
        public int staticFrictionCooldownFrames = 2;

        [Range(0f, 0.2f)]
        [Tooltip("Per-substep rate at which the static anchor relaxes toward the current tread position when the vehicle has settled on near-flat ground. Eliminates residual spring forces from initial settle-in where 4 wheel anchors were captured at slightly different poses. 0 disables. Active only when near-stationary AND slope-demand is small, so slope-holding is not compromised.")]
        public float staticFrictionAnchorRelaxRate = 0.02f;

        /// <summary>
        /// Longitudinal static spring stiffness (braking hold). Effective stiffness = vehicle mass * this.
        /// </summary>
        [Tooltip("Longitudinal Stiffness (Brakes). Stiffness = Mass * this.")]
        public float staticLongitudinalStiffness = 160.0f;

        /// <summary>
        /// Lateral (sidewall) static spring stiffness, as a multiple of the longitudinal stiffness.
        /// </summary>
        [Tooltip("Lateral Stiffness (Sidewall). Multiplier of Longitudinal.")]
        [Range(0.1f, 1.0f)]
        public float staticLateralStiffness = 1.0f;

        /// <summary>
        /// Tire-surface speed (m/s) below which the wheel is treated as rotationally stopped.
        /// </summary>
        [Tooltip("Linear velocity (m/s) at the tire surface below which the wheel is considered rotationally stopped.")]
        public float lowSpeedSurfaceThreshold = 1.5f;

        /// <summary>
        /// Speed (m/s) at which slip scaling reaches full; below it slip is scaled down to cut low-speed sensitivity.
        /// </summary>
        [Tooltip("Speed (m/s) at which slip scaling reaches full (no reduction). Below this, slip is scaled down to reduce sensitivity.")]
        [Range(0.5f, 2.0f)]
        public float lowSpeedSlipRampEnd = 1.0f;

        /// <summary>
        /// Minimum slip scale at the static/dynamic transition. Lower trims force there to damp oscillation.
        /// </summary>
        [Tooltip("Minimum slip scale at static/dynamic transition. Lower values reduce force at transition to prevent oscillation.")]
        [Range(0.0f, 1.0f)]
        public float lowSpeedSlipMinScale = 0.95f;

        /// <summary>
        /// Minimum lateral slip scale at the static/dynamic transition. 1 = no low-speed lateral trim (recovers grip
        /// at the handoff); lower trims lateral force there. Lateral is not in the Newton solver, so trimming is optional.
        /// </summary>
        [Range(0.0f, 1.0f)]
        [Tooltip("Minimum lateral slip scale at the static/dynamic transition. 1.0 = no trim (recovers grip at handoff). Lower trims lateral force at the transition.")]
        public float lateralLowSpeedMinScale = 1.0f;

        /// <summary>
        /// Closes the static-to-dynamic lateral grip cliff: at low slide speed the lateral force blends toward the
        /// slope-hold force (up to this fraction of available grip) immediately instead of waiting for slip to build
        /// over the slide. 0 = off. Fades out above the static-entry speed.
        /// </summary>
        [Range(0f, 1f)]
        [Tooltip("At low slide speed, build lateral force toward the slope-hold force up to this fraction of grip immediately, instead of waiting for slip to develop. Closes the static->dynamic grip cliff. 0 = off.")]
        public float lowSpeedLateralGripFloor = 0.9f;

        /// <summary>
        /// At low slide speed, hold the lateral operating point at the Pacejka peak (clamp lateral slip to peak slip)
        /// instead of letting the slip-denominator floor push it onto the falling side. Fades out above the entry speed.
        /// </summary>
        [Tooltip("At low slide speed, keep lateral slip at the curve peak (max grip) instead of the falling side. Fades out above the static-entry speed.")]
        public bool lowSpeedLateralSlipAtPeak = true;

        /// <summary>
        /// Regularization floor for the slip denominator (sqrt(v^2 + eps^2)); sets low-speed friction sensitivity.
        /// </summary>
        [Tooltip("Regularization epsilon for slip denominator. Controls low-speed friction sensitivity via sqrt(v^2 + eps^2).")]
        [Range(0.1f, 2.0f)]
        public float slipDenominatorFloor = 0.3f;

        /// <summary>
        /// Wheel angular-velocity threshold (rad/s) below which brake force direction is blended to avoid sign flips.
        /// </summary>
        [Tooltip("Angular velocity threshold for brake direction blending (rad/s).")]
        public float brakeBlendThreshold = 0.5f;

        /// <summary>
        /// Minimum brake torque (Nm) before wheel-lock handling is evaluated.
        /// </summary>
        [Tooltip("Minimum brake torque to trigger wheel lock checks (Nm).")]
        public float brakeLockThreshold = 50f;

        /// <summary>
        /// ABS pump cycle (s): the brake modifier is sampled then held this long. 0 = resample every substep.
        /// </summary>
        [Range(0f, 0.2f)]
        [Tooltip("ABS pump cycle interval (s). Brake modifier is sampled then held for this long, like a real pump (0.05 = 20 Hz). 0 = resample every substep.")]
        public float absPulseInterval = 0.05f;

        /// <summary>
        /// Newton-Raphson convergence tolerance for the friction solver.
        /// </summary>
        [Tooltip("Newton-Raphson convergence threshold for friction solver.")]
        public float solverConvergenceThreshold = 0.01f;

        /// <summary>
        /// Pneumatic trail as a fraction of wheel radius; sets the self-aligning torque arm.
        /// </summary>
        [Tooltip("Pneumatic trail coefficient as fraction of wheel radius.")]
        [Range(0.02f, 0.15f)]
        public float pneumaticTrailCoefficient = 0.08f;

        /// <summary>
        /// Mechanical (caster) trail as a fraction of wheel radius. Persists at high slip, keeping steering weight in slides.
        /// </summary>
        [Tooltip("Mechanical (caster) trail as fraction of wheel radius. Does not collapse at high slip, keeping steering weight in slides.")]
        [Range(0f, 0.15f)]
        public float mechanicalTrailCoefficient = 0.08f;

        /// <summary>
        /// Upper bound on Newton-Raphson iterations per solve.
        /// </summary>
        [Tooltip("Maximum Newton-Raphson iterations per frame.")]
        [Range(1, 30)]
        public int maxSolverIterations = 20;

        /// <summary>
        /// Longitudinal relaxation length (m): distance the tire must roll to build full longitudinal force. Smooths grip onset.
        /// </summary>
        [Tooltip("Longitudinal relaxation length (m). Distance tire must travel to fully develop longitudinal force. Smooths grip transitions.")]
        [Range(0.01f, 0.3f)]
        public float relaxationLengthX = 0.1f;

        /// <summary>
        /// Lateral relaxation length (m): distance the tire must roll to build full lateral force. Typically ~2x longitudinal.
        /// </summary>
        [Tooltip("Lateral relaxation length (m). Distance tire must travel to fully develop lateral force. Typically 2x longitudinal.")]
        [Range(0.01f, 0.6f)]
        public float relaxationLengthY = 0.2f;

        // Solver constants
        private const float ZERO_SLIP_GUARD = 1e-6f;
        private const float MOTOR_TORQUE_DEADZONE = 0.001f;
        private const float JACOBIAN_FLOOR = 0.5f;
        private const float BRAKE_DEADZONE = 1e-4f;
        // Brakes are passive: never let the low-omega vx-blend point brake torque along omega_0. false reverts.
        private const bool PREVENT_BRAKE_WHEEL_AMPLIFICATION = true;
        // Fresh static entry decides on holding terms (spring+slope+camber); the velocity-proportional
        // damper vanishes once omega locks, so counting it bars entry in the creep band. false reverts.
        private const bool STATIC_ENTRY_IGNORES_DAMPER = true;
        private const float MIN_PLAUSIBLE_SPEED = 50f;
        // Floor for wheel inertia (kg m^2). Keeps angular integration finite when wheel.mass is 0;
        // far below any real wheel, including scale models, so it never inflates a configured wheel.
        private const float MIN_INERTIA = 1e-6f;
        private const float SURFACE_DRAG_FULL_SPEED = 5f;
        private const float LATERAL_PLOW_FULL_SPEED = 4f;
        // Floor on effective slip stiffness. Divides the TCS target slip and the pre-impulse omega
        // cap, and a negative value points the tire force along the slip.
        private const float MIN_SLIP_STIFFNESS = 1e-3f;

        // Cache for peak friction force capacity
        private Vector2 peakForce;

        // Divides several low-speed blends. staticFrictionSpeedThreshold is range-limited in the
        // inspector but not against a value assigned from script or serialized by an older version.
        private float SafeStaticSpeedThreshold =>
            staticFrictionSpeedThreshold > 1e-3f ? staticFrictionSpeedThreshold : 1e-3f;

        // STATE VARIABLES
        // Runtime-only. Serializing these would carry a stale world anchor and force history into a
        // clone or a domain reload, and the first substep reads a metre-scale drift against an
        // anchor belonging to another pose.
        /// <summary>World-space static friction anchor used when the contact surface has no transform to track.</summary>
        [System.NonSerialized]
        public Vector3 _staticFrictionPoint;
        private Transform _staticFrictionSurface;
        private Vector3 _staticFrictionLocalPoint;

        // Static friction anchor cache, avoids a TransformPoint per substep. Double stamp: float
        // fixedTime ulp exceeds fixedDt after ~1.5 days of uptime and the frame comparison would
        // stop distinguishing frames on long-running servers.
        private Vector3 _cachedWorldAnchor;
        private double _anchorCacheTime = -1.0;

        /// <summary>
        /// Contact-patch slip integrated over time while grounded (X = longitudinal, Y = lateral).
        /// Accumulates every substep and is never cleared here - a consumer reads it and zeroes it.
        /// </summary>
        [System.NonSerialized]
        public Vector2 slipTimeIntegral;

        // Relaxation length filter state
        /// <summary>Previous-substep longitudinal force, filtered by relaxation length (N).</summary>
        [System.NonSerialized]
        public float _prevForceX;
        /// <summary>Previous-substep lateral force, filtered by relaxation length (N).</summary>
        [System.NonSerialized]
        public float _prevForceY;

        // Lateral slip-space relaxation state: lagged stiffness-scaled slip angle. The lateral
        // deflection builds over rolled distance BEFORE the curve, so transients shape through
        // the Pacejka nonlinearity instead of being smoothed after it.
        private float _laggedSlipY;

        // Previous-substep raw Pacejka outputs. The sign-flip override compares against these,
        // not the filtered _prevForceX/Y: filtered history self-suppresses at low speed (small
        // floor holds |prev| below 0.5×capacity) and misses the ±saturation flip it must catch.
        private float _prevRawForceX;
        private float _prevRawForceY;

        // Set when the wheel-lock branch fires this substep. The relaxation filter forces full
        // smoothing in the brake-locked stuck regime to break the sub-frame sign-flip limit cycle.
        private bool _wheelLockedThisStep;

        // ABS sample-and-hold state (pump cycling)
        private float _absPulseTimer;
        private float _absHeldModifier = 1f;

        // Pooled FrictionContext to avoid struct allocation per UpdateFriction call
        private FrictionContext _ctx;

        /// <summary>
        /// Shared friction calculation context to reduce parameter passing between methods.
        /// </summary>
        private struct FrictionContext
        {
            // Inputs
            public WheelController wc;
            public float deltaTime;
            public float effectiveMassForSlope;
            public float effectiveMassForSpring;
            public float vx, vy, absVx, absVy;
            public float invDenomX, invDenomY;
            public float totalBrakeInput, absBrakeTorque, absRollingTorque;
            public float slopeForceX, slopeForceY;
            public float camberThrustForce;
            public float maxLong, maxLat;
            public float loadScaledX, loadScaledY;
            public float loadNormalized;
            public float effStiffnessX, effStiffnessY;
            public float inertia, radius;
            public float lowSpeedAngVelThreshold;

            // Hit point (cached)
            public float hitPointX, hitPointY, hitPointZ;

            // Wheel axes (cached)
            public float wcForwardX, wcForwardY, wcForwardZ;
            public float wcRightX, wcRightY, wcRightZ;

            // State (modified)
            public float omega;
            public float omega_0;

            // Outputs
            public float forceX, forceY;
            public float resistingTorque;
            // Signed brake torque the substep applied. Lets the caller rebuild resistingTorque from
            // the post-filter patch force without re-deriving the brake direction.
            public float appliedBrakeTorque;
            public float slipRatio, slipAngle;
            public float aligningMoment;
            // Trail arm the aligning moment was computed with; used to rebuild Mz from the final forceY.
            public float mzTrail;

            // Cached multipliers
            public float damageGrip;

            // ABS/TCS inputs (from WheelController.stabilityControl)
            public bool absEnabled;
            public float absSlipThreshold, absSlipRange;
            public bool tcsEnabled;
            public float tcsSlipThreshold;

            // ABS/TCS outputs
            public bool absActive, tcsActive;
        }

        // grip, stiffness and loadSensitivity are the three core tunables with no inspector range.
        // A negative grip or stiffness reverses the force so it points along the slip, and a
        // negative loadSensitivity makes FastPow blow up as load approaches zero.
        private void OnValidate()
        {
            if (grip.x < 0f) grip.x = 0f;
            if (grip.y < 0f) grip.y = 0f;
            if (stiffness.x < MIN_SLIP_STIFFNESS) stiffness.x = MIN_SLIP_STIFFNESS;
            if (stiffness.y < MIN_SLIP_STIFFNESS) stiffness.y = MIN_SLIP_STIFFNESS;
            loadSensitivity.x = Mathf.Clamp(loadSensitivity.x, 0f, 2f);
            loadSensitivity.y = Mathf.Clamp(loadSensitivity.y, 0f, 2f);
        }

        /// <inheritdoc/>
        public override void BreakStaticFriction(int cooldownFrames = 0, bool clearFilterHistory = false)
        {
            isStaticActive = false;
            _staticFrictionSurface = null;
            staticReEntryCooldown = (cooldownFrames > 0 ? cooldownFrames : staticFrictionCooldownFrames) * SUBSTEP_REF_DT;
            if (clearFilterHistory)
            {
                _prevForceX = 0f;
                _prevForceY = 0f;
                _prevRawForceX = 0f;
                _prevRawForceY = 0f;
                _laggedSlipY = 0f;
            }
        }

        /// <summary>
        /// Processes static friction anchoring. Returns true if wheel is in static mode.
        /// </summary>
        private bool ProcessStaticFriction(ref FrictionContext ctx)
        {
            // Fresh entries that fail the break checks below back out quietly instead of
            // breaking: they never held, so a cascade/cooldown would just re-arm the cycle.
            bool freshEntry = !isStaticActive;

            // Set anchor only when entering static mode
            if (!isStaticActive)
            {
                var hitCollider = ctx.wc.wheelHit.collider;
                // Use tread position for anchor to prevent lateral drift from contact point variation
                Vector3 treadPos = ctx.wc.treadPosition;
                if (hitCollider != null)
                {
                    _staticFrictionSurface = hitCollider.transform;
                    _staticFrictionLocalPoint = _staticFrictionSurface.InverseTransformPoint(treadPos);
                }
                else
                {
                    _staticFrictionSurface = null;
                }

                _staticFrictionPoint = treadPos;
                isStaticActive = true;
                // Force cache refresh: the fixed-time stamp is constant across substeps, so a
                // static/dynamic/static round-trip within one FixedUpdate would otherwise reuse a
                // _cachedWorldAnchor mapped from a stale _staticFrictionLocalPoint.
                _anchorCacheTime = -1.0;
            }

            // World anchor follows moving platforms. Cached per physics frame to avoid a
            // TransformPoint every substep.
            float anchorX, anchorY, anchorZ;
            double currentTime = Time.fixedTimeAsDouble;
            if (_staticFrictionSurface != null)
            {
                if (currentTime != _anchorCacheTime)
                {
                    _cachedWorldAnchor = _staticFrictionSurface.TransformPoint(_staticFrictionLocalPoint);
                    _anchorCacheTime = currentTime;
                }
                anchorX = _cachedWorldAnchor.x;
                anchorY = _cachedWorldAnchor.y;
                anchorZ = _cachedWorldAnchor.z;
            }
            else
            {
                anchorX = _staticFrictionPoint.x;
                anchorY = _staticFrictionPoint.y;
                anchorZ = _staticFrictionPoint.z;
            }

            // Break static if surface changed (wheel moved to different collider)
            var currentCollider = ctx.wc.wheelHit.collider;
            if (_staticFrictionSurface != null &&
                (currentCollider == null || currentCollider.transform != _staticFrictionSurface))
            {
                isStaticActive = false;
                _staticFrictionSurface = null;
                brokeStaticThisFrame = true;
                staticReEntryCooldown = staticFrictionCooldownFrames * SUBSTEP_REF_DT;
                return false;
            }

            // Anchor relaxation: per-wheel anchors captured during settle-in sit at different
            // rigid-body poses, leaving kN-scale residual spring forces that cancel in sum but drift
            // slowly (the "stationary slide"). Damping can't clear it (v=0 at equilibrium), so pull
            // each anchor toward current tread when velocity is low AND slope is near-flat.
            if (staticFrictionAnchorRelaxRate > 0f)
            {
                const float ANCHOR_RELAX_VEL_THRESHOLD_SQ = 0.0025f; // (0.05 m/s)^2
                const float ANCHOR_RELAX_FULL_SLOPE_RATIO_SQ = 0.0025f; // (5% of capacity)^2
                const float ANCHOR_RELAX_ZERO_SLOPE_RATIO_SQ = 0.5f;    // (~70% of capacity)^2
                float velMag2 = ctx.vx * ctx.vx + ctx.vy * ctx.vy;
                float slopeMag2 = ctx.slopeForceX * ctx.slopeForceX + ctx.slopeForceY * ctx.slopeForceY;
                float capMag = (ctx.maxLong > 1f ? ctx.maxLong : 1f);
                // Drift-direction guard: spring force is -k·drift, so drift·v > 0 means the spring
                // opposes current motion; draining it would let the vehicle drift unopposed. At
                // rest drift·v = 0, so residual-stress cleanup still proceeds.
                float preDriftVecX = ctx.hitPointX - anchorX;
                float preDriftVecY = ctx.hitPointY - anchorY;
                float preDriftVecZ = ctx.hitPointZ - anchorZ;
                float preDriftFwd = preDriftVecX * ctx.wcForwardX + preDriftVecY * ctx.wcForwardY + preDriftVecZ * ctx.wcForwardZ;
                float preDriftRight = preDriftVecX * ctx.wcRightX + preDriftVecY * ctx.wcRightY + preDriftVecZ * ctx.wcRightZ;
                float driftDotVel = preDriftFwd * ctx.vx + preDriftRight * ctx.vy;
                if (velMag2 < ANCHOR_RELAX_VEL_THRESHOLD_SQ && driftDotVel <= 0f)
                {
                    float slopeRatioSq = slopeMag2 / (capMag * capMag);
                    // Linear attenuation from full rate (≤5% cap) to zero (≥70% cap). Slope hold
                    // relies on slopeForceX direct-add, not spring accumulation, so draining the
                    // drift is safe while demand stays below the break threshold.
                    float slopeAttenuation;
                    if (slopeRatioSq <= ANCHOR_RELAX_FULL_SLOPE_RATIO_SQ) slopeAttenuation = 1f;
                    else if (slopeRatioSq >= ANCHOR_RELAX_ZERO_SLOPE_RATIO_SQ) slopeAttenuation = 0f;
                    else slopeAttenuation = 1f - (slopeRatioSq - ANCHOR_RELAX_FULL_SLOPE_RATIO_SQ)
                        / (ANCHOR_RELAX_ZERO_SLOPE_RATIO_SQ - ANCHOR_RELAX_FULL_SLOPE_RATIO_SQ);

                    // Rate is authored as a per-substep weight at the reference substep. Converted
                    // to a one-pole alpha so the real drain time does not track targetEffectiveRate;
                    // identical to the authored value at the reference dt. Same form as OMEGA_BIAS_TAU.
                    float authoredRate = staticFrictionAnchorRelaxRate < 1f ? staticFrictionAnchorRelaxRate : 1f;
                    float relaxTau = SUBSTEP_REF_DT * (1f - authoredRate) / authoredRate;
                    float relaxAlpha = ctx.deltaTime / (ctx.deltaTime + relaxTau);

                    float alpha = relaxAlpha * slopeAttenuation;
                    if (alpha > 0f)
                    {
                        if (_staticFrictionSurface != null)
                        {
                            Vector3 treadWorld;
                            treadWorld.x = ctx.hitPointX;
                            treadWorld.y = ctx.hitPointY;
                            treadWorld.z = ctx.hitPointZ;
                            Vector3 treadLocal = _staticFrictionSurface.InverseTransformPoint(treadWorld);
                            _staticFrictionLocalPoint.x += (treadLocal.x - _staticFrictionLocalPoint.x) * alpha;
                            _staticFrictionLocalPoint.y += (treadLocal.y - _staticFrictionLocalPoint.y) * alpha;
                            _staticFrictionLocalPoint.z += (treadLocal.z - _staticFrictionLocalPoint.z) * alpha;
                            _cachedWorldAnchor = _staticFrictionSurface.TransformPoint(_staticFrictionLocalPoint);
                            anchorX = _cachedWorldAnchor.x;
                            anchorY = _cachedWorldAnchor.y;
                            anchorZ = _cachedWorldAnchor.z;
                        }
                        else
                        {
                            _staticFrictionPoint.x += (ctx.hitPointX - _staticFrictionPoint.x) * alpha;
                            _staticFrictionPoint.y += (ctx.hitPointY - _staticFrictionPoint.y) * alpha;
                            _staticFrictionPoint.z += (ctx.hitPointZ - _staticFrictionPoint.z) * alpha;
                            anchorX = _staticFrictionPoint.x;
                            anchorY = _staticFrictionPoint.y;
                            anchorZ = _staticFrictionPoint.z;
                        }
                    }
                }
            }

            // Calculate drift from anchor
            float driftVecX = ctx.hitPointX - anchorX;
            float driftVecY = ctx.hitPointY - anchorY;
            float driftVecZ = ctx.hitPointZ - anchorZ;

            float driftX = (driftVecX * ctx.wcForwardX) + (driftVecY * ctx.wcForwardY) + (driftVecZ * ctx.wcForwardZ);
            float driftY = (driftVecX * ctx.wcRightX) + (driftVecY * ctx.wcRightY) + (driftVecZ * ctx.wcRightZ);

            // Stiffness scales with load. Load-floored mass keeps a transient lift-off from
            // collapsing the spring while grounded; see effectiveMassForSpring in UpdateFriction.
            // Floored at zero: no inspector range, and a negative value NaNs the sqrt below.
            float longStiffness = staticLongitudinalStiffness > 0f ? staticLongitudinalStiffness : 0f;
            float latStiffness = staticLateralStiffness > 0f ? staticLateralStiffness : 0f;
            float damping = staticFrictionDamping > 0f ? staticFrictionDamping : 0f;
            float kLong = ctx.effectiveMassForSpring * longStiffness;
            float kLat = kLong * latStiffness;
            // Damping and integration use true mass (what the spring actually accelerates)
            float trueMass = ctx.effectiveMassForSlope;
            float safeTrueMass = trueMass > 1f ? trueMass : 1f;
            float cCritLong = 2f * (float)System.Math.Sqrt(safeTrueMass * kLong);
            float cCritLat = 2f * (float)System.Math.Sqrt(safeTrueMass * kLat);

            float springForceX = -driftX * kLong;
            float springForceY = -driftY * kLat;
            float damperForceX = -ctx.vx * cCritLong * damping;
            float damperForceY = -ctx.vy * cCritLat * damping;

            // Full implicit integration: spring (dt²*k/m) + damping (dt*c/m) terms.
            // Unconditionally stable for any stiffness/mass combination.
            float invMass = 1f / safeTrueMass;
            float dt = ctx.deltaTime;
            float dt2 = dt * dt;

            float gammaLong = 1f + dt * cCritLong * damping * invMass + dt2 * kLong * invMass;
            float gammaLat = 1f + dt * cCritLat * damping * invMass + dt2 * kLat * invMass;

            float candidateForceX = (springForceX + damperForceX) * staticFrictionStrength / gammaLong;
            float candidateForceY = (springForceY + damperForceY) * staticFrictionStrength / gammaLat;

            // Check if spring-damper + gravity + camber demand exceeds capacity
            float totalDemandX = candidateForceX + ctx.slopeForceX;
            float totalDemandY = candidateForceY + ctx.slopeForceY + ctx.camberThrustForce;
            float capacityX = (ctx.maxLong > 1f) ? ctx.maxLong : 1f;
            float capacityY = (ctx.maxLat > 1f) ? ctx.maxLat : 1f;

            // Fresh entry breaks on the holding terms only: the damper is velocity-proportional and
            // vanishes once omega locks, so counting it inflates demand in the ≤0.4 m/s entry band and
            // bars the catch. It still enters the applied force (totalDemand) below.
            float breakDemandX = totalDemandX;
            float breakDemandY = totalDemandY;
            if (freshEntry && STATIC_ENTRY_IGNORES_DAMPER)
            {
                breakDemandX = (springForceX * staticFrictionStrength / gammaLong) + ctx.slopeForceX;
                breakDemandY = (springForceY * staticFrictionStrength / gammaLat) + ctx.slopeForceY + ctx.camberThrustForce;
            }

            float normX = breakDemandX / capacityX;
            float normY = breakDemandY / capacityY;
            float demandMagnitude = (float)System.Math.Sqrt(normX * normX + normY * normY);

            if (demandMagnitude > staticBreakThreshold)
            {
                // Fresh entry can't hold this: drift=0 and breakDemand is spring+slope+camber (damper
                // excluded above), so only real slope/camber demand past capacity lands here. Quiet
                // back-out (nothing held, so no brokeStaticThisFrame cascade, no cooldown, _prevForce
                // keeps its dynamic history), retried every substep: no chatter in the ≤0.4 m/s band.
                if (freshEntry)
                {
                    isStaticActive = false;
                    _staticFrictionSurface = null;
                    return false;
                }
                // Seed relaxation with the clamped static force; excludes slope excess beyond capacity.
                float breakScale = 1f / demandMagnitude;
                _prevForceX = normX * breakScale * capacityX;
                _prevForceY = normY * breakScale * capacityY;
                _prevRawForceX = 0f;
                _prevRawForceY = 0f;
                isStaticActive = false;
                brokeStaticThisFrame = true;
                staticReEntryCooldown = staticFrictionCooldownFrames * SUBSTEP_REF_DT;
                return false;
            }

            // Precondition: motorTorqueAbs ≤ ctx.totalBrakeInput here; the wantsStatic short-circuit in
            // UpdateFriction bars entry when motor exceeds brake plus rolling resistance. Still needed
            // for the unpowered check.
            float motorTorqueAbs = (ctx.wc.motorTorque < 0) ? -ctx.wc.motorTorque : ctx.wc.motorTorque;

            // Unpowered unbraked wheels break when force demand exists (pushed by other wheels).
            // absBrakeTorque excludes rolling resistance: totalBrakeInput would lock non-powered
            // wheels (front on RWD, rear on FWD) permanently in static. See commit c85d9b9e.
            if (motorTorqueAbs < MOTOR_TORQUE_DEADZONE && ctx.absBrakeTorque < MOTOR_TORQUE_DEADZONE && demandMagnitude > unpoweredBreakThreshold)
            {
                // Same quiet back-out as the capacity break above; coasting wheels otherwise
                // chatter through the ~0.35-0.4 m/s band where the entry damper exceeds 0.8.
                if (freshEntry)
                {
                    isStaticActive = false;
                    _staticFrictionSurface = null;
                    return false;
                }
                if (demandMagnitude > 1f)
                {
                    float scale = 1f / demandMagnitude;
                    _prevForceX = normX * scale * capacityX;
                    _prevForceY = normY * scale * capacityY;
                }
                else
                {
                    _prevForceX = totalDemandX;
                    _prevForceY = totalDemandY;
                }
                _prevRawForceX = 0f;
                _prevRawForceY = 0f;
                isStaticActive = false;
                brokeStaticThisFrame = true;
                staticReEntryCooldown = staticFrictionCooldownFrames * SUBSTEP_REF_DT;
                ctx.omega = ctx.vx / ctx.radius;
                return false;
            }

            if (!isStaticActive) return false;

            // Static can exceed kinetic peak up to staticBreakThreshold (stiction: static mu > kinetic
            // mu); clamping to 1.0x here would creep the vehicle down slopes in the 1.0-1.15x band.
            // Clamp to that stiction ellipse though: the applied demand carries the velocity damper the
            // fresh-entry test excludes, and on the entry substep drift is zero so nothing else bounds it.
            float appliedNormX = totalDemandX / capacityX;
            float appliedNormY = totalDemandY / capacityY;
            float appliedMagnitude = (float)System.Math.Sqrt(appliedNormX * appliedNormX + appliedNormY * appliedNormY);
            if (appliedMagnitude > staticBreakThreshold)
            {
                float appliedScale = staticBreakThreshold / appliedMagnitude;
                totalDemandX *= appliedScale;
                totalDemandY *= appliedScale;
            }

            ctx.forceX = totalDemandX;
            ctx.forceY = totalDemandY;

            // Reaction the anchor supplies back to the driveline, capped by the hold capacity. A held
            // wheel returns the drive torque it absorbs, which is what bogs an engine against a
            // handbrake. Brake torque is left out: omega is zero, so it has no direction.
            float holdCapacityTorque = (ctx.maxLong > 0f ? ctx.maxLong : 0f) * ctx.radius;
            float holdReaction = -ctx.wc.motorTorque;
            if (holdReaction > holdCapacityTorque) holdReaction = holdCapacityTorque;
            else if (holdReaction < -holdCapacityTorque) holdReaction = -holdCapacityTorque;
            ctx.resistingTorque = holdReaction;

            ctx.omega = 0f;
            // Seed the relaxation filter with the applied force so a cascading external break
            // (CoordinateStaticFrictionBreak from another wheel) starts dynamic from sane data.
            _prevForceX = ctx.forceX;
            _prevForceY = ctx.forceY;
            // No Pacejka output while static; zero raw history so the first dynamic substep
            // doesn't fire a spurious sign-flip off stale pre-static data.
            _prevRawForceX = 0f;
            _prevRawForceY = 0f;
            return true;
        }

        /// <summary>
        /// Combined slip magnitude used as the friction-curve argument.
        /// </summary>
        /// <remarks>
        /// Ellipticity weights only the cross term, so the metric reduces to |Sx| on the pure
        /// longitudinal axis and |Sy| on the pure lateral one. Weighting Sy^2 would push a
        /// pure-cornering peak down by 1/sqrt(e) while maxLat still budgets the unscaled value.
        /// </remarks>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private float CombinedSlip(float slipX, float slipY)
        {
            float absX = slipX < 0f ? -slipX : slipX;
            float absY = slipY < 0f ? -slipY : slipY;
            float s2 = slipX * slipX + slipY * slipY + 2f * (frictionEllipticity - 1f) * absX * absY;
            // Positive for the whole 0.5-2.0 ellipticity range; guarded against a scripted value.
            return s2 > 0f ? (float)System.Math.Sqrt(s2) : 0f;
        }

        /// <summary>
        /// Weighted low-speed lateral peak clamp. Applied wherever lateral slip is built so the
        /// published force uses the same operating point the solver converged on.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static float ClampLateralSlipToPeak(float scaledSlipY, float peakLimit, float weight)
        {
            if (weight <= 0f) return scaledSlipY;
            float clamped = scaledSlipY > peakLimit ? peakLimit
                          : (scaledSlipY < -peakLimit ? -peakLimit : scaledSlipY);
            return scaledSlipY + (clamped - scaledSlipY) * weight;
        }

        /// <summary>
        /// Computes longitudinal and lateral friction forces from combined slip model.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private void ComputeForces(
            float scaledSlipX, float scaledSlipY,
            float combinedMu, float combinedMuLat, float combinedSlip,
            float loadScaledX, float loadScaledY, float damageGrip,
            out float forceX, out float forceY)
        {
            float invCombinedSlip = 1f / combinedSlip;
            forceX = scaledSlipX * (combinedMu * invCombinedSlip) * loadScaledX * grip.x * damageGrip;
            forceY = -scaledSlipY * (combinedMuLat * invCombinedSlip) * loadScaledY * grip.y * damageGrip;
        }

        /// <summary>
        /// Processes dynamic friction using Newton-Raphson solver.
        /// </summary>
        private void ProcessDynamicFriction(ref FrictionContext ctx)
        {
            isStaticActive = false;
            _wheelLockedThisStep = false;

            // Low-speed slip scaling to reduce sensitivity near static/dynamic transition
            float lowSpeedSlipScaleX = 1.0f;
            float lowSpeedSlipScaleY = 1.0f;
            float combinedSpeed = Mathf.Sqrt(ctx.absVx * ctx.absVx + ctx.absVy * ctx.absVy);
            if (combinedSpeed < lowSpeedSlipRampEnd)
            {
                // Start ramp at entry threshold (not exit) for more force in the transition band.
                // Span is floored: the two thresholds have overlapping inspector ranges and can be
                // set equal.
                float rampStart = SafeStaticSpeedThreshold;
                float rampSpan = lowSpeedSlipRampEnd - rampStart;
                if (rampSpan < 1e-3f) rampSpan = 1e-3f;
                float t = (combinedSpeed - rampStart) / rampSpan;
                t = (t < 0f) ? 0f : (t > 1f ? 1f : t);
                // Quintic ease-in-out: flatter near zero for more damping at very low speeds
                float smooth = t * t * t * (t * (6f * t - 15f) + 10f);
                lowSpeedSlipScaleX = lowSpeedSlipMinScale + (1f - lowSpeedSlipMinScale) * smooth;
                // Lateral needs less aggressive scaling (not part of N-R solver, no stability concern)
                lowSpeedSlipScaleY = lateralLowSpeedMinScale + (1f - lateralLowSpeedMinScale) * smooth;
            }

            // Lateral slip (fixed, doesn't depend on omega)
            float rawSlipY = ctx.vy * ctx.invDenomY;
            float targetSlipY = rawSlipY * ctx.effStiffnessY;

            // Slip-space relaxation: lateral deflection builds over rolled distance. Blended out toward
            // raw slip below the static-entry band (same shape as the force filter blend) so slope-hold
            // and parking stay immediate; the force filter's low-speed floor still covers that regime.
            float relaxSpeed = combinedSpeed > 1f ? combinedSpeed : 1f;
            float relaxLenY = relaxationLengthY > 1e-3f ? relaxationLengthY : 1e-3f;
            float alphaSlipY = 1f - (float)System.Math.Exp(-relaxSpeed * ctx.deltaTime / relaxLenY);
            _laggedSlipY += (targetSlipY - _laggedSlipY) * alphaSlipY;
            float staticSpeedRef = SafeStaticSpeedThreshold;
            float latBlend = (combinedSpeed - staticSpeedRef) / (staticSpeedRef * 2f);
            latBlend = latBlend < 0f ? 0f : (latBlend > 1f ? 1f : latBlend);
            latBlend = latBlend * latBlend * latBlend * (latBlend * (6f * latBlend - 15f) + 10f);
            float stiffSlipY = targetSlipY + (_laggedSlipY - targetSlipY) * latBlend;

            // Newton-Raphson iteration for equilibrium omega
            var frictionPreset = ctx.wc.activeFrictionPreset;

            // Low-speed lateral slip-at-peak: clamp lateral slip to the curve peak so the slip-denominator
            // floor can't push the operating point onto the falling (sub-peak) side at low slide speed.
            // Weight fades from full at standstill to zero by twice the static-entry speed.
            float latPeakLimit = float.MaxValue;
            float latPeakWeight = 0f;
            if (lowSpeedLateralSlipAtPeak && frictionPreset.peakSlipLateral > 0.001f
                && combinedSpeed < staticSpeedRef * 2f)
            {
                latPeakLimit = frictionPreset.peakSlipLateral;
                float fp = combinedSpeed / (staticSpeedRef * 2f);
                fp = fp < 0f ? 0f : (fp > 1f ? 1f : fp);
                latPeakWeight = 1f - (fp * fp * fp * (fp * (6f * fp - 15f) + 10f));
            }

            // Lateral slip is omega-independent, so the scale and the peak clamp resolve once here.
            // Every path that rebuilds the published force reads this, otherwise the solver
            // converges against one lateral operating point and the force is emitted at another.
            float scaledSlipY = ClampLateralSlipToPeak(stiffSlipY * lowSpeedSlipScaleY, latPeakLimit, latPeakWeight);

            // Brake direction anchored to omega_0, not iteration omega: a per-iter sign flips when a
            // Newton step crosses omega = 0 inside the |omega| < brakeBlendThreshold band, turning the
            // brake from damping into amplifying. Hits unpowered/trailer wheels too, via rolling
            // resistance. omega_0 is bounded per substep (few rad/s vs the 0.5 rad/s threshold).
            float omega0Sign = (ctx.omega_0 >= 0f) ? 1f : -1f;
            float absOmega0 = (ctx.omega_0 < 0f) ? -ctx.omega_0 : ctx.omega_0;
            float signVx = (ctx.vx >= 0f) ? 1f : -1f;
            // Threshold is floored: it has no inspector range, and 0 on a stopped-but-sliding
            // wheel (the substep after a lock) would make this 0/0.
            float blendThreshold = brakeBlendThreshold > 1e-4f ? brakeBlendThreshold : 1e-4f;
            float brakeBlend0 = absOmega0 / blendThreshold;
            if (brakeBlend0 > 1f) brakeBlend0 = 1f;
            float brakeDir = -(omega0Sign * brakeBlend0 + signVx * (1f - brakeBlend0));
            // Rolling back while the wheel still spins forward, the vx-blend can point brakeDir along
            // omega_0 and spin the wheel up. Null that component so the brake only ever removes spin.
            if (PREVENT_BRAKE_WHEEL_AMPLIFICATION && absOmega0 > BRAKE_DEADZONE && brakeDir * omega0Sign > 0f)
                brakeDir = 0f;
            bool brakeActive = (absOmega0 > BRAKE_DEADZONE) || (ctx.absVx > BRAKE_DEADZONE);

            // ABS sample-and-hold: modifier sampled from start-of-substep slip and held for
            // absPulseInterval to model pump cycling (per-iter modulation is an ideal controller no
            // real ABS matches). Constant through the solve, so it drops out of the Jacobian. Rolling
            // resistance stays unmodulated (tire property, not caliper).
            float effectiveBrakeInput = ctx.totalBrakeInput;
            if (ctx.absEnabled && ctx.absBrakeTorque > brakeLockThreshold)
            {
                _absPulseTimer -= ctx.deltaTime;
                if (_absPulseTimer <= 0f)
                {
                    float slip0 = (ctx.omega_0 * ctx.radius - ctx.vx) * ctx.invDenomX * ctx.effStiffnessX * lowSpeedSlipScaleX;
                    // Only under-rotation in the direction of travel calls for ABS release.
                    float brakeSlip = ctx.absVx > BRAKE_DEADZONE && ctx.omega_0 * signVx >= 0f
                        ? -slip0 * signVx : 0f;
                    _absHeldModifier = 1f;
                    if (brakeSlip > ctx.absSlipThreshold)
                    {
                        _absHeldModifier = 1f - WheelMathUtility.Clamp01((brakeSlip - ctx.absSlipThreshold) / ctx.absSlipRange);
                    }
                    _absPulseTimer = absPulseInterval;
                }
                if (_absHeldModifier < 1f)
                {
                    ctx.absActive = true;
                    effectiveBrakeInput = ctx.absBrakeTorque * _absHeldModifier + ctx.absRollingTorque;
                }
            }
            else
            {
                _absHeldModifier = 1f;
                _absPulseTimer = 0f;
            }

            for (int iter = 0; iter < maxSolverIterations; iter++)
            {
                // Current longitudinal slip
                float wheelSpeed = ctx.omega * ctx.radius;
                float rawSlipX = (wheelSpeed - ctx.vx) * ctx.invDenomX;
                float stiffSlipX = rawSlipX * ctx.effStiffnessX;

                // Apply slip scaling BEFORE friction curve evaluation (relaxes response at low speeds)
                float scaledSlipX = stiffSlipX * lowSpeedSlipScaleX;

                // Combined slip (friction circle) - uses scaled slip values
                float combinedSlip = CombinedSlip(scaledSlipX, scaledSlipY);
                float combinedMu = frictionPreset.EvaluateLUT(combinedSlip);
                float combinedMuLat = frictionPreset.EvaluateLateralLUT(combinedSlip);

                // Calculate forces from combined slip - no force scaling, full grip available.
                // Only forceX matters for the residual; Mz is computed once for the final omega.
                float currentForceX = 0f;
                float currentForceY = 0f;

                if (combinedSlip > ZERO_SLIP_GUARD)
                {
                    ComputeForces(scaledSlipX, scaledSlipY, combinedMu, combinedMuLat, combinedSlip,
                        ctx.loadScaledX, ctx.loadScaledY, ctx.damageGrip, out currentForceX, out currentForceY);
                }

                // Friction torque on wheel
                float frictionTorque = currentForceX * ctx.radius;

                // Brake torque: omega_0-anchored direction and the ABS-held input sampled above,
                // both constant within the substep.
                float brakeTorque = brakeActive ? effectiveBrakeInput * brakeDir : 0f;

                // Total resisting torque (TCS uses slip limiting, not counter-torque)
                float totalResistingTorque = -frictionTorque + brakeTorque;

                // Predicted omega from explicit step
                float omega_predicted = ctx.omega_0 + (ctx.wc.motorTorque + totalResistingTorque) * ctx.deltaTime / ctx.inertia;

                // Residual: distance from equilibrium
                float residual = ctx.omega - omega_predicted;

                // Check convergence
                float absResidual = (residual < 0) ? -residual : residual;
                if (absResidual < solverConvergenceThreshold)
                    break;

                // Jacobian: d(residual)/d(omega) - accounts for slip scaling
                float dFrictionTorque_dOmega = 0f;
                if (combinedSlip > ZERO_SLIP_GUARD)
                {
                    // Chain rule: dScaledSlipX/dOmega = dStiffSlipX/dOmega * lowSpeedSlipScaleX
                    float dStiffSlipX_dOmega = ctx.effStiffnessX * ctx.radius * ctx.invDenomX;
                    float dScaledSlipX_dOmega = dStiffSlipX_dOmega * lowSpeedSlipScaleX;
                    // ds/dSx of the elliptical metric: the cross term contributes (e-1)*|Sy|*sign(Sx).
                    float absScaledSlipY = scaledSlipY < 0f ? -scaledSlipY : scaledSlipY;
                    float dS2_dSlipX = scaledSlipX
                                     + (frictionEllipticity - 1f) * absScaledSlipY * (scaledSlipX >= 0f ? 1f : -1f);
                    float dCombinedSlip_dOmega = (dS2_dSlipX / combinedSlip) * dScaledSlipX_dOmega;
                    float dMu_dSlip = frictionPreset.EvaluateDerivativeLUT(combinedSlip);

                    float muOverS = combinedMu / combinedSlip;
                    float slipXOverS = scaledSlipX / combinedSlip;
                    // Term 1: dFx/dω from dμ/ds (curve slope contribution)
                    float dForceX_dOmega = dMu_dSlip * dCombinedSlip_dOmega * ctx.loadScaledX * grip.x * ctx.damageGrip * slipXOverS;
                    // Term 2: dFx/dω from dSlipX/dω (direct slip change)
                    dForceX_dOmega += muOverS * dScaledSlipX_dOmega * ctx.loadScaledX * grip.x * ctx.damageGrip;
                    // Term 3: dFx/dω from d(1/s)/dω (combined slip denominator change)
                    dForceX_dOmega -= muOverS * slipXOverS * dCombinedSlip_dOmega * ctx.loadScaledX * grip.x * ctx.damageGrip;

                    dFrictionTorque_dOmega = dForceX_dOmega * ctx.radius;
                }

                float jacobian = 1f + dFrictionTorque_dOmega * ctx.deltaTime / ctx.inertia;

                // No brake Jacobian term: brakeDir is anchored to omega_0, independent of
                // iteration omega, so it contributes zero to d(residual)/d(omega).

                // stepDamping < 1 when the Jacobian had to be clamped. Undamped, a clamped Jacobian
                // at saturated/descending friction overshoots equilibrium and sets up an omega
                // sign-flip limit cycle (vehicle coasts indefinitely, wheels oscillating).
                float stepDamping = 1f;
                if (jacobian < 0f)
                {
                    // Descending friction curve: use magnitude if large (preserves convergence info),
                    // otherwise fall back to explicit-Euler step (J=1, most conservative)
                    jacobian = (-jacobian > 1f) ? -jacobian : 1f;
                    stepDamping = 0.5f;
                }
                else if (jacobian < JACOBIAN_FLOOR)
                {
                    jacobian = JACOBIAN_FLOOR;
                    stepDamping = 0.5f;
                }

                // Free-rolling (motorTorque ≈ 0): with no motor bias, full-amplitude Newton steps
                // overshoot through omega = 0 against the steep near-zero Pacejka slope and limit
                // cycle. Powered wheels get a restoring bias from motorTorque.
                float motorTorqueAbsIter = (ctx.wc.motorTorque < 0f) ? -ctx.wc.motorTorque : ctx.wc.motorTorque;
                if (motorTorqueAbsIter < MOTOR_TORQUE_DEADZONE && stepDamping > 0.7f)
                {
                    stepDamping = 0.7f;
                }

                // Newton step (damped when Jacobian clamped or wheel is free-rolling)
                ctx.omega = ctx.omega - stepDamping * residual / jacobian;
            }

            // Safety clamp: divergence guard only. Needs slip headroom above rolling speed; a bare
            // max(absVx, 50)/r cap forbids positive slip past 50 m/s and zeroes drive force (hard
            // top-speed wall at ~180 km/h). Headroom spans the full LUT slip range, so the guard can
            // never clip a slip the friction curve can still represent.
            float safeStiffnessX = ctx.effStiffnessX > 0.1f ? ctx.effStiffnessX : 0.1f;
            float slipHeadroomSpeed = (FrictionPreset.LUT_MAX_SLIP / safeStiffnessX) / ctx.invDenomX;
            float maxPlausibleOmega = ((ctx.absVx > MIN_PLAUSIBLE_SPEED ? ctx.absVx : MIN_PLAUSIBLE_SPEED) + slipHeadroomSpeed) / ctx.radius;
            if (ctx.omega > maxPlausibleOmega) ctx.omega = maxPlausibleOmega;
            else if (ctx.omega < -maxPlausibleOmega) ctx.omega = -maxPlausibleOmega;

            // A free wheel (no motor/brake) is stable only at rolling (omega = vx/radius); past the
            // friction peak the curve descends and that branch is unstable for a passive wheel, but
            // the low-speed Newton solver can still land there and limit-cycle. Snap a free wheel back
            // to rolling when its solved slip exceeds peak; driven/braked wheels keep their slip.
            float motorAbsFinal = (ctx.wc.motorTorque < 0f) ? -ctx.wc.motorTorque : ctx.wc.motorTorque;
            float snapReactionX = 0f;
            if (motorAbsFinal < MOTOR_TORQUE_DEADZONE && ctx.absBrakeTorque < BRAKE_DEADZONE && ctx.absVx > 0.05f)
            {
                float finalSlipX = (ctx.omega * ctx.radius - ctx.vx) * ctx.invDenomX * ctx.effStiffnessX * lowSpeedSlipScaleX;
                float absFinalSlipX = (finalSlipX < 0f) ? -finalSlipX : finalSlipX;
                // peakSlip guard: a degenerate preset (no valid peak) must not snap every free wheel to rolling
                if (frictionPreset.peakSlip > 0.001f && absFinalSlipX > frictionPreset.peakSlip)
                {
                    float rollingOmega = ctx.vx / ctx.radius;
                    // Book the angular momentum the snap removes as a patch force instead of letting
                    // it vanish. Capped at longitudinal capacity; the ellipse clamp bounds it again.
                    snapReactionX = -ctx.inertia * (rollingOmega - ctx.omega) / (ctx.radius * ctx.deltaTime);
                    float snapCap = ctx.maxLong > 0f ? ctx.maxLong : 0f;
                    if (snapReactionX > snapCap) snapReactionX = snapCap;
                    else if (snapReactionX < -snapCap) snapReactionX = -snapCap;
                    ctx.omega = rollingOmega;
                }
            }

            // Recompute forces for the final omega (the loop either converged and broke, or
            // exhausted iterations with omega updated by the last Newton step)
            float finalBrakeTorque = 0f;
            {
                float wheelSpeed = ctx.omega * ctx.radius;
                float rawSlipX = (wheelSpeed - ctx.vx) * ctx.invDenomX;
                float finalStiffSlipX = rawSlipX * ctx.effStiffnessX;
                float finalScaledSlipX = finalStiffSlipX * lowSpeedSlipScaleX;
                float finalCombinedSlip = CombinedSlip(finalScaledSlipX, scaledSlipY);

                if (finalCombinedSlip > ZERO_SLIP_GUARD)
                {
                    float finalMu = frictionPreset.EvaluateLUT(finalCombinedSlip);
                    float finalMuLat = frictionPreset.EvaluateLateralLUT(finalCombinedSlip);
                    ComputeForces(finalScaledSlipX, scaledSlipY, finalMu, finalMuLat, finalCombinedSlip,
                        ctx.loadScaledX, ctx.loadScaledY, ctx.damageGrip, out ctx.forceX, out ctx.forceY);

                    float peakSlipLat = frictionPreset.peakSlipLateral;
                    // Same slip the force used, so trail normalization matches it.
                    float slipNormalized = peakSlipLat > 0.001f
                        ? WheelMathUtility.Clamp01(WheelMathUtility.Abs(scaledSlipY) / peakSlipLat)
                        : 0f;
                    float trailLoadFactor2 = ctx.loadNormalized > 0.01f ? Mathf.Sqrt(ctx.loadNormalized) : 0.1f;
                    float trailFactor2 = 1f - 2f * slipNormalized * slipNormalized;
                    if (trailFactor2 < -0.3f) trailFactor2 = -0.3f;
                    float trail = ctx.radius * (pneumaticTrailCoefficient * trailLoadFactor2 * trailFactor2 + mechanicalTrailCoefficient);
                    ctx.aligningMoment = ctx.forceY * trail;
                    ctx.mzTrail = trail;
                }
                else
                {
                    ctx.forceX = 0f;
                    ctx.forceY = 0f;
                    ctx.aligningMoment = 0f;
                    ctx.mzTrail = 0f;
                }

                // Reaction for the momentum the free-wheel snap removed, if it fired.
                ctx.forceX += snapReactionX;

                float finalFrictionTorque = ctx.forceX * ctx.radius;

                // Same omega_0-anchored brakeDir and ABS-held brake input as the solver loop.
                finalBrakeTorque = brakeActive ? effectiveBrakeInput * brakeDir : 0f;
                ctx.appliedBrakeTorque = finalBrakeTorque;
                ctx.resistingTorque = -finalFrictionTorque + finalBrakeTorque;
                ctx.slipRatio = finalStiffSlipX;
                ctx.slipAngle = stiffSlipY;
            }

            // Pre-calculate Motor vs Resistance for lock checks
            float motorTorqueAbs = (ctx.wc.motorTorque < 0) ? -ctx.wc.motorTorque : ctx.wc.motorTorque;
            bool wheelLocked = false;

            // Caliper torque the solver actually applied. The raw wc.brakeTorque pins the wheel
            // straight through a full ABS release, and because the pin feeds omega_0 = 0 back in,
            // ABS then commands maximum release against a wheel it can never free.
            // _absHeldModifier is 1 whenever ABS is not modulating.
            float lockBrakeTorque = ctx.absBrakeTorque * _absHeldModifier;

            // Zero-crossing guard: a passive brake cannot drive the wheel backwards through zero,
            // including the exact-zero case when the solved motion follows brakeDir. A hard brake pins
            // omega on one substep, then the next solve starts at zero and overshoots tens of rad/s
            // in the brake direction. ABS recovers: the held/modulated lockBrakeTorque drops below this gate.
            if (lockBrakeTorque > brakeLockThreshold && motorTorqueAbs < lockBrakeTorque)
            {
                bool wouldReverse = (ctx.omega_0 > 0f && ctx.omega < 0f) ||
                                    (ctx.omega_0 < 0f && ctx.omega > 0f) ||
                                    (WheelMathUtility.Abs(ctx.omega_0) <= BRAKE_DEADZONE &&
                                     ctx.omega * brakeDir > BRAKE_DEADZONE);
                if (wouldReverse)
                {
                    ctx.omega = 0f;
                    wheelLocked = true;
                }
            }

            // Low-speed lock. Gated on capacity, not on a fixed torque: the brake only holds the
            // wheel when it out-torques what the tire can feed back at full slip (mu*N*r) plus the
            // motor, and can absorb the spin the pin discards. Below that a partial-slip
            // equilibrium exists and the solver has already found it.
            float finalAbsOmega = (ctx.omega < 0) ? -ctx.omega : ctx.omega;
            if (finalAbsOmega < ctx.lowSpeedAngVelThreshold && lockBrakeTorque > brakeLockThreshold)
            {
                float holdTorque = ctx.maxLong * ctx.radius + motorTorqueAbs
                                 + ctx.inertia * finalAbsOmega / ctx.deltaTime;
                if (lockBrakeTorque > holdTorque)
                {
                    ctx.omega = 0f;
                    wheelLocked = true;
                }
            }

            _wheelLockedThisStep = wheelLocked;

            // Recalculate friction forces for locked wheel to match omega=0 state
            if (wheelLocked)
            {
                float rawSlipXLocked = -ctx.vx * ctx.invDenomX;
                float stiffSlipXLocked = rawSlipXLocked * ctx.effStiffnessX;
                // Apply low-speed scaling for force continuity with the N-R path (prevents force jump at lock)
                float scaledSlipXLocked = stiffSlipXLocked * lowSpeedSlipScaleX;
                float combinedSlipLocked = CombinedSlip(scaledSlipXLocked, scaledSlipY);

                if (combinedSlipLocked > ZERO_SLIP_GUARD)
                {
                    float combinedMuLocked = frictionPreset.EvaluateLUT(combinedSlipLocked);
                    float combinedMuLatLocked = frictionPreset.EvaluateLateralLUT(combinedSlipLocked);
                    ComputeForces(scaledSlipXLocked, scaledSlipY, combinedMuLocked, combinedMuLatLocked, combinedSlipLocked,
                        ctx.loadScaledX, ctx.loadScaledY, ctx.damageGrip, out ctx.forceX, out ctx.forceY);
                    ctx.slipRatio = stiffSlipXLocked;

                    // Recompute aligning moment to match locked-wheel forceY (mirrors TCS path).
                    float lockedPeakSlipLat = frictionPreset.peakSlipLateral;
                    float lockedSlipNorm = lockedPeakSlipLat > 0.001f
                        ? WheelMathUtility.Clamp01(WheelMathUtility.Abs(scaledSlipY) / lockedPeakSlipLat)
                        : 0f;
                    float lockedTrailLoadFactor = ctx.loadNormalized > 0.01f ? Mathf.Sqrt(ctx.loadNormalized) : 0.1f;
                    float lockedTrailFactor = 1f - 2f * lockedSlipNorm * lockedSlipNorm;
                    if (lockedTrailFactor < -0.3f) lockedTrailFactor = -0.3f;
                    float lockedTrail = ctx.radius * (pneumaticTrailCoefficient * lockedTrailLoadFactor * lockedTrailFactor + mechanicalTrailCoefficient);
                    ctx.aligningMoment = ctx.forceY * lockedTrail;
                    ctx.mzTrail = lockedTrail;
                }
                else
                {
                    ctx.forceX = 0f;
                    ctx.forceY = 0f;
                    ctx.slipRatio = 0f;
                    ctx.aligningMoment = 0f;
                    ctx.mzTrail = 0f;
                }

                // Update resisting torque to match locked-wheel forces
                ctx.resistingTorque = -ctx.forceX * ctx.radius + finalBrakeTorque;
            }

            // ============ TCS SLIP LIMITING ============
            // Apply after Newton-Raphson converges to prevent solver from overwriting
            if (ctx.tcsEnabled && ctx.wc.motorTorque != 0f)
            {
                // Recalculate slip with final omega
                float wheelSpeed = ctx.omega * ctx.radius;
                float rawSlipX = (wheelSpeed - ctx.vx) * ctx.invDenomX;
                float tcsStiffSlipX = rawSlipX * ctx.effStiffnessX;

                float motorSign = (ctx.wc.motorTorque >= 0f) ? 1f : -1f;
                float accelSlip = tcsStiffSlipX * motorSign;

                if (accelSlip > ctx.tcsSlipThreshold)
                {
                    ctx.tcsActive = true;

                    // Calculate omega that produces exactly threshold slip in stiffness-scaled space.
                    // Trigger fires when rawSlip * effStiffnessX > threshold, so target rawSlip = threshold / effStiffnessX.
                    // rawSlip = (omega * r - vx) / denomX  =>  omega = (rawSlip * denomX + vx) / r
                    // Reuse the solver's denominator (1/invDenomX) to match load-adaptive regularization
                    float tcsDenom = 1f / ctx.invDenomX;
                    float targetRawSlip = ctx.tcsSlipThreshold / ctx.effStiffnessX;

                    if (motorSign >= 0f)
                    {
                        float targetOmega = (targetRawSlip * tcsDenom + ctx.vx) / ctx.radius;
                        if (ctx.omega > targetOmega) ctx.omega = targetOmega;
                    }
                    else
                    {
                        float targetOmega = (-targetRawSlip * tcsDenom + ctx.vx) / ctx.radius;
                        if (ctx.omega < targetOmega) ctx.omega = targetOmega;
                    }

                    // Recalculate friction forces to match clamped omega
                    float tcsWheelSpeed = ctx.omega * ctx.radius;
                    float tcsRawSlipX = (tcsWheelSpeed - ctx.vx) * ctx.invDenomX;
                    float tcsScaledSlipX = tcsRawSlipX * ctx.effStiffnessX * lowSpeedSlipScaleX;
                    float tcsCombinedSlip = CombinedSlip(tcsScaledSlipX, scaledSlipY);

                    if (tcsCombinedSlip > ZERO_SLIP_GUARD)
                    {
                        float tcsCombinedMu = frictionPreset.EvaluateLUT(tcsCombinedSlip);
                        float tcsCombinedMuLat = frictionPreset.EvaluateLateralLUT(tcsCombinedSlip);
                        ComputeForces(tcsScaledSlipX, scaledSlipY, tcsCombinedMu, tcsCombinedMuLat, tcsCombinedSlip,
                            ctx.loadScaledX, ctx.loadScaledY, ctx.damageGrip, out ctx.forceX, out ctx.forceY);
                        ctx.slipRatio = tcsRawSlipX * ctx.effStiffnessX;

                        // Recalculate aligning moment to match updated forceY.
                        float tcsPeakSlipLat = frictionPreset.peakSlipLateral;
                        float tcsSlipNorm = tcsPeakSlipLat > 0.001f
                            ? WheelMathUtility.Clamp01(WheelMathUtility.Abs(scaledSlipY) / tcsPeakSlipLat)
                            : 0f;
                        float tcsTrailLoadFactor = ctx.loadNormalized > 0.01f ? Mathf.Sqrt(ctx.loadNormalized) : 0.1f;
                        float tcsTrailFactor = 1f - 2f * tcsSlipNorm * tcsSlipNorm;
                        if (tcsTrailFactor < -0.3f) tcsTrailFactor = -0.3f;
                        float tcsTrail = ctx.radius * (pneumaticTrailCoefficient * tcsTrailLoadFactor * tcsTrailFactor + mechanicalTrailCoefficient);
                        ctx.aligningMoment = ctx.forceY * tcsTrail;
                        ctx.mzTrail = tcsTrail;

                        // Update resisting torque to match TCS-adjusted forces (include brake component)
                        ctx.resistingTorque = -ctx.forceX * ctx.radius + finalBrakeTorque;
                    }
                }
            }

            // No slope force here: gravity acts on the rigidbody directly and slope-induced slip
            // already drives the friction response. Adding it explicitly would double-count.
        }

        public override void UpdateFriction(WheelController wc, float deltaTime)
        {
            // No preset means no curve to evaluate. Zero the outputs and leave rather than
            // dereferencing it once per substep.
            if (wc.activeFrictionPreset == null)
            {
                brokeStaticThisFrame = false;
                isStaticActive = false;
                wc.frictionForce = Vector3.zero;
                wc.frictionForceMagnitude = Vector2.zero;
                wc.frictionSlip = Vector2.zero;
                wc.absFrictionSlip = Vector2.zero;
                wc.counterTorque = 0f;
                wc.aligningMoment = 0f;
                wc.absActive = false;
                wc.tcsActive = false;
                wc.tcsCounterTorque = 0f;
                return;
            }

            brokeStaticThisFrame = false;

            if (deltaTime < Vehicle.SMALL_NUMBER) deltaTime = Vehicle.SMALL_NUMBER;

            // Cooldown drains in seconds, so the re-entry delay is the same at any solver rate
            if (staticReEntryCooldown > 0f) staticReEntryCooldown -= deltaTime;

            // Cache properties
            float wcLoad = wc.load;
            // Rating divides the load below. OnValidate only clamps it in the editor, and only
            // when the wheel has a target Rigidbody.
            float wcLoadRating = wc.loadRating > 0.1f ? wc.loadRating : 0.1f;

            // Load & capacity calculations. FastPow is exp(y*log(x)): a fully unloaded but still
            // grounded wheel with zero load sensitivity would evaluate 0 * -inf. No load, no capacity.
            float loadNormalized = wcLoad > 0f ? wcLoad / wcLoadRating : 0f;
            float loadScaledX = loadNormalized > 0f
                ? WheelMathUtility.FastPow(loadNormalized, loadSensitivity.x) * wcLoadRating : 0f;
            float loadScaledY = loadNormalized > 0f
                ? WheelMathUtility.FastPow(loadNormalized, loadSensitivity.y) * wcLoadRating : 0f;

            // Peak-slip shift with load: loaded tires peak at higher slip (softer, more progressive),
            // lightly loaded tires sharper. Inverse scale on slip stiffness, curve shape unchanged.
            float effStiffnessX = stiffness.x;
            float effStiffnessY = stiffness.y;
            if (loadPeakSlipShift > 0f)
            {
                float shiftLoadNorm = loadNormalized < 0.25f ? 0.25f : (loadNormalized > 2.5f ? 2.5f : loadNormalized);
                float slipShiftScale = 1f / (1f + loadPeakSlipShift * (shiftLoadNorm - 1f));
                effStiffnessX = stiffness.x * slipShiftScale;
                effStiffnessY = stiffness.y * slipShiftScale;
            }

            // stiffness is public and unranged. Zero makes the TCS target slip and the pre-impulse
            // omega cap infinite; negative points the tire force along the slip velocity, which
            // injects energy every substep.
            if (effStiffnessX < MIN_SLIP_STIFFNESS) effStiffnessX = MIN_SLIP_STIFFNESS;
            if (effStiffnessY < MIN_SLIP_STIFFNESS) effStiffnessY = MIN_SLIP_STIFFNESS;

            // True curve maxima, not the D parameter: for shape factor C <= 1 the Pacejka peak sits
            // below D and D-based capacity would inflate the ellipse/static-break/floor budgets.
            // Falls back to D while the LUTs are not generated (peakValue 0).
            var activePreset = wc.activeFrictionPreset;
            float peakMuLong = activePreset.peakValue > 0.001f ? activePreset.peakValue : activePreset.BCDE.z;
            float peakMuLat = activePreset.HasSeparateLateralCurve
                ? (activePreset.peakValueLateral > 0.001f ? activePreset.peakValueLateral : activePreset.BCDELateral.z)
                : peakMuLong;
            peakForce.x = peakMuLong * loadScaledX;
            peakForce.y = peakMuLat * loadScaledY;

            // Cache vectors
            float wcForwardX = wc.forward.x, wcForwardY = wc.forward.y, wcForwardZ = wc.forward.z;
            float wcRightX = wc.right.x, wcRightY = wc.right.y, wcRightZ = wc.right.z;
            float hitPointX = 0f, hitPointY = 0f, hitPointZ = 0f;
            float hitNormalX = 0f, hitNormalY = 0f, hitNormalZ = 0f;

            bool isGrounded = wc.isGrounded;

            if (isGrounded)
            {
                var hit = wc.wheelHit;
                // Use treadPosition, not hit.point: the anchor inside ProcessStaticFriction is set
                // to treadPosition, so a hit.point drift point leaves a vertical offset that, on a
                // pitched wc.forward, projects onto driftX as a spring spike on the first static substep.
                hitPointX = wc.treadPosition.x;
                hitPointY = wc.treadPosition.y;
                hitPointZ = wc.treadPosition.z;
                hitNormalX = hit.normal.x; hitNormalY = hit.normal.y; hitNormalZ = hit.normal.z;
            }

            // Camber thrust from chassis-relative camber, NOT world-space lean: chassis-vs-road
            // lean would double-count the MotorcycleModule's own lean thrust, and a chassis that
            // follows the banking needs no extra term anyway. Scaled by lateral peak mu so a
            // low-mu surface doesn't spend most of its lateral capacity on static camber.
            float camberThrustForce = 0.0f;
            if (isGrounded)
            {
                float camberRad = wc.camber * Mathf.Deg2Rad;
                float camberSin = Mathf.Sin(camberRad);
                float camberMuScale = peakMuLat < 1f ? peakMuLat : 1f;
                camberThrustForce = -camberSin * loadScaledY * camberMuScale;
            }

            if (isGrounded)
            {
                // Setup context for friction calculations. Inertia divides the angular acceleration
                // in the solver, and wheel.mass = 0 makes CalculateInertia return 0.
                float inertia = wc.wheel.inertia > MIN_INERTIA ? wc.wheel.inertia : MIN_INERTIA;
                float radius = wc.wheel.radius;
                Vector3 grav = WheelControllerManager.Gravity;
                float gravMag = WheelControllerManager.GravityMagnitude;
                float gravityMag = (gravMag > 1f) ? gravMag : 1f;
                // Load-floored mass for the static spring: keeps it stiff during transient lift-off
                // (terrain articulation, load transfer on platforms) where load dips below rated.
                // Without the floor kLong/kLat collapse and the wheel drifts before capacity-break trips.
                float springLoad = wcLoad > wcLoadRating * 0.25f ? wcLoad : wcLoadRating * 0.25f;
                float effectiveMassForSpring = springLoad / gravityMag;

                float safeRadius = radius > 0.01f ? radius : 0.3f;
                float lowSpeedAngVelThreshold = lowSpeedSurfaceThreshold / safeRadius;

                // Slope compensation
                float gravDotNormal = (grav.x * hitNormalX) + (grav.y * hitNormalY) + (grav.z * hitNormalZ);

                // True mass per wheel: load / |gravity . normal| corrects the cos(theta) underestimation
                // from load/g and uses actual per-wheel load (accounts for weight distribution)
                float absGravDotNormal = (gravDotNormal < 0) ? -gravDotNormal : gravDotNormal;
                if (absGravDotNormal < 1f) absGravDotNormal = 1f; // Clamp for extreme slopes (>~84 deg)
                float effectiveMassForSlope = wcLoad / absGravDotNormal;
                float slopeGravX = grav.x - gravDotNormal * hitNormalX;
                float slopeGravY = grav.y - gravDotNormal * hitNormalY;
                float slopeGravZ = grav.z - gravDotNormal * hitNormalZ;
                float slopeAccelForward = (slopeGravX * wcForwardX) + (slopeGravY * wcForwardY) + (slopeGravZ * wcForwardZ);
                float slopeAccelRight = (slopeGravX * wcRightX) + (slopeGravY * wcRightY) + (slopeGravZ * wcRightZ);
                float slopeForceX = -effectiveMassForSlope * slopeAccelForward;
                float slopeForceY = -effectiveMassForSlope * slopeAccelRight;

                // Velocity and slip setup
                float vx = wc.frictionSpeed.x, vy = wc.frictionSpeed.y;
                float absVx = (vx < 0) ? -vx : vx;
                float absVy = (vy < 0) ? -vy : vy;
                float combinedContactSpeed = Mathf.Sqrt(absVx * absVx + absVy * absVy);
                // sqrt(v^2 + eps^2) regularization: smooth, no hard-floor discontinuity, full capacity
                // at low speed. Load-adaptive eps: heavier wheels favor stability, lighter response.
                // Both denominators use contact speed so (slipX, slipY)/s tracks the slip direction; a
                // vx-only denomX inflates slipX in a 4WD off-throttle sideways slide and skates the car.
                float loadEpsFactor = loadNormalized > 0.01f ? Mathf.Sqrt(loadNormalized) : 0.1f;
                float epsX = slipDenominatorFloor * loadEpsFactor;
                float denomX = (float)System.Math.Sqrt(combinedContactSpeed * combinedContactSpeed + epsX * epsX);
                // Floors: at a standstill the denominator is eps alone, so a zero slipDenominatorFloor
                // leaves 0 and the slip becomes 0 * inf.
                if (denomX < 1e-4f) denomX = 1e-4f;
                float invDenomX = 1f / denomX;
                float epsY = slipDenominatorFloor * 0.5f * loadEpsFactor;
                float denomY = (float)System.Math.Sqrt(combinedContactSpeed * combinedContactSpeed + epsY * epsY);
                if (denomY < 1e-4f) denomY = 1e-4f;
                float invDenomY = 1f / denomY;

                // External torques (use effective rolling resistance including damage)
                float absBrakeTorque = (wc.brakeTorque < 0) ? -wc.brakeTorque : wc.brakeTorque;
                float effectiveRollingResistance = wc.EffectiveRollingResistanceTorque;
                float absRollingTorque = (effectiveRollingResistance < 0) ? -effectiveRollingResistance : effectiveRollingResistance;
                float totalBrakeInput = absBrakeTorque + absRollingTorque;

                float omega = wc.wheel.angularVelocity;
                // Static mode forces ctx.omega = 0 back into angularVelocity. Inside the hysteresis band
                // the chassis can still creep (~0.6 m/s default), so vx/radius is the correct rolling
                // estimate, not 0. The group's cascade wake-up resets this; per-wheel exits (capacity
                // break, surface change, wantsStatic short-circuit) don't, and Newton oscillates off a stale 0.
                if (isStaticActive) omega = vx / safeRadius;
                float omega_0 = omega;

                float motorImpulse = wc.motorTorque * deltaTime / inertia;
                // Cap pre-impulse at the peak-force-slip omega. Above it lies the descending-μ side
                // where step damping handles stability; below it is well-conditioned. Floor at the
                // 3× peak-slip window for very low v where denomX is small.
                float peakSlipOmega = 3f * wc.activeFrictionPreset.peakSlip / effStiffnessX * denomX / safeRadius;
                if (peakSlipOmega < 0.3f) peakSlipOmega = 0.3f;
                float peakForceOmega = (wc.activeFrictionPreset.peakSlip * denomX + absVx) / safeRadius;
                float adaptiveCap = (peakForceOmega > peakSlipOmega) ? peakForceOmega : peakSlipOmega;
                if (motorImpulse > adaptiveCap) motorImpulse = adaptiveCap;
                else if (motorImpulse < -adaptiveCap) motorImpulse = -adaptiveCap;
                omega += motorImpulse;

                // Unpowered moving wheel: bias omega toward pure rolling (vx/radius) so prior-substep
                // oscillation doesn't seed the next solve. Powered wheels use the motorImpulse cap
                // above; braking wheels skip it so it never fights deliberate slip targeting. Gated on
                // actual motion: parked wheels go to static friction below.
                float motorTorqueAbsInit = (wc.motorTorque < 0f) ? -wc.motorTorque : wc.motorTorque;
                if (motorTorqueAbsInit < MOTOR_TORQUE_DEADZONE
                    && absBrakeTorque < BRAKE_DEADZONE
                    && absVx > 0.05f)
                {
                    // dt-normalized pull (~0.1 per 5 ms substep) so bias doesn't scale with substep count
                    const float OMEGA_BIAS_TAU = 0.045f;
                    float omegaTarget = vx / safeRadius;
                    omega += (omegaTarget - omega) * (deltaTime / (deltaTime + OMEGA_BIAS_TAU));
                }

                // Static friction check
                float absOmega = (omega_0 < 0) ? -omega_0 : omega_0;
                float currentSpeedThreshold = isStaticActive
                    ? staticFrictionSpeedThreshold * staticFrictionHysteresis
                    : staticFrictionSpeedThreshold;
                bool wheelIsSlow = absOmega < lowSpeedAngVelThreshold;
                // Cooldown gate is <= 0, not == 0: staticFrictionCooldownFrames is an unranged int
                // and a negative seed never drains back up to zero, latching static off.
                bool wantsStatic = staticFrictionEnabled && wheelIsSlow && combinedContactSpeed < currentSpeedThreshold
                    && staticFrictionStrength > 0f && staticReEntryCooldown <= 0f;

                if (wantsStatic)
                {
                    // When motor drive exceeds brake, ProcessStaticFriction would enter and exit in the
                    // same substep, reseeding _prevForceX from near-zero clamped demand. Below 0.4 m/s
                    // that round trip repeats every ~3 substeps and saps ~20% of longitudinal force on a
                    // 0 to 1 m/s launch. Short-circuit so _prev carries the dynamic value across substeps.
                    // Compared against brake plus rolling resistance: torque below that cannot turn the
                    // wheel, and the driveline leaves a residual on driven wheels (diff wind-up, ~1e-7 Nm
                    // in neutral) that would otherwise bar static entry forever against a zero brake.
                    float absMotorTorque = (wc.motorTorque < 0f) ? -wc.motorTorque : wc.motorTorque;
                    // Hold intent (DemandGated + rig held at rest by a brake/handbrake): keep the hold
                    // even on an unbraked driven wheel, so handbrake+throttle holds still on a slope.
                    // Static absorbs the motor torque (omega locked), safe only while a brake co-holds;
                    // the group clears groupHoldIntent the moment the brake releases or the rig moves.
                    bool holdIntent = staticDriveBreakMode == StaticDriveBreakMode.DemandGated
                        && wc.rigidbodyGroup != null && wc.rigidbodyGroup.groupHoldIntent;
                    if (absMotorTorque > totalBrakeInput && !holdIntent)
                    {
                        wantsStatic = false;
                    }
                    // Synchronized fresh entry: the whole rigidbody must be at rest so all wheels
                    // transition on one substep and capture anchors from one pose. Per-wheel thresholds
                    // otherwise let them enter across substeps while decelerating (~9mm apart at
                    // 0.3 m/s × 6 substeps), leaving residual spring forces that net to drift.
                    // Also barred under group drive intent, where CheckEarlyWakeConditions breaks static
                    // every substep: an undriven wheel entering here would just pulse enter/break at the
                    // substep rate under throttle (the motor short-circuit above covers only driven wheels).
                    else if (!isStaticActive)
                    {
                        bool rbReadyForEntry = wc.rigidbodyGroup != null
                            && wc.rigidbodyGroup.rigidBodyReadyForStaticEntry
                            && !wc.rigidbodyGroup.groupDriveActive;
                        if (!rbReadyForEntry)
                        {
                            wantsStatic = false;
                        }
                    }
                }

                // Populate pooled context (avoids struct allocation per call)
                var sc = wc.stabilityControl;
                _ctx.wc = wc;
                _ctx.deltaTime = deltaTime;
                _ctx.effectiveMassForSlope = effectiveMassForSlope;
                _ctx.effectiveMassForSpring = effectiveMassForSpring;
                _ctx.vx = vx; _ctx.vy = vy; _ctx.absVx = absVx; _ctx.absVy = absVy;
                _ctx.invDenomX = invDenomX; _ctx.invDenomY = invDenomY;
                _ctx.totalBrakeInput = totalBrakeInput; _ctx.absBrakeTorque = absBrakeTorque; _ctx.absRollingTorque = absRollingTorque;
                _ctx.slopeForceX = slopeForceX; _ctx.slopeForceY = slopeForceY;
                _ctx.camberThrustForce = camberThrustForce;
                // Cache damage grip multiplier once per update
                float damageGrip = wc.DamageGripMultiplier;
                // Sliding-speed grip falloff: rubber mu decays with absolute slide velocity.
                // Slide speed from start-of-substep slip; folded into the grip multiplier so
                // forces, ellipse and static-break capacities all shrink together. ~0 when rolling.
                float slideGripFalloff = wc.activeFrictionPreset.slideGripFalloff;
                if (slideGripFalloff > 0f)
                {
                    float slipVelX = omega_0 * safeRadius - vx;
                    float slideSpeed = (float)System.Math.Sqrt(slipVelX * slipVelX + vy * vy);
                    float falloffSpeed = wc.activeFrictionPreset.slideGripFalloffSpeed;
                    if (falloffSpeed < 1f) falloffSpeed = 1f;
                    float slideRatio = slideSpeed / falloffSpeed;
                    if (slideRatio > 1f) slideRatio = 1f;
                    damageGrip *= 1f - slideGripFalloff * slideRatio;
                }
                // Camber away from optimal costs grip. Chassis-relative camber, same source as
                // camber thrust. Loss capped so extreme angles can't zero the tire out.
                if (camberGripFalloff > 0f)
                {
                    float camberDev = wc.camber - optimalCamber;
                    float camberLoss = camberGripFalloff * camberDev * camberDev;
                    if (camberLoss > 0.5f) camberLoss = 0.5f;
                    damageGrip *= 1f - camberLoss;
                }
                // Surface patchiness: deterministic spatial grip noise centered on the preset value,
                // so average grip is unchanged.
                float gripNoiseAmp = wc.activeFrictionPreset.gripNoiseAmplitude;
                if (gripNoiseAmp > 0f)
                {
                    float patch = wc.activeFrictionPreset.gripNoiseScale;
                    if (patch < 0.1f) patch = 0.1f;
                    float invPatch = 1f / patch;
                    float noise = WheelMathUtility.ValueNoise2D(hitPointX * invPatch, hitPointZ * invPatch);
                    damageGrip *= 1f + gripNoiseAmp * (noise - 0.5f);
                }
                _ctx.damageGrip = damageGrip;
                _ctx.maxLong = peakForce.x * grip.x * damageGrip; _ctx.maxLat = peakForce.y * grip.y * damageGrip;
                _ctx.loadScaledX = loadScaledX; _ctx.loadScaledY = loadScaledY;
                _ctx.loadNormalized = loadNormalized;
                _ctx.effStiffnessX = effStiffnessX; _ctx.effStiffnessY = effStiffnessY;
                _ctx.inertia = inertia; _ctx.radius = safeRadius;
                _ctx.lowSpeedAngVelThreshold = lowSpeedAngVelThreshold;
                _ctx.hitPointX = hitPointX; _ctx.hitPointY = hitPointY; _ctx.hitPointZ = hitPointZ;
                _ctx.wcForwardX = wcForwardX; _ctx.wcForwardY = wcForwardY; _ctx.wcForwardZ = wcForwardZ;
                _ctx.wcRightX = wcRightX; _ctx.wcRightY = wcRightY; _ctx.wcRightZ = wcRightZ;
                _ctx.omega = omega; _ctx.omega_0 = omega_0;
                // ABS/TCS settings
                _ctx.absEnabled = sc.absEnabled;
                _ctx.absSlipThreshold = sc.absSlipThreshold;
                _ctx.absSlipRange = sc.absSlipRange;
                _ctx.tcsEnabled = sc.tcsEnabled;
                _ctx.tcsSlipThreshold = sc.tcsSlipThreshold;
                // Reset outputs
                _ctx.forceX = 0f; _ctx.forceY = 0f;
                _ctx.resistingTorque = 0f;
                _ctx.appliedBrakeTorque = 0f;
                _ctx.slipRatio = 0f; _ctx.slipAngle = 0f;
                _ctx.aligningMoment = 0f;
                _ctx.mzTrail = 0f;
                _ctx.absActive = false; _ctx.tcsActive = false;

                // Process friction
                bool processedAsStatic = wantsStatic && ProcessStaticFriction(ref _ctx);
                if (!processedAsStatic)
                {
                    ProcessDynamicFriction(ref _ctx);
                }
                else
                {
                    // Anchored wheel has no slip; lateral deflection rebuilds over the relaxation
                    // length on exit instead of starting from stale pre-static slip.
                    _laggedSlipY = 0f;

                    // A held tire carries full pneumatic trail. Without this Mz stays 0 through the
                    // static gate and FFB steps discontinuously at crawl speed.
                    float staticTrailLoadFactor = _ctx.loadNormalized > 0.01f ? Mathf.Sqrt(_ctx.loadNormalized) : 0.1f;
                    _ctx.mzTrail = _ctx.radius * (pneumaticTrailCoefficient * staticTrailLoadFactor + mechanicalTrailCoefficient);
                    _ctx.aligningMoment = _ctx.forceY * _ctx.mzTrail;
                }

                // Relaxation length filter: smooths force build-up over tire travel. Blended out near
                // static-friction speed for slope-hold response, forced full-on when brake-locked at low
                // speed: the one regime where the undamped lateral path sign-flip limit cycles in
                // saturated Pacejka and pins the chassis above the entry gate.
                if (!processedAsStatic)
                {
                    float effectiveSpeed = combinedContactSpeed > 1f ? combinedContactSpeed : 1f;
                    // Lengths floored: non-positive turns the filter from a contraction into an
                    // amplifier that runs away over successive substeps.
                    float relaxLenX = relaxationLengthX > 1e-3f ? relaxationLengthX : 1e-3f;
                    float relaxLenY = relaxationLengthY > 1e-3f ? relaxationLengthY : 1e-3f;
                    float alphaX = 1f - (float)System.Math.Exp(-effectiveSpeed * deltaTime / relaxLenX);
                    float alphaY = 1f - (float)System.Math.Exp(-effectiveSpeed * deltaTime / relaxLenY);

                    float filteredFx = _prevForceX + (_ctx.forceX - _prevForceX) * alphaX;
                    float filteredFy = _prevForceY + (_ctx.forceY - _prevForceY) * alphaY;

                    // Blend out relaxation near static friction to preserve slope holding
                    float staticSpeedRef = SafeStaticSpeedThreshold;
                    float rBlend = (combinedContactSpeed - staticSpeedRef)
                                 / (staticSpeedRef * 2f);
                    rBlend = (rBlend < 0f) ? 0f : (rBlend > 1f ? 1f : rBlend);
                    float relaxSmooth = rBlend * rBlend * rBlend * (rBlend * (6f * rBlend - 15f) + 10f);

                    // Floor keeps a little filter weight below the static-entry speed so a static-to-
                    // dynamic handoff and solver noise don't land as a raw single-substep impulse.
                    const float LOW_SPEED_FILTER_FLOOR = 0.25f;
                    float relaxBlendX = relaxSmooth < LOW_SPEED_FILTER_FLOOR ? LOW_SPEED_FILTER_FLOOR : relaxSmooth;
                    // Lateral steady-state lag lives in slip space (ProcessDynamicFriction), so the
                    // Y force filter is protection-only: low-speed floor fading to zero at speed.
                    float relaxBlendY = (1f - relaxSmooth) * LOW_SPEED_FILTER_FLOOR;

                    // Stuck-regime override: brake-locked below the static-friction speed is the
                    // sign of the sub-frame limit cycle, so apply full filtering. Other low-speed
                    // cases (rest, slope climb, gentle braking) keep the regular blend-out.
                    if (_wheelLockedThisStep && combinedContactSpeed < staticSpeedRef)
                    {
                        relaxBlendX = 1f;
                        relaxBlendY = 1f;
                    }

                    // Sign-flip detection: the non-locked free-rolling diagonal-drift case where a
                    // saturated Pacejka force alternates sign per substep. Compares raw vs raw (this
                    // output vs the previous substep's pre-filter output); filtered _prevForceX/Y
                    // self-suppresses below 0.5×capacity at low speed and misses the ±saturation flip.
                    float rawForceX = _ctx.forceX;
                    float rawForceY = _ctx.forceY;
                    float capLongSat = (_ctx.maxLong > 1f) ? _ctx.maxLong : 1f;
                    float capLatSat = (_ctx.maxLat > 1f) ? _ctx.maxLat : 1f;
                    float absCurX = (rawForceX < 0f) ? -rawForceX : rawForceX;
                    float absCurY = (rawForceY < 0f) ? -rawForceY : rawForceY;
                    float absPrevRawX = (_prevRawForceX < 0f) ? -_prevRawForceX : _prevRawForceX;
                    float absPrevRawY = (_prevRawForceY < 0f) ? -_prevRawForceY : _prevRawForceY;
                    bool xSignFlip = (_prevRawForceX * rawForceX) < 0f
                                     && absCurX > 0.5f * capLongSat && absPrevRawX > 0.5f * capLongSat;
                    bool ySignFlip = (_prevRawForceY * rawForceY) < 0f
                                     && absCurY > 0.5f * capLatSat && absPrevRawY > 0.5f * capLatSat;
                    if (xSignFlip) relaxBlendX = 1f;
                    if (ySignFlip) relaxBlendY = 1f;

                    _ctx.forceX = rawForceX + (filteredFx - rawForceX) * relaxBlendX;
                    _ctx.forceY = rawForceY + (filteredFy - rawForceY) * relaxBlendY;
                    _prevRawForceX = rawForceX;
                    _prevRawForceY = rawForceY;
                    _prevForceX = filteredFx;
                    _prevForceY = filteredFy;
                }

                // Low-speed lateral grip floor: fill lateral force toward the slope-hold force (what
                // static applies) up to a fraction of grip instead of waiting for slip to build over the
                // slide. Closes the static-to-dynamic cliff that slides the car downhill. Only fills a
                // deficit in the resisting direction; never cuts an already-larger dynamic force.
                if (!processedAsStatic && lowSpeedLateralGripFloor > 0f
                    && combinedContactSpeed < SafeStaticSpeedThreshold * 2f)
                {
                    float capY = lowSpeedLateralGripFloor * _ctx.maxLat;
                    float holdY = _ctx.slopeForceY;
                    if (holdY > capY) holdY = capY;
                    else if (holdY < -capY) holdY = -capY;
                    float curY = _ctx.forceY;
                    // Same sign and strictly larger in magnitude. A signed comparison would read a zero
                    // hold (flat ground) as a positive target and bleed negative lateral force toward
                    // zero while leaving positive force untouched.
                    float absHoldY = holdY < 0f ? -holdY : holdY;
                    float absCurY = curY < 0f ? -curY : curY;
                    bool fillsDeficit = holdY * curY >= 0f && absHoldY > absCurY;
                    if (fillsDeficit)
                    {
                        float fb = combinedContactSpeed / (SafeStaticSpeedThreshold * 2f);
                        fb = fb < 0f ? 0f : (fb > 1f ? 1f : fb);
                        float wB1 = 1f - (fb * fb * fb * (fb * (6f * fb - 15f) + 10f));
                        _ctx.forceY = curY + (holdY - curY) * wB1;
                    }
                }

                // Include camber thrust and clamp combined force to friction ellipse
                if (!processedAsStatic)
                {
                    float maxLat = _ctx.maxLat;
                    // Cap camber to remaining lateral capacity. Otherwise camber thrust pushes forceY
                    // past maxLat and the ellipse clamp below scales both X and Y, cutting longitudinal
                    // force purely from vertical camber.
                    if (maxLat > 0f)
                    {
                        float upperBound = maxLat - _ctx.forceY;
                        float lowerBound = -maxLat - _ctx.forceY;
                        if (camberThrustForce > upperBound) camberThrustForce = upperBound;
                        else if (camberThrustForce < lowerBound) camberThrustForce = lowerBound;
                    }
                    _ctx.forceY += camberThrustForce;

                    float maxLong = _ctx.maxLong;
                    if (maxLong > 0f && maxLat > 0f)
                    {
                        float normFx = _ctx.forceX / maxLong;
                        float normFy = _ctx.forceY / maxLat;
                        float ellipseMag = normFx * normFx + normFy * normFy;
                        if (ellipseMag > 1f)
                        {
                            float scale = 1f / (float)System.Math.Sqrt(ellipseMag);
                            float symFx = _ctx.forceX * scale;
                            float symFy = _ctx.forceY * scale;
                            // Lateral priority for a locked/near-stationary wheel: keep lateral grip
                            // (cross-slope hold), give longitudinal the rest of the ellipse budget. Cutting
                            // both equally spends a handbrake-locked wheel's grip on brake reaction.
                            bool lowOrLocked = _wheelLockedThisStep
                                || combinedContactSpeed < SafeStaticSpeedThreshold;
                            if (ellipseLateralPriority > 0f && lowOrLocked)
                            {
                                float priFy = _ctx.forceY > maxLat ? maxLat
                                            : (_ctx.forceY < -maxLat ? -maxLat : _ctx.forceY);
                                float fyNorm = priFy / maxLat;
                                float xBudgetSq = 1f - fyNorm * fyNorm;
                                float xBudget = maxLong * (float)System.Math.Sqrt(xBudgetSq > 0f ? xBudgetSq : 0f);
                                float priFx = _ctx.forceX > xBudget ? xBudget
                                            : (_ctx.forceX < -xBudget ? -xBudget : _ctx.forceX);
                                _ctx.forceX = symFx + (priFx - symFx) * ellipseLateralPriority;
                                _ctx.forceY = symFy + (priFy - symFy) * ellipseLateralPriority;
                            }
                            else
                            {
                                _ctx.forceX = symFx;
                                _ctx.forceY = symFy;
                            }
                        }
                    }
                    else
                    {
                        // A zero-capacity axis cannot carry force or retain force history.
                        if (maxLong > 0f)
                        {
                            _ctx.forceX = Mathf.Clamp(_ctx.forceX, -maxLong, maxLong);
                        }
                        else
                        {
                            _ctx.forceX = 0f;
                            _prevForceX = 0f;
                            _prevRawForceX = 0f;
                        }

                        if (maxLat > 0f)
                        {
                            _ctx.forceY = Mathf.Clamp(_ctx.forceY, -maxLat, maxLat);
                        }
                        else
                        {
                            _ctx.forceY = 0f;
                            _prevForceY = 0f;
                            _prevRawForceY = 0f;
                        }
                    }

                    // Mz so far tracks the raw solver forceY; rebuild it from the post-filter/floor/
                    // camber/ellipse value so FFB matches the lateral force actually applied. Plow
                    // below is bulldozing, not patch shear, so it stays out.
                    _ctx.aligningMoment = _ctx.forceY * _ctx.mzTrail;

                    // Same for the patch reaction: the wheel and the chassis must exchange the same
                    // impulse, so take it from the force that is actually applied rather than the
                    // pre-filter solver output. Sinkage drag below is body-only and stays out of it.
                    _ctx.resistingTorque = -_ctx.forceX * _ctx.radius + _ctx.appliedBrakeTorque;
                }

                // Soft-surface sinkage: longitudinal drag and lateral plow from displaced material.
                // Outside the ellipse on purpose, bulldozing resistance is not mu-capped. Linear
                // speed ramps fade both to zero at rest.
                if (!processedAsStatic)
                {
                    var sinkPreset = wc.activeFrictionPreset;
                    if (sinkPreset.surfaceDrag > 0f)
                    {
                        float dragRamp = absVx / SURFACE_DRAG_FULL_SPEED;
                        if (dragRamp > 1f) dragRamp = 1f;
                        _ctx.forceX -= (vx >= 0f ? 1f : -1f) * sinkPreset.surfaceDrag * wcLoad * dragRamp;
                    }
                    if (sinkPreset.lateralPlow > 0f)
                    {
                        float plowRamp = absVy / LATERAL_PLOW_FULL_SPEED;
                        if (plowRamp > 1f) plowRamp = 1f;
                        _ctx.forceY -= (vy >= 0f ? 1f : -1f) * sinkPreset.lateralPlow * wcLoad * plowRamp;
                    }
                }

                // Apply results
                wc.wheel.angularVelocity = _ctx.omega;
                wc.frictionForceMagnitude.x = _ctx.forceX;
                wc.frictionForceMagnitude.y = _ctx.forceY;
                wc.counterTorque = _ctx.resistingTorque;

                wc.frictionSlip.x = (_ctx.slipRatio < -5f) ? -5f : (_ctx.slipRatio > 5f ? 5f : _ctx.slipRatio);
                wc.frictionSlip.y = (_ctx.slipAngle < -5f) ? -5f : (_ctx.slipAngle > 5f ? 5f : _ctx.slipAngle);
                wc.absFrictionSlip.x = wc.frictionSlip.x < 0f ? -wc.frictionSlip.x : wc.frictionSlip.x;
                wc.absFrictionSlip.y = wc.frictionSlip.y < 0f ? -wc.frictionSlip.y : wc.frictionSlip.y;
                wc.aligningMoment = _ctx.aligningMoment;

                // Slip integrated over contact time, for wear and any other consumer that samples
                // slower than the substep rate. Point-sampling frictionSlip at 10 Hz aliases a
                // signal the solver rewrites every substep and beats against the ABS pulse.
                slipTimeIntegral.x += wc.absFrictionSlip.x * deltaTime;
                slipTimeIntegral.y += wc.absFrictionSlip.y * deltaTime;

                // Apply ABS/TCS state for telemetry
                wc.absActive = _ctx.absActive;
                wc.tcsActive = _ctx.tcsActive;
                wc.tcsCounterTorque = 0f; // Slip limiting doesn't use counter-torque
            }
            else
            {
                // NOT GROUNDED - update angular velocity based on torques only
                wc.IntegrateFreeWheelSpin(deltaTime);
                wc.frictionForceMagnitude = Vector2.zero;
                wc.frictionSlip = Vector2.zero;
                wc.counterTorque = 0f;
                wc.aligningMoment = 0f;
                isStaticActive = false;

                // Reset ABS/TCS state and relaxation filter when airborne
                wc.absActive = false;
                wc.tcsActive = false;
                wc.tcsCounterTorque = 0f;
                _prevForceX = 0f;
                _prevForceY = 0f;
                _prevRawForceX = 0f;
                _prevRawForceY = 0f;
                _laggedSlipY = 0f;
                _absPulseTimer = 0f;
                _absHeldModifier = 1f;
            }

            // Final transform to world space
            float magX = wc.frictionForceMagnitude.x;
            float magY = wc.frictionForceMagnitude.y;
            wc.frictionForce.x = (wcRightX * magY) + (wcForwardX * magX);
            wc.frictionForce.y = (wcRightY * magY) + (wcForwardY * magX);
            wc.frictionForce.z = (wcRightZ * magY) + (wcForwardZ * magX);
        }
    }
}

#if UNITY_EDITOR
namespace NWH.WheelController3D
{
    using UnityEditor;

    /// <inheritdoc />
    [CustomEditor(typeof(StandardFriction))]
    [CanEditMultipleObjects]
    public partial class StandardFrictionEditor : WheelController3DNUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            int tabIndex = drawer.HorizontalToolbar("standardFrictionMenu",
                                                    new[] { "Dynamic Friction", "Static Friction", "Advanced" },
                                                    true,
                                                    true);

            if (tabIndex == 0)
            {
                drawer.BeginSubsection("Friction Circle");
                drawer.Info("Controls the interaction between longitudinal and lateral forces.");
                drawer.EndSubsection();

                drawer.BeginSubsection("Grip & Stiffness");
                drawer.Field("grip");
                drawer.Field("stiffness");
                drawer.Field("frictionEllipticity");
                drawer.Field("ellipseLateralPriority", true, null, "Lateral Priority (Low Speed)");
                drawer.EndSubsection();

                drawer.BeginSubsection("Load Factor");
                drawer.Field("loadSensitivity");
                drawer.Field("loadPeakSlipShift", true, null, "Peak Slip Load Shift");
                drawer.EndSubsection();

                drawer.BeginSubsection("Camber");
                drawer.Field("optimalCamber", true, "deg", "Optimal Camber");
                drawer.Field("camberGripFalloff", true, "/deg²", "Grip Falloff");
                drawer.EndSubsection();

                drawer.BeginSubsection("Tire Response");
                drawer.Info("Controls how quickly tire forces build up. Smooths grip transitions.");
                drawer.Field("relaxationLengthX", true, "m", "Longitudinal Relaxation");
                drawer.Field("relaxationLengthY", true, "m", "Lateral Relaxation");
                drawer.EndSubsection();
            }
            else if (tabIndex == 1)
            {
                drawer.BeginSubsection("Static Friction Setup");
                drawer.Info("Anchors the wheel to a world position to prevent drift when stopped.");

                drawer.Field("staticFrictionEnabled", true, null, "Enabled");
                drawer.Field("staticFrictionStrength", true, null, "Strength");
                drawer.Field("staticFrictionSpeedThreshold", true, "m/s", "Entry Speed Limit");
                drawer.Field("staticFrictionHysteresis", true, "x", "Exit Speed Multiplier");
                drawer.Field("staticFrictionDamping", true, null, "Damping (1.0 = Critical)");
                drawer.Field("staticFrictionAnchorRelaxRate", true, null, "Anchor Relax Rate");
                drawer.EndSubsection();
                
                drawer.BeginSubsection("Break Threshold");
                drawer.Info("Controls when the static friction 'gives up' and lets the tire slide.");
                drawer.Field("staticBreakThreshold", true, "x Grip", "Break Threshold");
                drawer.Field("unpoweredBreakThreshold", true, "x Grip", "Unpowered Break (Trailers)");
                drawer.Field("staticDriveBreakMode", true, null, "Drive Break Mode");
                drawer.Field("staticFrictionCooldownFrames", true, "x 5 ms", "Re-Entry Cooldown");
                drawer.EndSubsection();
            }
            else if (tabIndex == 2)
            {
                drawer.BeginSubsection("Simulation Settings");
                drawer.Info("Semi-implicit Newton solver. Typically 2-3 iterations, capped by Max Iterations.");
                drawer.EndSubsection();

                drawer.BeginSubsection("Advanced Coefficients");

                drawer.Label("Static Friction Spring");
                drawer.Field("staticLongitudinalStiffness", true, null, "Long Stiffness");
                drawer.Field("staticLateralStiffness", true, "x", "Lat Stiffness Multiplier");

                drawer.Label("Low Speed Threshold");
                drawer.Field("lowSpeedSurfaceThreshold", true, "m/s", "Surface Lock Speed");

                drawer.Label("Low-Speed Transition");
                drawer.Field("lowSpeedSlipRampEnd", true, "m/s", "Full Force Speed");
                drawer.Field("lowSpeedSlipMinScale", true, null, "Min Force Scale");
                drawer.Field("lateralLowSpeedMinScale", true, null, "Lateral Min Scale");
                drawer.Field("lowSpeedLateralGripFloor", true, null, "Lateral Grip Floor");
                drawer.Field("lowSpeedLateralSlipAtPeak", true, null, "Lateral Slip At Peak");

                drawer.EndSubsection();

                drawer.BeginSubsection("Solver Settings");

                drawer.Field("maxSolverIterations", true, "iter", "Max Iterations");
                drawer.Field("solverConvergenceThreshold", true, null, "Convergence Threshold");
                drawer.Field("slipDenominatorFloor", true, "m/s", "Slip Regularization Eps");
                drawer.Field("brakeBlendThreshold", true, "rad/s", "Brake Blend Threshold");
                drawer.Field("brakeLockThreshold", true, "Nm", "Brake Lock Threshold");
                drawer.Field("absPulseInterval", true, "s", "ABS Pulse Interval");
                drawer.Field("pneumaticTrailCoefficient", true, "x radius", "Pneumatic Trail");
                drawer.Field("mechanicalTrailCoefficient", true, "x radius", "Mechanical Trail");

                drawer.EndSubsection();
            }

            drawer.EndEditor(this);
            return true;
        }

        public override bool UseDefaultMargins()
        {
            return false;
        }
    }
}
#endif
