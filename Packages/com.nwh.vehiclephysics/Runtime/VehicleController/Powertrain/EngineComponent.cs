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
using NWH.Common.Utility;
using NWH.Common.Vehicles;
using NWH.WheelController3D;
using UnityEngine;
using UnityEngine.Events;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.Powertrain
{
    /// <summary>
    /// Simulates internal combustion engines (ICE) or electric motors. Supplies drivetrain
    /// power based on throttle input, RPM, and power curves.
    /// </summary>
    /// <remarks>
    /// Output power is powerCurve sampled at normalized RPM, times maxPower, times the product of
    /// every powerModifiers callback. ICE needs ignition and a starter, stalls below stallRPM and
    /// holds idleRPM through the idle governor; Electric has no starter, cannot stall and runs in
    /// both directions.
    /// </remarks>
    [Serializable]
    public partial class EngineComponent : PowertrainComponent
    {
        /// <summary>
        /// Delegate for a function that calculates engine output torque.
        /// </summary>
        public delegate float CalculateTorque(float angularVelocity, float dt);

        /// <summary>
        /// Delegate for a function that checks if the engine can run.
        /// </summary>
        public delegate bool CanRunModifier();

        /// <summary>
        /// Delegate for a function that modifies engine power.
        /// </summary>
        public delegate float PowerModifier(float DeltaTime);

        /// <summary>
        /// Type of engine simulation to use, affecting starting behavior, stalling, and torque characteristics.
        /// </summary>
        /// <remarks>
        /// ICE has a starter, idle control and stalls below stallRPM. Electric has none of those and
        /// runs in both directions.
        /// </remarks>
        public enum EngineType
        {
            /// <summary>Internal Combustion Engine with starter, idle, and stalling behavior</summary>
            ICE,
            /// <summary>Electric motor with instant torque and bidirectional operation</summary>
            Electric,
        }

        /// <summary>
        /// Conversion factor from RPM to angular velocity in rad/s (2π/60).
        /// </summary>
        public const float RPM_TO_ANGULAR_VELOCITY = 0.10471975511966f;

        /// <summary>
        /// Conversion factor from watts to kilowatts (1/1000).
        /// </summary>
        public const float WATTS_TO_KILOWATTS = 0.001f;

        /// <summary>
        /// Minimum angular velocity for electric motor torque calculations (~95 RPM).
        /// Prevents division by very small values near zero RPM.
        /// </summary>
        private const float MIN_ELECTRIC_ANGULAR_VELOCITY = 10f;

        /// <summary>
        /// Same divisor floor for the ICE power-curve conversion. Below stallRPM on any sane
        /// configuration, so it only bounds the 1/w divergence of a curve with a non-zero intercept.
        /// </summary>
        private const float MIN_ICE_ANGULAR_VELOCITY = 10f;

        /// <summary>
        /// Electric motor base speed as a fraction of the rev limiter. Below it the motor is in its
        /// constant-torque region, above it in constant power.
        /// </summary>
        private const float ELECTRIC_BASE_SPEED_FRACTION = 0.25f;

        /// <summary>
        /// Upper bound on the reflected-inertia scaling applied to starter torque. With the clutch
        /// open the ratio is ~1; unbounded it lets the starter out-crank any coupled load.
        /// </summary>
        private const float MAX_STARTER_INERTIA_RATIO = 2f;

        /// <summary>
        /// Time constant (s) of the soft rev limiter's overshoot decay. Sets the steady-state
        /// overshoot independently of the substep size.
        /// </summary>
        private const float REV_LIMITER_TIME_CONSTANT = 0.02f;

        /// <summary>
        /// Minimum allowed rev limiter RPM to prevent division by zero in physics calculations.
        /// </summary>
        public const float MIN_REV_LIMITER_RPM = 100f;

        /// <summary>
        /// Upper bound on the idle governor's integral accumulator. Caps its steady-state throttle
        /// contribution (IDLE_INTEGRAL_MAX * kI) and provides anti-windup.
        /// </summary>
        private const float IDLE_INTEGRAL_MAX = 1f;

        /// <summary>
        /// Rate (1/s) at which the idle governor's integrator bleeds toward zero while RPM is outside
        /// the idle band, so it does not dump accumulated throttle when idle is re-entered.
        /// </summary>
        private const float IDLE_INTEGRAL_BLEED_RATE = 5f;

        /// <summary>
        /// Enables automatic engine starting when throttle input is detected.
        /// Only applies to ICE engines - electric motors don't require starting.
        /// </summary>
        /// <remarks>
        /// Throttle on a stopped ICE engine engages the starter for startDuration, so no separate
        /// ignition input is needed. Turn it off for manual ignition or race start procedures.
        /// </remarks>
        [Tooltip("If true, the starter runs for [starterRunTime] seconds if the engine receives any throttle input.")]
        public bool autoStartOnThrottle = true;

        /// <summary>
        /// Custom delegate for calculating engine torque output.
        /// </summary>
        /// <remarks>
        /// Defaults to CalculateTorqueICE or CalculateTorqueElectric depending on engineType.
        /// Assign to replace the torque model outright.
        /// </remarks>
        [Tooltip("Assign your own delegate to use a different type of torque calculation.")]
        public CalculateTorque calculateTorqueDelegate;

        /// <summary>
        /// Engine parasitic losses as a percentage of maximum power, ranging from 0 (no losses) to 1 (100% loss).
        /// </summary>
        /// <remarks>
        /// Covers friction, pumping and accessory drag. Higher values give stronger engine braking
        /// and a slower coast-down.
        /// </remarks>
        [Range(0, 1)]
        [Tooltip(
            "Loss power (pumping, friction losses) is calculated as the percentage of maxPower.\r\nShould be between 0 and 1 (100%).")]
        public float engineLossPercent = 0.25f;

        /// <summary>
        /// Rate (1/s) at which the throttle-position loss factor approaches its target. Higher = snappier engine-braking transition off-throttle.
        /// </summary>
        [Range(0.5f, 50f)]
        [Tooltip("Rate (1/s) at which the throttle-position loss factor approaches its target. The pumping-loss curve jumps ~20x when throttle is fully released, which propagates through a locked diff to wheels as a sudden negative torque step that destabilises the free-rolling friction solver. Smoothing across frames keeps the engine-drag transition gradual. Default 8 = ~0.125s time constant (perceptually instant). Raise toward 20+ if engine braking feels soggy.")]
        public float throttleLossFactorResponseRate = 8f;

        /// <summary>
        /// How strongly off-throttle engine-braking torque rises with RPM (0-1). At 0, drag torque is
        /// roughly constant across the rev range (original behaviour). At 1, drag torque grows linearly
        /// with RPM, approximating real engine friction/pumping (FMEP) which increases with engine speed.
        /// </summary>
        [Range(0f, 1f)]
        [Tooltip("How strongly off-throttle engine braking rises with RPM. 0 = constant drag torque across the rev range (original behaviour, presets unchanged). 1 = drag torque grows linearly with RPM, matching the rising friction/pumping of a real engine, so engine braking is stronger near the redline.")]
        public float engineBrakingRpmRise = 0f;


        /// <summary>
        /// Position of the exhaust in local space relative to the vehicle transform.
        /// </summary>
        /// <remarks>
        /// Drives exhaust particles and sound positioning. Shown as a gizmo when gizmos are on.
        /// </remarks>
        [Tooltip("Position of the exhaust relative to the vehicle. Turn on gizmos to see the marker.")]
        public Vector3 exhaustPosition = new(0f, 0.1f, -2f);

        /// <summary>
        /// Engine type. ICE (Internal Combustion Engine) supports features such as starter, stalling, etc.
        /// Electric engine (motor) can run in reverse, cannot be stalled and does not use starter.
        /// </summary>
        [Tooltip(
            "Engine type. ICE (Internal Combustion Engine) supports features such as starter, stalling, etc.\r\nElectric engine (motor) can run in reverse, can not be stalled and does not use starter.")]
        [ShowInTelemetry]
        public EngineType engineType = EngineType.ICE;

        /// <summary>
        /// If true, the engine will be started immediately, without running the starter, when the vehicle is enabled.
        /// Sets engine angular velocity to idle angular velocity.
        /// </summary>
        [Tooltip(
            "If true the engine will be started immediately, without running the starter, when the vehicle is enabled.\r\nSets engine angular velocity to idle angular velocity.")]
        public bool flyingStartEnabled;

        /// <summary>
        /// Turbocharger or supercharger.
        /// </summary>
        [Tooltip("Turbocharger or supercharger.")]
        public ForcedInduction forcedInduction = new();

        /// <summary>
        /// Power generated by the engine in kW
        /// </summary>
        [ShowInTelemetry(min: 0f, max: 500f, format: "0.0", unit: "kW")]
        [NonSerialized]
        [Tooltip("Power generated by the engine in kW")]
        public float generatedPower;

        /// <summary>
        /// Gross combustion/motor power this substep (kW), before losses/starter. Used for engine load.
        /// </summary>
        private float _grossOutputPowerKW;

        /// <summary>
        /// Target idle RPM that the idle control system maintains when the engine is running with no throttle input.
        /// </summary>
        /// <remarks>
        /// The idle governor trims throttle to hold this RPM. ICE only; electric motors can sit at 0 RPM.
        /// Keep it well above stallRPM or the engine stalls during normal idle.
        /// </remarks>
        [SerializeField]
        [Tooltip("RPM at which idler circuit will try to keep RPMs when there is no input.")]
        public float idleRPM = 900;

        /// <summary>
        /// Ignition switch state. When false, the engine cannot generate power even if running.
        /// </summary>
        /// <remarks>
        /// Prefer StartEngine() and StopEngine() over writing this field, they also fire the events
        /// and reset the starter state.
        /// </remarks>
        public bool ignition = true;

        /// <summary>
        /// Peak engine power in kilowatts (kW), produced at optimal RPM.
        /// </summary>
        /// <remarks>
        /// Multiplied by the powerCurve coefficient to get instantaneous power at a given RPM.
        /// </remarks>
        [ShowInSettings("Max. Power", 20, 400, 10)]
        [Tooltip("Maximum engine power in [kW].")]
        public float maxPower = 120;

        /// <summary>
        /// Called when engine hits rev limiter.
        /// </summary>
        [Tooltip("Called when engine hits rev limiter.")]
        public UnityEvent onRevLimiter = new();

        /// <summary>
        /// Called when engine is started.
        /// </summary>
        [Tooltip("Called when engine is started.")]
        public UnityEvent onStart = new();

        /// <summary>
        /// Called when engine is stopped.
        /// </summary>
        [Tooltip("Called when engine is stopped.")]
        public UnityEvent onStop = new();

        /// <summary>
        /// Power curve with RPM range [0,1] on the X axis and power coefficient [0,1] on Y axis.
        /// Both values are represented as percentages and should be in the 0 to 1 range.
        /// Power coefficient is multiplied by maxPower to get the final power at a given RPM.
        /// </summary>
        [Tooltip(
            "Power curve with RPM range [0,1] on the X axis and power coefficient [0,1] on Y axis.\r\nBoth values are represented as percentages and should be in 0 to 1 range.\r\nPower coefficient is multiplied by maxPower to get the final power at given RPM.")]
        public AnimationCurve powerCurve;

        /// <summary>
        /// List of callbacks that influence engine power. Examples would be traction control that
        /// reduces power (returns less than 1) or forced induction which increases power (returns more than 1).
        /// Can also be used by modules to reduce engine power in certain situations.
        /// The final power modifier value is calculated by multiplying return values of all callbacks.
        /// </summary>
        [Tooltip(
            "List of callbacks that influence engine power. Examples would be traction control which\r\nreduces power (returns less than 1) or forced induction which increases power (returns more than 1).\r\nCan also be used by modules to reduce engine power in certain situations.\r\nFinal power modifier value is calculated by multiplying return values of all callbacks.")]
        [NonSerialized]
        public List<PowerModifier> powerModifiers = new();

        /// <summary>
        /// Is the engine currently hitting the rev limiter?
        /// </summary>
        [NonSerialized]
        [ShowInTelemetry]
        [Tooltip("Is the engine currently hitting the rev limiter?")]
        public bool revLimiterActive;

        /// <summary>
        /// If engine RPM rises above revLimiterRPM, how long should fuel cutoff last?
        /// Higher values make hitting rev limiter more rough and choppy.
        /// </summary>
        [Tooltip(
            "If engine RPM rises above revLimiterRPM, how long should fuel cutoff last?\r\nHigher values make hitting rev limiter more rough and choppy.")]
        public float revLimiterCutoffDuration = 0.05f;

        /// <summary>
        /// Engine RPM at which rev limiter activates.
        /// </summary>
        [Tooltip("Engine RPM at which rev limiter activates.")]
        public float revLimiterRPM = 4700;

        /// <summary>
        /// List of callbacks that influence if the engine can run. All modifiers have to return true for the engine to run.
        /// </summary>
        [NonSerialized]
        [Tooltip(
            "List of callbacks that influence if the engine can run. All modifiers have to return true for the engine to run.")]
        public List<CanRunModifier> runModifiers = new();

        /// <summary>
        /// Minimum RPM below which the ICE engine will stall and stop running. Set to 0 to disable stalling.
        /// </summary>
        /// <remarks>
        /// Electric motors ignore this and run at any RPM including zero. Keep it 400-600 RPM below
        /// idleRPM; too close and the engine stalls during normal idle or low-speed maneuvering.
        /// </remarks>
        [SerializeField]
        [Tooltip("RPM at which the engine will stall. Set to 0 to disable stalling.")]
        public float stallRPM = 400;

        /// <summary>
        /// Maximum power reduction at full damage (0-1). 0.8 means 80% power loss when damage=1.
        /// </summary>
        [Range(0f, 1f)]
        [Tooltip("Maximum power reduction at full damage (0-1). 0.8 = 80% power loss at damage=1.")]
        public float damagePowerReduction = 0.8f;

        /// <summary>
        /// Additional engine loss percentage added at full damage. Increases engine braking and parasitic losses.
        /// </summary>
        [Range(0f, 0.5f)]
        [Tooltip("Additional engine loss percentage at full damage. Increases engine braking.")]
        public float damageLossIncrease = 0.3f;

        /// <summary>
        /// Duration in seconds that the starter motor operates when starting the engine.
        /// </summary>
        /// <remarks>
        /// Starter torque is sized from engine inertia and this duration, so too short a value fails
        /// to reach idle and stalls straight after starting. Floored at 0.1 s to bound the impulse.
        /// </remarks>
        [Tooltip("Duration in seconds that the starter motor operates when starting the engine.")]
        public float startDuration = 0.5f;

        /// <summary>
        /// Is the starter currently active?
        /// </summary>
        [NonSerialized]
        [ShowInTelemetry]
        [Tooltip("Is the starter currently active?")]
        public bool starterActive;

        private float _idleAngularVelocity;
        private float _peakPower;
        private float _peakPowerRpm;
        private float _peakTorque;
        private float _peakTorqueRpm;
        private float _powerModifierSum;
        private float _revLimiterAngularVelocity;
        private float _revLimiterCutoffTimer;
        private bool  _revLimiterHit;
        private float _stallAngularVelocity;
        private float _starterTimer;
        private float _starterTorque;
        private float _userThrottleInput;
        private float _prevIdleError;
        private float _idleIntegral;
        private bool  _wasRunning;
        private float _smoothedThrottleLossFactor = 1f;
        private bool  _startEventFired;
        private float _inertiaSum;
        private bool  _noOutputWarned;

        /// <summary>
        /// Start duration floored to a value that will not produce a huge torque impulse. A local so
        /// the serialized field is never written at runtime.
        /// </summary>
        private float EffectiveStartDuration
        {
            get { return startDuration < 0.1f ? 0.1f : startDuration; }
        }

        /// <summary>
        /// Peak power as calculated from the power curve. If the power curve peaks at Y=1, the peak power will equal max power
        /// field value.
        /// Call UpdatePeakPowerAndTorque() after changing power, the power curve, or the RPM range to update this value.
        /// </summary>
        public float EstimatedPeakPower
        {
            get { return _peakPower; }
        }

        /// <summary>
        /// RPM at which the peak power is achieved.
        /// Call UpdatePeakPowerAndTorque() after changing power, the power curve, or the RPM range to update this value.
        /// </summary>
        public float EstimatedPeakPowerRPM
        {
            get { return _peakPowerRpm; }
        }

        /// <summary>
        /// Peak torque value as calculated from the power curve.
        /// Call UpdatePeakPowerAndTorque() after changing power, the power curve, or the RPM range to update this value.
        /// </summary>
        public float EstimatedPeakTorque
        {
            get { return _peakTorque; }
        }

        /// <summary>
        /// RPM at which the engine achieves the peak torque, calculated from the power curve.
        /// Call UpdatePeakPowerAndTorque() after changing power, the power curve, or the RPM range to update this value.
        /// </summary>
        public float EstimatedPeakTorqueRPM
        {
            get { return _peakTorqueRpm; }
        }

        /// <summary>
        /// RPM as a percentage of maximum RPM.
        /// </summary>
        [NonSerialized] public float rpmPercent;

        /// <summary>
        /// Engine throttle position. 0 for no throttle and 1 for full throttle.
        /// </summary>
        [NonSerialized, ShowInTelemetry(min: 0f, max: 1f, format: "0.00")]
        public float throttlePosition;

        /// <summary>
        /// Is the engine currently running?
        /// Requires ignition to be enabled and engine RPM above the stall RPM.
        /// </summary>
        [NonSerialized, ShowInTelemetry]
        public bool isRunning;

        /// <summary>
        /// Is the engine stalled or stalling?
        /// ICE engine only.
        /// </summary>
        [ShowInTelemetry]
        public bool IsStalled
        {
            // Mathf.Abs()
            get { return engineType == EngineType.ICE && (outputAngularVelocity < 0f ? -outputAngularVelocity : outputAngularVelocity) < _stallAngularVelocity; }
        }

        /// <summary>
        /// Current load of the engine, based on the power produced.
        /// </summary>
        [NonSerialized, ShowInTelemetry(min: 0f, max: 1f, format: "0.00")]
        public float load;

        /// <summary>Pre-14.0 name of <see cref="rpmPercent" />.</summary>
        [Obsolete("Renamed to rpmPercent.")]
        public float RPMPercent => rpmPercent;

        /// <summary>Pre-14.0 name of <see cref="throttlePosition" />.</summary>
        [Obsolete("Renamed to throttlePosition.")]
        public float ThrottlePosition => throttlePosition;

        /// <summary>Pre-14.0 name of <see cref="isRunning" />.</summary>
        [Obsolete("Renamed to isRunning.")]
        public bool IsRunning => isRunning;

        /// <summary>Pre-14.0 name of <see cref="load" />.</summary>
        [Obsolete("Renamed to load.")]
        public float Load => load;


        protected override void VC_Initialize()
        {
            // Peak scans and ICE torque evaluation both dereference the curve every call.
            if (powerCurve == null)
            {
                powerCurve = new AnimationCurve(new Keyframe(0f, 0f, 0f, 1f), new Keyframe(1f, 1f));
            }

            UpdatePeakPowerAndTorque();

            _wasRunning      = false;
            isRunning        = false;
            _startEventFired = false;

            // A user-supplied delegate is preserved; only our own defaults (or null) get
            // (re)assigned, so switching engineType still swaps the stock ICE/Electric curve.
            bool torqueDelegateIsDefault = calculateTorqueDelegate == null
                                           || calculateTorqueDelegate == CalculateTorqueICE
                                           || calculateTorqueDelegate == CalculateTorqueElectric;

            if (engineType == EngineType.ICE)
            {
                if (torqueDelegateIsDefault)
                {
                    calculateTorqueDelegate = CalculateTorqueICE;
                }
            }
            else if (engineType == EngineType.Electric)
            {
                forcedInduction.useForcedInduction = false;
                _stallAngularVelocity              = 0f;
                idleRPM                            = 0f;
                flyingStartEnabled                 = true;
                if (torqueDelegateIsDefault)
                {
                    calculateTorqueDelegate = CalculateTorqueElectric;
                }
                starterActive                      = false;
                startDuration                      = 0.001f;
                revLimiterCutoffDuration           = 0f;
            }

            base.VC_Initialize();
        }


        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            inertia                  = 0.25f;
            revLimiterCutoffDuration = 0.05f;
            forcedInduction          = new ForcedInduction();
            powerCurve = new AnimationCurve
            {
                keys = new[]
                {
                    new Keyframe(0f, 0f, 0, 1f),
                    new Keyframe(1f, 1f),
                },
            };
            UpdatePeakPowerAndTorque();
            Output = vehicleController.powertrain.clutch;
        }


        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                if (flyingStartEnabled)
                {
                    StartEngine();
                }

                return true;
            }

            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                StopEngine();
                return true;
            }

            return false;
        }


        public override void VC_Validate(VehicleController vc)
        {
            base.VC_Validate(vc);

            if (engineType != EngineType.Electric && (powerCurve == null || powerCurve.keys.Length < 2))
            {
                PC_LogWarning(vc, "Power curve of the engine is not set.");
            }

            // Floor rev limiter RPM, used as a divisor.
            if (revLimiterRPM < MIN_REV_LIMITER_RPM)
            {
                PC_LogWarning(vc, $"Rev limiter RPM ({revLimiterRPM}) is below minimum ({MIN_REV_LIMITER_RPM}). Clamping to minimum.");
                revLimiterRPM = MIN_REV_LIMITER_RPM;
            }

            if (engineType != EngineType.Electric)
            {
                // GetPeakTorque skips every sample below idleRPM, so an idle up near the limiter
                // leaves EstimatedPeakTorque at 0 and the clutch sizes its capacity from it.
                float maxIdleRPM = revLimiterRPM * 0.5f;
                if (idleRPM >= maxIdleRPM)
                {
                    PC_LogWarning(vc, $"Idle RPM ({idleRPM}) is too close to the rev limiter ({revLimiterRPM})." +
                                      $" Clamping to {maxIdleRPM}.");
                    idleRPM = maxIdleRPM;
                }

                // stallRPM at or above idle makes IsStalled true at the governor's own setpoint, so
                // the engine stalls the instant it reaches idle. 0 disables stalling and is left be.
                float maxStallRPM = idleRPM * 0.9f;
                if (stallRPM > 0f && stallRPM >= maxStallRPM)
                {
                    PC_LogWarning(vc, $"Stall RPM ({stallRPM}) is too close to idle RPM ({idleRPM}). The engine would" +
                                      $" stall as soon as it reached idle. Clamping to {maxStallRPM}.");
                    stallRPM = maxStallRPM;
                }

                // Curve power that does not go to 0 with RPM is a torque singularity at zero speed.
                if (powerCurve != null && powerCurve.length >= 2 && powerCurve.Evaluate(0f) > 0.01f)
                {
                    PC_LogWarning(vc, $"Power curve starts at {powerCurve.Evaluate(0f):F2} rather than 0. Torque is" +
                                      " power over speed, so a non-zero intercept diverges as RPM approaches zero.");
                }
            }

            // Default position: 1/4 forward, slightly above center.
            if (position == Vector3.zero && vc != null)
            {
                Vector3 dims = vc.dimensions;
                position = new Vector3(0f, dims.y * 0.3f, dims.z * 0.25f);
            }

            // Default exhaust position: rear, low.
            if (exhaustPosition == Vector3.zero && vc != null)
            {
                Vector3 dims = vc.dimensions;
                exhaustPosition = new Vector3(0f, dims.y * 0.1f, -dims.z * 0.4f);
            }
        }


        /// <summary>
        /// Recalculates peak power and torque values from the current power curve and engine settings.
        /// </summary>
        /// <remarks>
        /// Call after modifying power curve, max power, rev limiter, or forced induction.
        /// Automatically called during initialization; only needed for runtime changes.
        /// </remarks>
        public void UpdatePeakPowerAndTorque()
        {
            GetPeakPower(out _peakPower, out _peakPowerRpm);
            GetPeakTorque(out _peakTorque, out _peakTorqueRpm);
        }


        /// <summary>
        /// Toggles the engine between running and stopped states.
        /// </summary>
        /// <remarks>
        /// ICE goes through the starter unless flyingStartEnabled is set; electric starts instantly.
        /// </remarks>
        public void StartStopEngine()
        {
            // Cranking counts as started, otherwise the ignition can't be switched off mid-start.
            if (isRunning || starterActive)
            {
                StopEngine();
            }
            else
            {
                StartEngine();
            }
        }


        /// <summary>
        /// Calculates output torque for electric motor powerplants.
        /// </summary>
        /// <param name="angularVelocity">Current engine angular velocity in rad/s.</param>
        /// <param name="dt">Time step for the calculation in seconds.</param>
        /// <returns>Total torque output in N⋅m, including generated power and resistive losses.</returns>
        /// <remarks>
        /// Constant torque below the base speed, constant power above it. No starter and no idle
        /// system, and torque follows the shaft direction so the motor runs both ways. Throttle is
        /// zeroed while the transmission shifts to keep torque spikes out.
        /// </remarks>
        public float CalculateTorqueElectric(float angularVelocity, float dt)
        {
            float absAngVel = angularVelocity < 0f ? -angularVelocity : angularVelocity;

            // Avoid angular velocity spikes while shifting.
            if (vehicleController.powertrain.transmission.isShifting)
            {
                throttlePosition = 0;
            }

            float damageMultiplier = 1f - (_damage * damagePowerReduction);
            float effectiveLossPercent = engineLossPercent + (_damage * damageLossIncrease);

            // Rev fraction from this substep's angular velocity; cached rpmPercent lags one substep.
            float revFraction = absAngVel / _revLimiterAngularVelocity;
            revFraction = revFraction < 0f ? 0f : (revFraction > 1f ? 1f : revFraction);

            float maxLossPower = maxPower * effectiveLossPercent;
            float lossPower    = maxLossPower * (1f - throttlePosition) * revFraction;
            float demand       = ignition ? throttlePosition * damageMultiplier * _powerModifierSum : 0f;
            _grossOutputPowerKW = maxPower * demand;

            float clampedAngVel = absAngVel < MIN_ELECTRIC_ANGULAR_VELOCITY ? MIN_ELECTRIC_ANGULAR_VELOCITY : absAngVel;

            // Rated envelope: constant torque up to base speed, constant power above it, scaled by
            // demand. Converting total power with only a floored divisor peaked at the floor and
            // dipped at zero speed, the inverse of a real motor, which makes peak torque at 0 RPM
            // and holds it flat to base speed.
            float baseAngVel = _revLimiterAngularVelocity * ELECTRIC_BASE_SPEED_FRACTION;
            if (baseAngVel < MIN_ELECTRIC_ANGULAR_VELOCITY) baseAngVel = MIN_ELECTRIC_ANGULAR_VELOCITY;

            float ratedTorque = maxPower * 1000f / clampedAngVel;
            float maxTorque   = maxPower * 1000f / baseAngVel;
            if (ratedTorque > maxTorque) ratedTorque = maxTorque;

            // Loss power is proportional to speed, so the drag torque it maps to stays bounded.
            float torque = ratedTorque * demand - lossPower * 1000f / clampedAngVel;

            // The motor is bidirectional: drive and drag both follow the shaft direction, +1 at rest.
            return angularVelocity < 0f ? -torque : torque;
        }


        /// <summary>
        /// Calculates output torque for internal combustion engine (ICE) powerplants.
        /// </summary>
        /// <param name="angularVelocity">Current engine angular velocity in rad/s.</param>
        /// <param name="dt">Time step for the calculation in seconds.</param>
        /// <returns>Total torque output in N⋅m, including generated power, losses, starter motor, and idle correction.</returns>
        /// <remarks>
        /// Implements ICE simulation: power curve torque, idle control, starter motor, rev limiter,
        /// stall logic, friction/pumping losses, and forced induction. Throttle is auto-managed
        /// during shifting and starting. Loss torque provides engine braking off-throttle.
        /// </remarks>
        public float CalculateTorqueICE(float angularVelocity, float dt)
        {
            // Zeroed here, set when the power curve is evaluated; starter/stall/rev-cut leave it 0.
            _grossOutputPowerKW = 0f;

            // Set the throttle to 0 when shifting, but avoid doing so around idle RPM to prevent stalls.
            if (vehicleController.powertrain.transmission.isShifting && angularVelocity > _idleAngularVelocity)
            {
                throttlePosition = 0f;
            }

            // Set throttle to 0 when starter active.
            if (starterActive)
            {
                throttlePosition = 0f;
            }
            // Apply idle throttle correction to keep the engine running
            else
            {
                ApplyICEIdleCorrection(dt);
            }

            // Rev limiter. The event fires on the rising edge whether or not a fuel cut is
            // configured, so limiter chatter and exhaust pops still get called with cutoff 0.
            if (engineType != EngineType.Electric)
            {
                if (angularVelocity >= _revLimiterAngularVelocity)
                {
                    if (!_revLimiterHit)
                    {
                        _revLimiterHit = true;
                        onRevLimiter.Invoke();
                    }

                    if (!revLimiterActive && revLimiterCutoffDuration > 0f)
                    {
                        revLimiterActive       = true;
                        _revLimiterCutoffTimer = 0f;
                    }
                }
                else if (angularVelocity < _revLimiterAngularVelocity * 0.99f)
                {
                    _revLimiterHit = false;
                }
            }

            // Calculate torque
            float generatedTorque;

            // Do not generate any torque while the starter is active to prevent RPM spike during startup
            // or while stalled to prevent accidental starts.
            if (starterActive || IsStalled)
            {
                generatedTorque = 0f;
            }
            else
            {
                generatedTorque = CalculateICEGeneratedTorqueFromPowerCurve();
            }

            float lossTorque = starterActive ? 0f : CalculateICELossTorqueFromPowerCurve(dt);

            // Reduce the loss torque at rev limiter, but allow it to be >0 to prevent the vehicle getting
            // stuck at rev limiter.
            if (revLimiterActive)
            {
                lossTorque *= 0.25f;
            }

            // Drop the constant crank torque once at idle so it can't overshoot before the timer's
            // end check. _starterTorque is sized over engine inertia; scale by the live reflected
            // inertia so the crank reaches idle regardless of clutch engagement (~1 with clutch
            // open), bounded so a start in gear can bog and fail like a real starter.
            float reflectedRatio = _inertiaSum > inertia ? _inertiaSum / inertia : 1f;
            if (reflectedRatio > MAX_STARTER_INERTIA_RATIO) reflectedRatio = MAX_STARTER_INERTIA_RATIO;
            float starterTorque = (starterActive && outputAngularVelocity >= _idleAngularVelocity) ? 0f : _starterTorque * reflectedRatio;

            generatedTorque += starterTorque + lossTorque;
            return generatedTorque;
        }


        private float CalculateICELossTorqueFromPowerCurve(float dt)
        {
            float effectiveLossPercent = engineLossPercent + (_damage * damageLossIncrease);

            // Local rev fraction; cached rpmPercent lags one substep.
            float angVelPercent = outputAngularVelocity / _revLimiterAngularVelocity;
            angVelPercent = angVelPercent < 0f ? 0f : (angVelPercent > 1f ? 1f : angVelPercent);

            // Pumping loss decays fast as the throttle opens (most of it gone by ~15% TPS); 0.05 floor
            // is the residual bearing/valvetrain/oil-pump friction at WOT.
            float targetThrottleLossFactor = 0.05f + 0.95f * Mathf.Exp(-25f * throttlePosition);

            // Smooth across substeps: the raw factor jumps ~20x on throttle release, stepping wheels
            // into the free-rolling solver via a locked diff. dt is the substep delta (NOT
            // Time.fixedDeltaTime), so the time constant is independent of substep count.
            // Freeze while shifting: throttlePosition is force-zeroed then, so smoothing would ramp
            // engine braking to full and dip drag on shift exit.
            if (!vehicleController.powertrain.transmission.isShifting)
            {
                float lossSmoothAlpha = 1f - Mathf.Exp(-throttleLossFactorResponseRate * dt);
                _smoothedThrottleLossFactor += (targetThrottleLossFactor - _smoothedThrottleLossFactor) * lossSmoothAlpha;
            }
            float throttleLossFactor = _smoothedThrottleLossFactor;

            // Loss POWER (negative = drag). The linear term gives roughly constant drag torque, same
            // as the Electric variant; engineBrakingRpmRise blends in a squared term whose torque
            // rises with RPM (FMEP). Both vanish near zero RPM, so no low-RPM ramp is needed.
            float lossShape = angVelPercent * (1f - engineBrakingRpmRise) +
                              angVelPercent * angVelPercent * engineBrakingRpmRise;
            float lossPower = -maxPower * effectiveLossPercent * throttleLossFactor * lossShape;
            return PowerInKWToTorque(outputAngularVelocity, lossPower);
        }


        private float CalculateICEGeneratedTorqueFromPowerCurve()
        {
            float torque = 0;

            if (!ignition && !starterActive)
            {
                return 0;
            }

            if (revLimiterActive)
            {
                throttlePosition = 0.2f;
            }
            else
            {
                // Generated power from the power curve; loss torque is subtracted separately.
                float damageMultiplier = 1f - (_damage * damagePowerReduction);
                // Nonlinear airflow vs throttle (sin approximation); small openings admit a
                // disproportionate share of WOT airflow. Endpoints exact: 0->0, 1->1.
                float airflowFraction = Mathf.Sin(throttlePosition * Mathf.PI * 0.5f);
                // Fresh rev fraction; cached rpmPercent lags one substep.
                float curveRpmPercent = outputAngularVelocity / _revLimiterAngularVelocity;
                curveRpmPercent = curveRpmPercent < 0f ? 0f : (curveRpmPercent > 1f ? 1f : curveRpmPercent);
                float power = powerCurve.Evaluate(curveRpmPercent) * maxPower * damageMultiplier *
                              airflowFraction
                              * _powerModifierSum * forcedInduction.PowerGainMultiplier;
                _grossOutputPowerKW = power;

                // Floored divisor, same as the electric path. A curve with a non-zero value near
                // x = 0 otherwise diverges as 1/w, and stallRPM = 0 removes the only other cap.
                float divisorAngVel = outputAngularVelocity < MIN_ICE_ANGULAR_VELOCITY
                                          ? MIN_ICE_ANGULAR_VELOCITY
                                          : outputAngularVelocity;
                torque = power * 1000f / divisorAngVel;
            }

            return torque;
        }


        private void ApplyICEIdleCorrection(float dt)
        {
            // Engage the governor only as RPM approaches idle from below.
            if (ignition && outputAngularVelocity < _idleAngularVelocity * 1.1f)
            {
                // PID governor on idleRPM. Integral holds idle under load. Signed error feeds the
                // integrator (RPM over setpoint drains it); clamped error feeds P/D only, so output
                // is never negative.
                float rawError = _idleAngularVelocity - outputAngularVelocity;
                float error = rawError < 0f ? 0f : rawError;

                // Divide by substep dt so the D gain is independent of substep count and timestep.
                float errorRate = (error - _prevIdleError) / dt;
                _prevIdleError = error;

                // Accumulate only while running, else bleed: a not-running engine must not wind up and
                // blip the throttle on re-enable.
                if (isRunning)
                {
                    _idleIntegral += rawError * dt;
                }
                else
                {
                    _idleIntegral -= _idleIntegral * (1f - Mathf.Exp(-IDLE_INTEGRAL_BLEED_RATE * dt));
                }
                _idleIntegral = _idleIntegral < 0f ? 0f : (_idleIntegral > IDLE_INTEGRAL_MAX ? IDLE_INTEGRAL_MAX : _idleIntegral);

                const float kP = 0.01f;
                const float kD = 0.00002f;
                const float kI = 0.4f;
                // Fade the governor output to 0 at the upper band edge so crossing idle*1.1 is continuous.
                float bandFade = (_idleAngularVelocity * 1.1f - outputAngularVelocity) / (_idleAngularVelocity * 0.1f);
                bandFade = bandFade < 0f ? 0f : (bandFade > 1f ? 1f : bandFade);
                float idleThrottleTemp = (error * kP + errorRate * kD + _idleIntegral * kI) * bandFade;
                float idleThrottlePosition = idleThrottleTemp < 0f ? 0f : (idleThrottleTemp > 1f ? 1f : idleThrottleTemp);
                throttlePosition = _userThrottleInput > idleThrottlePosition ? _userThrottleInput : idleThrottlePosition;
            }
            else
            {
                _prevIdleError = 0f;
                // Bleed the integrator while out of band so it can't dump throttle on re-entry.
                _idleIntegral -= _idleIntegral * (1f - Mathf.Exp(-IDLE_INTEGRAL_BLEED_RATE * dt));
            }
        }


        /// <summary>
        /// Arms the starter. Torque is sized from the serialized RPM fields rather than the caches
        /// only IntegrateDownwards writes, so a StartEngine() from Start()/OnEnable() still cranks.
        /// </summary>
        private void ArmStarter()
        {
            if (engineType == EngineType.Electric || starterActive)
            {
                return;
            }

            float idleAngVel  = idleRPM * RPM_TO_ANGULAR_VELOCITY;
            float targetDelta = idleAngVel - outputAngularVelocity;
            _starterTorque = targetDelta > 0f ? targetDelta * inertia / EffectiveStartDuration : 0f;
            _starterTimer  = 0f;
            starterActive  = true;
        }


        /// <summary>
        /// Advances the starter and rev-limiter cutoff windows in physics time. Both gate torque, so
        /// timing them off the render clock made cranking and the limiter chop frame-rate dependent.
        /// </summary>
        private void AdvanceEngineTimers(float DeltaTime)
        {
            if (starterActive)
            {
                _starterTimer += DeltaTime;
                if (_starterTimer >= EffectiveStartDuration)
                {
                    _starterTorque = 0f;
                    starterActive  = false;
                    _starterTimer  = 0f;

                    // Start failed if the crank never made it over the stall floor.
                    if (outputAngularVelocity < _stallAngularVelocity)
                    {
                        StopEngine();
                    }
                }
            }

            if (revLimiterActive)
            {
                _revLimiterCutoffTimer += DeltaTime;
                if (_revLimiterCutoffTimer >= revLimiterCutoffDuration)
                {
                    revLimiterActive       = false;
                    _revLimiterCutoffTimer = 0f;
                }
            }
        }


        /// <summary>
        /// Main physics update method that solves engine dynamics and propagates torque through the powertrain.
        /// </summary>
        /// <param name="DeltaTime">Physics time step in seconds.</param>
        /// <param name="group">Optional wheel group receiving the downward powertrain integration.</param>
        /// <remarks>
        /// Called each physics frame by Powertrain.VC_FixedUpdate(). Updates engine state, queries wheel
        /// velocities, calculates torque, propagates through drivetrain, and integrates RPM. Uses semi-implicit
        /// integration with generated, reaction, and return torques. Do not call manually.
        /// </remarks>
        public void IntegrateDownwards(float DeltaTime, WheelControllerGroup group = null)
        {
            if (DeltaTime == 0)
            {
                if (Debug.isDebugBuild)
                {
                    Debug.LogError("Dt is 0!");
                }
                return;
            }

            // Cache values
            _wasRunning                = isRunning;
            _userThrottleInput         = vehicleController.input.InputSwappedThrottle;
            throttlePosition           = _userThrottleInput;
            _idleAngularVelocity       = idleRPM * RPM_TO_ANGULAR_VELOCITY;
            _stallAngularVelocity      = stallRPM * RPM_TO_ANGULAR_VELOCITY;

            // Ensure rev limiter is above minimum to prevent division by zero
            float safeRevLimiterRPM = revLimiterRPM < MIN_REV_LIMITER_RPM ? MIN_REV_LIMITER_RPM : revLimiterRPM;
            _revLimiterAngularVelocity = safeRevLimiterRPM * RPM_TO_ANGULAR_VELOCITY;

            AdvanceEngineTimers(DeltaTime);

            bool runModifiersSum = SumRunModifiers();
            bool runningNow      = ignition && runModifiersSum && _damage < 1f && !IsStalled;

            if (_wasRunning && !runningNow)
            {
                // isRunning is left true across the call; StopEngine() clears it once onStop has
                // been dispatched. Listeners gating on it (stop sound, user handlers) would
                // otherwise see an already-stopped engine and skip their work.
                StopEngine();
            }
            else
            {
                isRunning = runningNow;

                // Check for user start/stop input
                if (vehicleController.input.EngineStartStop)
                {
                    StartStopEngine();
                    vehicleController.input.EngineStartStop = false;
                }
            }

            // Check for start on throttle
            if (autoStartOnThrottle && !isRunning && _userThrottleInput > 0.2f && _damage < 0.999f)
            {
                StartEngine();
            }

            // Combine all the external power modifiers
            _powerModifierSum = isRunning ? SumPowerModifiers(DeltaTime) : 0f;

            // The disabled path clears public boost and internal spool state after a live toggle.
            forcedInduction.Update(this, DeltaTime);

            // Physics update. Tested on the resolved reference, not the serialized hash: a component
            // disabled in StateSettings never resolves its links while its hash stays non-zero, and
            // every dereference past a hash-only guard is an NRE per substep.
            if (_output == null)
            {
                // Once, not per substep; this path floods the console otherwise.
                if (!_noOutputWarned)
                {
                    if (Debug.isDebugBuild)
                    {
                        Debug.LogWarning("[EngineComponent] Engine has no output connected. Skipping physics integration.");
                    }
                    _noOutputWarned = true;
                }
                return;
            }

            // Calculate inertia sum
            float drivetrainInertia = _output.QueryInertia(DeltaTime);
            float inertiaSum        = inertia + drivetrainInertia;

            // Floor the inertia sum; it's used as a divisor.
            const float MIN_INERTIA_SUM = 0.0001f;
            if (inertiaSum < MIN_INERTIA_SUM)
            {
                Debug.LogError($"Inertia Sum is too low ({inertiaSum}). Clamping to minimum value {MIN_INERTIA_SUM} to prevent division by zero.");
                inertiaSum = MIN_INERTIA_SUM;
            }

            _inertiaSum         = inertiaSum;
            float invInertiaSum = 1f / inertiaSum;
            float invDt         = 1f / DeltaTime;
            float invRevLimiter = 1f / _revLimiterAngularVelocity;

            // Calculate target angular velocity
            float drivetrainAngularVelocity = QueryAngularVelocity(outputAngularVelocity, DeltaTime);
            float targetAngularVelocity = (inertia * outputAngularVelocity +
                                           drivetrainInertia * drivetrainAngularVelocity) * invInertiaSum;

            // Torque the coupling to the drivetrain can transmit this substep. Infinite for a
            // rigid/no output; the clutch returns its current friction capacity.
            float clutchCapacity = _output != null ? _output.QueryTorqueCapacity() : float.PositiveInfinity;

            // Calculate generated torque and power
            float generatedTorque = calculateTorqueDelegate(outputAngularVelocity, DeltaTime);
            // Gross power (>=0). Net shaft torque can go negative on overrun, which would report as
            // negative power and skew the fuel calc.
            generatedPower = _grossOutputPowerKW;

            // Calculate reaction torque
            float reactionTorque = (targetAngularVelocity - outputAngularVelocity) * inertia * invDt;

            // Apply torque to wheels (sets motorTorque on all driven wheels). PowertrainComponent adds
            // this component's inertia while forwarding, so the explicit seed must stay at zero.
            outputTorque = generatedTorque - reactionTorque;
            ForwardStep(outputTorque, 0f, DeltaTime);

            // Step all wheels to get fresh counterTorque (eliminates 1-substep lag)
            if (group != null)
            {
                int wheelCount = group.wheels.Count;
                for (int i = 0; i < wheelCount; i++)
                {
                    WheelController wc = group.wheels[i];
                    if (wc != null && wc.initialized && wc.isActiveAndEnabled)
                    {
                        wc.SubStep(DeltaTime, group.state, group);
                    }
                }
            }

            // Fresh counterTorque, now that the wheels have stepped.
            float returnTorque = _output?.QueryReturnTorque() ?? 0f;

            // Sync torque limited to what the clutch can transmit.
            float syncReaction = Mathf.Clamp(reactionTorque, -clutchCapacity, clutchCapacity);

            // The clamp binding means the friction surface is at its limit and slipping, so the two
            // inertias are physically independent: crank alone against generated plus friction
            // torque. Adding the engagement-scaled driveline load on top of a saturated friction
            // torque retarded the engine by roughly C*(1/I_total + 1/I_engine) instead of C/I_engine,
            // and diluted the flare through inertia the slipping clutch does not couple.
            bool clutchSlipping = reactionTorque > clutchCapacity || reactionTorque < -clutchCapacity;
            if (clutchSlipping)
            {
                outputAngularVelocity += (generatedTorque + syncReaction) / inertia * DeltaTime;
            }
            else
            {
                // Locked: driveline torque over the full reflected inertia (exact single-DOF step
                // when synced), plus the sync term over engine inertia (reactionTorque is sized for it).
                outputAngularVelocity += (generatedTorque + returnTorque) * invInertiaSum * DeltaTime;
                outputAngularVelocity += syncReaction / inertia * DeltaTime;
            }

            // Prevent negative angular velocity - an ICE cannot spin backwards. An electric motor is
            // bidirectional and keeps its sign.
            if (engineType != EngineType.Electric && outputAngularVelocity < 0f)
            {
                outputAngularVelocity = 0f;
            }

            // Soft limiter: first-order decay of the overshoot with a fixed time constant, so the
            // steady-state overshoot no longer scales with 1/dt. Monotonic and only ever reduces the
            // magnitude, so it cannot fold back or inject torque.
            float absAngularVelocity = outputAngularVelocity < 0f ? -outputAngularVelocity : outputAngularVelocity;
            if (absAngularVelocity > _revLimiterAngularVelocity)
            {
                float over = (absAngularVelocity - _revLimiterAngularVelocity) *
                             Mathf.Exp(-DeltaTime / REV_LIMITER_TIME_CONSTANT);
                absAngularVelocity    = _revLimiterAngularVelocity + over;
                outputAngularVelocity = outputAngularVelocity < 0f ? -absAngularVelocity : absAngularVelocity;
            }

            // Calculate cached values
            rpmPercent = absAngularVelocity * invRevLimiter;
            rpmPercent = rpmPercent > 1f ? 1f : rpmPercent;

            // Load is the fraction of the power available at this RPM that is being produced, which
            // is what the sound and smoke systems want. Dividing by peak power instead just tracked
            // the power curve, so a WOT low-gear launch read as light cruising.
            float availableKW = engineType == EngineType.Electric
                                    ? maxPower
                                    : powerCurve.Evaluate(rpmPercent) * maxPower * forcedInduction.PowerGainMultiplier;
            load = availableKW > 0.001f ? _grossOutputPowerKW / availableKW : 0f;
            load = load < 0f ? 0f : (load > 1f ? 1f : load);
        }


        /// <summary>
        /// Starts the engine, engaging the starter motor if needed for ICE engines.
        /// </summary>
        /// <remarks>
        /// ICE either jumps straight to idle RPM when flyingStartEnabled is set, or cranks for
        /// startDuration. Electric starts instantly. Refused at full damage or when any run modifier
        /// returns false. Fires onStart on the stopped to started edge only.
        /// </remarks>
        public void StartEngine()
        {
            // A run modifier represents a prerequisite for starting as well as continued running.
            // Otherwise auto-start can repeatedly re-arm the starter while a prerequisite (fuel,
            // interlock, etc.) is absent.
            if (_damage >= 1f || !SumRunModifiers())
            {
                ignition = false;
                return;
            }

            ignition = true;

            // autoStartOnThrottle re-enters every substep during cranking; fire onStart only on the
            // stopped->started edge. Ignition and the starter kick below are idempotent.
            if (!_startEventFired)
            {
                _startEventFired = true;
                onStart.Invoke();
            }

            if (engineType != EngineType.Electric)
            {
                if (flyingStartEnabled)
                {
                    FlyingStart();
                }
                else if (!starterActive)
                {
                    ArmStarter();
                }
            }
        }


        private void FlyingStart()
        {
            ignition              = true;
            starterActive         = false;
            // Clear the crank alongside the flag, as StopEngine does. Taking this branch while a
            // crank is in progress would otherwise strand a non-zero starter torque.
            _starterTorque        = 0f;
            _starterTimer         = 0f;
            outputAngularVelocity = UnitConverter.RPMToAngularVelocity(idleRPM);
        }


        /// <summary>
        /// Stops the engine and resets all engine operating parameters.
        /// </summary>
        /// <remarks>
        /// Cuts ignition, cancels the starter and rev-limiter cutoff, and zeroes throttle, load and
        /// the idle governor state. RPM then decays on drivetrain inertia and losses. Fires onStop on
        /// the started to stopped edge only.
        /// </remarks>
        public void StopEngine()
        {
            // Cancel an in-progress crank and rev limiter cutoff.
            revLimiterActive              = false;
            _revLimiterCutoffTimer        = 0f;
            _revLimiterHit                = false;

            ignition                      = false;
            _starterTorque                = 0f;
            _starterTimer                 = 0f;
            throttlePosition              = 0f;
            _userThrottleInput            = 0f;
            _powerModifierSum             = 0f;
            load                          = 0f;
            starterActive                 = false;
            _smoothedThrottleLossFactor   = 1f;
            _prevIdleError                = 0f;
            _idleIntegral                 = 0f;

            // Fire onStop only on the started->stopped edge (this path can be hit twice). A running
            // engine always gets the edge, including one the driveline spun up without StartEngine().
            // isRunning is cleared after the event so listeners gating on it still see it running.
            if (_startEventFired || isRunning)
            {
                _startEventFired = false;
                onStop.Invoke();
            }

            isRunning = false;
        }


        private float SumPowerModifiers(float DeltaTime)
        {
            if (powerModifiers.Count == 0)
            {
                return 1f;
            }

            float coefficient = 1;
            int   n           = powerModifiers.Count;
            for (int i = 0; i < n; i++)
            {
                coefficient *= powerModifiers[i].Invoke(DeltaTime);
            }

            return coefficient < 0f ? 0f : coefficient;
        }


        private bool SumRunModifiers()
        {
            if (runModifiers.Count == 0)
            {
                return true;
            }

            bool canRun = true;
            int  n      = runModifiers.Count;
            for (int i = 0; i < n; i++)
            {
                canRun &= runModifiers[i].Invoke();
                if (!canRun)
                {
                    break;
                }
            }

            return canRun;
        }


        /// <summary>
        /// Calculates the peak torque output and the RPM at which it occurs from the power curve.
        /// </summary>
        /// <param name="peakTorque">Output parameter receiving the maximum torque value in N⋅m.</param>
        /// <param name="peakTorqueRpm">Output parameter receiving the RPM at which peak torque occurs.</param>
        /// <remarks>
        /// Samples the curve in 5% steps between idleRPM and revLimiterRPM, converting each sample
        /// with T = P / w, then applies the forced induction multiplier.
        /// </remarks>
        public void GetPeakTorque(out float peakTorque, out float peakTorqueRpm)
        {
            peakTorque    = 0;
            peakTorqueRpm = 0;

            for (float i = 0.05f; i < 1.0001f; i += 0.05f)
            {
                float rpm = i * revLimiterRPM;
                float P   = powerCurve.Evaluate(i) * maxPower;
                if (rpm < idleRPM)
                {
                    continue;
                }

                float W = UnitConverter.RPMToAngularVelocity(rpm);
                float T = P * 1000f / W;

                if (T > peakTorque)
                {
                    peakTorque    = T;
                    peakTorqueRpm = rpm;
                }
            }

            // Every sample below idleRPM is skipped, so an idle up near the limiter leaves this at 0,
            // which callers (the clutch's slipTorque default) take at face value. Fall back to the
            // limiter sample so a non-degenerate curve can never report zero peak torque.
            if (peakTorque <= 0f)
            {
                float limiterAngVel = UnitConverter.RPMToAngularVelocity(revLimiterRPM);
                if (limiterAngVel > 0f)
                {
                    peakTorque    = powerCurve.Evaluate(1f) * maxPower * 1000f / limiterAngVel;
                    peakTorqueRpm = revLimiterRPM;
                }
            }

            float fiCoefficient = forcedInduction.useForcedInduction ? forcedInduction.powerGainMultiplier : 1f;
            peakTorque = peakTorque * fiCoefficient;
        }


        /// <summary>
        /// Calculates the peak power output and the RPM at which it occurs from the power curve.
        /// </summary>
        /// <param name="peakPower">Output parameter receiving the maximum power value in kW.</param>
        /// <param name="peakPowerRpm">Output parameter receiving the RPM at which peak power occurs.</param>
        /// <remarks>
        /// Samples the curve in 5% steps for the highest coefficient, multiplies by maxPower and
        /// applies the forced induction multiplier. The sample X gives the RPM fraction.
        /// </remarks>
        public void GetPeakPower(out float peakPower, out float peakPowerRpm)
        {
            float maxY = 0f;
            float maxX = 1f;
            for (float i = 0f; i < 1.0001f; i += 0.05f)
            {
                float y = powerCurve.Evaluate(i);
                if (y > maxY)
                {
                    maxY = y;
                    maxX = i;
                }
            }

            float fiCoefficient = forcedInduction.useForcedInduction ? forcedInduction.powerGainMultiplier : 1f;
            peakPower    = maxY * maxPower * fiCoefficient;
            peakPowerRpm = maxX * revLimiterRPM;
        }


        /// <summary>
        /// Gets the world position of the engine component.
        /// </summary>
        /// <param name="vc">The vehicle controller.</param>
        /// <returns>Engine position in world space.</returns>
        public override Vector3 GetWorldPosition(VehicleController vc)
        {
            if (vc == null)
            {
                return Vector3.zero;
            }

            Transform vTransform = vc.vehicleTransform ?? vc.transform;
            return vTransform.TransformPoint(position);
        }


#if UNITY_EDITOR
        /// <summary>
        /// Draws engine gizmo as a box shape.
        /// </summary>
        public override void VC_DrawGizmos()
        {
            base.VC_DrawGizmos();

            if (vehicleController == null)
            {
                return;
            }

            if (!Application.isPlaying)
            {
                LoadComponentFromHash(vehicleController, ref _output, ref outputNameHash);
            }

            Vector3 worldPos = GetWorldPosition(vehicleController);

            if (_output != null)
            {
                DrawShaftGizmo(vehicleController, worldPos, _output, outputTorque);
            }

            Vector3 dimensions = vehicleController.dimensions;
            float scale = Mathf.Max(dimensions.x, dimensions.y, dimensions.z) * 0.0585f * 0.7f;
            Vector3 size = new Vector3(scale * 0.8f, scale * 0.6f, scale * 1.2f);

            Transform vTransform = vehicleController.vehicleTransform ?? vehicleController.transform;

            UnityEditor.Handles.color = new Color(1f, 0.5f, 0f, 1f);
            UnityEditor.Handles.matrix = Matrix4x4.TRS(worldPos, vTransform.rotation, Vector3.one);
            UnityEditor.Handles.CubeHandleCap(0, Vector3.zero, Quaternion.identity, Mathf.Max(size.x, size.y, size.z), EventType.Repaint);
            UnityEditor.Handles.matrix = Matrix4x4.identity;
        }
#endif
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Powertrain
{
    [CustomPropertyDrawer(typeof(EngineComponent))]
    public partial class EngineComponentDrawer : PowertrainComponentDrawer
    {
        private EngineComponent _engineComponent;


        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            DrawCommonProperties();

            _engineComponent =
                SerializedPropertyHelper.GetTargetObjectOfProperty(property) as EngineComponent;
            if (_engineComponent == null)
            {
                return false;
            }

            drawer.BeginSubsection("Positions");
            drawer.Field("position");
            drawer.Field("exhaustPosition");
            drawer.EndSubsection();

            drawer.BeginSubsection("Type");
            drawer.Field("engineType", !Application.isPlaying);
            int typeEnumValue = property.FindPropertyRelative("engineType").enumValueIndex;
            drawer.EndSubsection();

            bool isElectric = typeEnumValue == (int)EngineComponent.EngineType.Electric;

            if (isElectric)
            {
                drawer.BeginSubsection("Power & Torque");
                drawer.Field("maxPower", true, "kW");
                drawer.Info(
                    "Electric EngineType is using constant torque to calculate power which is why there is no power curve " +
                    "setting.");
                drawer.Field("engineLossPercent");
                drawer.Field("throttleLossFactorResponseRate");
                drawer.EndSubsection();

                drawer.BeginSubsection("");
                drawer.Field("ignition");
                drawer.Field("autoStartOnThrottle");
                drawer.Field("revLimiterRPM");
                drawer.EndSubsection();
            }
            else
            {
                if (Application.isPlaying)
                {
                    drawer.BeginSubsection("Debug");
                    drawer.Label($"Is Running: {_engineComponent.isRunning}");
                    drawer.Label($"Is Stalled: {_engineComponent.IsStalled}");
                    drawer.EndSubsection();
                }

                drawer.BeginSubsection("Power & Torque");
                drawer.Field("maxPower", true, "kW");
                drawer.Field("powerCurve");
                drawer.Info(
                    "Power and torque curves are showing the same information. That is why there is no additional torque curve. " +
                    "If you know one, you know the other.");
                drawer.Field("engineLossPercent");
                drawer.Field("throttleLossFactorResponseRate");
                drawer.Field("engineBrakingRpmRise");
                drawer.Space();

                _engineComponent.UpdatePeakPowerAndTorque();

                GUI.enabled = false;
                string fiString = _engineComponent.forcedInduction.useForcedInduction
                                      ? "(including +" +
                                        ((_engineComponent.forcedInduction.powerGainMultiplier - 1f) * 100f).ToString(
                                            "F0") + "% from FI)"
                                      : "";
                drawer.Label($"Peak Power:\t{_engineComponent.EstimatedPeakPower:F0}kw " +
                             $"@ {_engineComponent.EstimatedPeakPowerRPM:F0}RPM {fiString}");

                drawer.Label($"Peak Torque:\t{_engineComponent.EstimatedPeakTorque:F0}Nm " +
                             $"@ {_engineComponent.EstimatedPeakTorqueRPM:F0}RPM");
                GUI.enabled = true;

                drawer.EndSubsection();

                drawer.BeginSubsection("Starter");
                drawer.Field("ignition");
                drawer.Field("startDuration", true, "s");
                drawer.Field("autoStartOnThrottle");
                drawer.Field("flyingStartEnabled");
                drawer.EndSubsection();

                drawer.BeginSubsection("RPM");
                drawer.Field("idleRPM");
                drawer.Field("stallRPM");
                drawer.Field("revLimiterRPM");
                drawer.Field("revLimiterCutoffDuration");
                drawer.EndSubsection();

                drawer.BeginSubsection("Forced Induction");
                drawer.Property("forcedInduction");
                drawer.EndSubsection();
            }

            drawer.BeginSubsection("Damage Settings");
            drawer.Field("damagePowerReduction");
            drawer.Field("damageLossIncrease");
            drawer.EndSubsection();

            drawer.BeginSubsection("Events");
            drawer.Field("onRevLimiter");
            drawer.Field("onStart");
            drawer.Field("onStop");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
