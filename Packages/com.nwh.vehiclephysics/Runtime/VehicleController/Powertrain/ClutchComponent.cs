// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using NWH.Common;
using NWH.Common.Utility;
using NWH.Common.Vehicles;
using NWH.WheelController3D;
using UnityEngine;
using UnityEngine.Serialization;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.Powertrain
{
    /// <summary>
    /// Friction clutch between the engine and the transmission. Slip torque sets the maximum
    /// transferable torque at a given engagement level; higher values engage faster, lower values
    /// are more progressive. Automatic, user-input and manual control modes.
    /// </summary>
    /// <seealso cref="EngineComponent"/>
    /// <seealso cref="TransmissionComponent"/>
    /// <seealso cref="PowertrainComponent"/>
    /// <seealso cref="Powertrain"/>
    /// <seealso cref="ClutchControlType"/>
    [Serializable]
    public partial class ClutchComponent : PowertrainComponent
    {
        /// <summary>
        /// How clutch engagement and disengagement are controlled.
        /// </summary>
        public enum ClutchControlType
        {
            /// <summary>Fully automatic clutch operation based on engine and vehicle conditions</summary>
            Automatic,
            /// <summary>Clutch controlled by user input (clutch pedal)</summary>
            UserInput,
            /// <summary>Manual script-based clutch control for custom implementations</summary>
            Manual,
        }

        /// <summary>
        /// Lower bound on slipTorque. At 0 the clutch capacity is identically 0 and no torque can
        /// ever reach the wheels.
        /// </summary>
        private const float MIN_SLIP_TORQUE = 10f;

        /// <summary>
        /// Clutch engagement in range [0,1] where 1 is fully engaged clutch.
        /// Affected by Slip Torque field as the clutch can transfer [clutchEngagement * slipTorque] Nm
        /// meaning that higher value of slipTorque will result in a more sensitive clutch.
        /// </summary>
        [Range(0, 1)]
        [Tooltip(
            "Clutch engagement in range [0,1] where 1 is fully engaged clutch.\r\nAffected by Slip Torque field as the clutch can transfer [clutchEngagement * slipTorque] Nm\r\nmeaning that higher value of slipTorque will result in more sensitive clutch.")]
        [ShowInTelemetry(min: 0f, max: 1f, format: "0.00")]
        public float clutchInput;

        /// <summary>
        /// Method used to control clutch engagement: Automatic, UserInput or Manual.
        /// </summary>
        [Tooltip("Method used to control clutch engagement: Automatic, UserInput or Manual.")]
        public ClutchControlType controlType = ClutchControlType.Automatic;

        /// <summary>
        /// Vehicle speed (m/s) below which creep torque is applied.
        /// </summary>
        [Tooltip("Vehicle speed (m/s) below which creep torque is applied.")]
        public float creepSpeedLimit = 1f;

        /// <summary>
        /// Torque floor applied ahead of the clutch capacity clamp to emulate torque converter creep
        /// on automatic transmissions. Still bounded by clutch engagement times slip torque, so a fully
        /// open clutch transmits none of it - creep only helps once the clutch has partial engagement.
        /// Applies while the engine is running and fades to zero at <see cref="creepSpeedLimit"/>.
        /// Should be higher than rolling resistance of the wheels to get the vehicle rolling.
        /// </summary>
        [Tooltip(
            "Torque floor applied ahead of the clutch capacity clamp to emulate torque converter creep on automatic transmissions. " +
            "Bounded by clutch engagement times slip torque, so a fully open clutch transmits none of it, and fades to zero at creepSpeedLimit. " +
            "Should be higher than rolling resistance of the wheels to get the vehicle rolling.")]
        [ShowInSettings("Creep Torque", 0f, 100f, 10f)]
        public float creepTorque;

        /// <summary>
        /// Curve representing pedal travel vs. clutch engagement. Should start at 0,0 and end at 1,1.
        /// </summary>
        [Tooltip("Curve representing pedal travel vs. clutch engagement. Should start at 0,0 and end at 1,1.")]
        [FormerlySerializedAs("clutchEngagementCurve")]
        public AnimationCurve engagementCurve = new();

        /// <summary>
        /// The RPM range in which the clutch will go from disengaged to engaged and vice versa.
        /// E.g., if set to 400 and engagementRPM is 1000, 1000 will mean clutch is fully disengaged and
        /// 1400 fully engaged. Setting it too low might cause the clutch to hunt/oscillate.
        /// </summary>
        [ShowInSettings("Engagement Range", 200f, 1000f, 100f)]
        [Tooltip(
            "The RPM range in which the clutch will go from disengaged to engaged and vice versa. \r\nE.g. if set to 400 and engagementRPM is 1000, 1000 will mean clutch is fully disengaged and\r\n1400 fully engaged. Setting it too low might cause clutch to hunt/oscillate.")]
        public float engagementRange = 400f;

        /// <summary>
        /// RPM at which automatic clutch will try to engage.
        /// </summary>
        [FormerlySerializedAs("baseEngagementRPM")]
        [ShowInTelemetry(min: 0f, max: 3000f, format: "0", unit: "RPM")]
        [ShowInSettings("Engagement RPM", 900, 2000, 100)]
        [Tooltip("RPM at which automatic clutch will try to engage.")]
        public float engagementRPM = 1200f;

        /// <summary>
        /// Torque at which the clutch will slip / maximum torque that the clutch can transfer.
        /// This value also affects clutch engagement as a higher slip value will result in a clutch
        /// that grabs higher up / sooner. Too high slip torque value combined with low inertia of
        /// powertrain components might cause instability in the powertrain solver.
        /// </summary>
        [SerializeField]
        [Tooltip(
            "Torque at which the clutch will slip / maximum torque that the clutch can transfer.\r\nThis value also affects clutch engagement as higher slip value will result in clutch\r\nthat grabs higher up / sooner. Too high slip torque value combined with low inertia of\r\npowertrain components might cause instability in powertrain solver.")]
        [ShowInSettings("Slip Torque", 10f, 5000f, 100f)]
        public float slipTorque = 500f;

        /// <summary>
        /// Maximum slip torque reduction at full damage (0-1). 0.6 = 60% slip torque loss at damage=1.
        /// </summary>
        /// <remarks>
        /// Inert as shipped. ClutchComponent.Damage is only ever reset to 0 - DamageHandler raises damage on the
        /// engine, the transmission and the wheels only - so this multiplies a permanent zero.
        /// </remarks>
        [Range(0f, 1f)]
        [Tooltip("Inert as shipped - clutch damage is never raised. Maximum slip torque reduction at full damage (0-1).")]
        public float damageSlipTorqueReduction = 0.6f;

        /// <summary>
        /// Additional RPM added to engagementRPM, scaled by throttle squared, so the clutch engages
        /// higher up under throttle.
        /// </summary>
        [Tooltip("Additional RPM added to the engagement RPM, scaled by throttle squared, so the clutch engages higher up under throttle.")]
        public float throttleEngagementOffsetRPM = 400f;

        /// <summary>
        /// Speed above which engagement blends toward full lockup, provided engine RPM is also
        /// above idleRPM * lockupRPMFactor.
        /// </summary>
        [ShowInSettings("Lockup Speed", 1f, 10f, 1f)]
        [Tooltip("Vehicle speed (m/s) above which the clutch blends toward full engagement, once engine RPM is above idleRPM * lockupRPMFactor.")]
        public float lockupSpeed = 1f;

        /// <summary>
        /// RPM factor above idle RPM required for high-speed lockup.
        /// </summary>
        [ShowInSettings("Lockup RPM Factor", 1.0f, 1.5f, 0.05f)]
        [Tooltip("Engine RPM must be above (idleRPM * this factor) for high-speed clutch lockup.")]
        public float lockupRPMFactor = 1.1f;

        /// <summary>
        /// Brake input threshold above which clutch starts to disengage at low speeds.
        /// Set to 1 to disable brake-based disengagement.
        /// </summary>
        [ShowInSettings("Brake Disengage Threshold", 0f, 1f, 0.1f)]
        [Tooltip("Brake input level above which the clutch starts disengaging at low speeds. Set to 1 to disable.")]
        public float brakeDisengageThreshold = 0.5f;

        /// <summary>
        /// Vehicle speed (m/s) below which heavy braking disengages the clutch.
        /// 0 falls back to lockupSpeed.
        /// </summary>
        [ShowInSettings("Brake Disengage Speed", 0f, 10f, 1f)]
        [Tooltip("Vehicle speed (m/s) below which heavy braking disengages the clutch. Set to 0 to follow Lockup Speed.")]
        public float brakeDisengageSpeed;

        /// <summary>
        /// Enable clutch disengagement when wheels lock up at high speed to prevent engine stall.
        /// </summary>
        [Tooltip("Enable clutch disengagement when wheels lock up at high speed to prevent engine stall.")]
        public bool highSpeedLockupProtection = true;

        /// <summary>
        /// Longitudinal slip threshold that triggers lockup protection. Higher = later intervention.
        /// </summary>
        [Range(0.1f, 0.9f)]
        [ShowInSettings("Lockup Slip Threshold", 0.1f, 0.9f, 0.05f)]
        [Tooltip("Longitudinal slip threshold that triggers lockup protection. Higher = later intervention.")]
        public float lockupSlipThreshold = 0.4f;

        /// <summary>
        /// Brake input above which high-speed wheel-lock protection can disengage the clutch.
        /// Independent of the low-speed brake-disengagement threshold.
        /// </summary>
        [Range(0f, 1f)]
        [Tooltip("Brake input threshold for high-speed wheel-lock protection.")]
        public float lockupProtectionBrakeThreshold = 0.5f;

        /// <summary>
        /// Fraction of RPM difference allowed for re-engagement. Lower = smoother but slower.
        /// </summary>
        [Range(0.05f, 0.4f)]
        [ShowInSettings("RPM Match Tolerance", 0.05f, 0.4f, 0.05f)]
        [Tooltip("Fraction of RPM difference allowed for re-engagement. Lower = smoother but slower.")]
        public float rpmMatchTolerance = 0.2f;

        /// <summary>
        /// Minimum speed (m/s) for high-speed lockup protection to activate.
        /// </summary>
        [ShowInSettings("Lockup Protection Min Speed", 2f, 20f, 1f)]
        [Tooltip("Minimum speed (m/s) for high-speed lockup protection to activate.")]
        public float lockupProtectionMinSpeed = 5f;

        [NonSerialized]
        private float _clutchEngagement;

        /// <summary>
        /// Smooth blend value for lockup protection (0 = normal, 1 = fully protected/disengaged).
        /// </summary>
        [NonSerialized]
        private float _lockupProtectionBlend;

        /// <summary>
        /// Time.fixedTime of the last auto-clutch decision. Decision runs once per FixedUpdate, not
        /// per substep: per-substep RPM oscillation otherwise collapses clutchInput to ~0 and pins
        /// the vehicle at crawling speed.
        /// </summary>
        [NonSerialized]
        private float _autoClutchLastFixedTime = -1f;

        /// <summary>
        /// Time.fixedTime of the last FixedUpdate with clutchInput > 0.05. Keeps the engagement-RPM
        /// hysteresis active for a short recovery window after stall protection forces clutchInput
        /// to 0, so steep-ratio gears (esp. reverse) don't have to free-rev to the high threshold to
        /// re-engage.
        /// </summary>
        [NonSerialized]
        private float _lastEngagedFixedTime = -1f;

        /// <summary>
        /// True while high-speed lockup protection is actively disengaging the clutch.
        /// </summary>
        [NonSerialized]
        [ShowInTelemetry]
        public bool lockupProtectionActive;

        /// <summary>
        /// Clutch engagement based on clutchInput and the clutchEngagementCurve
        /// </summary>
        [ShowInTelemetry(min: 0f, max: 1f, format: "0.00")]
        public float Engagement
        {
            get { return _clutchEngagement; }
        }

        /// <summary>
        /// Maximum torque the clutch friction surface can transmit at full engagement, after damage.
        /// </summary>
        private float EffectiveSlipTorque
        {
            get { return slipTorque * (1f - _damage * damageSlipTorqueReduction); }
        }

        /// <summary>
        /// Speed window for brake-based disengagement. Falls back to lockupSpeed when unset.
        /// </summary>
        private float BrakeDisengageSpeed
        {
            get { return brakeDisengageSpeed > 0f ? brakeDisengageSpeed : lockupSpeed; }
        }


        /// <summary>
        /// Recomputes _clutchEngagement from the current clutchInput via the engagement curve.
        /// QueryInertia, QueryAngularVelocity and ForwardStep read this shared value each
        /// substep, removing the one-substep engagement evaluation lag.
        /// </summary>
        private void RecalculateEngagement()
        {
            // A null or keyless curve evaluates to 0 for every input, pinning engagement at 0 and
            // making the clutch transmit nothing; fall back to the linear default.
            if (engagementCurve == null || engagementCurve.length < 2)
            {
                SetDefaultClutchEngagementCurve();
            }

            float e = engagementCurve.Evaluate(clutchInput);
            // Mathf.Clamp01()
            _clutchEngagement = e < 0f ? 0f : (e > 1f ? 1f : e);
        }


        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            inertia = 0.02f;

            EngineComponent engine = vehicleController.powertrain.engine;
            float peakTorque = engine.EstimatedPeakTorque;
            if (peakTorque <= 0f)
            {
                // Degenerate curve or RPM range leaves EstimatedPeakTorque at 0; size the capacity
                // from rated power at the limiter instead so it can never come out as 0.
                float limiterAngVel = engine.revLimiterRPM * EngineComponent.RPM_TO_ANGULAR_VELOCITY;
                peakTorque = PowerInKWToTorque(limiterAngVel, engine.maxPower);
            }

            slipTorque = peakTorque * 1.5f;
            if (slipTorque < MIN_SLIP_TORQUE)
            {
                slipTorque = MIN_SLIP_TORQUE;
            }

            SetDefaultClutchEngagementCurve();
            Output = vehicleController.powertrain.transmission;
        }


        public override void VC_Validate(VehicleController vc)
        {
            base.VC_Validate(vc);

            // Warnings
            if (vc.powertrain.engine.engineType == EngineComponent.EngineType.ICE
                && engagementRPM <= vc.powertrain.engine.idleRPM)
            {
                PC_LogWarning(
                    vc,
                    $"Clutch engagement RPM is too low on vehicle {vc.name}. Clutch might stay engaged while in idle. Increase clutch" +
                    " engagement RPM to be larger than engine idle RPM.");
            }

            // An empty but non-null curve evaluates to 0 everywhere, which pins engagement at 0.
            // Repair rather than only warn, same as the engagementRange guard below.
            if (engagementCurve == null || engagementCurve.length < 2)
            {
                PC_LogWarning(vc, "Clutch engagement curve is not set. Installing the default [0,0] to [1,1] curve.");
                SetDefaultClutchEngagementCurve();
            }

            // engagementRange divides the engagement ramp; zero/negative gives NaN or inverts it.
            if (engagementRange < 1f)
            {
                PC_LogWarning(vc, $"Clutch engagement range ({engagementRange}) is too low. Clamping to 1.");
                engagementRange = 1f;
            }

            // slipTorque is the friction capacity and multiplies every torque the clutch passes.
            if (slipTorque < MIN_SLIP_TORQUE)
            {
                PC_LogWarning(vc,
                              $"Clutch slip torque ({slipTorque} Nm) is too low on vehicle {vc.name}. The clutch would" +
                              $" transmit no torque. Clamping to {MIN_SLIP_TORQUE} Nm.");
                slipTorque = MIN_SLIP_TORQUE;
            }

            // Calculate default position if not set
            if (position == Vector3.zero && vc != null)
            {
                Vector3 dims = vc.dimensions;
                position = new Vector3(0f, dims.y * 0.25f, dims.z * 0.15f);  // Between engine and transmission
            }
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                clutchInput            = 0f;
                _clutchEngagement      = 0f;
                _lockupProtectionBlend = 0f;
                lockupProtectionActive = false;
                return true;
            }

            return false;
        }


        private void SetDefaultClutchEngagementCurve()
        {
            engagementCurve = new AnimationCurve(
                new Keyframe(0, 0),
                new Keyframe(1, 1)
            );
        }


        /// <summary>
        /// Finalizes clutchInput once per FixedUpdate, before engine integration, so every substep
        /// pass reads one engagement value.
        /// </summary>
        public void UpdateClutchInput()
        {
            UpdateClutchInput(Time.fixedDeltaTime);
        }


        /// <summary>
        /// Substep variant. substepDt bounds the per-step stall cap; the full fixed step is the
        /// conservative fallback.
        /// </summary>
        public void UpdateClutchInput(float substepDt)
        {
            if (_input == null || _output == null)
            {
                return;
            }

            // Clutch input shaft is the engine output shaft.
            inputAngularVelocity = vehicleController.powertrain.engine.outputAngularVelocity;

            // Adjust clutch engagement based on conditions
            if (controlType == ClutchControlType.Automatic)
            {
                EngineComponent engine = vehicleController.powertrain.engine;
                TransmissionComponent transmission = vehicleController.powertrain.transmission;
                float fuDt = Time.fixedDeltaTime;

                // Every RPM threshold in this controller is ICE-shaped. An electric motor makes
                // torque from 0 RPM, cannot stall, and has idleRPM forced to 0, so applying them
                // would hold it below a phantom stall floor at every stop.
                bool isICE = engine.engineType == EngineComponent.EngineType.ICE;

                // Stall floor: trip partway between stallRPM and idleRPM, not at idleRPM. The idle
                // governor sits at idleRPM, so an idleRPM threshold false-disconnects every time the
                // engine is loaded to its idle floor.
                const float STALL_DISENGAGE_FRACTION = 0.5f;
                float stallProtectionRPM = isICE
                                               ? engine.stallRPM + (engine.idleRPM - engine.stallRPM) *
                                                 STALL_DISENGAGE_FRACTION
                                               : 0f;

                // Once-per-FixedUpdate bookkeeping. Per-substep RPM oscillation otherwise collapses
                // clutchInput to ~0 and pins the vehicle. Stamped here rather than inside the branch
                // ladder so the stall guard below consumes the frame's decision too, instead of
                // letting a mid-frame RPM recovery apply a full FU of ramp from substep state.
                bool newFixedUpdate = Time.fixedTime != _autoClutchLastFixedTime;
                if (newFixedUpdate)
                {
                    _autoClutchLastFixedTime = Time.fixedTime;

                    // Lockup-protection blend is a dt-integrated state, so it has to advance no
                    // matter which branch the ladder takes; otherwise it freezes at whatever value
                    // it held when the clutch was last opened by a stall, shift or neutral.
                    UpdateLockupProtection(engine, transmission, fuDt);
                }

                // Stall protection runs every substep, not just once per FixedUpdate: a sudden brake
                // or wheel lock otherwise drags RPM past the stall floor mid-frame before the
                // once-per-FU decision below can react, and the engine dies. Engagement is capped at
                // the fraction of the floor band the engine has left rather than relayed to 0, so the
                // clutch settles on a sustainable slip instead of snapping open and re-grabbing.
                // Disengage-only, so it also runs under the shift profile below; neutral is out via
                // Gear != 0. Stamp _lastEngagedFixedTime so the re-engage recovery window survives.
                float stallCap = 1f;
                if (isICE && transmission.Gear != 0)
                {
                    float engineRPM = engine.OutputRPM;
                    if (engineRPM < stallProtectionRPM)
                    {
                        float floorBand = stallProtectionRPM - engine.stallRPM;
                        stallCap = floorBand > 1f ? (engineRPM - engine.stallRPM) / floorBand : 0f;
                        stallCap = stallCap < 0f ? 0f : (stallCap > 1f ? 1f : stallCap);

                        // Braking with no throttle: nothing to slip against, a braked or ABS-locked
                        // driveline only drags the engine, and the proportional cap parks it a few rpm
                        // above the floor where engine friction finishes it. Open fully instead.
                        if (vehicleController.input.InputSwappedBrakes > brakeDisengageThreshold &&
                            vehicleController.input.InputSwappedThrottle < Vehicle.INPUT_DEADZONE)
                        {
                            stallCap = 0f;
                        }
                    }

                    // The plate drags the crank by at most slipTorque * dt per step. Bound engagement
                    // so one step cannot take the engine from above the floor band to below stall
                    // RPM, which the reactive cap above only sees a step late. Only while the
                    // driveline is the slower side; on overrun the plate spins the engine up.
                    if (OutputRPM < engineRPM)
                    {
                        float omegaMargin = UnitConverter.RPMToAngularVelocity(engineRPM - stallProtectionRPM);
                        float dt = substepDt > Vehicle.SMALL_NUMBER ? substepDt : Time.fixedDeltaTime;
                        float torqueCap = engine.inertia * omegaMargin / dt;
                        float capacity = EffectiveSlipTorque;
                        // Linear engagement curve assumed for the map back to clutchInput, same as
                        // the proportional cap; a progressive curve only makes this conservative.
                        float momentumCap = capacity > MIN_SLIP_TORQUE ? torqueCap / capacity : 0f;
                        momentumCap = momentumCap < 0f ? 0f : (momentumCap > 1f ? 1f : momentumCap);
                        if (momentumCap < stallCap) stallCap = momentumCap;
                    }

                    if (engineRPM < stallProtectionRPM)
                    {
                        if (clutchInput > stallCap)
                        {
                            clutchInput = stallCap;
                        }

                        _lastEngagedFixedTime = Time.fixedTime;
                        RecalculateEngagement();
                        return;
                    }
                }

                if (newFixedUpdate)
                {
                    float targetClutchInput;
                    bool instantTransition = false;

                    // Stall prevention - immediate disconnect. Reachable while shifting or in
                    // neutral, which the per-substep guard above skips.
                    if (isICE && engine.OutputRPM < stallProtectionRPM)
                    {
                        targetClutchInput = 0f;
                        instantTransition = true;
                    }
                    // Shifting - |cos| ramp with a hard-zero window around the half point. The gear
                    // change happens on the Update clock, so relying on the cosine touching zero at
                    // exactly 0.5 leaves torque flowing through the ratio step; the window is sized
                    // so at least one FixedUpdate lands inside it.
                    else if (transmission.isShifting)
                    {
                        float shiftProgress = transmission.shiftProgress;
                        float halfWindow = transmission.shiftDuration > Vehicle.SMALL_NUMBER
                                               ? fuDt / transmission.shiftDuration
                                               : 0.5f;
                        if (halfWindow > 0.5f) halfWindow = 0.5f;

                        float fromHalf = shiftProgress - 0.5f;
                        if (fromHalf < 0f) fromHalf = -fromHalf;

                        if (fromHalf <= halfWindow)
                        {
                            targetClutchInput = 0f;
                        }
                        else
                        {
                            float cosValue = Mathf.Cos(Mathf.PI * shiftProgress);
                            targetClutchInput = cosValue < 0f ? -cosValue : cosValue;
                        }

                        // The profile assumes a closed clutch at shift start. One the stall guard or
                        // brake bleed already opened stays open through the disengage half instead of
                        // chasing the cosine back up into a braked driveline.
                        if (shiftProgress < 0.5f && targetClutchInput > clutchInput)
                        {
                            targetClutchInput = clutchInput;
                        }

                        // Dumping the clutch open is instant, taking it back up is rate limited, so
                        // capacity cannot step by slipTorque in a single substep.
                        instantTransition = targetClutchInput < clutchInput;
                        _lastEngagedFixedTime = -1f;
                    }
                    // Neutral gear - disengage clutch
                    else if (transmission.Gear == 0)
                    {
                        targetClutchInput = 0f;
                        _lastEngagedFixedTime = -1f;
                    }
                    // Electric motor in gear: nothing below applies, the coupling stays locked.
                    else if (!isICE)
                    {
                        targetClutchInput = 1f;
                    }
                    // Heavy braking at low speed - prevent stall
                    else if (brakeDisengageThreshold < 1f &&
                             vehicleController.input.InputSwappedBrakes > brakeDisengageThreshold &&
                             vehicleController.Speed < BrakeDisengageSpeed)
                    {
                        // Lower-bound the denominator so a near-1 threshold cannot amplify small
                        // brake inputs into a clutch disengage spike.
                        float disengageSpan = 1f - brakeDisengageThreshold;
                        if (disengageSpan < 0.1f) disengageSpan = 0.1f;
                        float brakeFactor = (vehicleController.input.InputSwappedBrakes - brakeDisengageThreshold)
                                          / disengageSpan;
                        if (brakeFactor > 1f) brakeFactor = 1f;

                        // Exponential bleed toward disengaged, ~30 ms time constant at full brake. A
                        // bare per-FixedUpdate fraction would make the bleed rate timestep dependent.
                        const float BRAKE_DISENGAGE_RATE = 35f;
                        targetClutchInput = clutchInput * Mathf.Exp(-BRAKE_DISENGAGE_RATE * brakeFactor * fuDt);
                    }
                    // Vehicle rolling opposite to the engaged gear (rolled backward after a spin-out
                    // while still in a forward gear, or the mirror case in reverse). Locking the clutch
                    // here couples the forward-revving engine to the backward-spinning drivetrain, bogs
                    // it past the stall floor and trips the instant disengage above, so the clutch
                    // limit-cycles 0<->partial and delivers no sustained torque. Govern engagement off
                    // engine headroom above idle with no ratchet/lockup: the clutch slips like a torque
                    // converter, passing engine torque to the drivetrain to arrest the roll and pull the
                    // vehicle the commanded way while the idle governor keeps the engine alive.
                    else if (RollingAgainstGear(transmission) &&
                             vehicleController.input.InputSwappedThrottle > Vehicle.INPUT_DEADZONE)
                    {
                        float reverseRollRange = engagementRange < 1f ? 1f : engagementRange;
                        targetClutchInput = (engine.OutputRPM - engine.idleRPM) / reverseRollRange;
                        targetClutchInput = targetClutchInput < 0f ? 0f : (targetClutchInput > 1f ? 1f : targetClutchInput);
                        if (clutchInput > 0.05f) _lastEngagedFixedTime = Time.fixedTime;
                    }
                    // Normal RPM-based engagement
                    else
                    {
                        float throttleInput = vehicleController.input.InputSwappedThrottle;
                        float effectiveEngagementRPM = engagementRPM + throttleEngagementOffsetRPM * (throttleInput * throttleInput);

                        // Hysteresis: once engaged (or within the recovery window below), anchor the
                        // disengage threshold to idle+200 instead of engagementRPM. Without it a
                        // low-power/high-gear engine bogs below the engage threshold under load and
                        // bistable-oscillates engage/disengage. Idle-anchored absolute threshold
                        // works for any engagementRPM; stall protection above stays the hard floor.
                        //
                        // Recovery window keeps the lowered threshold for a short period after last
                        // engagement so the value-gated (clutchInput > 0.05) check survives a stall
                        // cap, else steep gears (esp. reverse) must free-rev past the un-lowered
                        // threshold every attempt and never move.
                        const float STALL_RECOVERY_WINDOW = 0.5f;
                        bool inStallRecovery = _lastEngagedFixedTime >= 0f &&
                                               Time.fixedTime - _lastEngagedFixedTime < STALL_RECOVERY_WINDOW;
                        if (clutchInput > 0.05f || inStallRecovery)
                        {
                            effectiveEngagementRPM = engine.idleRPM + 200f;
                        }

                        // Max of crank RPM and the drivetrain-side shaft RPM, so the driven side can
                        // also call for engagement - overrun re-engagement and push-starting.
                        float referenceRPM = InputRPM > OutputRPM ? InputRPM : OutputRPM;

                        // Base engagement from RPM. Floored divisor; zero/negative would yield NaN past the clamps.
                        float safeEngagementRange = engagementRange < 1f ? 1f : engagementRange;
                        targetClutchInput = (referenceRPM - effectiveEngagementRPM) / safeEngagementRange;
                        targetClutchInput = targetClutchInput < 0f ? 0f : (targetClutchInput > 1f ? 1f : targetClutchInput);

                        // Slip-aware hold (ratchet): don't reduce engagement while above the stall
                        // floor under throttle. The proportional target is memoryless, so a loaded
                        // engine settling just below effectiveEngagementRPM collapses the target to
                        // 0 and the once-per-FU decision relays bang-bang, so engagement never
                        // climbs to lockup. Holding lets it climb on launch or hold a steady slip
                        // against an immovable load; if the engine bogs the condition drops and
                        // stall protection takes over.
                        if (clutchInput > 0.05f &&
                            throttleInput > 0.05f &&
                            engine.OutputRPM > stallProtectionRPM &&
                            targetClutchInput < clutchInput)
                        {
                            targetClutchInput = clutchInput;
                        }

                        // Consume the lockup-protection state advanced above.
                        if (_lockupProtectionBlend < 0.5f)
                        {
                            targetClutchInput = ApplyHighSpeedLockupBlend(targetClutchInput, engine, stallProtectionRPM);
                        }

                        if (_lockupProtectionBlend > 0f)
                        {
                            targetClutchInput = Mathf.Lerp(targetClutchInput, 0f, _lockupProtectionBlend);
                        }
                    }

                    // Smooth toward target at 8/s (0.24 step/FU, full engage in ~5 FU / 150 ms):
                    // brisk enough for launches, slow enough a low-power engine doesn't bog before
                    // finding equilibrium with the load. Stall and clutch release transition instantly.
                    if (instantTransition)
                    {
                        clutchInput = targetClutchInput;
                    }
                    else
                    {
                        clutchInput = Mathf.MoveTowards(clutchInput, targetClutchInput, 8f * fuDt);
                    }

                    clutchInput = clutchInput < 0f ? 0f : (clutchInput > 1f ? 1f : clutchInput);

                    // Stamp last-engaged time for the recovery-window hysteresis above.
                    if (clutchInput > 0.05f)
                    {
                        _lastEngagedFixedTime = Time.fixedTime;
                    }
                }
                // else: clutchInput remains stable across remaining substeps of this FixedUpdate.

                // Whatever branch decided, this step's crank momentum still bounds it.
                if (clutchInput > stallCap)
                {
                    clutchInput = stallCap;
                }
            }
            else if (controlType == ClutchControlType.UserInput)
            {
                // Pedal is 0 = released = engaged, 1 = pressed = disengaged, while clutchInput is
                // engagement. Single conversion point between the two.
                clutchInput = 1f - Mathf.Clamp01(vehicleController.input.Clutch);
            }

            RecalculateEngagement();
        }


        /// <summary>
        /// True when the vehicle is moving opposite to the selected gear direction above a small
        /// threshold, e.g. rolled backward after a spin-out while still in a forward gear. Neutral
        /// and near-standstill (normal launch) return false.
        /// </summary>
        private bool RollingAgainstGear(TransmissionComponent transmission)
        {
            int gear = transmission.Gear;
            if (gear == 0) return false;

            // m/s; above creep so a normal launch from standstill is not treated as a reverse roll.
            const float ROLL_THRESHOLD = 0.5f;
            float fwdVel = vehicleController.localForwardVelocity;
            return gear > 0 ? fwdVel < -ROLL_THRESHOLD : fwdVel > ROLL_THRESHOLD;
        }


        public override float QueryAngularVelocity(float angularVelocity, float dt)
        {
            inputAngularVelocity = angularVelocity;

            if (_output == null)
            {
                outputAngularVelocity = angularVelocity;
                return inputAngularVelocity;
            }

            // clutchInput is finalized in UpdateClutchInput before this pass runs.
            RecalculateEngagement();

            // Output plate speed is set by the drivetrain, not by plate clamp force, so the input
            // shaft speed is passed downstream unscaled and only the returned value is blended.
            // Scaling both by engagement made every degenerate branch that echoes the seed back
            // (neutral, unassigned output) report w*(e^2+1-e), a phantom slip of up to 25% that the
            // engine then fought with a large sync torque.
            float Wout = _output.QueryAngularVelocity(angularVelocity, dt);
            outputAngularVelocity = Wout;
            return Wout * _clutchEngagement + angularVelocity * (1f - _clutchEngagement);
        }


        public override float QueryInertia(float DeltaTime)
        {
            if (_output == null)
            {
                return inertia;
            }

            RecalculateEngagement();
            // Half the clutch inertia sits on the input plate, half on the output plate (same
            // split as ForwardStep); the output plate couples to the engine through engagement.
            float halfClutchInertia = inertia * 0.5f;
            return halfClutchInertia + (halfClutchInertia + _output.QueryInertia(DeltaTime)) * _clutchEngagement;
        }


        public override float ForwardStep(float torque, float inertiaSum, float DeltaTime)
        {
            inputTorque  = torque;
            inputInertia = inertiaSum;

            if (_output == null)
            {
                return torque;
            }

            RecalculateEngagement();

            // Half the inertia sits on the input plate, half on the output plate.
            float halfClutchInertia = inertia * 0.5f;
            outputInertia = (inertiaSum + halfClutchInertia) * _clutchEngagement + halfClutchInertia;

            // Torque converter creep, applied before the capacity clamp: an open clutch cannot
            // transmit, and creep injected after the clamp reaches the driveline with no reaction
            // upstream and no way for the engine to see it.
            outputTorque = inputTorque;
            ApplyCreepTorque(ref outputTorque, creepTorque);

            // Capacity clamp: engagement times damage-reduced slip torque.
            float outputTorqueClamp = EffectiveSlipTorque * _clutchEngagement;
            outputTorque = outputTorque < -outputTorqueClamp
                               ? -outputTorqueClamp
                               : (outputTorque > outputTorqueClamp ? outputTorqueClamp : outputTorque);

            // Send the torque downstream. The engine takes its reaction from QueryReturnTorque after
            // the wheels have stepped, so this return value only serves chained callers.
            float returnTorque = _output.ForwardStep(outputTorque, outputInertia, DeltaTime) * _clutchEngagement;

            // Clamp the return torque to capacity as well. Mathf.Clamp()
            returnTorque = returnTorque < -outputTorqueClamp ? -outputTorqueClamp : (returnTorque > outputTorqueClamp ? outputTorqueClamp : returnTorque);

            return returnTorque;
        }


        public override float QueryReturnTorque()
        {
            // Scale return torque by clutch engagement (same as ForwardStep)
            float returnTorque = (_output?.QueryReturnTorque() ?? 0f) * _clutchEngagement;

            // Clamp to clutch slip torque limit (apply damage-based reduction)
            float torqueClamp = EffectiveSlipTorque * _clutchEngagement;
            returnTorque = returnTorque < -torqueClamp ? -torqueClamp : (returnTorque > torqueClamp ? torqueClamp : returnTorque);

            return returnTorque;
        }


        /// <summary>
        /// Maximum torque magnitude the clutch can transmit at the current engagement, after damage.
        /// The engine uses this to bound how fast it synchronizes to the drivetrain so it cannot
        /// sync faster than the friction surface can physically transmit.
        /// </summary>
        public override float QueryTorqueCapacity()
        {
            // Scripted clutch input can change between drivetrain queries. Keep this public
            // capacity query on the same current-input contract as QueryInertia(),
            // QueryAngularVelocity(), and ForwardStep() instead of returning a stale cached value.
            RecalculateEngagement();
            return EffectiveSlipTorque * _clutchEngagement;
        }


        /// <summary>
        /// Blends target engagement toward full lockup above lockupSpeed once engine RPM clears
        /// idleRPM * lockupRPMFactor, scaled down as the selected ratio's synchronous speed
        /// approaches the stall floor.
        /// </summary>
        private float ApplyHighSpeedLockupBlend(float target, EngineComponent engine, float stallProtectionRPM)
        {
            float rpmThreshold = engine.idleRPM * lockupRPMFactor;
            if (engine.OutputRPM <= rpmThreshold || vehicleController.Speed <= lockupSpeed)
            {
                return target;
            }

            const float RPM_BLEND_RANGE = 200f;
            const float SPEED_BLEND_RANGE = 1f;
            float rpmBlend = (engine.OutputRPM - rpmThreshold) / RPM_BLEND_RANGE;
            float speedBlend = (vehicleController.Speed - lockupSpeed) / SPEED_BLEND_RANGE;
            float lockupBlend = rpmBlend < speedBlend ? rpmBlend : speedBlend;

            // Locking up drags the engine to this component's output shaft speed, i.e. the current
            // ratio's synchronous engine speed. Neither absolute road speed nor crank RPM says
            // whether that is survivable, so fade the blend out as the margin over the stall floor
            // shrinks; otherwise a gear far too tall for the road speed locks up and lugs the engine
            // out, which the stall guard then has to catch.
            const float LUG_MARGIN_RPM = 300f;
            float syncMargin = (OutputRPM - stallProtectionRPM) / LUG_MARGIN_RPM;
            if (syncMargin < lockupBlend) lockupBlend = syncMargin;

            lockupBlend = lockupBlend < 0f ? 0f : (lockupBlend > 1f ? 1f : lockupBlend);
            return target + (1f - target) * lockupBlend;
        }


        private void ApplyCreepTorque(ref float torque, float inCreepTorque)
        {
            if (inCreepTorque <= 0f || creepSpeedLimit <= 0f || !vehicleController.powertrain.engine.isRunning)
            {
                return;
            }

            // Fade creep out with speed and raise the torque toward it instead of replacing it. The
            // replace-within-a-band form stepped by 2x creepTorque at the band edge and by the full
            // creep torque at the speed limit, feeding the tyre solver a square wave.
            float speedFade = 1f - vehicleController.Speed / creepSpeedLimit;
            if (speedFade <= 0f)
            {
                return;
            }

            if (speedFade > 1f) speedFade = 1f;

            float creep = inCreepTorque * speedFade;
            if (torque < creep) torque = creep;
        }


        /// <summary>
        /// Advances the lockup-protection blend. Runs once per FixedUpdate independently of the
        /// engagement branch taken, so the dt-integrated state cannot freeze at a stale value.
        /// </summary>
        private void UpdateLockupProtection(EngineComponent engine, TransmissionComponent transmission, float dt)
        {
            if (!highSpeedLockupProtection || vehicleController.Speed <= lockupProtectionMinSpeed)
            {
                _lockupProtectionBlend = 0f;
                lockupProtectionActive = false;
                return;
            }
            // Calculate max slip and average angular velocity from driven wheels
            float maxSlip = 0f;
            float avgWheelAngVel = 0f;
            int drivenWheelCount = 0;

            for (int i = 0; i < vehicleController.powertrain.wheelCount; i++)
            {
                WheelComponent wheelComp = vehicleController.powertrain.wheels[i];
                if (wheelComp.wheelController == null) continue;

                // Check if wheel is driven (has input from powertrain)
                if (wheelComp.inputNameHash != 0)
                {
                    WheelController wc = wheelComp.wheelController;

                    // frictionSlip.x is longitudinal slip (negative during braking)
                    float absSlip = wc.frictionSlip.x < 0f ? -wc.frictionSlip.x : wc.frictionSlip.x;
                    if (absSlip > maxSlip) maxSlip = absSlip;

                    float absAngVel = wc.wheel.angularVelocity < 0f ? -wc.wheel.angularVelocity : wc.wheel.angularVelocity;
                    avgWheelAngVel += absAngVel;
                    drivenWheelCount++;
                }
            }

            if (drivenWheelCount > 0)
            {
                avgWheelAngVel /= drivenWheelCount;
            }

            bool isBraking = vehicleController.input.InputSwappedBrakes > lockupProtectionBrakeThreshold;

            float protectionNeed = 0f;
            if (isBraking && maxSlip > lockupSlipThreshold)
            {
                // Intensity scales with how far slip exceeds the threshold.
                float slipExcess = (maxSlip - lockupSlipThreshold) / (1f - lockupSlipThreshold);
                protectionNeed = slipExcess * 3f;
                protectionNeed = protectionNeed > 1f ? 1f : protectionNeed;
            }

            // Smooth protection blend: ramp up fast (10/s), decay slow (2/s) = built-in timeout
            if (protectionNeed > _lockupProtectionBlend)
            {
                _lockupProtectionBlend = Mathf.MoveTowards(_lockupProtectionBlend, protectionNeed, dt * 10f);
            }
            else
            {
                _lockupProtectionBlend = Mathf.MoveTowards(_lockupProtectionBlend, protectionNeed, dt * 2f);
            }

            // A good RPM match accelerates recovery.
            float rpmMatchQuality = CalculateRPMMatchQuality(avgWheelAngVel, engine, transmission);
            if (rpmMatchQuality > (1f - rpmMatchTolerance))
            {
                _lockupProtectionBlend = Mathf.MoveTowards(_lockupProtectionBlend, 0f, dt * 5f);
            }

            lockupProtectionActive = _lockupProtectionBlend > 0.1f;
        }


        /// <summary>
        /// Calculates how well engine RPM matches expected RPM based on wheel speed and gear ratio.
        /// Returns 0-1 where 1 = perfect match.
        /// </summary>
        private float CalculateRPMMatchQuality(float avgWheelAngVel, EngineComponent engine, TransmissionComponent transmission)
        {
            float wheelRPM = avgWheelAngVel * 9.5493f; // rad/s to RPM
            // currentGearRatio already includes finalGearRatio
            float gearRatio = transmission.currentGearRatio;
            gearRatio = gearRatio < 0f ? -gearRatio : gearRatio; // Absolute value for reverse

            // Cannot match RPM in neutral or with invalid gear ratio
            const float MIN_GEAR_RATIO = 0.1f;
            if (gearRatio < MIN_GEAR_RATIO)
            {
                return 0f;
            }

            float expectedEngineRPM = wheelRPM * gearRatio;

            // Use safe minimum RPM to prevent division issues
            const float MIN_RPM_FOR_MATCHING = 100f;
            float safeEngineRPM = engine.OutputRPM > MIN_RPM_FOR_MATCHING ? engine.OutputRPM : MIN_RPM_FOR_MATCHING;

            // Calculate normalized RPM difference
            float absDiff = expectedEngineRPM > safeEngineRPM
                ? expectedEngineRPM - safeEngineRPM
                : safeEngineRPM - expectedEngineRPM;
            float rpmDifference = absDiff / safeEngineRPM;

            // Convert to quality (0-1)
            float quality = 1f - rpmDifference;
            return quality < 0f ? 0f : (quality > 1f ? 1f : quality);
        }


        /// <summary>
        /// Gets the world position of the clutch component as the midpoint between engine and transmission.
        /// </summary>
        /// <param name="vc">The vehicle controller.</param>
        /// <returns>Clutch position in world space.</returns>
        public override Vector3 GetWorldPosition(VehicleController vc)
        {
            if (vc == null)
            {
                return Vector3.zero;
            }

            return Vector3.Lerp(vc.WorldEnginePosition, vc.WorldTransmissionPosition, 0.5f);
        }


#if UNITY_EDITOR
        /// <summary>
        /// Draws clutch gizmo as a disc shape.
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
            float scale = Mathf.Max(dimensions.x, dimensions.y, dimensions.z) * 0.045f;

            Transform vTransform = vehicleController.vehicleTransform ?? vehicleController.transform;
            Vector3 forward = vTransform.forward;

            Matrix4x4 originalMatrix = UnityEditor.Handles.matrix;
            Vector3 squishScale = new Vector3(1f, 1f, 0.2f);
            UnityEditor.Handles.matrix = Matrix4x4.TRS(worldPos, Quaternion.LookRotation(forward), squishScale);

            UnityEditor.Handles.color = new Color(0f, 1f, 0f, 1f);
            UnityEditor.Handles.CylinderHandleCap(0, Vector3.zero, Quaternion.identity, scale, EventType.Repaint);

            UnityEditor.Handles.matrix = originalMatrix;
        }
#endif
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Powertrain
{
    [CustomPropertyDrawer(typeof(ClutchComponent))]
    public partial class ClutchComponentDrawer : PowertrainComponentDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            DrawCommonProperties();

            ClutchComponent cc = SerializedPropertyHelper.GetTargetObjectOfProperty(property) as ClutchComponent;

            drawer.BeginSubsection("General");
            drawer.Field("controlType");

            drawer.BeginSubsection("Engagement");
            if (cc != null && cc.controlType == ClutchComponent.ClutchControlType.Automatic)
            {
                drawer.Field("engagementRPM");
                drawer.Field("throttleEngagementOffsetRPM");
                drawer.Field("engagementRange");

                drawer.BeginSubsection("Lockup");
                drawer.Field("lockupSpeed", true, "m/s");
                drawer.Field("lockupRPMFactor");
                drawer.EndSubsection();

                drawer.BeginSubsection("Stall Prevention");
                drawer.Field("brakeDisengageThreshold");
                drawer.Field("brakeDisengageSpeed", true, "m/s");
                drawer.EndSubsection();

                drawer.BeginSubsection("High-Speed Lockup Protection");
                drawer.Field("highSpeedLockupProtection");
                if (cc.highSpeedLockupProtection)
                {
                    drawer.Field("lockupProtectionBrakeThreshold");
                    drawer.Field("lockupSlipThreshold");
                    drawer.Field("rpmMatchTolerance");
                    drawer.Field("lockupProtectionMinSpeed", true, "m/s");
                    if (Application.isPlaying)
                    {
                        drawer.Label($"Protection Active:\t{cc.lockupProtectionActive}");
                    }
                }
                drawer.EndSubsection();
            }

            drawer.Field("engagementCurve");
            if (cc != null)
            {
                drawer.Label($"Current engagement:\t{cc.Engagement}");
                drawer.EndSubsection();

                drawer.Field("clutchInput", cc.controlType == ClutchComponent.ClutchControlType.Manual);

                switch (cc.controlType)
                {
                    case ClutchComponent.ClutchControlType.Automatic:
                        drawer.Info("Clutch input is being set automatically based on engine RPM.");
                        break;
                    case ClutchComponent.ClutchControlType.UserInput:
                        drawer.Info(
                            "Clutch input is being set through user input. Check input settings for 'Clutch' axis.");
                        break;
                    case ClutchComponent.ClutchControlType.Manual:
                    default:
                        drawer.Info(
                            "Clutch input is not being set due to the controlType being 'Manual'. Set it manually.");
                        break;
                }
            }

            drawer.Field("slipTorque", true, "Nm");
            drawer.Field("damageSlipTorqueReduction");

            drawer.BeginSubsection("Creep");
            drawer.Field("creepTorque",     true, "Nm");
            drawer.Field("creepSpeedLimit", true, "m/s");
            drawer.EndSubsection();
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
