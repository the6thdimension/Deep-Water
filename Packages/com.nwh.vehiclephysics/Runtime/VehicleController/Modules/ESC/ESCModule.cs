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
using UnityEngine;
using UnityEngine.Serialization;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules.ESC
{
    /// <summary>
    /// Electronic stability control. Measures body sideslip and brakes the wheels on the outside
    /// of the slide to counter the yaw moment, scaling the command with slip excess and speed.
    /// </summary>
    /// <remarks>
    /// Needs left/right wheel pairs. Single-track vehicles get no useful correction and should
    /// leave it disabled. Braking is routed through Brakes, which must be active.
    /// </remarks>
    /// <seealso cref="ModuleManager"/>
    /// <seealso cref="VehicleController"/>
    /// <seealso cref="NWH.VehiclePhysics2.Modules.ABS.ABSModule"/>
    /// <seealso cref="NWH.VehiclePhysics2.Modules.TCS.TCSModule"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.WheelComponent"/>
    /// <seealso cref="NWH.VehiclePhysics2.Brakes"/>
    [Serializable]
    public partial class ESCModule : VehicleComponent
    {
        /// <summary>
        /// Base brake torque in Nm for a correction. Multiplied by intensity and slip excess to get
        /// the torque actually applied.
        /// </summary>
        [Tooltip("Base torque applied to wheels")]
        public float baseBrakeTorque = 50.0f;

        /// <summary>
        /// Global multiplier on every ESC correction. Useful band is 1-30; below 1 barely corrects.
        /// </summary>
        [Tooltip("Intensity of ESC correction")]
        public float intensity = 10.0f;

        /// <summary>
        /// Sideslip angle in degrees, between the velocity vector and vehicle forward, below which
        /// ESC does not intervene. Command grows from zero at this angle, it does not step in.
        /// </summary>
        [Tooltip("Minimum angle (degrees) before ESC activates")]
        public float interventionThreshold = 2.0f;

        /// <summary>
        /// Minimum vehicle speed in m/s for ESC to run. Keeps it out of parking and tight turns,
        /// where the slip angle is noise.
        /// </summary>
        [FormerlySerializedAs("lowerSpeedThreshold")]
        [Tooltip("Minimum speed (m/s) for ESC to activate")]
        public float minimumSpeed = 3.0f;

        /// <summary>
        /// Intensity multiplier at speed. Lerps linearly from 1x at standstill to this value at
        /// 50 m/s (180 km/h) and holds there.
        /// </summary>
        [Tooltip("Intervention strength increase at higher speeds")]
        public float speedMultiplier = 1.5f;

        /// <summary>
        /// Steering angle is multiplied by this to give a symmetric sideslip allowance, so a driver
        /// steering into a slide is not fought. 0 treats all slip as unintended; raising it can only
        /// make ESC less intrusive.
        /// </summary>
        [Tooltip("How much to compensate for steering input")]
        public float steeringCompensation = 0.5f;

        // Wheel X offsets in vehicle space, cached to keep transform math out of the hot path
        private float[] _cachedWheelLocalXPositions;

        private bool _inactiveBrakesWarned;

        // A wheel this close to the centreline produces no corrective yaw moment when braked.
        private const float MIN_WHEEL_SIDE_OFFSET = 0.05f;


        protected override void VC_Initialize()
        {
            base.VC_Initialize();

            // Clamp parameters to valid ranges
            intensity = intensity < 0f ? 0f : intensity;
            baseBrakeTorque = baseBrakeTorque < 0f ? 0f : baseBrakeTorque;
            interventionThreshold = interventionThreshold < 0.1f ? 0.1f : interventionThreshold;
            minimumSpeed = minimumSpeed < 0f ? 0f : minimumSpeed;
            // Below 1 only softens ESC at speed, negative would invert the correction
            speedMultiplier = speedMultiplier < 0f ? 0f : speedMultiplier;

            // Cache wheel X offsets relative to the vehicle, wheels without a controller stay at 0 and are skipped
            int wheelCount = vehicleController.powertrain.wheelCount;
            _cachedWheelLocalXPositions = new float[wheelCount];
            for (int i = 0; i < wheelCount; i++)
            {
                WheelComponent wheel = vehicleController.powertrain.wheels[i];
                if (wheel == null || wheel.wheelController == null)
                {
                    Debug.LogWarning($"ESCModule: wheel {i} has no WheelController assigned, it will be ignored.");
                    continue;
                }

                _cachedWheelLocalXPositions[i] =
                    vehicleController.vehicleTransform.InverseTransformPoint(wheel.wheelController.transform.position).x;
            }
        }


        public override void VC_FixedUpdate(float DeltaTime)
        {
            base.VC_FixedUpdate(DeltaTime);

            // Skip ESC at very low speeds. VelocityMagnitude, not Speed: the forward-axis
            // projection collapses toward zero in a big slide, which is when ESC is needed.
            if (vehicleController.VelocityMagnitude < minimumSpeed)
            {
                return;
            }

            // ESC works only through Brakes, which drops external torque while it is inactive.
            if (!vehicleController.brakes.IsActive)
            {
                if (!_inactiveBrakesWarned)
                {
                    _inactiveBrakesWarned = true;
                    Debug.LogWarning($"{vehicleController.name}: ESC is enabled but Brakes is not active, " +
                                     "so ESC cannot intervene. Enable Brakes in StateSettings.");
                }

                return;
            }

            // Planar sideslip from the body-frame velocity cached in Vehicle.FixedUpdate. |z| keeps the
            // measure direction-agnostic so straight reverse travel reads ~0, and dropping the world
            // velocity keeps vertical motion out of it. Positive = nose right of the velocity vector.
            Vector3 localVelocity = vehicleController.localVelocity;
            float slipAngle = -Mathf.Atan2(localVelocity.x, Mathf.Abs(localVelocity.z)) * Mathf.Rad2Deg;

            // Steering is an allowance, not a signed expected-slip estimate. A fixed signed subtraction
            // can increase the error in low-speed corners and while counter-steering; moving toward zero
            // guarantees that increasing this setting can only make ESC less intrusive.
            float steeringAllowance = Mathf.Abs(vehicleController.steering.angle)
                                      * Mathf.Max(0f, steeringCompensation);
            slipAngle = Mathf.MoveTowards(slipAngle, 0f, steeringAllowance);
            float absSlipAngle = Mathf.Abs(slipAngle);

            if (absSlipAngle < interventionThreshold)
            {
                return;
            }

            // Command grows from zero at the threshold rather than stepping to full authority, so
            // sideslip dithering across the threshold no longer chatters the brakes.
            float slipExcess = Mathf.Sign(slipAngle) * (absSlipAngle - interventionThreshold);

            float speedFactor       = Mathf.Clamp01(vehicleController.VelocityMagnitude / 50.0f);
            float adjustedIntensity = intensity * Mathf.Lerp(1.0f, speedMultiplier, speedFactor);

            int wheelCount = vehicleController.powertrain.wheelCount;
            for (int i = 0; i < wheelCount; i++)
            {
                WheelComponent wheel = vehicleController.powertrain.wheels[i];
                if (wheel == null || wheel.wheelController == null || !wheel.wheelController.isGrounded)
                {
                    continue;
                }

                // Wheel side from the cached vehicle-space X. Centreline wheels have no side.
                float wheelLocalX = _cachedWheelLocalXPositions[i];
                if (wheelLocalX > -MIN_WHEEL_SIDE_OFFSET && wheelLocalX < MIN_WHEEL_SIDE_OFFSET)
                {
                    continue;
                }

                float wheelSide = wheelLocalX < 0f ? -1f : 1f;

                // Only apply braking to outer wheels during a slide
                if (Mathf.Sign(slipAngle) == wheelSide)
                {
                    continue;
                }

                float additionalBrakeTorque = slipExcess * -wheelSide *
                                              baseBrakeTorque *
                                              adjustedIntensity;

                // Brakes ticks after the module manager and resets brake torque each frame;
                // a direct AddBrakeTorque would be zeroed, so route through Brakes instead.
                vehicleController.brakes.AddExternalBrakeTorque(i, additionalBrakeTorque);
            }
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Modules.ESC
{
    [CustomPropertyDrawer(typeof(ESCModule))]
    public partial class ESCModuleDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Info("ESC is designed for vehicles with left/right wheel pairs.");
            SerializedProperty intensityProperty = drawer.Field("intensity");
            if (intensityProperty != null && intensityProperty.floatValue < 1f)
            {
                // Anything under 1 is off the bottom of the useful band and produces no correction
                // worth having. It is what a project upgraded from the old [Range(0,1)] scale carries.
                drawer.Info("Intensity is below 1 and will barely correct anything. The useful band is " +
                            "1-30, with 10 as the default.",
                            MessageType.Warning);
            }
            drawer.Field("minimumSpeed",          true, "m/s");
            drawer.Field("interventionThreshold", true, "deg");
            drawer.Field("steeringCompensation");
            drawer.Field("baseBrakeTorque", true, "Nm");
            drawer.Field("speedMultiplier", true, "x100%");

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
