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
using NWH.VehiclePhysics2.Powertrain;
using NWH.VehiclePhysics2.Powertrain.Wheel;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// Converts steering input into per-wheel steer angles, with Ackermann geometry on two-wheel
    /// axles, speed-sensitive angle and rate reduction, and visual steering wheel animation.
    /// Front and rear steering both come from the wheel group steer coefficients.
    /// </summary>
    /// <seealso cref="VehicleController"/>
    /// <seealso cref="VehicleComponent"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.WheelComponent"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.Wheel.WheelGroup"/>
    /// <seealso cref="NWH.VehiclePhysics2.Input.VehicleInputHandler"/>
    [Serializable]
    public partial class Steering : VehicleComponent
    {
        /// <summary>
        /// Current steering angle in degrees applied to the wheels.
        /// </summary>
        /// <remarks>
        /// Post-processing angle: speed-sensitive curve, rate limit and smoothing already applied.
        /// Positive is right, negative is left, normally within +/- maximumSteerAngle.
        /// </remarks>
        [ShowInTelemetry]
        [Tooltip("Current steer angle.")]
        public float angle;

        /// <summary>
        /// Maximum steering rate in degrees per second. Applies whenever useRawInput is false. 0 or less removes the limit.
        /// </summary>
        /// <remarks>
        /// Stands in for power steering response time. 60-120 deg/s simulates a heavy vehicle;
        /// 300-500 deg/s simulates a sports car. At 30° max steer angle and 180 deg/s, full lock to lock
        /// takes 0.33 s.
        /// </remarks>
        [Tooltip(
            "Limits how fast the wheels can steer, in degrees per second. Applies whenever Raw Input is off. " +
            "E.g. 60 deg/s means wheels with a 30 degree steer angle take 1 second to go from full left to full right. " +
            "Set to 0 to remove the limit.")]
        [ShowInSettings("deg/s Limit", 50f, 500f, 10f)]
        public float degreesPerSecondLimit = 180f;

        /// <summary>
        /// Time in seconds for steering to reach its target angle.
        /// Uses SmoothDamp to give steering a sense of momentum.
        /// </summary>
        /// <remarks>
        /// Sports car 0.04-0.06 s, sedan 0.06-0.10 s, truck or SUV 0.10-0.15 s.
        /// </remarks>
        [Range(0.01f, 0.3f)]
        [ShowInSettings("Smooth Time", 0.01f, 0.3f, 0.01f)]
        [Tooltip("Time in seconds for steering to reach target. Lower = faster response, higher = smoother/heavier feel.")]
        public float smoothTime = 0.08f;

        /// <summary>
        /// Not read. Serialized only so prefabs that already carry the key deserialize cleanly.
        /// </summary>
        [HideInInspector]
        [Obsolete("Not read. Use smoothTime.")]
        public float smoothing = 12f;

        /// <summary>
        /// Multiplier for steering rate when counter-steering (steering opposite to vehicle slip).
        /// Higher values allow faster corrections during oversteer recovery.
        /// </summary>
        [Range(1f, 5f)]
        [Tooltip("Steering speed multiplier when counter-steering. 2-4x recommended for keyboard.")]
        public float counterSteerRateMultiplier = 2.5f;

        /// <summary>
        /// Vehicle slip angle threshold in degrees before counter-steer rate boost activates.
        /// </summary>
        [Tooltip("Slip angle threshold before counter-steer rate boost activates.")]
        public float counterSteerSlipThreshold = 5f;

        /// <summary>
        /// Additional steering angle added to the final steering calculation.
        /// Bypasses all input processing, smoothing, and rate limiting.
        /// </summary>
        /// <remarks>
        /// Added straight onto the processed angle with no smoothing or clamping, so use this
        /// rather than writing to angle for external steering sources: motorcycle balance, lane
        /// keep, stability systems.
        /// </remarks>
        [Tooltip("    angle added to the user set angle, used mostly for motorcycle balancing.\r\n    " +
                 "To add angle to the current steer angle use this instead of angle, since this goes around smoothing and clamping.")]
        public float externallyAddedAngle;

        // Steering assist - auto counter-steer during slides.

        /// <summary>
        /// Strength of steering assist (0 = disabled, 1 = full assist).
        /// Automatically adds counter-steer when vehicle is sliding to help maintain control.
        /// </summary>
        [Range(0f, 1f)]
        [ShowInSettings("Assist Strength", 0f, 1f, 0.1f)]
        [Tooltip("Steering assist strength. 0 = disabled, 1 = full assist. Helps counter-steer during slides.")]
        public float steeringAssistStrength = 0f;

        /// <summary>
        /// Slip angle in degrees where assist starts blending in, reaching full strength at twice this angle.
        /// </summary>
        [Tooltip("Assist starts at this slip angle and blends to full strength at twice the angle (degrees).")]
        public float assistSlipThreshold = 8f;

        /// <summary>
        /// Maximum steering correction in degrees before strength, activation and reward scaling.
        /// </summary>
        [Tooltip("Maximum correction angle (degrees) before assist strength, activation and counter-steer reward scale it down.")]
        public float assistMaxAngle = 20f;

        /// <summary>
        /// Reduces assist when player is already counter-steering correctly (0-1).
        /// Higher values reduce intervention more when the player is already correcting.
        /// </summary>
        [Range(0f, 1f)]
        [Tooltip("Reduces assist when player counter-steers correctly. 0 = no reduction, 1 = full reduction.")]
        public float assistCounterSteerReward = 0.7f;

        /// <summary>
        /// Minimum planar speed in m/s for assist. Blends to full strength at twice this speed.
        /// </summary>
        [Tooltip("Minimum ground-plane speed (m/s). Assist blends in up to twice this speed, while grounded and moving forward.")]
        public float assistMinSpeed = 5f;

        /// <summary>
        /// Assist strength by planar speed. X = 0-50 m/s normalized to 0-1, Y = multiplier (0-1).
        /// </summary>
        [Tooltip("Assist strength by ground-plane speed. X: 0-50 m/s normalized, Y: strength multiplier.")]
        public AnimationCurve assistSpeedCurve = new(
            new Keyframe(0f, 0f),
            new Keyframe(0.3f, 0.5f),
            new Keyframe(0.6f, 1.0f),
            new Keyframe(1f, 1.0f)
        );

        /// <summary>
        /// Proportional gain for the steering assist PD controller.
        /// Higher values increase response to current slip angle.
        /// </summary>
        [Range(0.1f, 2.0f)]
        [Tooltip("Proportional gain (kP). Controls response to current slip angle.")]
        public float assistProportionalGain = 0.6f;

        /// <summary>
        /// Derivative gain for the steering assist PD controller.
        /// Higher values dampen oscillations but may reduce responsiveness.
        /// </summary>
        [Range(0f, 1.0f)]
        [Tooltip("Derivative gain (kD). Dampens oscillations.")]
        public float assistDerivativeGain = 0.4f;

        /// <summary>
        /// Counter-steering angle in degrees at which the full counter-steer reward applies.
        /// </summary>
        [Range(1f, 10f)]
        [Tooltip("Counter-steering angle (deg) for the full reward. Smaller corrections receive a partial reward.")]
        public float assistCounterSteerThreshold = 5f;

        /// <summary>
        /// Smoothing time for the derivative term to reduce noise/jitter.
        /// </summary>
        [Range(0f, 0.1f)]
        [Tooltip("Derivative smoothing time (seconds). Reduces noise/jitter.")]
        public float assistDerivativeSmoothing = 0.03f;

        /// <summary>
        /// Smoothing time for the assist output angle.
        /// </summary>
        [Range(0f, 0.2f)]
        [Tooltip("Output smoothing time (seconds). Prevents sudden corrections.")]
        public float assistOutputSmoothing = 0.08f;

        // Private state for PD controller
        private float _lastSlipAngle;
        private float _assistAngle;
        private float _smoothedSlipRate;
        private float _smoothedAssistAngle;
        private float _assistAngleVelocity;
        private bool  _assistActive;

        // Steering smoothing state
        private float _steerVelocity;

        // Counter-steer rate detection
        private float _vehicleSlipAngle;

        // Last speedSensitiveSteeringCurve sample. Acts as the hand wheel to road wheel ratio.
        private float _speedSteerFactor = 1f;

        // Hand wheel angle as rendered, advanced at frame rate
        private float _visualAngle;

        /// <summary>
        /// Curve defining the relationship between steering input (0-1) and steering angle response (0-1).
        /// Controls the non-linearity of steering input to provide more precise control around center.
        /// </summary>
        /// <remarks>
        /// X is normalized input (0 center, 1 full), Y normalized angle (0 straight, 1 max).
        /// Default is linear. An S-curve gives finer control around centre, a progressive curve
        /// dulls the centre and sharpens the extremes.
        /// </remarks>
        public AnimationCurve linearity = new(
            new Keyframe(0, 0, 1, 1),
            new Keyframe(1, 1, 1, 1)
        );

        /// <summary>
        /// Maximum steering angle in degrees that the wheels can achieve.
        /// Defines the vehicle's turning radius and maneuverability.
        /// </summary>
        /// <remarks>
        /// Angle at full input, before the speed-sensitive curve cuts it back at speed.
        /// Compact car 30-35°, sedan 25-30°, SUV or truck 35-45°, racing car 15-25°.
        /// </remarks>
        [Range(0f, 90f)]
        [ShowInSettings("Max. Steer Angle", 5f, 50f, 5f)]
        [Tooltip("Maximum steering angle at the wheels.")]
        public float maximumSteerAngle = 25f;

        /// <summary>
        /// Current damage level of the steering system (0-1). Affects max angle and causes offset.
        /// </summary>
        [NonSerialized]
        [Tooltip("Current steering system damage (0-1).")]
        public float damage;

        /// <summary>
        /// Maximum steering angle reduction at full damage (0-1). 0.3 = 30% angle reduction at damage=1.
        /// </summary>
        /// <remarks>
        /// Inert as shipped. Steering.damage is only ever reset to 0 - DamageHandler raises damage on the
        /// engine, the transmission and the wheels only - so this multiplies a permanent zero.
        /// </remarks>
        [Range(0f, 0.5f)]
        [Tooltip("Inert as shipped - steering damage is never raised. Maximum steering angle reduction at full damage (0-1).")]
        public float damageAngleReduction = 0.3f;

        /// <summary>
        /// Maximum steering offset (pull) in degrees at full damage. Vehicle will pull to one side.
        /// </summary>
        /// <remarks>
        /// Inert as shipped. Steering.damage is only ever reset to 0 - DamageHandler raises damage on the
        /// engine, the transmission and the wheels only - so this multiplies a permanent zero.
        /// </remarks>
        [Range(0f, 15f)]
        [Tooltip("Inert as shipped - steering damage is never raised. Maximum steering offset (pull) in degrees at full damage.")]
        public float damageSteeringOffset = 10f;

        /// <summary>
        /// Controls whether wheels automatically return to center position when no steering input is applied.
        /// </summary>
        /// <remarks>
        /// Off holds the last angle until new input arrives, for manual or externally driven
        /// centering.
        /// </remarks>
        [ShowInSettings("Return to Center")]
        [Tooltip("Should wheels return to neutral position when there is no input?")]
        public bool returnToCenter = true;

        /// <summary>
        /// Curve defining how maximum steering angle is reduced with vehicle speed for improved stability.
        /// X-axis represents normalized speed (0-1 = 0-50 m/s), Y-axis represents steering multiplier (0-1).
        /// </summary>
        /// <remarks>
        /// Multiplies maximumSteerAngle by speed. Default is 1.0x at 0 km/h, 0.4x at ~54 km/h
        /// (0.3 normalized) and 0.2x at 180 km/h (1.0 normalized).
        /// Acts as a variable steering ratio: the visual steering wheel is rendered from the
        /// pre-curve angle, so it does not move on its own as speed changes.
        /// </remarks>
        [Tooltip(
            "Curve that shows how the steering angle behaves at certain speed.\r\nX axis represents velocity in range 0 to 50m/s (normalized to 0,1).\r\nY axis represents 0 to maximumSteerAngle (normalized to 0,1).")]
        public AnimationCurve speedSensitiveSteeringCurve = new(
            new Keyframe(0f,   1f,   0f,    0f),
            new Keyframe(0.3f, 0.4f, -0.6f, -0.6f),
            new Keyframe(1f,   0.2f, -0.1f, 0.1f)
        );

        /// <summary>
        /// Curve defining how steering rate is reduced with vehicle speed.
        /// X-axis: normalized speed (0-1 = 0-50 m/s), Y-axis: rate multiplier (0-1).
        /// </summary>
        /// <remarks>
        /// This curve multiplies the smoothing value based on vehicle speed.
        /// Lower values at high speed mean slower steering response, which helps
        /// keyboard players maintain control at highway speeds.
        /// Only affects steering input rate, not return-to-center behavior.
        /// </remarks>
        [Tooltip("Curve that reduces steering rate at higher speeds. X: speed (0-50m/s normalized), Y: rate multiplier (0-1).")]
        public AnimationCurve speedSensitiveSteeringRateCurve = new(
            new Keyframe(0f, 1f, 0f, 0f),
            new Keyframe(0.5f, 0.7f, -0.4f, -0.4f),
            new Keyframe(1f, 0.5f, -0.2f, 0f)
        );

        /// <summary>
        /// Transform of the visual steering wheel object that will be rotated to match steering input.
        /// Leave null if no visual steering wheel rotation is needed.
        /// </summary>
        /// <remarks>
        /// Rotated about its local Z by angle times steeringWheelTurnRatio. Model the wheel in the
        /// straight-ahead position; the initial local rotation is cached and used as the base.
        /// </remarks>
        [Tooltip("Steering wheel transform that will be rotated when steering. Optional.")]
        public Transform steeringWheel;

        /// <summary>
        /// Multiplier that converts steering wheel angle to visual steering wheel rotation.
        /// Controls how many degrees the visual steering wheel rotates relative to the actual wheel steering angle.
        /// </summary>
        /// <remarks>
        /// Stands in for the steering box reduction; real cars run 10:1 to 20:1. Sports car 12-15,
        /// sedan 16-18, truck 20-24, racing car 8-12. Negative flips the rotation direction for
        /// models authored the other way round.
        /// </remarks>
        [Tooltip(
            "Steer angle will be multiplied by this value to get steering wheel angle. Ignored if steering wheel is null.\r\nIf you want the steering wheel to rotate in opposite direction use negative value.")]
        public float steeringWheelTurnRatio = 10f;

        /// <summary>
        /// Controls whether steering input is processed or applied directly to the wheels.
        /// When enabled, bypasses all smoothing, rate limiting, and speed-sensitive adjustments.
        /// </summary>
        /// <remarks>
        /// True maps input straight to wheel angle, for arcade handling, debugging or custom
        /// processing. False routes it through smoothing, speed sensitivity, the linearity curve
        /// and the rate limit, which is what gamepad and keyboard input needs.
        /// </remarks>
        [ShowInSettings("Raw Input")]
        [Tooltip("If true direct steering input will be used, without any modification.")]
        public bool useRawInput;

        /// <summary>
        /// Cached initial rotation of the steering wheel transform in local space.
        /// Used as the base rotation for applying steering wheel animations.
        /// </summary>
        private Vector3 _initialSteeringWheelRotation;


        protected override void VC_Initialize()
        {
            if (steeringWheel != null)
            {
                _initialSteeringWheelRotation = steeringWheel.transform.localRotation.eulerAngles;
            }

            vehicleController.wheelbase = CalculateWheelbase();

            // Reset steering state
            _steerVelocity       = 0f;
            angle                = 0f;
            _speedSteerFactor    = 1f;
            _visualAngle         = 0f;
            _assistActive        = false;
            _assistAngle         = 0f;
            _smoothedAssistAngle = 0f;
            _assistAngleVelocity = 0f;
            _smoothedSlipRate    = 0f;
            _lastSlipAngle       = 0f;

            base.VC_Initialize();
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (!base.VC_Disable(calledByParent))
            {
                return false;
            }

            // Rates go stale across the disabled window; re-arming the assist reseeds the slip sample.
            _assistActive        = false;
            _lastSlipAngle       = 0f;
            _smoothedSlipRate    = 0f;
            _assistAngleVelocity = 0f;
            _steerVelocity       = 0f;

            return true;
        }


        public override void VC_Validate(VehicleController vc)
        {
            base.VC_Validate(vc);

            bool hasSteeringAxle = false;
            foreach (WheelGroup wheelGroup in vc.powertrain.wheelGroups)
            {
                if (Mathf.Abs(wheelGroup.steerCoefficient) > Vehicle.SMALL_NUMBER)
                {
                    hasSteeringAxle = true;
                    break;
                }
            }

            if (!hasSteeringAxle)
            {
                return;
            }

            if (maximumSteerAngle <= 0f)
            {
                Debug.LogWarning($"{vc.name}: Steering maximumSteerAngle is {maximumSteerAngle}. Should be > 0.");
            }

            if (degreesPerSecondLimit < 0f)
            {
                Debug.LogWarning($"{vc.name}: Steering degreesPerSecondLimit is {degreesPerSecondLimit}. Use 0 to disable the steering rate limit.");
            }
        }


        public override void VC_FixedUpdate(float DeltaTime)
        {
            base.VC_FixedUpdate(DeltaTime);
            CalculateSteerAngles(DeltaTime);
        }


        public override void VC_Update(float DeltaTime)
        {
            base.VC_Update(DeltaTime);
            VisualUpdate();
        }


        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            speedSensitiveSteeringCurve = new AnimationCurve(
                new Keyframe(0f,   1f,   0f,    0f),
                new Keyframe(0.3f, 0.4f, -0.6f, -0.6f),
                new Keyframe(1f,   0.2f, -0.1f, 0.1f)
            );

            linearity = new AnimationCurve(
                new Keyframe(0, 0, 1, 1),
                new Keyframe(1, 1, 1, 1));

            speedSensitiveSteeringRateCurve = new AnimationCurve(
                new Keyframe(0f, 1f, 0f, 0f),
                new Keyframe(0.5f, 0.7f, -0.4f, -0.4f),
                new Keyframe(1f, 0.5f, -0.2f, 0f)
            );

            // Steering smoothing defaults
            smoothTime = 0.08f;
            counterSteerRateMultiplier = 2.5f;
            counterSteerSlipThreshold = 5f;

            // Steering assist defaults (disabled by default)
            steeringAssistStrength = 0f;
            assistSlipThreshold = 8f;
            assistMaxAngle = 20f;
            assistCounterSteerReward = 0.7f;
            assistMinSpeed = 5f;
            assistSpeedCurve = new AnimationCurve(
                new Keyframe(0f, 0f),
                new Keyframe(0.3f, 0.5f),
                new Keyframe(0.6f, 1.0f),
                new Keyframe(1f, 1.0f)
            );
            assistProportionalGain = 0.6f;
            assistDerivativeGain = 0.4f;
            assistCounterSteerThreshold = 5f;
            assistDerivativeSmoothing = 0.03f;
            assistOutputSmoothing = 0.08f;
        }


        /// <summary>
        /// Calculates and applies steering angles to all wheel groups based on current input and vehicle state.
        /// Handles input processing, speed sensitivity, Ackermann geometry, and rate limiting.
        /// </summary>
        /// <param name="DeltaTime">Time elapsed since the last update, used for rate limiting calculations</param>
        public virtual void CalculateSteerAngles(float DeltaTime)
        {
            float horizontalInput = vehicleController.input.Steering;

            // no input and no return-to-center holds the user angle, assist/external/damage still get applied
            bool holdAngle = !useRawInput
                             && !returnToCenter
                             && horizontalInput is > -Vehicle.INPUT_DEADZONE and < Vehicle.INPUT_DEADZONE;

            // Calculate effective max steer angle with damage reduction
            float damageAngleMultiplier = 1f - (damage * damageAngleReduction);
            float effectiveMaxSteerAngle = maximumSteerAngle * damageAngleMultiplier;

            if (useRawInput)
            {
                angle = horizontalInput * effectiveMaxSteerAngle;
                _steerVelocity = 0f;
                _speedSteerFactor = 1f;
            }
            else if (!holdAngle)
            {
                float absHorizontalInput  = horizontalInput < 0 ? -horizontalInput : horizontalInput;
                float horizontalInputSign = horizontalInput < 0 ? -1 : 1;
                _speedSteerFactor = speedSensitiveSteeringCurve.Evaluate(vehicleController.Speed / 50f);
                float maxAngle    = _speedSteerFactor * effectiveMaxSteerAngle;
                float inputAngle  = maxAngle * linearity.Evaluate(absHorizontalInput) * horizontalInputSign;

                float effectiveSmoothTime = smoothTime;

                // curve < 1 at speed -> longer smoothTime -> slower steering; return-to-center keeps base smoothTime
                float speedRateFactor = speedSensitiveSteeringRateCurve.Evaluate(vehicleController.Speed / 50f);
                if (speedRateFactor > 0.01f && absHorizontalInput > Vehicle.INPUT_DEADZONE)
                {
                    effectiveSmoothTime /= speedRateFactor;
                }

                // boost rate when steering into the slide
                if (vehicleController.Speed > 3f)
                {
                    Vector3 localVelocity = vehicleController.localVelocity;
                    if (localVelocity.sqrMagnitude > 1f)
                    {
                        _vehicleSlipAngle = PlanarSlipAngle(localVelocity);
                        float absSlip = _vehicleSlipAngle < 0 ? -_vehicleSlipAngle : _vehicleSlipAngle;

                        if (absSlip > counterSteerSlipThreshold)
                        {
                            bool isCounterSteering = (horizontalInput > 0 && _vehicleSlipAngle < 0) ||
                                                     (horizontalInput < 0 && _vehicleSlipAngle > 0);
                            if (isCounterSteering)
                            {
                                effectiveSmoothTime /= counterSteerRateMultiplier;
                            }
                        }
                    }
                }

                // degreesPerSecondLimit caps SmoothDamp velocity
                float maxSpeed = degreesPerSecondLimit > 0f ? degreesPerSecondLimit : Mathf.Infinity;
                angle = Mathf.SmoothDamp(angle, inputAngle, ref _steerVelocity, effectiveSmoothTime, maxSpeed, DeltaTime);
            }

            // Calculate steering assist if enabled
            if (steeringAssistStrength > 0f)
            {
                _assistAngle = CalculateSteeringAssist(DeltaTime);
            }
            else
            {
                // decay the last correction; hard-zeroing it steps the road wheels past degreesPerSecondLimit
                _assistActive = false;
                _assistAngle  = DecaySteeringAssist(DeltaTime);
            }

            // damage pulls steering to one side
            float steeringOffset = damage * damageSteeringOffset;

            foreach (WheelGroup wheelGroup in vehicleController.powertrain.wheelGroups)
            {
                float axleSteerAngle = (angle + externallyAddedAngle + _assistAngle + steeringOffset) * wheelGroup.steerCoefficient;

                // Apply Ackerman angle if feasible
                if (wheelGroup.Wheels.Count == 2
                    && wheelGroup.wheels[0] != null && wheelGroup.wheels[0].wheelController
                    && wheelGroup.wheels[1] != null && wheelGroup.wheels[1].wheelController
                    && vehicleController.wheelbase > Vehicle.SMALL_NUMBER
                    && wheelGroup.trackWidth > Vehicle.SMALL_NUMBER
                    && wheelGroup.addAckerman)
                {
                    float radAxleAngle            = axleSteerAngle * Mathf.Deg2Rad;
                    float sinAxleAngle            = Mathf.Sin(radAxleAngle);
                    float cosAxleAngle            = Mathf.Cos(radAxleAngle);
                    float doubleWheelbase         = 2.0f * vehicleController.wheelbase;
                    float doubleWheelbaseTimeSin  = doubleWheelbase * sinAxleAngle;
                    float doubleWheelbaseTimesCos = doubleWheelbase * cosAxleAngle;
                    float trackWidthComponent     = wheelGroup.trackWidth * sinAxleAngle;

                    // Atan2 keeps the quadrant. The inner denominator goes negative past
                    // atan(2L/T) and single-argument Atan flips the wheel to the opposite lock there.
                    float angleInnerDeg =
                        Mathf.Atan2(doubleWheelbaseTimeSin, doubleWheelbaseTimesCos - trackWidthComponent) *
                        Mathf.Rad2Deg;
                    float angleOuterDeg =
                        Mathf.Atan2(doubleWheelbaseTimeSin, doubleWheelbaseTimesCos + trackWidthComponent) *
                        Mathf.Rad2Deg;

                    bool isFrontAxle = wheelGroup.steerCoefficient > 0.0f;
                    wheelGroup.wheels[1].wheelController.steerAngle = isFrontAxle ? angleInnerDeg : angleOuterDeg;
                    wheelGroup.wheels[0].wheelController.steerAngle = isFrontAxle ? angleOuterDeg : angleInnerDeg;
                }
                // Apply raw steering angle in case the axle is not valid for Ackerman
                else
                {
                    foreach (WheelComponent wheel in wheelGroup.Wheels)
                    {
                        if (wheel == null || !wheel.wheelController) continue;
                        wheel.wheelController.steerAngle = axleSteerAngle;
                    }
                }
            }
        }


        /// <summary>
        /// Calculates the steering assist correction angle based on vehicle slip.
        /// Uses a PD controller with counter-steer reward to help stabilize the vehicle.
        /// </summary>
        /// <param name="deltaTime">Time elapsed since the last tick</param>
        /// <returns>Steering correction angle in degrees added to the wheel command.</returns>
        private float CalculateSteeringAssist(float deltaTime)
        {
            Vector3 localVelocity = vehicleController.localVelocity;
            float planarSpeed = Mathf.Sqrt(localVelocity.x * localVelocity.x + localVelocity.z * localVelocity.z);
            if (localVelocity.z <= 0f || planarSpeed <= Mathf.Max(assistMinSpeed, Vehicle.SMALL_NUMBER)
                || !vehicleController.IsGrounded())
            {
                _assistActive = false;
                return DecaySteeringAssist(deltaTime);
            }

            float slipAngle = PlanarSlipAngle(localVelocity);

            // Seed derivative history when assistance becomes eligible.
            if (!_assistActive)
            {
                _assistActive     = true;
                _lastSlipAngle    = slipAngle;
                _smoothedSlipRate = 0f;
            }

            // Keep the derivative current inside the slip deadband too.
            float rawSlipRate = deltaTime > 0.0001f ? (slipAngle - _lastSlipAngle) / deltaTime : 0f;
            _lastSlipAngle = slipAngle;

            if (assistDerivativeSmoothing > 0.0001f)
            {
                float alpha = deltaTime / (assistDerivativeSmoothing + deltaTime);
                _smoothedSlipRate = Mathf.Lerp(_smoothedSlipRate, rawSlipRate, alpha);
            }
            else
            {
                _smoothedSlipRate = rawSlipRate;
            }

            float absSlip = Mathf.Abs(slipAngle);
            float slipThreshold = Mathf.Max(0f, assistSlipThreshold);
            float slipFactor = Mathf.SmoothStep(0f, 1f,
                (absSlip - slipThreshold) / Mathf.Max(slipThreshold, Vehicle.SMALL_NUMBER));
            float speedFactor = assistSpeedCurve.Evaluate(planarSpeed / 50f);
            speedFactor *= Mathf.SmoothStep(0f, 1f,
                (planarSpeed - assistMinSpeed) / Mathf.Max(assistMinSpeed, Vehicle.SMALL_NUMBER));

            // Hand control back gradually as the driver's wheels turn into the slide.
            float counterSteerAngle = Mathf.Max(0f, -Mathf.Sign(slipAngle) * angle);
            float counterSteerFactor = Mathf.SmoothStep(0f, 1f,
                counterSteerAngle / Mathf.Max(assistCounterSteerThreshold, Vehicle.SMALL_NUMBER));
            float rewardFactor = 1f - Mathf.Clamp01(assistCounterSteerReward) * counterSteerFactor;

            float correction = (-slipAngle * assistProportionalGain) + (-_smoothedSlipRate * assistDerivativeGain);
            float maxCorrection = Mathf.Max(0f, assistMaxAngle);
            correction = Mathf.Clamp(correction, -maxCorrection, maxCorrection);
            correction *= Mathf.Clamp01(steeringAssistStrength) * Mathf.Clamp01(speedFactor) * slipFactor * rewardFactor;

            // Apply output smoothing
            if (assistOutputSmoothing > 0.0001f)
            {
                _smoothedAssistAngle = Mathf.SmoothDamp(_smoothedAssistAngle, correction,
                    ref _assistAngleVelocity, assistOutputSmoothing, Mathf.Infinity, deltaTime);
            }
            else
            {
                _smoothedAssistAngle = correction;
                _assistAngleVelocity = 0f;
            }

            return _smoothedAssistAngle;
        }


        /// <summary>
        /// Winds the assist output down to zero while assistance is ineligible or disabled.
        /// </summary>
        private float DecaySteeringAssist(float deltaTime)
        {
            if (_smoothedAssistAngle > -0.01f && _smoothedAssistAngle < 0.01f)
            {
                _smoothedAssistAngle = 0f;
                _assistAngleVelocity = 0f;
            }
            else if (assistOutputSmoothing > 0.0001f)
            {
                _smoothedAssistAngle = Mathf.SmoothDamp(_smoothedAssistAngle, 0f, ref _assistAngleVelocity,
                    assistOutputSmoothing, Mathf.Infinity, deltaTime);
            }
            else
            {
                _smoothedAssistAngle = 0f;
                _assistAngleVelocity = 0f;
            }

            _smoothedSlipRate = 0f;
            return _smoothedAssistAngle;
        }


        /// <summary>
        /// Planar sideslip in degrees from the body-frame velocity. Positive means the nose is to
        /// the right of the velocity vector. Same definition ESCModule uses.
        /// </summary>
        /// <remarks>
        /// Vector3.SignedAngle on the world velocity returns the full 3D angle and reads tens of
        /// degrees of slip off a crest with no lateral motion at all. |z| keeps the measure
        /// direction-agnostic so straight reverse travel reads ~0 instead of ~180.
        /// </remarks>
        private static float PlanarSlipAngle(Vector3 localVelocity)
        {
            return -Mathf.Atan2(localVelocity.x, Mathf.Abs(localVelocity.z)) * Mathf.Rad2Deg;
        }


        /// <summary>
        /// Calculates the wheelbase (distance between front and rear axles) for the current vehicle configuration.
        /// </summary>
        /// <returns>
        /// Wheelbase distance in meters, or -1 if fewer than two wheels carry a WheelController
        /// </returns>
        /// <remarks>
        /// Longitudinal separation of the front-most and rear-most axle centres, taken from
        /// wheelController.transform.localPosition.z - the same source WheelGroup uses for trackWidth.
        /// Covers any axle count, and being the local z rather than a 3D distance it carries no
        /// track or ride-height component. Used for Ackermann calculations.
        /// </remarks>
        public float CalculateWheelbase()
        {
            float frontZ    = float.NegativeInfinity;
            float rearZ     = float.PositiveInfinity;
            int   wheelsHit = 0;

            List<WheelComponent> wheels = vehicleController.powertrain.wheels;
            int wheelCount = wheels.Count;
            for (int i = 0; i < wheelCount; i++)
            {
                WheelComponent wheel = wheels[i];
                if (wheel == null || wheel.wheelController == null)
                {
                    continue;
                }

                float z = wheel.wheelController.transform.localPosition.z;
                if (z > frontZ) frontZ = z;
                if (z < rearZ) rearZ = z;
                wheelsHit++;
            }

            if (wheelsHit < 2)
            {
                return -1f;
            }

            return frontZ - rearZ;
        }


        /// <summary>
        /// Updates the visual steering wheel rotation to match the current steering angle.
        /// Called each frame to keep visual elements synchronized with the steering state.
        /// </summary>
        /// <remarks>
        /// Rotates the steering wheel Transform around Z-axis by angle * steeringWheelTurnRatio.
        /// No-op if no steering wheel is assigned.
        /// </remarks>
        public virtual void VisualUpdate()
        {
            if (steeringWheel == null)
            {
                return;
            }

            // speedSensitiveSteeringCurve is a hand wheel to road wheel ratio, so dividing it back
            // out keeps the hand wheel where the driver put it instead of unwinding it with speed.
            float handWheelAngle = _speedSteerFactor > 0.01f ? angle / _speedSteerFactor : angle;

            // Posed at frame rate against an interpolated body. Smoothed over one physics step so
            // it does not stair-step against the dashboard it is parented to.
            float smoothing = 1f - Mathf.Exp(-vehicleController.deltaTime /
                                             Mathf.Max(Time.fixedDeltaTime, 0.0001f));
            _visualAngle = Mathf.Lerp(_visualAngle, handWheelAngle, smoothing);

            float wheelAngle = _visualAngle * steeringWheelTurnRatio;
            steeringWheel.transform.localRotation = Quaternion.Euler(_initialSteeringWheelRotation);
            steeringWheel.transform.Rotate(Vector3.forward, wheelAngle);
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// Property drawer for Steering.
    /// </summary>
    [CustomPropertyDrawer(typeof(Steering))]
    public partial class SteeringDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.BeginSubsection("Steer Angle");
            drawer.Field("maximumSteerAngle");
            drawer.Field("useRawInput");
            drawer.EndSubsection();

            if (!drawer.FindProperty("useRawInput").boolValue)
            {
                drawer.BeginSubsection("Input Processing");
                drawer.Field("speedSensitiveSteeringCurve");
                drawer.Field("linearity");
                drawer.Space(5);
                drawer.Field("smoothTime", true, "s", "Smooth Time");
                drawer.Field("degreesPerSecondLimit", true, "deg/s", "Rate Limit");
                drawer.Field("speedSensitiveSteeringRateCurve");
                drawer.Space(5);
                drawer.Field("returnToCenter");
                drawer.Field("counterSteerRateMultiplier", true, "x", "Counter-Steer Rate");
                drawer.Field("counterSteerSlipThreshold", true, "deg", "Counter-Steer Threshold");
                drawer.EndSubsection();
            }

            drawer.BeginSubsection("Steering Wheel");
            drawer.Field("steeringWheel");
            drawer.Field("steeringWheelTurnRatio");
            drawer.Info("Use negative turn ratio to turn the wheel in opposite direction if needed.");
            drawer.EndSubsection();

            drawer.BeginSubsection("Steering Assist");
            drawer.FloatSlider("steeringAssistStrength", 0f, 1f, "Off", "Full");
            drawer.Info("Assists counter-steering during slides. 0 = disabled.");
            if (drawer.FindProperty("steeringAssistStrength").floatValue > 0f)
            {
                drawer.Space(5);
                drawer.Field("assistSlipThreshold", true, "deg", "Slip Threshold");
                drawer.Field("assistMinSpeed", true, "m/s", "Min Speed");
                drawer.Field("assistSpeedCurve", true, null, "Speed Curve");
                drawer.Space(5);
                drawer.Field("assistMaxAngle", true, "deg", "Max Correction");
                drawer.FloatSlider("assistCounterSteerReward", 0f, 1f, "None", "Full");
                drawer.Field("assistCounterSteerThreshold", true, "deg", "Counter-Steer Threshold");

                drawer.BeginSubsection("PD Controller");
                drawer.Field("assistProportionalGain", true, null, "P Gain (Response)");
                drawer.Field("assistDerivativeGain", true, null, "D Gain (Damping)");
                drawer.Field("assistDerivativeSmoothing", true, "s", "D Smoothing");
                drawer.Field("assistOutputSmoothing", true, "s", "Output Smoothing");
                drawer.EndSubsection();
            }
            drawer.EndSubsection();

            drawer.BeginSubsection("Damage Settings");
            drawer.Field("damageAngleReduction");
            drawer.Field("damageSteeringOffset");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
