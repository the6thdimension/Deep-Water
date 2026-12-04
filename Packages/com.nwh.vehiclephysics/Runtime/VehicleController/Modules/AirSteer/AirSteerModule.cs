// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules.AirSteer
{
    /// <summary>
    /// Mid-air orientation control. Applies relative torque from driver input: steering yaws,
    /// throttle pitches the nose down and brake pitches it up.
    /// </summary>
    /// <remarks>
    /// Runs only while no wheel is grounded, so it never fights the driving physics.
    /// </remarks>
    /// <seealso cref="ModuleManager"/>
    /// <seealso cref="VehicleController"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.WheelComponent"/>
    [Serializable]
    public partial class AirSteerModule : VehicleComponent
    {
        /// <summary>
        /// Nm applied around the local X axis for pitch, from throttle (nose down) and brake (nose up).
        /// 0 disables pitch control while leaving yaw active.
        /// </summary>
        /// <remarks>
        /// Scale with vehicle mass: torque = baseTorque * (vehicleMass / 1500kg).
        /// </remarks>
        [Tooltip(
            "Torque applied around the X axis to steer the vehicle while in the air (nose up, down).\r\nActivated with throttle / brake input.")]
        public float pitchTorque = 10000f;

        /// <summary>
        /// Nm applied around the local Y axis for yaw, from steering input. Positive steering yaws
        /// the nose right. 0 disables aerial steering while leaving pitch active.
        /// </summary>
        /// <remarks>
        /// Scales with vehicle mass the same way pitchTorque does.
        /// </remarks>
        [Tooltip(
            "Torque applied around the Y axis to steer the vehicle while in the air (nose left/right).\r\nActivated with steering input.")]
        public float yawTorque = 10000f;


        public override void VC_FixedUpdate(float DeltaTime)
        {
            base.VC_FixedUpdate(DeltaTime);
            if (vehicleController.IsGrounded())
            {
                return;
            }

            Vector3 torque = Vector3.zero;
            torque.x = (vehicleController.input.Throttle - vehicleController.input.Brakes) * pitchTorque;
            torque.y = vehicleController.input.Steering * yawTorque;

            vehicleController.vehicleRigidbody.AddRelativeTorque(torque);
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Modules.AirSteer
{
    [CustomPropertyDrawer(typeof(AirSteerModule))]
    public partial class AirSteerModuleDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            AirSteerModule airSteerModule =
                SerializedPropertyHelper.GetTargetObjectOfProperty(property) as AirSteerModule;
            if (airSteerModule == null)
            {
                drawer.EndProperty();
                return false;
            }

            drawer.Field("yawTorque");
            drawer.Field("pitchTorque");

            drawer.EndProperty();
            return true;
        }
    }
}
#endif
