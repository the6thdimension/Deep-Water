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
using UnityEngine.Events;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules.TCS
{
    /// <summary>
    /// Traction control. Pushes an enable flag and a per-wheel slip threshold to each
    /// WheelController; the friction solver holds the wheel at that threshold and recomputes
    /// tire forces to match.
    /// </summary>
    /// <remarks>
    /// The clamp runs per substep after the friction solve, so intervention shows up as wheel speed
    /// held near the threshold, not as an engine or throttle cut. Engine output is untouched.
    /// Off below lowerSpeedThreshold and during a gear change.
    /// </remarks>
    /// <seealso cref="ModuleManager"/>
    /// <seealso cref="VehicleController"/>
    /// <seealso cref="NWH.VehiclePhysics2.Modules.ABS.ABSModule"/>
    /// <seealso cref="NWH.VehiclePhysics2.Modules.ESC.ESCModule"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.WheelComponent"/>
    [Serializable]
    public partial class TCSModule : VehicleComponent
    {
        /// <summary>
        /// True while any driven wheel is being slip-limited. Read-only at runtime.
        /// </summary>
        [Tooltip("Is TCS currently active?")]
        public bool active;

        /// <summary>
        /// Minimum vehicle speed in m/s for TCS to engage. Below it TCS is off, so pulling away on
        /// slopes or rough terrain is unaffected.
        /// </summary>
        [Tooltip("Speed under which TCS will not work.")]
        public float lowerSpeedThreshold = 2f;

        /// <summary>
        /// Unity event triggered when TCS starts limiting wheel slip.
        /// </summary>
        /// <remarks>
        /// Rising edge only, so it will not stack one call per physics frame. Poll
        /// <see cref="active"/> for the continuous state.
        /// </remarks>
        [Tooltip("Called when TCS becomes active.")]
        public UnityEvent onTCSActive = new();

        /// <summary>
        /// Dry-asphalt-reference longitudinal slip threshold used by TCS.
        /// </summary>
        /// <remarks>
        /// Authored against the dry-asphalt tire and scaled at runtime by each wheel's active
        /// friction-curve peak, which keeps the same relative intervention point on wet and loose
        /// surfaces. Usually set lower than the ABS slip threshold, since acceleration slip peaks
        /// earlier than braking slip.
        /// </remarks>
        [Range(0f, 1f)]
        [Tooltip("Dry-asphalt slip threshold for TCS. Scaled to each wheel's active friction-curve peak.")]
        public float slipThreshold = 0.1f;

        /// <summary>
        /// Dry-asphalt-reference slip threshold at low speeds (more permissive than slipThreshold).
        /// </summary>
        /// <remarks>
        /// Differential action in slow turns spreads wheel speeds and reads as slip, so the band is
        /// widened down low. The effective threshold interpolates from here to slipThreshold as speed
        /// rises from lowerSpeedThreshold to upperSpeedThreshold.
        /// </remarks>
        [Range(0f, 1f)]
        [Tooltip("Dry-asphalt slip threshold at low speeds. Scaled to the active friction curve and interpolated to slipThreshold.")]
        public float lowSpeedSlipThreshold = 0.25f;

        /// <summary>
        /// Speed (m/s) at which TCS transitions to full intensity.
        /// </summary>
        /// <remarks>
        /// Above this speed the threshold is slipThreshold; below it, down to lowerSpeedThreshold,
        /// it interpolates from lowSpeedSlipThreshold.
        /// </remarks>
        [Tooltip("Speed at which TCS transitions to full intensity.")]
        public float upperSpeedThreshold = 10f;

        private bool _wasActive;

        // Serialized thresholds were tuned against the shipped dry-asphalt preset. Scaling by the
        // active curve's peak keeps the same fraction of available grip on loose and wet surfaces.
        private const float REFERENCE_ASPHALT_PEAK_SLIP = 0.15f;


        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                _wasActive = false;
                return true;
            }

            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                active     = false;
                _wasActive = false;

                // clear TCS flag on every wheel
                for (int i = 0; i < vehicleController.powertrain.wheelCount; i++)
                {
                    var wc = vehicleController.powertrain.wheels[i].wheelController;
                    if (wc == null) continue;
                    wc.stabilityControl.tcsEnabled = false;
                }

                return true;
            }

            return false;
        }


        /// <summary>
        /// Pushes TCS enable/threshold to each driven wheel; the friction solver clamps wheel speed to that threshold after solving.
        /// </summary>
        public override void VC_FixedUpdate(float DeltaTime)
        {
            base.VC_FixedUpdate(DeltaTime);

            active = false;

            bool shouldEnable = IsActive
                                && vehicleController.VelocityMagnitude >= lowerSpeedThreshold
                                && !vehicleController.powertrain.transmission.isShifting;

            // threshold eases off at low speed to ignore diff-induced wheel speed spread
            float speedFactor = Mathf.InverseLerp(lowerSpeedThreshold, upperSpeedThreshold,
                                                  vehicleController.VelocityMagnitude);
            float effectiveSlipThreshold = Mathf.Lerp(lowSpeedSlipThreshold, slipThreshold, speedFactor);

            for (int i = 0; i < vehicleController.powertrain.wheelCount; i++)
            {
                var wheelComponent = vehicleController.powertrain.wheels[i];
                var wc = wheelComponent.wheelController;
                if (wc == null) continue;

                // No drivenness test here: motorTorque is written per substep by the powertrain, which
                // runs after this module, so it would be a tick stale. The slip clamp itself is gated
                // on the live motorTorque inside the friction solver, so undriven wheels stay inert.
                // The module owns tcsSlipThreshold; anything serialized on the WheelController is
                // overwritten every step while a TCSModule is present.
                float wheelSlipThreshold = effectiveSlipThreshold;
                var frictionPreset = wc.activeFrictionPreset;
                if (frictionPreset != null && frictionPreset.peakSlip > 0f)
                {
                    wheelSlipThreshold = Mathf.Clamp01(effectiveSlipThreshold
                                                       * frictionPreset.peakSlip
                                                       / REFERENCE_ASPHALT_PEAK_SLIP);
                }

                wc.stabilityControl.tcsEnabled = shouldEnable;
                wc.stabilityControl.tcsSlipThreshold = wheelSlipThreshold;

                if (wc.tcsActive)
                {
                    active = true;
                }
            }

            // Rising edge only, so a one-shot listener fires once per event and not 50 times a second.
            if (active && !_wasActive)
            {
                onTCSActive.Invoke();
            }

            _wasActive = active;
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Modules.TCS
{
    [CustomPropertyDrawer(typeof(TCSModule))]
    public partial class TCSModuleDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Field("slipThreshold");
            drawer.Field("lowSpeedSlipThreshold");
            drawer.Field("lowerSpeedThreshold", true, "m/s");
            drawer.Field("upperSpeedThreshold", true, "m/s");
            drawer.Field("active",              false);

            drawer.BeginSubsection("Events");
            drawer.Field("onTCSActive");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}
#endif
