// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using NWH.Common.Vehicles;
using NWH.WheelController3D;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Powertrain
{
    /// <summary>
    /// Type of differential mechanism for torque distribution.
    /// </summary>
    public enum DifferentialType
    {
        /// <summary>
        /// Open differential - no locking, allows free speed difference between outputs.
        /// Typical for economy cars. Can result in one-wheel spin and loss of traction.
        /// </summary>
        Open,

        /// <summary>
        /// Limited-slip differential - clutch-type with configurable locking characteristics.
        /// Ramp angles control locking behavior: lower angle = more locking. Set coast to 80-90° for 1-way (drift),
        /// equal to power for 2-way (race), or higher than power for 1.5-way (street).
        /// </summary>
        LSD,

        /// <summary>
        /// Locked differential - solid axle, both outputs always rotate at same speed.
        /// Typical for off-road vehicles. Maximum traction but poor cornering.
        /// </summary>
        Locked,

        /// <summary>
        /// Torsen (torque-sensing) differential - gear-type that biases torque to wheel with more traction.
        /// Very smooth and progressive. Typical for AWD center differentials (Audi Quattro, Subaru STI).
        /// </summary>
        Torsen
    }

    /// <summary>
    /// Differential component that distributes torque between two outputs (typically left and right wheels)
    /// while allowing speed differences during cornering and varying traction conditions.
    /// </summary>
    /// <remarks>
    /// Types are Open, LSD, Locked and Torsen. LSD locking comes from the ramp angles: shallower
    /// angles lock harder, powerRampAngle applies under acceleration and coastRampAngle under
    /// braking. Coast at 80-90° gives a 1-way LSD (drift), equal angles a 2-way (race), coast
    /// above power a 1.5-way.
    /// </remarks>
    /// <seealso cref="PowertrainComponent"/>
    /// <seealso cref="EngineComponent"/>
    /// <seealso cref="TransmissionComponent"/>
    /// <seealso cref="ClutchComponent"/>
    /// <seealso cref="WheelComponent"/>
    /// <seealso cref="Powertrain"/>
    [Serializable]
    public partial class DifferentialComponent : PowertrainComponent
    {
        /// <summary>
        /// Torque bias between left (A) and right (B) output in [0,1] ranges.
        /// </summary>
        [SerializeField]
        [Range(0, 1)]
        [ShowInTelemetry]
        [ShowInSettings("Bias A/B", 0f, 1f)]
        [Tooltip("Torque bias between left (A) and right (B) output in [0,1] ranges.")]
        public float biasAB = 0.5f;

        /// <summary>
        /// Type of differential mechanism.
        /// </summary>
        [ShowInTelemetry]
        [Tooltip("Type of differential mechanism. LSD uses ramp angles, Torsen uses TBR, Locked ignores other settings.")]
        public DifferentialType differentialType = DifferentialType.LSD;

        /// <summary>
        /// Preload torque in Nm. Base locking force always present in LSD, even when unloaded.
        /// Prevents one-wheel spin, affects turn-in behavior. Typical: 50-150 Nm.
        /// </summary>
        [Tooltip("Preload torque (Nm). Base locking force in LSD. Typical: 50-150 Nm for street, 100-200 Nm for race.")]
        [ShowInSettings("Preload Torque", 0f, 300f, 50f)]
        public float preloadTorque = 50f;

        /// <summary>
        /// Ramp angle for power/acceleration in degrees. Controls locking aggression under power.
        /// Lower/shallower angle = more aggressive locking. Typical: 45° baseline, 30° aggressive (drift), 60° mild (street).
        /// </summary>
        [Range(1f, 89f)]
        [Tooltip("Power ramp angle (degrees). Lower angle = more aggressive locking under acceleration. 45° = baseline, 30° = aggressive drift, 60° = mild street.")]
        [ShowInSettings("Power Ramp Angle", 1f, 89f, 5f)]
        public float powerRampAngle = 45f;

        /// <summary>
        /// Ramp angle for coast/braking in degrees. Controls locking under engine braking.
        /// Set to 89 for 1-way LSD (minimal coast lock), equal to powerRampAngle for 2-way, higher than power for 1.5-way.
        /// </summary>
        [Range(1f, 89f)]
        [Tooltip("Coast ramp angle (degrees). 89° = 1-way LSD (minimal coast lock), same as power = 2-way (race), higher than power = 1.5-way (street).")]
        [ShowInSettings("Coast Ramp Angle", 1f, 89f, 5f)]
        public float coastRampAngle = 45f;

        /// <summary>
        /// Torque bias ratio for Torsen differential. How much more torque can be sent to one wheel vs the other.
        /// Typical: 2.5-4.0. Higher = more bias to wheel with traction, but less ability to help stuck wheel.
        /// </summary>
        [Range(1f, 10f)]
        [Tooltip("Torque Bias Ratio for Torsen type. How much more torque the high-traction wheel can receive. Typical: 2.5-4.0 for AWD center diff.")]
        [ShowInSettings("Torque Bias Ratio", 1f, 10f, 0.5f)]
        public float torqueBiasRatio = 3f;

        /// <summary>
        /// Gear ratio for this differential. Scales angular velocity reported upstream and torque received.
        /// Use to compensate for different wheel sizes on connected axles. Default 1.0 (no effect).
        /// Example: If rear wheels are 1.25x larger than front, set rear diff ratio to 1.25.
        /// </summary>
        [Range(0.1f, 10f)]
        [Tooltip("Gear ratio for wheel size compensation. 1.0 = no change. Set to wheelDiameter ratio to compensate for different wheel sizes between axles.")]
        [ShowInSettings("Gear Ratio", 0.1f, 10f, 0.1f)]
        public float gearRatio = 1f;

        /// <summary>
        /// If true, the torque will be sent to left/right based on the steering input.
        /// </summary>
        [Tooltip("If true, the torque will be sent to left/right based on the steering input.")]
        public bool differentialSteering;

        /// <summary>
        /// Maximum differential steering range (0-1). At 0.8, full steering input gives 80% torque difference.
        /// Prevents track reversal at full steering lock.
        /// </summary>
        [Range(0.1f, 1f)]
        [Tooltip("Maximum differential steering range (0-1). At 0.8, full steering gives 80% torque difference. Prevents track reversal.")]
        public float steeringRange = 0.8f;

        public int outputBNameHash;

        /// <summary>
        /// Name of the second output component, persisted for stable link reconstruction across runtime sessions.
        /// Preferred over <see cref="outputBNameHash"/> which is kept as a legacy fallback.
        /// </summary>
        [SerializeField]
        public string outputBName = "";

        /// <summary>
        /// Slip torque coefficient for load-dependent locking. Multiplies input torque to determine locking strength.
        /// Higher = more aggressive load-sensitive locking. Typical: 0.3-0.8 for street, 0.5-1.2 for race.
        /// </summary>
        [Range(0f, 2f)]
        [Tooltip("Slip torque coefficient. Determines load-dependent locking strength (torque × coefficient). Typical: 0.5 for street, 0.8 for race.")]
        [ShowInSettings("LSD Slip Coefficient", 0f, 2f, 0.1f)]
        public float slipTorqueCoefficient = 0.5f;

        /// <summary>
        /// LSD effectiveness reduction at full damage (0-1). 0.7 = 70% LSD effectiveness loss at damage=1.
        /// </summary>
        /// <remarks>
        /// Inert as shipped. DifferentialComponent.Damage is only ever reset to 0 - DamageHandler raises damage on the
        /// engine, the transmission and the wheels only - so this multiplies a permanent zero.
        /// </remarks>
        [Range(0f, 1f)]
        [Tooltip("Inert as shipped - differential damage is never raised. LSD effectiveness reduction at full damage (0-1).")]
        public float damageLsdEffectivenessReduction = 0.7f;

        /// <summary>
        /// Preload reduction at full damage (0-1). 0.5 = 50% preload loss at damage=1.
        /// </summary>
        /// <remarks>
        /// Inert as shipped. DifferentialComponent.Damage is only ever reset to 0 - DamageHandler raises damage on the
        /// engine, the transmission and the wheels only - so this multiplies a permanent zero.
        /// </remarks>
        [Range(0f, 1f)]
        [Tooltip("Inert as shipped - differential damage is never raised. Preload reduction at full damage (0-1).")]
        public float damagePreloadReduction = 0.5f;

        /// <summary>
        /// Torque range in Nm over which power/coast transition is smoothed.
        /// Prevents abrupt handling changes at throttle lift. Typical: 50-200 Nm.
        /// </summary>
        [Tooltip("Torque range (Nm) for smooth power/coast transition. Prevents sudden handling changes at throttle lift. Typical: 100 Nm.")]
        public float powerCoastBlendZone = 100f;

        /// <summary>
        /// How quickly the LSD locks/unlocks. Higher = faster response but may oscillate at low physics rates.
        /// Range: 0.1 (slow, smooth) to 1.0 (instant). Typical: 0.3 for 50Hz, 0.5 for 120Hz+.
        /// </summary>
        [Range(0.05f, 1f)]
        [Tooltip("LSD response rate. Higher = faster lock/unlock. 0.3 = smooth for 50Hz, 0.5-0.8 = for high physics rates.")]
        public float lsdResponseRate = 0.3f;

        /// <summary>
        /// Locked-diff firmness [0,1] scaling the equalizing impulse (1 = rigid lock). Legacy values >1 clamp.
        /// </summary>
        [Range(0f, 1f)]
        [Tooltip("Locked diff firmness (0-1). 1 = rigid lock, lower = softer.")]
        public float lockedStiffness = 1f;

        /// <summary>
        /// Viscous damping coefficient for the locked differential, in N·m per rad/s of output speed difference.
        /// Added on top of the inertia-matched equalizing impulse. Set to 0 for the impulse alone.
        /// </summary>
        [Range(0f, 50f)]
        [Tooltip("Locked diff viscous damping (N·m per rad/s). Extra resistance to speed difference on top of the lock impulse. 0 = off.")]
        public float lockedDamping = 0f;

        /// <summary>
        /// Multiplier for max corrective torque relative to input torque.
        /// Prevents physics explosion on stuck wheels while allowing high torque.
        /// </summary>
        [Range(1f, 10f)]
        [Tooltip("Max corrective torque multiplier. Higher = more rigid lock but may oscillate. Default 3 = 3x input torque.")]
        public float lockedMaxTorqueMultiplier = 3f;

        /// <summary>
        /// Current locking percentage (0-1). Shows how much the differential is locked right now.
        /// 0 = fully open, 1 = fully locked. Useful for tuning and debugging.
        /// </summary>
        [ShowInTelemetry]
        [NonSerialized]
        public float lockingPercentage;

        /// <summary>
        /// Current torque split between outputs. -1 = all to A, 0 = balanced, +1 = all to B.
        /// Useful for tuning and debugging.
        /// </summary>
        [ShowInTelemetry]
        [NonSerialized]
        public float actualTorqueSplitAB;

        /// <summary>
        /// Speed difference between output A and output B in rad/s (Wa - Wb).
        /// Shows why the differential is working to lock. Positive = A spinning faster than B.
        /// </summary>
        [ShowInTelemetry(min: -500f, max: 500f, format: "0.0", unit: "rad/s")]
        [NonSerialized]
        public float speedDifference;

        /// <summary>
        /// Corrective torque being applied by the differential mechanism to resist speed difference.
        /// Shows how hard the diff is working. Higher absolute value = more locking force being applied.
        /// </summary>
        [ShowInTelemetry(min: -2000f, max: 2000f, format: "0.0", unit: "Nm")]
        [NonSerialized]
        public float correctiveTorque;

        /// <summary>
        /// Torque sent to output A (left). Shows actual torque after LSD correction.
        /// </summary>
        [ShowInTelemetry(min: -2000f, max: 2000f, format: "0.0", unit: "Nm")]
        [NonSerialized]
        public float torqueA;

        /// <summary>
        /// Torque sent to output B (right). Shows actual torque after LSD correction.
        /// </summary>
        [ShowInTelemetry(min: -2000f, max: 2000f, format: "0.0", unit: "Nm")]
        [NonSerialized]
        public float torqueB;

        /// <summary>
        /// Name of output A component for debugging context.
        /// </summary>
        [ShowInTelemetry]
        public string OutputA_Name
        {
            get { return _output?.name ?? "None"; }
        }

        /// <summary>
        /// Name of output B component for debugging context.
        /// </summary>
        [ShowInTelemetry]
        public string OutputB_Name
        {
            get { return _outputB?.name ?? "None"; }
        }

        /// <summary>
        /// Output A angular velocity in RPM for easy visualization.
        /// </summary>
        [ShowInTelemetry(min: 0f, max: 8000f, format: "0", unit: "RPM")]
        public float OutputA_RPM => _cachedWa * 9.5492965855137f;

        /// <summary>
        /// Output B angular velocity in RPM for easy visualization.
        /// </summary>
        [ShowInTelemetry(min: 0f, max: 8000f, format: "0", unit: "RPM")]
        public float OutputB_RPM => _cachedWb * 9.5492965855137f;

        /// <summary>
        /// Internal state for LSD corrective torque smoothing. Prevents flickering from rapid torque changes.
        /// Stores the exponentially smoothed corrective torque in N·m.
        /// </summary>
        [NonSerialized]
        private float _lockingBias = 0f;

        /// <summary>
        /// Smoothed corrective torque for locked differential to prevent oscillation.
        /// Stores exponentially filtered torque value.
        /// </summary>
        [NonSerialized]
        private float _smoothedLockedTorque = 0f;

        /// <summary>
        /// Smoothed corrective torque for Torsen differential. Damps jitter from the noisy tyre load signal.
        /// </summary>
        [NonSerialized]
        private float _smoothedTorsenBias = 0f;

        /// <summary>
        /// Minimum corrective-torque authority (Nm) for the locked differential at low input torque.
        /// Fixed physical floor so the lockedStiffness rigidity knob does not scale the saturation cap.
        /// </summary>
        private const float LOCKED_MIN_LOCK_AUTHORITY_NM = 1500f;

        /// <summary>
        /// Lock/unlock response rate for the locked-diff smoothing filter, calibrated per 0.02s (50Hz) step.
        /// </summary>
        private const float LOCKED_RESPONSE_RATE = 0.3f;

        /// <summary>
        /// Lock/unlock response rate for the Torsen smoothing filter, calibrated per 0.02s (50Hz) step.
        /// </summary>
        private const float TORSEN_RESPONSE_RATE = 0.3f;

        /// <summary>
        /// Cached angular velocity of output A from QueryAngularVelocity pass.
        /// Used in ForwardStep to avoid redundant tree traversal.
        /// </summary>
        [NonSerialized]
        private float _cachedWa;

        /// <summary>
        /// Cached angular velocity of output B from QueryAngularVelocity pass.
        /// Used in ForwardStep to avoid redundant tree traversal.
        /// </summary>
        [NonSerialized]
        private float _cachedWb;

        /// <summary>
        /// Reaction reflection weights (dWout/dWin) for output A and B, written by QueryInertia and
        /// consumed by QueryReturnTorque. Both are 1 for a symmetric 50/50 differential.
        /// </summary>
        [NonSerialized]
        private float _returnWeightA = 1f;

        [NonSerialized]
        private float _returnWeightB = 1f;

        /// <summary>
        /// Last finite upstream inertia, substituted when ForwardStep receives a non-finite one.
        /// </summary>
        [NonSerialized]
        private float _lastValidInertiaSum;

        /// <summary>
        /// Limits the non-finite input warning to a single log; the fault repeats every substep.
        /// </summary>
        [NonSerialized]
        private bool _invalidInputWarned;

        [NonSerialized]
        protected PowertrainComponent _outputB;

        /// <summary>
        /// Second output of differential.
        /// </summary>
        public PowertrainComponent OutputB
        {
            get { return _outputB; }
            set
            {
                if (value != this && WouldCreateOutputCycle(value))
                {
                    Debug.LogWarning($"{name}: Output B '{value?.name}' would create a powertrain cycle.");
                    return;
                }

                if (value == this)
                {
                    Debug.LogWarning($"{name}: PowertrainComponent Output can not be self.");
                    value = null;
                }

                if (value != null && value == _output)
                {
                    Debug.LogWarning($"{name}: Differential outputs must point at different components.");
                    return;
                }

                if (_outputB != null)
                {
                    RemoveOutputLink(_outputB);
                }

                if (value != null)
                {
                    PowertrainComponent previousInput = value.Input;
                    if (previousInput != null && previousInput != this)
                    {
                        previousInput.RemoveOutputLink(value);
                    }

                    _outputB        = value;
                    outputBNameHash = value.name.GetHashCode();
                    outputBName     = value.name;
                    value.SetInputLink(this);
                }
                else
                {
                    outputBNameHash = 0;
                    outputBName     = "";
                }
            }
        }


        internal override bool CanUseAsPrimaryOutput(PowertrainComponent target)
        {
            if (target != null && target == _outputB)
            {
                Debug.LogWarning($"{name}: Differential outputs must point at different components.");
                return false;
            }

            return true;
        }


        internal override void RemoveOutputLink(PowertrainComponent target)
        {
            bool removeA = target != null && _output == target;
            bool removeB = target != null && _outputB == target;
            if (!removeA && !removeB)
            {
                return;
            }

            // Remove both branches if legacy serialized data points both at the same target.
            if (removeA)
            {
                _output       = null;
                outputNameHash = 0;
                outputName     = "";
            }

            if (removeB)
            {
                _outputB        = null;
                outputBNameHash = 0;
                outputBName     = "";
            }

            if (target.Input == this)
            {
                target.SetInputLink(null);
            }
        }


        protected override void VC_Initialize()
        {
            LoadComponent(vehicleController, ref _outputB, ref outputBName, ref outputBNameHash);
            base.VC_Initialize();

            // Old serialized configurations could bypass the setters. Keep the primary branch and
            // drop the duplicate so one downstream component is never stepped twice in a substep.
            if (_output != null && _output == _outputB)
            {
                PC_LogWarning(vehicleController,
                              "Both outputs referenced the same component. OutputB has been disconnected.");
                _outputB        = null;
                outputBNameHash = 0;
                outputBName     = "";
            }
        }


        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            name    = "Differential";
            inertia = 0.02f;
        }


        public override void VC_Validate(VehicleController vc)
        {
            base.VC_Validate(vc);

            if (outputBNameHash == 0)
            {
                PC_LogWarning(vc, "PowertrainComponent output not set. Ensure the powertrain outputs are assigned.");
            }

            if (outputNameHash != 0 && outputNameHash == outputBNameHash)
            {
                PC_LogWarning(vc, "Both differential outputs point at the same component. Each branch has to drive a" +
                                  " different component or the second one overwrites the torque of the first.");
            }

            if (Application.isPlaying && Input == null)
            {
                PC_LogWarning(vc, "Differential has no input. Differentials that are in no way connected to the engine" +
                                  " will not be updated and should be removed or they might cause the wheels attached to them" +
                                  " to spin up slower than usual due to the inertia of a dangling/dead differential.");
            }

            if (!(gearRatio > Vehicle.SMALL_NUMBER) || float.IsInfinity(gearRatio))
            {
                PC_LogWarning(vc, $"Gear ratio ({gearRatio}) must be a finite positive value. Using 1 instead.");
            }
        }


        /// <summary>
        /// One guarded ratio shared by all four passes. Zero, negative or non-finite falls back to 1
        /// so the velocity, inertia, return-torque and torque passes cannot disagree.
        /// </summary>
        private float EffectiveGearRatio
        {
            get { return gearRatio > Vehicle.SMALL_NUMBER && !float.IsInfinity(gearRatio) ? gearRatio : 1f; }
        }


        /// <summary>
        /// How much of the outputs' relative motion is rigidly tied, 0 = free, 1 = spooled.
        /// Used to pick between the free (split-weighted) and locked (summed) inertia forms.
        /// </summary>
        private float GetLockFraction()
        {
            if (differentialSteering)
            {
                return 0f;
            }

            switch (differentialType)
            {
                case DifferentialType.Locked:
                    return 1f;
                case DifferentialType.LSD:
                    // Written by SolveLSD in the previous ForwardStep and already filtered.
                    return lockingPercentage < 0f ? 0f : (lockingPercentage > 1f ? 1f : lockingPercentage);
                default:
                    // A Torsen biases torque but does not kinematically tie its outputs.
                    return 0f;
            }
        }


        public override float QueryAngularVelocity(float angularVelocity, float dt)
        {
            inputAngularVelocity = angularVelocity;

            if (_output == null || _outputB == null)
            {
                return angularVelocity;
            }

            float ratio = EffectiveGearRatio;

            // Output side spins slower by gearRatio. Wheels report their own omega back regardless;
            // this keeps downstream telemetry consistent when gearRatio != 1.
            outputAngularVelocity = inputAngularVelocity / ratio;

            // Cached for ForwardStep to skip a second tree traversal.
            _cachedWa = _output.QueryAngularVelocity(outputAngularVelocity, dt);
            _cachedWb = _outputB.QueryAngularVelocity(outputAngularVelocity, dt);

            // Split-weighted mean, the transpose of the biasAB torque split in ForwardStep: an output
            // that receives no torque must not pull the reported input speed either. Equals the plain
            // mean at biasAB 0.5. Scaled by gearRatio for wheel-size compensation.
            return ((1f - biasAB) * _cachedWa + biasAB * _cachedWb) * ratio;
        }


        public override float QueryInertia(float DeltaTime)
        {
            if (_output == null || _outputB == null)
            {
                return inertia;
            }

            float Ia = _output.QueryInertia(DeltaTime);
            float Ib = _outputB.QueryInertia(DeltaTime);
            float wA = 1f - biasAB;
            float wB = biasAB;

            // Locked ties the outputs so their inertias add. Free outputs fed through the biasAB split
            // accelerate independently, giving the reciprocal form dW_in/dt = T*(wA^2/Ia + wB^2/Ib).
            // The two coincide for a symmetric axle at biasAB 0.5, which is the usual case.
            float ia = Ia > MIN_INERTIA ? Ia : MIN_INERTIA;
            float ib = Ib > MIN_INERTIA ? Ib : MIN_INERTIA;
            float invFree = wA * wA / ia + wB * wB / ib;
            float lockedInertia = Ia + Ib;
            float freeInertia = invFree > Vehicle.SMALL_NUMBER ? 1f / invFree : lockedInertia;

            float lockFraction = GetLockFraction();

            // dWout/dWin along the same reduction; QueryReturnTorque reflects each branch's reaction
            // by its own factor. Both are 1 when locked and for a symmetric 50/50 split.
            _returnWeightA = Mathf.Lerp(freeInertia * wA / ia, 1f, lockFraction);
            _returnWeightB = Mathf.Lerp(freeInertia * wB / ib, 1f, lockFraction);

            // Input is the fast side, so reflect output-side inertia by 1/gearRatio^2 (as in Transmission).
            float ratio = EffectiveGearRatio;
            return inertia + Mathf.Lerp(freeInertia, lockedInertia, lockFraction) / (ratio * ratio);
        }


        public override float QueryReturnTorque()
        {
            // Same coupling guard as the other three passes; a half-wired differential must not hand
            // the engine reaction torque from a branch it is not driving.
            if (_output == null || _outputB == null)
            {
                return 0f;
            }

            float torqueA = _output?.QueryReturnTorque() ?? 0f;
            float torqueB = _outputB?.QueryReturnTorque() ?? 0f;
            return (_returnWeightA * torqueA + _returnWeightB * torqueB) / EffectiveGearRatio;
        }

        // Rejects NaN/Inf inputs before they propagate downstream.
        private bool ValidateInputs(float torque, float inertia, float wa, float wb)
        {
            bool valid = true;
            valid &= CheckFinite(torque, "torque");
            valid &= CheckFinite(inertia, "inertia");
            valid &= CheckFinite(wa, "OutputA velocity");
            valid &= CheckFinite(wb, "OutputB velocity");
            return valid;
        }

        // Non-short-circuiting (&=) so every field is checked; the log itself fires once.
        private bool CheckFinite(float value, string label)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                if (!_invalidInputWarned)
                {
                    _invalidInputWarned = true;
                    Debug.LogWarning($"[Differential:{name}] Invalid {label}: {value}. Substituting a safe value.");
                }

                return false;
            }
            return true;
        }

        public override float ForwardStep(float torque, float inertiaSum, float DeltaTime)
        {
            inputTorque = torque;
            inputInertia = inertiaSum;

            if (_output == null || _outputB == null)
            {
                return torque;
            }

            // gearRatio multiplies torque for wheel-size compensation; EffectiveGearRatio is the single
            // guarded value shared with the three query passes.
            float effectiveRatio  = EffectiveGearRatio;
            float effectiveTorque = torque * effectiveRatio;

            // Cached from QueryAngularVelocity pass.
            float Wa = _cachedWa;
            float Wb = _cachedWb;

            if (ValidateInputs(effectiveTorque, inertiaSum, Wa, Wb))
            {
                _lastValidInertiaSum = inertiaSum;
            }
            else
            {
                // Substitute safe values rather than forwarding the rejected ones. These land in
                // wheelController.motorTorque and wheel.inertia, where a non-finite value poisons the
                // wheel's angular velocity for the rest of the session.
                effectiveTorque = 0f;
                inertiaSum      = _lastValidInertiaSum;
                Wa              = 0f;
                Wb              = 0f;
            }

            float Wdiff = Wa - Wb;
            speedDifference = Wdiff;

            float Ta = 0f;
            float Tb = 0f;
            float Tcorrective = 0f;

            if (differentialSteering)
            {
                // The type solvers are skipped here, so their lag filters would resume from stale state
                // on a runtime toggle. biasAB is intentionally unused; the split is steering-symmetric.
                _lockingBias          = 0f;
                _smoothedLockedTorque = 0f;
                _smoothedTorsenBias   = 0f;
                SolveDifferentialSteering(effectiveTorque, out Ta, out Tb);
            }
            else
            {
                switch (differentialType)
                {
                    case DifferentialType.Open:
                        Tcorrective = SolveOpen();
                        break;
                    case DifferentialType.Locked:
                        Tcorrective = SolveLocked(Wdiff, effectiveTorque, DeltaTime);
                        break;
                    case DifferentialType.LSD:
                        Tcorrective = SolveLSD(Wdiff, effectiveTorque, DeltaTime);
                        break;
                    case DifferentialType.Torsen:
                        Tcorrective = SolveTorsen(effectiveTorque, DeltaTime);
                        break;
                }

                // biasAB is the only axle-disconnect control there is, so the corrective term has to
                // fade out with it or a wizard-built FWD/RWD car ends up driving all four wheels.
                // 1 at an even split, 0 once one output is fully cut out.
                float biasEngagement = 4f * biasAB * (1f - biasAB);
                Tcorrective *= biasEngagement < 0f ? 0f : biasEngagement;

                // Biased base split plus corrective torque; Ta+Tb stays equal to effectiveTorque.
                // Positive Tcorrective shifts torque from fast output A to slow output B.
                Ta = (effectiveTorque * (1f - biasAB)) - Tcorrective;
                Tb = (effectiveTorque * biasAB) + Tcorrective;

                correctiveTorque = Tcorrective;
                float totalTorqueAB = WheelMathUtility.Abs(Ta) + WheelMathUtility.Abs(Tb) + 0.001f;
                actualTorqueSplitAB = (Tb - Ta) / totalTorqueAB;
            }

            torqueA = Ta;
            torqueB = Tb;

            // Reflect upstream inertia to the output frame by gearRatio^2 (matches torque*gearRatio above),
            // split by the squared torque weights so an output the split leaves undriven does not
            // integrate against driveline inertia it cannot feel. Halves at biasAB 0.5; total preserved.
            float totalInertia = (inertiaSum + inertia) * (effectiveRatio * effectiveRatio);
            float weightA = 1f - biasAB;
            float weightB = biasAB;
            float weightSq = weightA * weightA + weightB * weightB;
            float shareA = weightSq > Vehicle.SMALL_NUMBER ? weightA * weightA / weightSq : 0.5f;
            float outAInertia = totalInertia * shareA;
            float outBInertia = totalInertia * (1f - shareA);

            outputTorque  = Ta + Tb;
            outputInertia = outAInertia + outBInertia;

            return (_output.ForwardStep(Ta, outAInertia, DeltaTime) + _outputB.ForwardStep(Tb, outBInertia, DeltaTime)) / effectiveRatio;
        }

        /// <summary>
        /// Solves torque split for differential steering (tracked vehicles).
        /// </summary>
        private void SolveDifferentialSteering(float torque, out float Ta, out float Tb)
        {
            // Clamped to steeringRange so the slow track never reverses.
            float steeringInput = Mathf.Clamp(vehicleController.input.Steering, -steeringRange, steeringRange);
            Ta = torque * (1.0f + steeringInput) / 2.0f;
            Tb = torque * (1.0f - steeringInput) / 2.0f;

            lockingPercentage = 0f;
            correctiveTorque = 0f;

            // Same normalized form as the non-steering branch; positive reports torque toward B.
            actualTorqueSplitAB = (Tb - Ta) / (WheelMathUtility.Abs(Ta) + WheelMathUtility.Abs(Tb) + 0.001f);
        }

        /// <summary>
        /// Solves Open Differential logic.
        /// </summary>
        private float SolveOpen()
        {
            lockingPercentage = 0f;
            return 0f;
        }

        /// <summary>
        /// Solves locked differential coupling via an inertia-matched equalizing impulse.
        /// </summary>
        private float SolveLocked(float Wdiff, float torque, float DeltaTime)
        {
            // No authority at zero input torque: Wdiff here is shaft drift, not a real split.
            // Skipping the guard lets the floor inject ~1500 Nm and drives a stationary slide. Matches SolveLSD.
            if (WheelMathUtility.Abs(torque) < Vehicle.SMALL_NUMBER)
            {
                _smoothedLockedTorque = 0f;
                lockingPercentage = 0f;
                return 0f;
            }

            // Inertia-matched impulse to null the speed difference: T = I_rel * Wdiff / dt.
            // lockedStiffness scales it as a [0,1] firmness (1 = rigid lock); legacy >1 values clamp.
            float Ia = GetEffectiveOutputInertia(_output, DeltaTime);
            float Ib = GetEffectiveOutputInertia(_outputB, DeltaTime);
            float sumInertia = Ia + Ib;
            float reducedInertia = sumInertia > Vehicle.SMALL_NUMBER ? (Ia * Ib) / sumInertia : 0f;
            float firmness = lockedStiffness < 0f ? 0f : (lockedStiffness > 1f ? 1f : lockedStiffness);
            float proportionalTorque = DeltaTime > 0.0001f ? reducedInertia * Wdiff / DeltaTime * firmness : 0f;

            // Viscous term in Nm per rad/s of speed difference. Differentiating Wdiff here amplified
            // substep-to-substep noise instead of damping it.
            float Tcorrective = proportionalTorque + lockedDamping * Wdiff;

            // Soft saturation to prevent physics explosion on stuck wheels.
            // Floor keeps minimum lock authority at low input torque, tied to a fixed physical torque
            // so the lockedStiffness rigidity knob does not scale the cap.
            float maxCorrective = Mathf.Max(WheelMathUtility.Abs(torque) * lockedMaxTorqueMultiplier, LOCKED_MIN_LOCK_AUTHORITY_NM);
            if (WheelMathUtility.Abs(Tcorrective) > maxCorrective)
            {
                Tcorrective = WheelMathUtility.Sign(Tcorrective) * maxCorrective;
            }

            // Smoothing for stability (frame-rate independent, calibrated for 0.02s / 50Hz)
            float smoothingRate = 1f - Mathf.Pow(1f - LOCKED_RESPONSE_RATE, DeltaTime / 0.02f);
            _smoothedLockedTorque = Mathf.Lerp(_smoothedLockedTorque, Tcorrective, smoothingRate);
            Tcorrective = _smoothedLockedTorque;

            lockingPercentage = 1f; // Locked is always functionally 100% locked
            return Tcorrective;
        }

        

        /// <summary>
        /// Solves Limited Slip Differential (LSD) logic using ramp angles and clutch locking.
        /// </summary>
        private float SolveLSD(float Wdiff, float torque, float DeltaTime)
        {
            float absTorque = WheelMathUtility.Abs(torque);

            // Acts open when unloaded to avoid oscillation.
            if (absTorque < Vehicle.SMALL_NUMBER)
            {
                _lockingBias = 0f;
                lockingPercentage = 0f;
                return 0f;
            }

            // Active ramp angle blended power<->coast across powerCoastBlendZone.
            float powerCoastBlend = powerCoastBlendZone > 1f
                ? Mathf.SmoothStep(0f, 1f, (torque + powerCoastBlendZone) / (2f * powerCoastBlendZone))
                : (torque > 0f ? 1f : 0f);
            float activeRampAngle = Mathf.Clamp(Mathf.Lerp(coastRampAngle, powerRampAngle, powerCoastBlend), 1f, 89f);

            // Ramp factor: F_clutch = F_input / tan(angle).
            float rampAngleRad = activeRampAngle * Mathf.Deg2Rad;
            float tanAngle = Mathf.Tan(rampAngleRad);
            float rampFactor = (WheelMathUtility.Abs(tanAngle) > 0.001f) ? (1.0f / tanAngle) : 0f;

            // Locking force, scaled down by damage.
            float effectiveSlipCoeff = slipTorqueCoefficient * (1f - _damage * damageLsdEffectivenessReduction);
            float effectivePreload = preloadTorque * (1f - _damage * damagePreloadReduction);
            float loadDependentSlip = absTorque * effectiveSlipCoeff;
            float lockingForce = effectivePreload + (loadDependentSlip * rampFactor);

            // A clutch pack transmits min(capacity, whatever nulls the speed difference), so bound the
            // couple by the inertia-matched impulse as SolveLocked does. Without it the law is an
            // unbounded proportional gain that diverges at low ramp angles or high preload. The impulse
            // is odd through zero, so no WheelMathUtility.Sign(0) bias while driving straight.
            float Ia = GetEffectiveOutputInertia(_output, DeltaTime);
            float Ib = GetEffectiveOutputInertia(_outputB, DeltaTime);
            float sumInertia = Ia + Ib;
            float reducedInertia = sumInertia > Vehicle.SMALL_NUMBER ? (Ia * Ib) / sumInertia : 0f;
            float syncTorque = DeltaTime > 0.0001f ? reducedInertia * Wdiff / DeltaTime : 0f;
            float absSyncTorque = WheelMathUtility.Abs(syncTorque);
            float targetTcorrective = absSyncTorque > lockingForce
                                          ? WheelMathUtility.Sign(syncTorque) * lockingForce
                                          : syncTorque;

            // Response-rate hysteresis, framerate-independent (calibrated for 0.02s / 50Hz).
            float adjustedRate = 1f - Mathf.Pow(1f - lsdResponseRate, DeltaTime / 0.02f);
            _lockingBias = Mathf.Lerp(_lockingBias, targetTcorrective, adjustedRate);
            float Tcorrective = _lockingBias;

            // Locked fraction is the share of the equalizing impulse the clutch can provide, not
            // clutch-capacity utilization. A holding clutch at matched speed is therefore locked,
            // while a saturated clutch that cannot synchronize the outputs is only partially locked.
            lockingPercentage = lockingForce <= Vehicle.SMALL_NUMBER
                                    ? 0f
                                    : (absSyncTorque <= Vehicle.SMALL_NUMBER
                                           ? 1f
                                           : Mathf.Clamp01(WheelMathUtility.Abs(Tcorrective) / absSyncTorque));
            return Tcorrective;
        }

        /// <summary>
        /// Solves Torsen (Torque Sensing) Differential logic based on wheel loads.
        /// </summary>
        private float SolveTorsen(float torque, float DeltaTime)
        {
            float loadA = GetOutputLoad(_output);
            float loadB = GetOutputLoad(_outputB);

            float totalLoad = loadA + loadB;
            float loadRatio = totalLoad > 0.1f ? (loadB - loadA) / totalLoad : 0f;

            // TBR -> 0-1 bias range; TBR 3.0 = 3:1 max split.
            float maxBias = (torqueBiasRatio - 1f) / (torqueBiasRatio + 1f);

            float biasFactor = Mathf.Clamp(loadRatio, -maxBias, maxBias);

            float targetTcorrective = torque * 0.5f * biasFactor;

            if (float.IsNaN(targetTcorrective)) targetTcorrective = 0f;

            // Framerate-independent smoothing (calibrated for 0.02s / 50Hz); damps load-signal jitter.
            float adjustedRate = 1f - Mathf.Pow(1f - TORSEN_RESPONSE_RATE, DeltaTime / 0.02f);
            _smoothedTorsenBias = Mathf.Lerp(_smoothedTorsenBias, targetTcorrective, adjustedRate);
            float Tcorrective = _smoothedTorsenBias;

            // Torsen changes torque bias but never couples the shafts as a locked inertia.
            lockingPercentage = 0f;
            return Tcorrective;
        }

        /// <summary>
        /// Inertia an output actually integrates over this substep. Wheels integrate omega over
        /// wheel.inertia (tire + reflected driveline, set in WheelComponent.ForwardStep), so sizing
        /// the lock impulse from bare QueryInertia leaves the lock far too soft in low gears.
        /// Recurses into nested differentials; anything else falls back to QueryInertia.
        /// </summary>
        private static float GetEffectiveOutputInertia(PowertrainComponent comp, float DeltaTime)
        {
            if (comp is WheelComponent wheelComp && wheelComp.wheelController != null)
            {
                float effective = wheelComp.wheelController.wheel.inertia;
                return effective > MIN_INERTIA ? effective : comp.QueryInertia(DeltaTime);
            }

            if (comp is DifferentialComponent diff && diff._output != null && diff._outputB != null)
            {
                float downstream = GetEffectiveOutputInertia(diff._output, DeltaTime) +
                                   GetEffectiveOutputInertia(diff._outputB, DeltaTime);
                float ratioSq = diff.gearRatio * diff.gearRatio;
                return diff.inertia + (ratioSq > Vehicle.SMALL_NUMBER ? downstream / ratioSq : downstream);
            }

            return comp.QueryInertia(DeltaTime);
        }


        /// <summary>
        /// Helper to retrieve traction load from a connected component, as vertical tyre load in N.
        /// Supports nested differentials by recursively summing downstream loads.
        /// </summary>
        /// <remarks>
        /// Only the ratio between the two outputs matters. counterTorque is not usable here: it is the
        /// reaction to the torque this differential just sent that wheel, so a Torsen driven from it
        /// closes a unity-gain loop on its own output, and it is in Nm while the fallback was in N.
        /// </remarks>
        private float GetOutputLoad(PowertrainComponent comp)
        {
            if (comp is WheelComponent wc && wc.wheelController != null)
            {
                float load = wc.wheelController.load;
                return float.IsNaN(load) || load < 0f ? 0f : load;
            }

            // Nested differential: sum the downstream loads.
            if (comp is DifferentialComponent dc)
            {
                float loadA = dc._output != null ? GetOutputLoad(dc._output) : 1f;
                float loadB = dc._outputB != null ? GetOutputLoad(dc._outputB) : 1f;
                return loadA + loadB;
            }

            return 1f;
        }


        /// <summary>
        /// Gets the world position of the differential component.
        /// Calculates position as midpoint between its two outputs.
        /// </summary>
        public override Vector3 GetWorldPosition(VehicleController vc)
        {
            if (vc == null)
            {
                return Vector3.zero;
            }

            // Midpoint between the two outputs.
            Vector3 posA = _output?.GetWorldPosition(vc) ?? Vector3.zero;
            Vector3 posB = _outputB?.GetWorldPosition(vc) ?? Vector3.zero;

            if (_output != null && _outputB != null)
            {
                return (posA + posB) * 0.5f;
            }
            else if (_output != null)
            {
                return posA;
            }
            else if (_outputB != null)
            {
                return posB;
            }

            // Fallback to vehicle center
            Transform vTransform = vc.vehicleTransform ?? vc.transform;
            return vTransform.position;
        }


#if UNITY_EDITOR
        /// <summary>
        /// Draws differential gizmo as a sphere with shaft connections to both outputs.
        /// </summary>
        public override void VC_DrawGizmos()
        {
            base.VC_DrawGizmos();

            if (vehicleController == null)
            {
                return;
            }

            // Edit mode has not run VC_Initialize, so resolve the links before drawing shafts.
            if (!Application.isPlaying)
            {
                LoadComponentFromHash(vehicleController, ref _output, ref outputNameHash);
                LoadComponentFromHash(vehicleController, ref _outputB, ref outputBNameHash);
            }

            Vector3 worldPos = GetWorldPosition(vehicleController);

            if (_output != null)
            {
                DrawShaftGizmo(vehicleController, worldPos, _output, outputTorque * (1f - biasAB));
            }

            if (_outputB != null)
            {
                DrawShaftGizmo(vehicleController, worldPos, _outputB, outputTorque * biasAB);
            }

            // Diff body sphere.
            Vector3 dimensions = vehicleController.dimensions;
            float scale = Mathf.Max(dimensions.x, dimensions.y, dimensions.z) * 0.03f;

            UnityEditor.Handles.color = new Color(1f, 0.5f, 0f, 1f); // Orange
            UnityEditor.Handles.SphereHandleCap(0, worldPos, Quaternion.identity, scale, EventType.Repaint);
        }
#endif
    }
}

#if UNITY_EDITOR

namespace NWH.VehiclePhysics2.Powertrain
{
    [CustomPropertyDrawer(typeof(DifferentialComponent))]
    public partial class DifferentialComponentDrawer : PowertrainComponentDrawer
    {
        public override void DrawPowertrainOutputSection(ref Rect rect, VehicleController vc, PowertrainComponent pc)
        {
            DifferentialComponent dc = pc as DifferentialComponent;
            if (dc == null)
            {
                return;
            }

            int resolvedSelectionA = ResolveOutputIndex(dc.outputName, dc.outputNameHash);
            int resolvedSelectionB = ResolveOutputIndex(dc.outputBName, dc.outputBNameHash);
            int displayedSelectionA = resolvedSelectionA < 0 ? 0 : resolvedSelectionA;
            int displayedSelectionB = resolvedSelectionB < 0 ? 0 : resolvedSelectionB;

            int selectedA = EditorGUI.Popup(drawer.positionRect, "OutputA",
                                            displayedSelectionA, componentNames.ToArray());
            drawer.Space(22);

            int selectedB = EditorGUI.Popup(drawer.positionRect, "OutputB",
                                            displayedSelectionB, componentNames.ToArray());

            drawer.Space(22);

            // Compared against the displayed index, so a repaint on its own cannot write an output.
            bool outputAChanged = selectedA != displayedSelectionA;
            bool outputBChanged = selectedB != displayedSelectionB;
            if (outputAChanged || outputBChanged)
            {
                Undo.RecordObject(vc, "Differential output change");
                if (outputAChanged)
                {
                    dc.Output = components[selectedA];
                }

                if (outputBChanged)
                {
                    dc.OutputB = components[selectedB];
                }

                EditorUtility.SetDirty(vc);
            }
        }


        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            DrawCommonProperties();

            drawer.BeginSubsection("Differential Settings");

            drawer.Field("differentialSteering");

            if (property.FindPropertyRelative("differentialSteering").boolValue == true)
            {
                drawer.Field("steeringRange");
                drawer.Field("biasAB");
                drawer.Field("gearRatio");
                drawer.Info(
                    "Differential steering mode: torque distributed based on steering input. Steering range prevents track reversal. Bias A/B does not affect the torque split here, only the inertia and reported velocity weighting - leave it at 0.5 unless the tracks differ.");
                drawer.EndSubsection();
                drawer.EndProperty();
                return true;
            }

            drawer.Field("differentialType");
            int diffTypeValue = property.FindPropertyRelative("differentialType").enumValueIndex;
            DifferentialType diffType = (DifferentialType)diffTypeValue;

            drawer.Field("biasAB");
            drawer.Field("gearRatio");

            // Per-type fields.
            switch (diffType)
            {
                case DifferentialType.Open:
                    drawer.Info("Open differential: no locking, free speed difference. Can cause one-wheel spin.");
                    break;

                case DifferentialType.Locked:
                    drawer.Field("lockedStiffness");
                    drawer.Field("lockedDamping");
                    drawer.Field("lockedMaxTorqueMultiplier");
                    drawer.Info("Locked differential: solid axle, both wheels same speed. Stiffness = rigidity, Damping = oscillation prevention, MaxTorque = saturation limit.");
                    break;

                case DifferentialType.LSD:
                    drawer.Field("preloadTorque");
                    drawer.Field("slipTorqueCoefficient");
                    drawer.Field("damageLsdEffectivenessReduction");
                    drawer.Field("damagePreloadReduction");
                    drawer.Field("powerRampAngle");
                    drawer.Field("coastRampAngle");
                    drawer.Field("powerCoastBlendZone");
                    drawer.Field("lsdResponseRate");

                    drawer.Info("LSD: Slip coefficient controls load-dependent locking (torque × coefficient = locking force). Ramp angles: Lower = more locking. Coast 80-90° = 1-way (drift), coast = power = 2-way (race).");

                    string[] lsdPresetNames = new string[] { "-----", "Street LSD", "Race LSD (2-way)", "Drift LSD (1-way)", "Off-Road" };
                    int selectedPreset = EditorGUI.Popup(drawer.positionRect, "Apply Preset", 0, lsdPresetNames);
                    drawer.Space(22);

                    ApplyLSDPreset(property, selectedPreset);
                    break;

                case DifferentialType.Torsen:
                    drawer.Field("torqueBiasRatio");
                    drawer.Info("Torsen: Gear-type differential. Smooth and progressive. Typical for AWD center diffs. TBR of 3.0 = 75% to high-traction wheel.");

                    string[] torsenPresetNames = new string[] { "-----", "Torsen AWD", "Off-Road Torsen" };
                    int selectedTorsenPreset = EditorGUI.Popup(drawer.positionRect, "Apply Preset", 0, torsenPresetNames);
                    drawer.Space(22);

                    if (selectedTorsenPreset == 1) // Torsen AWD
                    {
                        property.FindPropertyRelative("biasAB").floatValue = 0.5f;
                        property.FindPropertyRelative("torqueBiasRatio").floatValue = 3f;
                    }
                    else if (selectedTorsenPreset == 2) // Off-Road Torsen
                    {
                        property.FindPropertyRelative("biasAB").floatValue = 0.5f;
                        property.FindPropertyRelative("torqueBiasRatio").floatValue = 2.5f;
                    }
                    break;
            }

            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }

        // Persisted name is the stable key; the hash is only a fallback for legacy saved data.
        private int ResolveOutputIndex(string outputName, int outputNameHash)
        {
            int index = string.IsNullOrEmpty(outputName) ? -1 : componentNames.IndexOf(outputName);
            return index >= 0 ? index : componentNames.FindIndex(n => n.GetHashCode() == outputNameHash);
        }


        private void ApplyLSDPreset(SerializedProperty property, int selectedPreset)
        {
            if (selectedPreset == 1) // Street LSD (1.5-way)
            {
                property.FindPropertyRelative("biasAB").floatValue = 0.5f;
                property.FindPropertyRelative("preloadTorque").floatValue = 50f;
                property.FindPropertyRelative("slipTorqueCoefficient").floatValue = 0.5f; // Moderate load-dependent locking
                property.FindPropertyRelative("powerRampAngle").floatValue = 45f;
                property.FindPropertyRelative("coastRampAngle").floatValue = 60f; // Higher = less coast lock (1.5-way)
                property.FindPropertyRelative("powerCoastBlendZone").floatValue = 100f;
                property.FindPropertyRelative("lsdResponseRate").floatValue = 0.3f;
            }
            else if (selectedPreset == 2) // Race LSD (2-way)
            {
                property.FindPropertyRelative("biasAB").floatValue = 0.5f;
                property.FindPropertyRelative("preloadTorque").floatValue = 100f;
                property.FindPropertyRelative("slipTorqueCoefficient").floatValue = 0.8f; // Aggressive load-dependent locking
                property.FindPropertyRelative("powerRampAngle").floatValue = 45f;
                property.FindPropertyRelative("coastRampAngle").floatValue = 45f; // Equal = 2-way
                property.FindPropertyRelative("powerCoastBlendZone").floatValue = 100f;
                property.FindPropertyRelative("lsdResponseRate").floatValue = 0.3f;
            }
            else if (selectedPreset == 3) // Drift LSD (1-way)
            {
                property.FindPropertyRelative("biasAB").floatValue = 0.5f;
                property.FindPropertyRelative("preloadTorque").floatValue = 75f;
                property.FindPropertyRelative("slipTorqueCoefficient").floatValue = 0.6f; // Mid-range load-dependent locking
                property.FindPropertyRelative("powerRampAngle").floatValue = 35f; // Low = aggressive lock on power
                property.FindPropertyRelative("coastRampAngle").floatValue = 80f; // High = almost no coast lock (1-way)
                property.FindPropertyRelative("powerCoastBlendZone").floatValue = 100f;
                property.FindPropertyRelative("lsdResponseRate").floatValue = 0.3f;
            }
            else if (selectedPreset == 4) // Off-Road (2-way, strong lock)
            {
                property.FindPropertyRelative("biasAB").floatValue = 0.5f;
                property.FindPropertyRelative("preloadTorque").floatValue = 80f;
                property.FindPropertyRelative("slipTorqueCoefficient").floatValue = 0.7f; // Strong load-dependent locking
                property.FindPropertyRelative("powerRampAngle").floatValue = 40f; // Fairly aggressive
                property.FindPropertyRelative("coastRampAngle").floatValue = 40f; // 2-way for predictable handling
                property.FindPropertyRelative("powerCoastBlendZone").floatValue = 100f;
                property.FindPropertyRelative("lsdResponseRate").floatValue = 0.3f;
            }
        }
    }
}

#endif
