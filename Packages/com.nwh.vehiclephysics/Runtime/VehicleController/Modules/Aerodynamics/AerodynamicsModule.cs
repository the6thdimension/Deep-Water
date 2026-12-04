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
using NWH.VehiclePhysics2.Damage;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules.Aerodynamics
{
    /// <summary>
    /// Aerodynamic drag and downforce. Drag runs separately on the longitudinal and lateral axes as
    /// F = 0.5 * rho * A * Cd * v^2, with the areas derived from vehicleController.dimensions.
    /// Downforce is applied at the configured points and scales quadratically up to maxDownforceSpeed.
    /// </summary>
    /// <remarks>
    /// A DamageHandler on the vehicle scales drag by 1 + damageDragEffect * damage.
    /// See https://nwhcoding.com/VehiclePhysics/manual/AerodynamicsModule.html
    /// </remarks>
    /// <seealso cref="DownforcePoint"/>
    /// <seealso cref="ModuleManager"/>
    /// <seealso cref="VehicleController"/>
    [Serializable]
    public partial class AerodynamicsModule : VehicleComponent
    {
        /// <summary>
        /// Air density in kg/m³ at sea level and 15°C.
        /// </summary>
        public const float RHO = 1.225f;

        /// <summary>
        /// Extra drag at full damage. 0.5 is +50% on top of the undamaged value; partial damage
        /// scales linearly. Requires a DamageHandler on the vehicle.
        /// </summary>
        [Range(0, 5)]
        [Tooltip(
            "The amount of drag that will be added when the vehicle is fully damaged.\r\n0.5 equals +50% on top of the original, undamaged, drag value.")]
        public float damageDragEffect = 0.5f;

        /// <summary>
        /// Points at which downforce is applied, each with a local position and a maximum force.
        /// Drawn as red sphere gizmos while the vehicle is selected.
        /// </summary>
        /// <remarks>
        /// Keep the positions near wheel height. A high point turns downforce into a pitch moment
        /// and upsets suspension and steering.
        /// </remarks>
        [Tooltip(
            "Points at which downforce will be applied.\r\nAvoid applying force at too high positions as that will negatively influence suspension and steering.")]
        public List<DownforcePoint> downforcePoints = new();

        /// <summary>
        /// Drag coefficient of the frontal profile, used for forward and reverse motion.
        /// </summary>
        /// <remarks>
        /// Frontal area is derived as dimensions.x * dimensions.y * 0.85, the 0.85 covering rounded
        /// edges and ground clearance.
        /// </remarks>
        [Range(0f, 1f)]
        [Tooltip("Coefficient of drag of the vehicle's frontal profile.\r\nAlso used for reverse.")]
        public float frontalCd = 0.35f;

        /// <summary>
        /// Speed in m/s at which each downforce point reaches its maxForce. Downforce ramps
        /// quadratically up to here and is constant above it. Roughly 80-90% of the vehicle's top speed.
        /// </summary>
        [Tooltip(
            "Speed in [m/s] at which the downforce will reach it's maximum value\r\nassigned under downforce points settings.")]
        public float maxDownforceSpeed = 80f;

        /// <summary>
        /// Drag coefficient of the side profile, resisting sideways motion. Usually higher than
        /// frontalCd; 0.8 to 1.5 covers most vehicles.
        /// </summary>
        /// <remarks>
        /// Side area is derived as dimensions.y * dimensions.z * 0.8.
        /// </remarks>
        [Range(0f, 2f)]
        [Tooltip("Coefficient of drag of the vehicle's side profile.")]
        public float sideCd = 1.05f;

        /// <summary>
        /// Applies downforce at the configured points. Off means downforcePoints are ignored.
        /// </summary>
        [Tooltip("Should downforce be calculated?")]
        public bool simulateDownforce;

        /// <summary>
        /// Applies aerodynamic drag. Off removes air resistance entirely, so top speed climbs and
        /// coasting no longer decelerates.
        /// </summary>
        [Tooltip("Should drag be calculated?")]
        public bool simulateDrag = true;

        private DamageHandler _damageHandler;
        private float _forwardSpeed;
        private float _frontalArea;

        private float _sideArea;
        private float _sideSpeed;

        /// <summary>
        /// Lateral drag force in N, opposing sideways velocity. Positive is rightward, negative
        /// leftward. Inspector readout only.
        /// </summary>
        [SerializeField]
        private float lateralDragForce;

        /// <summary>
        /// Longitudinal drag force in N. Negative while moving forward, positive while reversing.
        /// Inspector readout only.
        /// </summary>
        [SerializeField]
        private float longitudinalDragForce;


        protected override void VC_Initialize()
        {
            base.VC_Initialize();
            _damageHandler = vehicleController.GetComponent<DamageHandler>();
        }


        public override void VC_Validate(VehicleController vc)
        {
            base.VC_Validate(vc);

            if (!simulateDrag)
            {
                return;
            }

            Rigidbody rb = vc != null ? vc.GetComponent<Rigidbody>() : null;
            if (rb != null && rb.linearDamping > 0f)
            {
                // Rigidbody damping is linear in v, the module quadratic, so the two stack with
                // different speed laws and damping dominates below the crossover speed.
                float area      = vc.dimensions.x * vc.dimensions.y * 0.85f;
                float crossover = area * frontalCd > NWH.Common.Vehicles.Vehicle.SMALL_NUMBER
                                      ? rb.mass * rb.linearDamping / (0.5f * RHO * area * frontalCd)
                                      : 0f;
                Debug.LogWarning(
                    $"{vc.name}: Rigidbody linearDamping is {rb.linearDamping} while AerodynamicsModule drag is " +
                    $"enabled. Both resist velocity; damping is the larger term below {crossover:F1} m/s. " +
                    "Set linearDamping to 0 and tune frontalCd, or disable simulateDrag.");
            }
        }


        public override void VC_FixedUpdate(float DeltaTime)
        {
            base.VC_FixedUpdate(DeltaTime);

            // Drag
            if (simulateDrag)
            {
                _frontalArea  = vehicleController.dimensions.x * vehicleController.dimensions.y * 0.85f;
                _sideArea     = vehicleController.dimensions.y * vehicleController.dimensions.z * 0.8f;
                _forwardSpeed = vehicleController.localVelocity.z;
                _sideSpeed    = vehicleController.localVelocity.x;

                float damageMultiplier = 1f;
                if (_damageHandler != null)
                {
                    damageMultiplier = 1f + damageDragEffect * _damageHandler.damage;
                }

                longitudinalDragForce = 0.5f * RHO * _frontalArea * frontalCd * (_forwardSpeed * _forwardSpeed) *
                                        (_forwardSpeed > 0 ? -1f : 1f) * damageMultiplier;
                lateralDragForce = 0.5f * RHO * _sideArea * sideCd * (_sideSpeed * _sideSpeed) *
                                   (_sideSpeed > 0 ? -1f : 1f) * damageMultiplier;
                vehicleController.vehicleRigidbody.AddRelativeForce(
                    new Vector3(lateralDragForce, 0, longitudinalDragForce));
            }

            // Downforce
            if (simulateDownforce)
            {
                // Keep the ramp denominator positive; a zero or negative setting would otherwise
                // give full or runaway downforce.
                float rampSpeed    = Mathf.Max(maxDownforceSpeed, NWH.Common.Vehicles.Vehicle.SMALL_NUMBER);
                float speedPercent = Mathf.Min(vehicleController.Speed / rampSpeed, 1f);
                float forceCoeff   = speedPercent * speedPercent;

                Transform vTransform = vehicleController.vehicleTransform;
                Vector3 downVector = -vTransform.up;

                foreach (DownforcePoint dp in downforcePoints)
                {
                    vehicleController.vehicleRigidbody.AddForceAtPosition(
                        forceCoeff * dp.maxForce * downVector,
                        vTransform.TransformPoint(dp.position));
                }
            }
        }


        public override void VC_DrawGizmos()
        {
            #if UNITY_EDITOR

            if (vehicleController == null)
            {
                return;
            }

            Transform vTransform = vehicleController.vehicleTransform ?? vehicleController.transform;

            foreach (DownforcePoint dp in downforcePoints)
            {
                Gizmos.color = Color.red;
                Vector3 pos = vTransform.TransformPoint(dp.position);
                Gizmos.DrawSphere(pos, 0.1f);
                Handles.Label(pos, new GUIContent("Downforce Point"));
            }

            #endif
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Modules.Aerodynamics
{
    [CustomPropertyDrawer(typeof(AerodynamicsModule))]
    public partial class AerodynamicsModuleDrawer : ComponentNUIPropertyDrawer
    {
        private float infoHeight;


        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.BeginSubsection("Vehicle Dimensions");
            drawer.Label("Dimensions are under VehicleController > Settings since v14.");
            drawer.EndSubsection();

            drawer.BeginSubsection("Drag");
            drawer.Field("simulateDrag");
            drawer.Field("frontalCd");
            drawer.Field("sideCd");
            drawer.Field("damageDragEffect");
            drawer.Field("longitudinalDragForce", false, "N");
            drawer.Field("lateralDragForce",      false, "N");
            drawer.EndSubsection();

            drawer.BeginSubsection("Downforce");
            drawer.Field("simulateDownforce");
            drawer.Field("maxDownforceSpeed", true, "m/s");
            drawer.ReorderableList("downforcePoints");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
