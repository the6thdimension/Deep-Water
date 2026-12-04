// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using NWH.Common.Utility;
using NWH.Common.Vehicles;
using NWH.VehiclePhysics2.Powertrain;
using NWH.WheelController3D;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules.MotorcycleModule
{
    /// <summary>
    /// Turns a standard VehicleController into a motorcycle by actively balancing it: steering
    /// input sets a target lean angle and a PID controller applies the roll torque to reach and
    /// hold it. Cornering force comes from the lean angle and is capped at tire grip. Active
    /// "point-and-lean" model: no gyroscopic precession, no trail/rake, no true counter-steering
    /// (the steered wheel does not move opposite to the turn). The PID stands in for the rider.
    /// </summary>
    /// <remarks>
    /// Requires exactly 2 wheels ordered [0] = front, [1] = rear, and no differentials; the
    /// transmission outputs straight to the rear wheel. The three PID gains are all multiplied by
    /// leanPIDCoefficient before use, so that coefficient works as an overall stability slider.
    /// Manual: https://nwhcoding.com/VehiclePhysics/manual/MotorcycleModule.html
    /// </remarks>
    /// <seealso cref="ModuleManager"/>
    /// <seealso cref="VehicleController"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.WheelComponent"/>
    /// <seealso cref="NWH.VehiclePhysics2.Steering"/>
    [Serializable]
    public partial class MotorcycleModule : VehicleComponent
    {
        /// <summary>
        /// PID controller derivative gain for lean stabilization.
        /// </summary>
        /// <remarks>
        /// Damps the roll rate. Usable range 0.5 to 2; below that the bike wobbles, above it lean
        /// transitions feel sluggish.
        /// The P/D ratio sets the roll rate the loop settles at: torque reaches zero when
        /// roll rate = (gainProportional / gainDerivative) * lean error, 5 deg/s per degree
        /// at the defaults. leanPIDCoefficient scales both, so it cannot change that ratio;
        /// lower gainDerivative to allow faster lean transitions.
        /// </remarks>
        [Tooltip("Lean PID controller derivative gain.")]
        public float gainDerivative = 1f;

        /// <summary>
        /// PID controller integral gain for lean error correction.
        /// </summary>
        /// <remarks>
        /// Removes the steady-state lean offset. Usable range 3 to 8; below that the bike never
        /// quite reaches the target lean, above it corrections turn aggressive.
        /// </remarks>
        [Tooltip("Lean PID controller integral gain.")]
        public float gainIntegral = 4f;

        // PID

        /// <summary>
        /// PID controller proportional gain for immediate lean response.
        /// </summary>
        /// <remarks>
        /// Immediate response to lean angle error, and the first gain to reach for when tuning.
        /// Usable range 2 to 6; below that the bike falls over in turns, above it overcorrects
        /// into a magnetic-feeling balance.
        /// </remarks>
        [Tooltip("Lean PID controller proportional gain.")]
        public float gainProportional = 5f;

        // Animation

        /// <summary>
        /// Transform representing the upper forks and handlebars for visual steering animation.
        /// </summary>
        /// <remarks>
        /// Rotated to match the front wheel steer angle. The pivot must sit on the steering axis;
        /// the initial local rotation is cached at init and used as the reference.
        /// </remarks>
        [Tooltip("Transform representing the upper forks and handlebars.")]
        public Transform handlebarsTransform;
        // Lean and turning

        /// <summary>
        /// Maximum lean angle change rate (degrees/second) at different speeds.
        /// </summary>
        /// <remarks>
        /// X-axis is speed in m/s, Y-axis max lean rate in deg/s. Default is 220 deg/s at 0 m/s
        /// falling to 100 deg/s at 90 m/s: a rider can shift weight quickly at walking pace, while
        /// at speed gyroscopic forces resist a fast lean change. Raise Y for an arcade feel.
        /// </remarks>
        [Tooltip("Maximum angle delta in [deg] per [s] for given speed [m/s].")]
        public AnimationCurve leanAngleMaxDelta = new(new Keyframe(0f, 220f), new Keyframe(90f, 100f));

        /// <summary>
        /// Additional lean angle applied based on rear wheel lateral slip.
        /// </summary>
        /// <remarks>
        /// Rear-wheel lateral slip adds corrective lean, standing in for the rider catching a
        /// slide. Negative leans into the slide (realistic); positive leans away. -40 to -20 is
        /// forgiving, -15 to 0 is realistic but harder.
        /// The sum is still capped at atan(mu) when gripLimitedCamberThrust is on, since more
        /// lean than grip can balance just falls over. Most of the effect is therefore at part
        /// lean, where there is headroom; at full lean there is only a couple of degrees.
        /// </remarks>
        [Tooltip(
            "Lean angle addition given the lateral tire slip.\r\nAllows the motorcycle to lean and slide sideways when drifting,\r\ninstead of highsiding.")]
        public float leanAngleSlipCoefficient = -30f;

        /// <summary>
        /// Minimum steering input required before slip compensation affects lean target.
        /// </summary>
        [Tooltip("Minimum steering input before slip compensation affects lean. Prevents straight-line drift.")]
        [Range(0f, 0.3f)]
        public float slipCompensationSteeringThreshold = 0.05f;

        /// <summary>
        /// Minimum lateral slip value before slip compensation is applied.
        /// </summary>
        [Tooltip("Minimum slip value before it affects lean. Filters numerical noise.")]
        [Range(0f, 0.2f)]
        public float slipCompensationDeadZone = 0.03f;

        /// <summary>
        /// Global multiplier for all PID gain values.
        /// </summary>
        /// <remarks>
        /// Scales all three gains at once, preserving their ratios, so it works as a difficulty
        /// slider. 10-30 is light assistance and the bike can fall over, 40-60 balanced, 70-100
        /// arcade-stable.
        /// </remarks>
        [Tooltip("Global multiplier for all PID gains. Higher = more stable, lower = more realistic.")]
        public float leanPIDCoefficient = 22f;

        /// <summary>
        /// Maximum achievable lean angle (degrees) at different speeds.
        /// </summary>
        /// <remarks>
        /// X-axis is speed in m/s, Y-axis max lean in degrees. Real-world reference: street bikes
        /// 35-45 deg, sport 45-55 deg, race 55-65 deg. Default is 43 deg at rest to 40 deg at
        /// 90 m/s, a street bike feel.
        /// With gripLimitedCamberThrust on it is additionally capped at the lean the steered
        /// path actually needs, so a full-lock crawl leans a few degrees rather than 43.
        /// </remarks>
        [Tooltip("Maximum lean angle [deg] for given speed [m/s]. Runtime-capped by atan(mu) when grip-limited.")]
        public AnimationCurve maxLeanAngle = new(new Keyframe(0f, 43f), new Keyframe(90f, 40f));

        /// <summary>
        /// Maximum corrective torque (Nm) the balance system can apply.
        /// </summary>
        /// <remarks>
        /// Saturation limit on PID authority. Size it by mass: 2500-4000 Nm at 150 kg,
        /// 4000-6000 Nm at 250 kg, 6000-10000 Nm at 400 kg and up. Set just high enough to cover
        /// normal riding, so the bike can still crash in extreme situations.
        /// </remarks>
        [Tooltip(
            "Maximum torque the lean controller can apply to the Rigidbody.\r\nToo small value will result in lack of lean control on the vehicle\r\nin extreme cases, but can be more realistic as the motorcycle will be able to\r\nfall over, highside, etc.")]
        public float maxLeanTorque = 4000f;

        /// <summary>
        /// Grip-limit the lean cornering force. When true, the lateral force from lean is tan(lean)*load
        /// capped at the tire's peak mu and at the friction ellipse left over after drive/brake force,
        /// and the target lean is capped at atan(mu) and at the lean the steered path needs - so
        /// cornering saturates and the bike runs wide / washes out on low grip, like a real bike.
        /// When false, the legacy arcade injection (sin(lean)*load, never grip-limited, "on rails") is used.
        /// </summary>
        [Tooltip("Cap lean cornering force at tire grip (tan(lean), clamped to mu). Off = legacy arcade on-rails feel.")]
        public bool gripLimitedCamberThrust = true;

        /// <summary>
        /// Integral windup cap as a fraction of maxLeanTorque. Lower removes rubber-band lag/overshoot on
        /// quick lean reversals (chicanes) without reducing proportional authority.
        /// </summary>
        [Tooltip("Integral windup cap as a fraction of maxLeanTorque.")]
        [Range(0.1f, 1f)]
        public float integralLimitFraction = 0.3f;

        /// <summary>
        /// Strength of the optional self-righting torque applied when the bike has fallen past the balance
        /// threshold. 0 (default) leaves a fallen bike down (realistic); raise for arcade recovery.
        /// </summary>
        [Tooltip("Self-right torque strength once fallen over. 0 = stays down (realistic), higher = arcade recovery.")]
        [Range(0f, 1f)]
        public float selfRightStrength;

        /// <summary>
        /// Transform representing the rear swingarm for visual suspension animation.
        /// </summary>
        /// <remarks>
        /// LookAt-tracks the rear wheel position so the arm follows suspension travel. The pivot
        /// must sit on the swingarm rotation axis.
        /// </remarks>
        [Tooltip("Transform representing the rear swingarm.")]
        public Transform swingarmTransform;

        /// <summary>
        /// Use ground normal instead of world up for lean angle calculation.
        /// </summary>
        /// <remarks>
        /// On: lean is measured against the ground surface, which is what banked tracks, loops,
        /// wall rides and sloped off-road need. Off: measured against world up, only correct on
        /// flat tracks or when world-relative lean is wanted.
        /// </remarks>
        [Tooltip(
            "Should the wheel hit normal be used as the up reference when calculating the lean angle?\r\nNormally world up is used, but this can be problematic with loops, leaning track, etc.")]
        public bool useHitNormalAsUp;

        private float          _absSpeed;
        private WheelComponent _frontWheel;
        private Quaternion     _handlebarInitRotation;
        private bool           _initFailed;
        private bool           _isFallen;
        private float          _leanAngleCurrent;
        private float          _leanAngleSlipContribution;
        private float          _leanAngleTarget;
        private float          _leanAngleTargetSmoothed;
        private PIDController  _leanPIDController;

        private float          _leanTorque;
        private Rigidbody      _rb;
        private WheelComponent _rearWheel;
        private float          _speed;
        private Transform      _transform;
        private Vector3        _transformForward;
        private Vector3        _transformUp;
        private Vector3        _up = Vector3.up;

        private bool HasWheelControllers => _frontWheel != null && _frontWheel.wheelController != null
                                            && _rearWheel != null && _rearWheel.wheelController != null;

        /// <summary>
        /// True when the front wheel is in contact with the ground.
        /// </summary>
        public bool FrontWheelGrounded
        {
            get { return _frontWheel != null && _frontWheel.wheelController && _frontWheel.wheelController.isGrounded; }
        }

        /// <summary>
        /// True when the rear wheel is in contact with the ground.
        /// </summary>
        /// <remarks>
        /// This is the driven wheel, so losing contact here also means losing drive.
        /// </remarks>
        public bool RearWheelGrounded
        {
            get { return _rearWheel != null && _rearWheel.wheelController && _rearWheel.wheelController.isGrounded; }
        }

        /// <summary>
        /// True when both wheels are in contact with the ground.
        /// </summary>
        public bool isGrounded
        {
            get { return FrontWheelGrounded && RearWheelGrounded; }
        }

        /// <summary>Pre-14.0 name of <see cref="isGrounded" />.</summary>
        [Obsolete("Renamed to isGrounded.")]
        public bool IsGrounded => isGrounded;

        /// <summary>
        /// True when at least one wheel is in contact with the ground. Balance authority keys off
        /// this, not <see cref="isGrounded"/> - a wheelie or stoppie still has a contact patch to
        /// react a roll moment against.
        /// </summary>
        public bool AnyWheelGrounded
        {
            get { return FrontWheelGrounded || RearWheelGrounded; }
        }

        /// <summary>
        /// True when only the rear wheel is grounded (front wheel lifted).
        /// </summary>
        public bool IsWheelie
        {
            get { return !FrontWheelGrounded && RearWheelGrounded; }
        }

        /// <summary>
        /// True when only the front wheel is grounded (rear wheel lifted).
        /// </summary>
        public bool IsStoppie
        {
            get { return !RearWheelGrounded && FrontWheelGrounded; }
        }


        /// <summary>
        /// Caches the front and rear wheel references, builds the lean PID controller from the
        /// configured gains and stores the initial handlebar rotation. Fails if the vehicle does
        /// not have exactly two wheels with WheelControllers.
        /// </summary>
        protected override void VC_Initialize()
        {
            _initFailed = vehicleController.powertrain.wheels.Count != 2;
            if (_initFailed)
            {
                Debug.LogError($"[MotorcycleModule] Requires exactly 2 wheels. Found: {vehicleController.powertrain.wheels.Count}");
                // Failed initialization leaves the module disabled.
                return;
            }

            _frontWheel = vehicleController.powertrain.wheels[0];
            _rearWheel  = vehicleController.powertrain.wheels[1];
            _initFailed = !HasWheelControllers;
            if (_initFailed)
            {
                Debug.LogError("[MotorcycleModule] Requires a WheelController on both wheels.");
                return;
            }

            _rb        = vehicleController.vehicleRigidbody;
            _transform = vehicleController.vehicleTransform;
            _leanPIDController = new PIDController(gainProportional, gainIntegral, gainDerivative,
                                                   -maxLeanTorque, maxLeanTorque);
            _up         = Vector3.up;

            if (handlebarsTransform != null)
            {
                _handlebarInitRotation = handlebarsTransform.localRotation;
            }

            base.VC_Initialize();
        }


        /// <summary>
        /// Physics update that applies lean control torque.
        /// </summary>
        /// <param name="DeltaTime">Fixed timestep delta time in seconds.</param>
        public override void VC_FixedUpdate(float DeltaTime)
        {
            if (_initFailed) return;

            if (!HasWheelControllers)
            {
                _leanPIDController?.Reset();
                _leanAngleTarget           = 0f;
                _leanAngleTargetSmoothed   = 0f;
                _leanAngleSlipContribution = 0f;
                _leanTorque                = 0f;
                return;
            }

            base.VC_FixedUpdate(DeltaTime);

            // angularDamping must stay 0 while active; other modules may set it
            _rb.angularDamping = 0f;

            bool frontGrounded = _frontWheel.wheelController.isGrounded;
            bool rearGrounded  = _rearWheel.wheelController.isGrounded;

            if (useHitNormalAsUp)
            {
                // Only grounded wheels contribute a normal. Substituting world up for an airborne
                // wheel halves the real normal during a wheelie and cancels it outright in a loop.
                // With nothing grounded the last valid reference is kept.
                Vector3 normalSum = Vector3.zero;
                if (frontGrounded) normalSum += _frontWheel.wheelController.wheelHit.normal;
                if (rearGrounded) normalSum  += _rearWheel.wheelController.wheelHit.normal;
                if (normalSum.sqrMagnitude > 1e-6f) _up = normalSum.normalized;
            }
            else
            {
                _up = Vector3.up;
            }

            _transformForward = _transform.forward;
            _transformUp      = _transform.up;

            // Signed: yaw reverses when rolling backwards, so the lean command has to follow it.
            _speed    = vehicleController.SpeedSigned;
            _absSpeed = _speed < 0f ? -_speed : _speed;

            // Measure the actual lean angle. Valid through the full roll range, so the PID's history
            // stays continuous even while fallen (no derivative kick on recovery).
            Vector3 projectedUp        = Vector3.ProjectOnPlane(_up,          _transformForward);
            Vector3 projectedVehicleUp = Vector3.ProjectOnPlane(_transformUp, _transformForward);
            bool validLean = projectedUp.sqrMagnitude > 1e-6f && projectedVehicleUp.sqrMagnitude > 1e-6f;
            if (validLean)
            {
                _leanAngleCurrent = Vector3.SignedAngle(projectedVehicleUp.normalized, projectedUp.normalized,
                                                        _transformForward);
            }

            // Fallen past the balance threshold: stop fighting the fall, but keep tracking the real lean
            // so recovery is smooth, and optionally apply a bounded self-right torque.
            if (Vector3.Dot(_transformUp, _up) <= 0.2f)
            {
                // The integral saturated during the fall and nothing else clears it, so a
                // natural recovery would resume with a full windup term pushing the bike back over.
                if (!_isFallen)
                {
                    _leanPIDController.Reset();
                    _isFallen = true;
                }

                if (validLean) SetPIDProcessVariable(DeltaTime);

                // Setpoint follows the real attitude, so control resumes at zero error instead of
                // the cornering setpoint held at the moment of the crash.
                _leanAngleTarget         = _leanAngleCurrent;
                _leanAngleTargetSmoothed = _leanAngleCurrent;

                _leanTorque = 0f;
                if (selfRightStrength > 0f && validLean && AnyWheelGrounded)
                {
                    _leanPIDController.GainProportional = gainProportional * leanPIDCoefficient;
                    _leanPIDController.GainIntegral     = 0f;
                    _leanPIDController.GainDerivative   = gainDerivative * leanPIDCoefficient;
                    _leanPIDController.minValue         = -maxLeanTorque;
                    _leanPIDController.maxValue         = maxLeanTorque;
                    _leanPIDController.integralLimit    = integralLimitFraction * maxLeanTorque;
                    _leanPIDController.SetPoint         = 0f;
                    _leanTorque                         = -_leanPIDController.ControlVariable(DeltaTime) * selfRightStrength;
                    _rb.AddTorque(_transformForward * _leanTorque);
                }

                return;
            }

            _isFallen = false;

            // Lean-induced cornering force at each contact patch, applied along the horizontal
            // (in-surface) lateral axis - NOT the leaned wheelRight, which would inject a spurious
            // vertical force = lateral*sin(lean) that bottoms the suspension and inflates tire load.
            float leanRad = _leanAngleCurrent * Mathf.Deg2Rad;
            Vector3 lateralAxis = Vector3.Cross(_up, _transformForward);
            if (lateralAxis.sqrMagnitude > 1e-6f)
            {
                lateralAxis.Normalize();
                ApplyLeanCorneringForce(_frontWheel.wheelController, leanRad, lateralAxis);
                ApplyLeanCorneringForce(_rearWheel.wheelController,  leanRad, lateralAxis);
            }

            // Nothing in contact. A roll couple here has no ground reaction, so it would be free
            // in-air roll control; hold the setpoint so the controller does not fight the landing.
            if (!frontGrounded && !rearGrounded)
            {
                _leanPIDController.Reset();
                SetPIDProcessVariable(DeltaTime);
                _leanTorque = 0f;
                return;
            }

            _leanAngleTarget = vehicleController.input.Steering * maxLeanAngle.Evaluate(_absSpeed);

            // No lean near standstill, and the sign flips with the direction of travel.
            _leanAngleTarget *= Mathf.Clamp(_speed * 0.5f, -1f, 1f);

            // Cap at the lean the steered path actually needs, atan(v^2*tan(steer)/(g*wheelbase)).
            // Without it a full-lock crawl commands full lean and the injected force shoves the
            // bike bodily out of the turn.
            if (gripLimitedCamberThrust)
            {
                float wheelbase = vehicleController.wheelbase;
                float gravity   = -Physics.gravity.y;
                if (wheelbase > Vehicle.SMALL_NUMBER && gravity > Vehicle.SMALL_NUMBER)
                {
                    float steerRad     = Mathf.Clamp(_frontWheel.wheelController.steerAngle, -80f, 80f) * Mathf.Deg2Rad;
                    float lateralAccel = _speed * _speed * Mathf.Abs(Mathf.Tan(steerRad)) / wheelbase;
                    float pathLeanDeg  = Mathf.Atan(lateralAccel / gravity) * Mathf.Rad2Deg;
                    _leanAngleTarget = Mathf.Clamp(_leanAngleTarget, -pathLeanDeg, pathLeanDeg);
                }
            }

            // slip compensation, dead zone removes noise
            float rawSlip = _rearWheel.wheelController.frictionSlip.y;
            float absSlip = rawSlip < 0f ? -rawSlip : rawSlip;
            float filteredSlip = 0f;
            if (absSlip > slipCompensationDeadZone)
            {
                filteredSlip = (rawSlip > 0f ? 1f : -1f) * (absSlip - slipCompensationDeadZone);
            }
            _leanAngleSlipContribution = Mathf.Clamp(filteredSlip, -1f, 1f);

            // ramp to full at 10 m/s
            _leanAngleSlipContribution *= Mathf.Clamp01(_absSpeed * 0.1f);

            // gate slip compensation off below the steering threshold, ramping to full over the next 0.1 of lock
            float absSteer = vehicleController.input.Steering < 0f
                ? -vehicleController.input.Steering
                : vehicleController.input.Steering;
            float steeringGate = Mathf.Clamp01((absSteer - slipCompensationSteeringThreshold) / 0.1f);
            _leanAngleSlipContribution *= steeringGate;

            _leanAngleTarget += _leanAngleSlipContribution * leanAngleSlipCoefficient;

            // Cap commanded lean at what tire grip can balance (atan(mu)). Makes cornering
            // surface-dependent: shallow lean on ice, deep lean on tarmac.
            if (gripLimitedCamberThrust)
            {
                float maxGripLeanDeg = Mathf.Atan(LimitingGrip()) * Mathf.Rad2Deg;
                _leanAngleTarget = Mathf.Clamp(_leanAngleTarget, -maxGripLeanDeg, maxGripLeanDeg);
            }

            float leanAngleMaxDeltaCurrent = leanAngleMaxDelta.Evaluate(_absSpeed);

            _leanAngleTargetSmoothed = Mathf.MoveTowardsAngle(_leanAngleTargetSmoothed, _leanAngleTarget,
                                                              leanAngleMaxDeltaCurrent * DeltaTime);

            // Gains are re-pushed every step so inspector edits take effect in Play mode.
            _leanPIDController.GainProportional = gainProportional * leanPIDCoefficient;
            _leanPIDController.GainIntegral     = gainIntegral * leanPIDCoefficient;
            _leanPIDController.GainDerivative   = gainDerivative * leanPIDCoefficient;
            _leanPIDController.minValue         = -maxLeanTorque;
            _leanPIDController.maxValue         = maxLeanTorque;
            _leanPIDController.integralLimit    = integralLimitFraction * maxLeanTorque;

            SetPIDProcessVariable(DeltaTime);
            _leanPIDController.SetPoint = _leanAngleTargetSmoothed;
            _leanTorque                 = -_leanPIDController.ControlVariable(DeltaTime);

            _rb.AddTorque(_transformForward * _leanTorque);
        }


        // PID process variable ends up as the current lean angle. The roll-rate sample computed here
        // is overwritten, so the derivative term sees the angle change between steps, not the measured
        // rate. Lean is positive to the right while a right roll is negative about +forward.
        private void SetPIDProcessVariable(float DeltaTime)
        {
            float rollRateDeg = -Vector3.Dot(_rb.angularVelocity, _transformForward) * Mathf.Rad2Deg;
            _leanPIDController.ProcessVariable = _leanAngleCurrent - rollRateDeg * DeltaTime;
            _leanPIDController.ProcessVariable = _leanAngleCurrent;
        }


        // Lean produces a lateral force at the contact patch (the bike turns because it leans).
        // Injected directly rather than routed through the tire solver, so wc.camber stays 0
        // (otherwise WheelController would also counter-rotate the wheel mesh on lean).
        // lateralAxis is the horizontal in-surface right direction so no vertical component leaks in.
        private void ApplyLeanCorneringForce(WheelController wc, float leanRad, Vector3 lateralAxis)
        {
            if (!wc.isGrounded) return;

            float lateral;
            if (gripLimitedCamberThrust)
            {
                // Steady-state balance needs lateral force = load * tan(lean); cap at grip (mu * load).
                // Beyond grip the force saturates, so the bike runs wide / washes out instead of railing.
                float mu       = GetWheelGrip(wc);
                float capacity = mu * wc.load;
                lateral = wc.load * Mathf.Clamp(Mathf.Tan(leanRad), -mu, mu);

                // Budget against the tire's friction ellipse. The solver has already spent part of
                // this patch on drive/brake and on its own lateral force, and the injection shares
                // it. Bounds only shrink the injection, never reverse or create one.
                float longForce    = wc.frictionForceMagnitude.x;
                float remainingSqr = capacity * capacity - longForce * longForce;
                float lateralCap   = remainingSqr > 0f ? Mathf.Sqrt(remainingSqr) : 0f;
                float tireLateral  = wc.frictionForceMagnitude.y;
                lateral = Mathf.Clamp(lateral, Mathf.Min(0f, -lateralCap - tireLateral),
                                               Mathf.Max(0f, lateralCap  - tireLateral));
            }
            else
            {
                // Legacy arcade injection: sin(lean) force, always available, never grip-limited.
                lateral = wc.load * Mathf.Sin(leanRad);
            }

            wc.targetRigidbody.AddForceAtPosition(lateralAxis * lateral, wc.wheelHit.point);
        }


        // Peak lateral friction coefficient of the wheel's active preset, read the way the tire
        // solver reads it: the generated LUT maximum, which sits below the Pacejka D for shape
        // factor C <= 1. Falls back to D while the LUTs are ungenerated, and to 1 only when there
        // is no preset - a low authored mu is an ice/oil surface, not a missing value.
        private static float GetWheelGrip(WheelController wc)
        {
            FrictionPreset fp = wc.activeFrictionPreset;
            if (fp == null) return 1f;

            float mu = fp.HasSeparateLateralCurve
                ? (fp.peakValueLateral > 0.001f ? fp.peakValueLateral : fp.BCDELateral.z)
                : (fp.peakValue > 0.001f ? fp.peakValue : fp.BCDE.z);

            // Positive floor keeps atan() and the force clamp finite on a zero-grip preset.
            return mu > 1e-3f ? mu : 1e-3f;
        }


        // Lowest grip across grounded wheels - the limiting tire sets how far the bike can lean.
        private float LimitingGrip()
        {
            float fg = _frontWheel.wheelController.isGrounded ? GetWheelGrip(_frontWheel.wheelController) : 1f;
            float rg = _rearWheel.wheelController.isGrounded  ? GetWheelGrip(_rearWheel.wheelController)  : 1f;
            return Mathf.Min(fg, rg);
        }


        public override void VC_Update(float DeltaTime)
        {
            if (_initFailed) return;

            base.VC_Update(DeltaTime);

            if (swingarmTransform != null && _rearWheel != null && _rearWheel.wheelController != null)
            {
                swingarmTransform.LookAt(_rearWheel.wheelController.wheelWorldPosition, _transformUp);
            }

            if (handlebarsTransform != null && _frontWheel != null && _frontWheel.wheelController != null)
            {
                handlebarsTransform.localRotation = _handlebarInitRotation *
                                                    Quaternion.AngleAxis(
                                                        _frontWheel.wheelController.steerAngle, Vector3.up);
            }
        }


        public override void VC_Validate(VehicleController vc)
        {
            base.VC_Validate(vc);

            if (vehicleController != null && vehicleController.powertrain.wheels.Count != 2)
            {
                Debug.LogWarning(
                    $"[MotorcycleModule] Vehicle has {vehicleController.powertrain.wheels.Count} wheels, requires exactly 2.");
            }
        }


        /// <summary>
        /// Enables the motorcycle module and removes angular damping for proper lean physics.
        /// </summary>
        /// <param name="calledByParent">Whether this was called by the parent component or LOD system.</param>
        /// <returns>True if successfully enabled, false otherwise.</returns>
        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                if (!HasWheelControllers)
                {
                    state.isEnabled = false;
                    return false;
                }

                vehicleController.vehicleRigidbody.angularDamping = 0f;
                _leanPIDController?.Reset();

                // Clear lean state so a re-enable (LOD / vehicle change) starts upright instead of
                // snapping to the smoothed setpoint left over from the last corner.
                _leanAngleCurrent          = 0f;
                _leanAngleTarget           = 0f;
                _leanAngleTargetSmoothed   = 0f;
                _leanAngleSlipContribution = 0f;
                _leanTorque                = 0f;
                _isFallen                  = false;
                _up                        = Vector3.up;
                return true;
            }

            return false;
        }


        /// <summary>
        /// Disables the motorcycle module and applies high angular damping to prevent tipping.
        /// </summary>
        /// <param name="calledByParent">Whether this was called by the parent component or LOD system.</param>
        /// <returns>True if successfully disabled, false otherwise.</returns>
        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                // VC_FixedUpdate does not run while disabled, so the lean PID is inactive; heavy
                // angular damping stands in to keep the bike upright.
                Rigidbody rb = vehicleController.vehicleRigidbody;
                rb.angularDamping  = 100f;
                rb.angularVelocity = Vector3.zero;

                // Park the bike upright: remove roll about forward while preserving heading and pitch.
                // Robust to parent rotation / gimbal, unlike zeroing local euler z.
                Transform t   = vehicleController.transform;
                Vector3   fwd = t.forward;
                Vector3   right = Vector3.Cross(Vector3.up, fwd);
                if (right.sqrMagnitude > 1e-6f)
                {
                    t.rotation = Quaternion.LookRotation(fwd, Vector3.Cross(fwd, right.normalized));
                }

                return true;
            }

            return false;
        }


    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Modules.MotorcycleModule
{
    [CustomPropertyDrawer(typeof(MotorcycleModule))]
    public partial class MotorcycleModuleDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            MotorcycleModule motorcycleModule =
                SerializedPropertyHelper.GetTargetObjectOfProperty(property) as MotorcycleModule;
            if (motorcycleModule == null)
            {
                drawer.EndProperty();
                return false;
            }

            drawer.BeginSubsection("Steering");
            drawer.Info("Steering settings are set through 'Control > Steering' tab.");
            drawer.EndSubsection();

            drawer.BeginSubsection("Lean");
            drawer.Field("gripLimitedCamberThrust");
            drawer.Field("leanAngleSlipCoefficient");
            drawer.Field("slipCompensationSteeringThreshold");
            drawer.Field("slipCompensationDeadZone");
            drawer.Field("leanAngleMaxDelta", true, "deg");
            drawer.Field("maxLeanAngle",      true, "deg");
            drawer.Field("maxLeanTorque",     true, "Nm");
            drawer.Field("selfRightStrength");
            drawer.Field("useHitNormalAsUp");

            drawer.IncreaseIndent();
            drawer.BeginSubsection("Lean PID Controller");
            drawer.Field("gainProportional");
            drawer.Field("gainIntegral");
            drawer.Field("gainDerivative");
            drawer.Field("leanPIDCoefficient");
            drawer.Field("integralLimitFraction");
            drawer.EndSubsection();
            drawer.DecreaseIndent();

            drawer.EndSubsection();

            drawer.BeginSubsection("Animation");
            drawer.Field("handlebarsTransform");
            drawer.Info("'forksTransform' was removed. Use the Non-rotating Visual field of WheelController instead.");
            drawer.Field("swingarmTransform");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
