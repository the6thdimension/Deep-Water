// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using NWH.VehiclePhysics2.Powertrain;
using NWH.VehiclePhysics2.Powertrain.Wheel;
using UnityEngine;
using UnityEngine.Serialization;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules.ArcadeModule
{
    /// <summary>
    /// Arcade driving assists applied as extra forces and torques on the vehicle Rigidbody, on top
    /// of the tire simulation. Steer assist adds yaw torque independent of tire grip, drift assist
    /// holds a target drift angle, and spin-out prevention damps excess yaw rate. Each is tuned or
    /// switched off independently.
    /// </summary>
    /// <seealso cref="ModuleManager"/>
    /// <seealso cref="VehicleController"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.WheelComponent"/>
    /// <seealso cref="NWH.VehiclePhysics2.Steering"/>
    [Serializable]
    public partial class ArcadeModule : VehicleComponent
    {
        // Steer assist

        /// <summary>
        /// Multiplier on the yaw torque added straight to the Rigidbody, so the vehicle turns
        /// regardless of tire grip. 0 is off, 1 is an arcade-sim balance, 2+ is full arcade.
        /// Torque scales with vehicle mass and speed, and only applies while fully grounded.
        /// </summary>
        [Tooltip(
            "Torque that will be applied to the Rigidbody to try and reach the steering angle,\r\nirrelevant of the tire slip. Only active when vehicle is fully grounded.")]
        public float artificialSteerStrength = 1f;

        // Drift assist

        /// <summary>
        /// Multiplier on the drift assist force. 0 is off, 0.5 leaves drifts loose, 1 is the
        /// standard balance, 2 holds them tightly.
        /// </summary>
        [Tooltip("Strength of drift assist.")]
        public float driftAssistStrength = 1f;

        /// <summary>
        /// Maximum lateral force in N applied at the rear axle to hold the drift angle.
        /// Typical: 500-1000 N light vehicles, 800-1500 N cars, 1500-3000 N heavy vehicles.
        /// </summary>
        [Tooltip(
            "Maximum force that will be applied to the rear axle to keep the vehicle at or below the target drift angle.")]
        public float maxDriftAssistForce = 800f;

        /// <summary>
        /// Degrees added to the target drift angle, multiplied by steering input (-1 to 1), so the
        /// driver can widen the drift with the wheel. 0 fixes the angle, 10 is moderate, 20+ is loose.
        /// </summary>
        [Tooltip(
            "angle that will be added to targetdriftAngle based on the steering input.\r\nIf the vehicle is drifting and there is steering input, drift angle will increase.")]
        public float steerAngleContribution = 10f;

        /// <summary>
        /// Drift angle in degrees the assist holds. Nothing is applied below it, so grip driving is
        /// untouched. 15-25 is grip-focused, 30-45 balanced, 50-60 show drifting.
        /// </summary>
        [FormerlySerializedAs("targetDriftAngle")]
        [Tooltip(
            "angle that the vehicle will attempt to hold when drifting.\r\nForce is applied if the angle goes over this value. If the angle is below the drift angle, no force is applied.")]
        public float targetdriftAngle = 45f;

        // Spin-out prevention

        /// <summary>
        /// Spin-out damping gain, in 1/s. The excess yaw rate decays with a time constant of
        /// 1/spinOutPrevention seconds. Torque is scaled by the body's own yaw inertia, so the
        /// same value gives the same correction on a kart and on a bus.
        /// </summary>
        [Tooltip("Spin-out prevention gain [1/s]. Higher = stronger correction.")]
        public float spinOutPrevention = 1f;

        /// <summary>
        /// Yaw rate threshold (deg/s) before spin-out damping activates.
        /// </summary>
        [Tooltip("Max yaw rate before damping kicks in.")]
        public float maxyawRate = 70f;

        // Counter-steer assist

        /// <summary>
        /// Assist reduction when counter-steering correctly. 1 = full player control.
        /// </summary>
        [Tooltip("Assist reduction when counter-steering. 1 = full player control.")]
        public float counterSteerReward = 0.6f;

        /// <summary>
        /// Bonus stability when counter-steering correctly.
        /// </summary>
        [Tooltip("Stability bonus when counter-steering.")]
        public float counterSteerStability = 0.3f;

        // Throttle influence

        /// <summary>
        /// Extra drift angle allowed when on throttle.
        /// </summary>
        [Tooltip("Additional drift angle when on throttle.")]
        public float throttleAngleContribution = 10f;

        private float _prevDriftError;
        private float _driftErrorRate;
        private bool  _hasPreviousDriftError;

        // Backward difference on a per-frame angle amplifies single-frame noise by 1/dt, so the
        // derivative runs through an EMA with this time constant.
        private const float DRIFT_RATE_SMOOTHING = 0.03f;

        // Spin-out damper gates, ramped over a band each so the damper fades in instead of stepping.
        private const float SPIN_OUT_MIN_SPEED       = 5f;
        private const float SPIN_OUT_SPEED_BAND      = 2f;
        private const float SPIN_OUT_MIN_DRIFT_ANGLE = 15f;
        private const float SPIN_OUT_ANGLE_BAND      = 5f;

        /// <summary>
        /// Current drift angle in degrees. Positive = right, negative = left.
        /// </summary>
        [NonSerialized] public float driftAngle;

        /// <summary>
        /// True when player is counter-steering into the drift.
        /// </summary>
        [NonSerialized] public bool isCounterSteering;

        /// <summary>
        /// Current yaw rate in degrees/second.
        /// </summary>
        [NonSerialized] public float yawRate;


        /// <summary>
        /// Updates arcade assists based on vehicle state and player input.
        /// Applies artificial steering torque and drift assistance forces.
        /// </summary>
        /// <param name="DeltaTime">Fixed time step in seconds.</param>
        public override void VC_FixedUpdate(float DeltaTime)
        {
            base.VC_FixedUpdate(DeltaTime);

            Vector3 localVelocity = vehicleController.localVelocity;
            float groundSpeed = Mathf.Sqrt(localVelocity.x * localVelocity.x
                                           + localVelocity.z * localVelocity.z);

            if (!IsActive || !vehicleController.IsFullyGrounded() || groundSpeed < 1f)
            {
                ResetDriftController();
                driftAngle       = 0f;
                yawRate          = 0f;
                isCounterSteering = false;
                return;
            }

            // Sideslip in the ground plane, so climb rate does not read as drift. Used by both
            // drift assist and spin-out prevention.
            driftAngle = Mathf.Clamp(-Mathf.Atan2(localVelocity.x, localVelocity.z) * Mathf.Rad2Deg, -90f, 90f);

            if (artificialSteerStrength > 0f)
            {
                float steerTorque = vehicleController.input.Steering * artificialSteerStrength *
                                    vehicleController.vehicleRigidbody.mass
                                    * -Physics.gravity.y * 0.4f;
                steerTorque *= Mathf.Clamp01(groundSpeed / 5f);

                // About the body up axis, not world Y: on a bank a world-Y torque leaks a cos-weighted
                // share into roll, and in a loop it yaws the wrong way entirely.
                vehicleController.vehicleRigidbody.AddRelativeTorque(new Vector3(0, steerTorque, 0));
            }

            int wheelGroupCount = vehicleController.powertrain.wheelGroups.Count;
            bool canApplyDriftAssist = driftAssistStrength > 0f && wheelGroupCount >= 2;
            WheelGroup rearGroup = canApplyDriftAssist
                                       ? vehicleController.powertrain.wheelGroups[wheelGroupCount - 1]
                                       : null;
            canApplyDriftAssist &= rearGroup != null && rearGroup.Wheels.Count >= 2;
            WheelComponent leftWheel  = canApplyDriftAssist ? rearGroup.wheels[0] : null;
            WheelComponent rightWheel = canApplyDriftAssist ? rearGroup.wheels[1] : null;
            canApplyDriftAssist &= leftWheel != null && leftWheel.wheelController != null
                                  && rightWheel != null && rightWheel.wheelController != null;

            if (canApplyDriftAssist)
            {
                Vector3 rearAxleCenter = (leftWheel.wheelController.transform.position
                                          + rightWheel.wheelController.transform.position) * 0.5f;

                // Target angle biased by steering and throttle input.
                float steeringInput = vehicleController.input.Steering;
                float throttleInput = vehicleController.input.Throttle;
                float driftAngleAimed = targetdriftAngle
                                        + steeringInput * Mathf.Sign(driftAngle) * steerAngleContribution
                                        + throttleInput * throttleAngleContribution;

                // Counter-steer is steering opposite the drift direction.
                isCounterSteering = Mathf.Sign(driftAngle) != Mathf.Sign(steeringInput)
                                    && Mathf.Abs(steeringInput) > 0.1f
                                    && Mathf.Abs(driftAngle) > 10f;

                // Ease off the assist while counter-steering.
                float assistMultiplier = 1f;
                if (isCounterSteering)
                {
                    float counterSteerAmount = Mathf.Abs(steeringInput);
                    assistMultiplier = 1f - (counterSteerReward * counterSteerAmount);
                    driftAngleAimed += counterSteerStability * 15f * counterSteerAmount;
                }

                // PD on the drift angle error.
                float absError = Mathf.Abs(driftAngle) - driftAngleAimed;
                if (_hasPreviousDriftError)
                {
                    float rateAlpha = DeltaTime / (DRIFT_RATE_SMOOTHING + DeltaTime);
                    _driftErrorRate = Mathf.Lerp(_driftErrorRate,
                                                 (absError - _prevDriftError) / DeltaTime,
                                                 rateAlpha);
                }
                else
                {
                    // The first sample after a gate transition is a baseline, not a one-frame error step.
                    _driftErrorRate        = 0f;
                    _hasPreviousDriftError = true;
                }

                // Normalized to 0..1 over the 90 deg error domain, so maxDriftAssistForce is the
                // Newton maximum the field and its tooltip claim rather than a per-degree gain.
                float demand = Mathf.Clamp01((absError * 0.8f + _driftErrorRate * 0.3f) / 90f);

                Vector3 force = vehicleController.transform.right
                                * (demand * Mathf.Sign(driftAngle) * maxDriftAssistForce);
                force *= Mathf.Clamp01(groundSpeed / 3f);
                force *= assistMultiplier;
                vehicleController.vehicleRigidbody.AddForceAtPosition(force * driftAssistStrength, rearAxleCenter);
                _prevDriftError = absError;
            }
            else
            {
                ResetDriftController();
                isCounterSteering = false;
            }

            // Damps yaw rate while drifting. Yaw is measured about the same body axis the correction
            // is applied to, so the threshold is not bank-angle dependent.
            Rigidbody rb = vehicleController.vehicleRigidbody;
            Vector3 bodyUp = vehicleController.transform.up;
            float omegaYaw = Vector3.Dot(rb.angularVelocity, bodyUp);
            yawRate = omegaYaw * Mathf.Rad2Deg;

            if (spinOutPrevention > 0f)
            {
                float excessYaw = Mathf.Abs(omegaYaw) - maxyawRate * Mathf.Deg2Rad;
                float gate = Mathf.InverseLerp(SPIN_OUT_MIN_SPEED, SPIN_OUT_MIN_SPEED + SPIN_OUT_SPEED_BAND,
                                               groundSpeed)
                             * Mathf.InverseLerp(SPIN_OUT_MIN_DRIFT_ANGLE,
                                                 SPIN_OUT_MIN_DRIFT_ANGLE + SPIN_OUT_ANGLE_BAND,
                                                 Mathf.Abs(driftAngle));

                if (excessYaw > 0f && gate > 0f)
                {
                    // rad/s * (1/s) * kg m^2 = Nm. Scaling by the body's yaw inertia rather than its
                    // mass makes the gain a real angular deceleration instead of a mass-dependent fudge.
                    float dampingTorque = -Mathf.Sign(omegaYaw) * excessYaw * spinOutPrevention
                                          * gate * BodyUpInertia(rb);
                    rb.AddTorque(bodyUp * dampingTorque, ForceMode.Force);
                }
            }
        }


        private void ResetDriftController()
        {
            _prevDriftError        = 0f;
            _driftErrorRate        = 0f;
            _hasPreviousDriftError = false;
        }


        // Moment of inertia about the body up axis. Rotating that axis into the principal frame
        // reduces a^T I a to a weighted sum of the three principal moments.
        private static float BodyUpInertia(Rigidbody rb)
        {
            Vector3 axis   = Quaternion.Inverse(rb.inertiaTensorRotation) * Vector3.up;
            Vector3 tensor = rb.inertiaTensor;
            return tensor.x * axis.x * axis.x
                   + tensor.y * axis.y * axis.y
                   + tensor.z * axis.z * axis.z;
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Modules.ArcadeModule
{
    [CustomPropertyDrawer(typeof(ArcadeModule))]
    public partial class ArcadeModuleDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            ArcadeModule moduleTemplate = SerializedPropertyHelper.GetTargetObjectOfProperty(property) as ArcadeModule;
            if (moduleTemplate == null)
            {
                drawer.EndProperty();
                return false;
            }

            drawer.BeginSubsection("Artificial Steer");
            drawer.Field("artificialSteerStrength", true, "x100%");
            drawer.EndSubsection();

            drawer.BeginSubsection("Drift Assist");
            drawer.Field("driftAssistStrength",      true, "x100%");
            drawer.Field("targetdriftAngle",         true, "deg");
            drawer.Field("steerAngleContribution",   true, "deg");
            drawer.Field("throttleAngleContribution", true, "deg");
            drawer.Field("maxDriftAssistForce",      true, "N");
            drawer.EndSubsection();

            drawer.BeginSubsection("Counter-Steer Assist");
            drawer.Field("counterSteerReward",    true, "x100%");
            drawer.Field("counterSteerStability", true, "x100%");
            drawer.EndSubsection();

            drawer.BeginSubsection("Spin-Out Prevention");
            drawer.Field("spinOutPrevention", true, "1/s");
            drawer.Field("maxyawRate",        true, "deg/s");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
