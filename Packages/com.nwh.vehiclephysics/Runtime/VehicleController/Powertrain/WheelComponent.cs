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
using NWH.VehiclePhysics2.GroundDetection;
using NWH.VehiclePhysics2.Powertrain.Wheel;
using NWH.WheelController3D;
using UnityEngine;
using UnityEngine.Serialization;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Powertrain
{
    /// <summary>
    /// Wheel node in the powertrain. Applies drive torque, distributes brake torque,
    /// and connects to the WheelController for physics simulation.
    /// </summary>
    /// <seealso cref="PowertrainComponent"/>
    /// <seealso cref="Powertrain"/>
    /// <seealso cref="DifferentialComponent"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.Wheel.WheelGroup"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.Wheel.WheelGroupSelector"/>
    /// <seealso cref="NWH.WheelController3D.WheelController"/>
    /// <seealso cref="NWH.VehiclePhysics2.VehicleController"/>
    /// <seealso cref="NWH.VehiclePhysics2.Brakes"/>
    /// <seealso cref="NWH.VehiclePhysics2.Modules.ABS.ABSModule"/>
    /// <seealso cref="NWH.VehiclePhysics2.Modules.TCS.TCSModule"/>
    [Serializable]
    public partial class WheelComponent : PowertrainComponent
    {
        /// <summary>
        /// Index of the surface in the active SurfaceMap that the wheel is currently in contact with.
        /// -1 if the wheel is not grounded.
        /// </summary>
        [NonSerialized]
        [ShowInTelemetry]
        public int surfaceMapIndex = -1;

        /// <summary>
        /// The SurfacePreset of the surface the wheel is currently in contact with.
        /// Null if the wheel is not grounded.
        /// </summary>
        [ShowInTelemetry]
        public SurfacePreset surfacePreset;

        /// <summary>
        /// Reference to the WheelController that handles the physics simulation for this wheel.
        /// </summary>
        [FormerlySerializedAs("wheelUAPI")]
        public WheelController wheelController;

        /// <summary>
        /// The WheelGroup this wheel belongs to. Set automatically when the wheel is assigned to a group.
        /// </summary>
        [NonSerialized]
        public WheelGroup wheelGroup;

        /// <summary>
        /// Selector for assigning this wheel to a specific WheelGroup.
        /// Used in the editor to organize wheels into axles/groups for differential and brake distribution.
        /// </summary>
        public WheelGroupSelector wheelGroupSelector = new();

        private float _initialRollingResistance;

        /// <summary>
        /// Limits the missing-WheelGroup brake warning to a single log per wheel.
        /// </summary>
        [NonSerialized]
        private bool _noWheelGroupWarned;


        protected override void VC_Initialize()
        {
            // A wheel with no WheelController stays inert instead of throwing on every
            // solver pass. VC_Validate fills the reference in the editor, but OnValidate
            // never runs in a build, so a prefab saved with a null reference reaches here.
            if (wheelController)
            {
                _initialRollingResistance = wheelController.rollingResistanceTorque;
            }
            else
            {
                PC_LogWarning(vehicleController,
                              $"Wheel '{name}' has no WheelController assigned and will not drive or brake." +
                              " Assign it under PWR > Wheels, or use Fill In Wheels.");
            }

            base.VC_Initialize();
        }


        public override void VC_Validate(VehicleController vc)
        {
            // Do not run base, not applicable to WheelComponent

            if (wheelController)
            {
                return;
            }

            vc.powertrain.FillInWheels();
#if UNITY_EDITOR
            if (!Application.isPlaying && wheelController)
            {
                EditorUtility.SetDirty(vc);
                if (PrefabUtility.IsPartOfPrefabInstance(vc))
                {
                    PrefabUtility.RecordPrefabInstancePropertyModifications(vc);
                }
            }
#endif

            PC_LogWarning(
                vc,
                "Detected that WheelController is null under PWR > Wheels. Automatically filling in the value." +
                " Prefabs might need re-saving!");

            if (!wheelController)
            {
                PC_LogWarning(vc, "WheelController is null. Use PWR > Wheels > Fill In Wheels to automatically " +
                                  "assign wheels or assign a wheel under VehicleController > PWR > Wheels.");
            }
        }


        /// <summary>
        /// Adds brake torque to the wheel on top of the existing torque.
        /// The torque is multiplied by the wheel group's brake coefficient or handbrake coefficient.
        /// Final value is clamped to the vehicle's maximum brake torque.
        /// </summary>
        /// <remarks>
        /// Writes the live WheelController field, which Brakes clears at the start of its VC_FixedUpdate.
        /// External systems should use Brakes.AddExternalBrakeTorque, which is buffered and applied after
        /// the service brake regardless of call order.
        /// </remarks>
        /// <param name="torque">The brake torque to add in Nm. Negative values are ignored.</param>
        /// <param name="isHandbrake">If true, applies the handbrake coefficient instead of the brake coefficient.</param>
        public void AddBrakeTorque(float torque, bool isHandbrake = false)
        {
            if (torque < 0)
            {
                return;
            }

            // No group means no brake distribution is configured for this wheel, so apply none.
            // Skipping the coefficient instead would hand the wheel full brakes.maxTorque.
            if (wheelGroup == null)
            {
                if (!_noWheelGroupWarned)
                {
                    _noWheelGroupWarned = true;
                    PC_LogWarning(vehicleController,
                                  $"Wheel '{name}' belongs to no WheelGroup (selector index {wheelGroupSelector.index})" +
                                  " so it has no brake or handbrake coefficient and will not brake. Assign it to an axle" +
                                  " under PWR > Wheel Groups.");
                }

                return;
            }

            if (!wheelController)
            {
                return;
            }

            float brakeTorque = wheelController.brakeTorque;

            torque *= isHandbrake ? wheelGroup.handbrakeCoefficient : wheelGroup.brakeCoefficient;

            brakeTorque += torque;

            if (brakeTorque > vehicleController.brakes.maxTorque)
            {
                brakeTorque = vehicleController.brakes.maxTorque;
            }

            if (brakeTorque < 0)
            {
                brakeTorque = 0;
            }

            wheelController.brakeTorque = brakeTorque;
        }


        public override float QueryAngularVelocity(float angularVelocity, float dt)
        {
            inputAngularVelocity = outputAngularVelocity =
                wheelController ? wheelController.wheel.angularVelocity : angularVelocity;
            return outputAngularVelocity;
        }


        public override float QueryInertia(float DeltaTime)
        {
            // wheel inertia in kg·m²
            return wheelController ? wheelController.wheel.CalculateInertia() : inertia;
        }


        public override float QueryReturnTorque()
        {
            return wheelController ? wheelController.counterTorque : 0f;
        }


        /// <summary>
        /// Applies a multiplier to the wheel's rolling resistance torque.
        /// Useful for simulating different surface conditions or temporary effects.
        /// </summary>
        /// <param name="multiplier">The multiplier to apply to the initial rolling resistance.
        /// Values greater than 1 increase resistance, less than 1 decrease it.</param>
        public void ApplyRollingResistanceMultiplier(float multiplier)
        {
            if (!wheelController)
            {
                return;
            }

            wheelController.rollingResistanceTorque = _initialRollingResistance * multiplier;
        }


        public override float ForwardStep(float torque, float inertiaSum, float DeltaTime)
        {
            inputTorque  = torque;
            inputInertia = inertiaSum;
            outputTorque = inputTorque;

            if (!wheelController)
            {
                outputInertia = inertia + inertiaSum;
                return 0f;
            }

            outputInertia = wheelController.wheel.CalculateInertia() + inertiaSum;
            wheelController.motorTorque   = outputTorque;
            wheelController.wheel.inertia = outputInertia;
            // NPhysicsManager substeps the step; counterTorque is last frame's value
            return wheelController.counterTorque;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                if (!wheelController)
                {
                    return true;
                }

                wheelController.brakeTorque = 0f;
                wheelController.motorTorque = 0f;
                // ForwardStep aliases wheel.inertia with tyre + reflected driveline inertia. The wheel
                // keeps substepping once the powertrain stops, so put the bare tyre inertia back or it
                // brakes and locks against a phantom flywheel from the last engaged gear.
                wheelController.wheel.inertia = wheelController.wheel.CalculateInertia();
                return true;
            }

            return false;
        }


        /// <summary>
        /// Sets the wheel group index for this wheel component.
        /// This determines which WheelGroup the wheel belongs to for brake distribution and differential connections.
        /// </summary>
        /// <param name="wheelGroupIndex">The index of the WheelGroup in the powertrain's wheelGroups list.</param>
        public void SetWheelGroup(int wheelGroupIndex)
        {
            wheelGroupSelector.index = wheelGroupIndex;
        }


        /// <summary>
        /// Gets the world position of the wheel component.
        /// </summary>
        /// <param name="vc">The vehicle controller.</param>
        /// <returns>Wheel position in world space.</returns>
        public override Vector3 GetWorldPosition(VehicleController vc)
        {
            if (wheelController == null)
            {
                if (vc == null)
                {
                    return Vector3.zero;
                }

                Transform vTransform = vc.vehicleTransform ?? vc.transform;
                return vTransform.position;
            }

            if (!Application.isPlaying)
            {
                Vector3 downVector = -wheelController.transform.up;
                float approximatedSpringLength = wheelController.spring.maxLength * 0.7f;
                return wheelController.transform.position + downVector * approximatedSpringLength;
            }

            return wheelController.wheelWorldPosition;
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Powertrain
{
    [CustomPropertyDrawer(typeof(WheelComponent))]
    public partial class WheelComponentDrawer : PowertrainComponentDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            // Inertia hidden: WheelComponent.QueryInertia uses wheel.CalculateInertia(), not the field.
            DrawCommonProperties(false);

            drawer.BeginSubsection("Wheel Settings");
            drawer.Field("wheelController");
            drawer.Field("wheelGroupSelector");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }


        public override void DrawPowertrainOutputSection(ref Rect rect, VehicleController vc, PowertrainComponent pc)
        {
            // WheelComponent does not support outputs, do nothing.
        }
    }
}

#endif