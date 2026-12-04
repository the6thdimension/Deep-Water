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
using UnityEngine.Events;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules.ABS
{
    /// <summary>
    /// Anti-lock braking. Reduces brake torque per wheel once longitudinal slip passes the
    /// threshold, over a band of slipRange.
    /// </summary>
    /// <remarks>
    /// Off below lowerSpeedThreshold and while the handbrake is applied. Not gated by engine state
    /// or the rev limiter, so it stays active under two-foot braking.
    /// </remarks>
    /// <seealso cref="ModuleManager"/>
    /// <seealso cref="VehicleController"/>
    /// <seealso cref="NWH.VehiclePhysics2.Modules.TCS.TCSModule"/>
    /// <seealso cref="NWH.VehiclePhysics2.Modules.ESC.ESCModule"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.WheelComponent"/>
    /// <seealso cref="NWH.VehiclePhysics2.Brakes"/>
    [Serializable]
    public partial class ABSModule : VehicleComponent
    {
        /// <summary>
        /// Unity event triggered when ABS starts modulating brake torque.
        /// </summary>
        /// <remarks>
        /// Rising edge only, so it will not stack one call per physics frame. Poll
        /// <see cref="active"/> for the continuous state.
        /// </remarks>
        [Tooltip("Called when ABS becomes active.")]
        public UnityEvent absActivated = new();

        /// <summary>
        /// True while ABS is reducing brake torque on any wheel. Read-only at runtime.
        /// </summary>
        [Tooltip("Is ABS currently active?")]
        public bool active;

        /// <summary>
        /// Minimum vehicle speed in m/s for ABS to engage. Below it ABS is off, so low-speed
        /// maneuvering and parking are unaffected.
        /// </summary>
        [Tooltip("ABS will not work below this speed.")]
        public float lowerSpeedThreshold = 1f;

        /// <summary>
        /// Slip band over which brake torque is progressively reduced. Larger means less sensitive ABS.
        /// </summary>
        /// <remarks>
        /// The band starts at the per-wheel capped threshold, so the operating range is
        /// that capped value to (capped value + slipRange). See <see cref="slipThreshold"/>.
        /// </remarks>
        [Range(0.001f, 1)]
        [Tooltip("Range in which brake torque will be reduced. Larger value means less sensitive ABS.")]
        public float slipRange = 0.2f;

        /// <summary>
        /// Longitudinal slip at which ABS starts to intervene.
        /// </summary>
        /// <remarks>
        /// An upper bound, not the exact trigger point. Each wheel uses
        /// min(slipThreshold, 0.9 * its active FrictionPreset's peakSlip), so on the shipped road
        /// presets, which peak near 0.15-0.18 slip, anything authored much above ~0.14 behaves the
        /// same. Values below the cap pass through unchanged, and loose surfaces peak later so they
        /// leave the authored value intact.
        /// </remarks>
        [Range(0, 1)]
        [Tooltip("Longitudinal slip required for ABS to trigger. Capped per wheel at 0.9x the surface's peak slip, so higher values have no effect on high-grip surfaces.")]
        public float slipThreshold = 0.16f;

        // Highest fraction of the active surface's peak slip the band may start at. Past the peak
        // an increment of brake torque reduces available friction, so lock-up self-accelerates.
        private const float PEAK_SLIP_MARGIN = 0.9f;

        private bool _wasActive;


        public override bool VC_Enable(bool calledByParent)
        {
            if (!base.VC_Enable(calledByParent))
            {
                return false;
            }

            // Clamp slip range to avoid division by zero
            slipRange = slipRange < Vehicle.SMALL_NUMBER ? Vehicle.SMALL_NUMBER : slipRange;
            _wasActive = false;

            return true;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (!base.VC_Disable(calledByParent))
            {
                return false;
            }

            active     = false;
            _wasActive = false;

            // Clear ABS flag on every wheel
            for (int i = 0; i < vehicleController.powertrain.wheelCount; i++)
            {
                var wc = vehicleController.powertrain.wheels[i].wheelController;
                if (wc == null) continue;
                wc.stabilityControl.absEnabled = false;
            }

            return true;
        }


        /// <summary>
        /// Pushes ABS settings to every wheel; the friction solver does the per-wheel braking.
        /// </summary>
        public override void VC_FixedUpdate(float DeltaTime)
        {
            base.VC_FixedUpdate(DeltaTime);

            active = false;

            Brakes brakes = vehicleController.brakes;

            // Brakes ticks after the module manager, so IsBraking is still last frame's value; the
            // driver pedal is current, so OR the two to arm on the same frame the pedal goes down.
            // The per-wheel flag is read by the friction solver at substep time, after Brakes ran.
            bool brakeDemand = vehicleController.input.InputSwappedBrakes > Vehicle.INPUT_DEADZONE
                               || brakes.IsBraking;

            // Handbrake exclusion tests the applied value as well as the input: a latching handbrake
            // holds torque in the same per-wheel accumulator after the input has returned to 0.
            bool handbrakeIdle = vehicleController.input.Handbrake <= Vehicle.INPUT_DEADZONE
                                 && brakes.handbrakeValue <= Vehicle.INPUT_DEADZONE;

            // Global enable conditions. Rev limiter is deliberately not gated so ABS stays
            // active during two-foot braking.
            bool shouldEnable = IsActive
                                && vehicleController.VelocityMagnitude >= lowerSpeedThreshold
                                && brakeDemand
                                && handbrakeIdle;

            // Re-clamp in case slipRange was scripted to 0 after enable
            float effectiveSlipRange = slipRange < Vehicle.SMALL_NUMBER ? Vehicle.SMALL_NUMBER : slipRange;

            for (int i = 0; i < vehicleController.powertrain.wheelCount; i++)
            {
                var wc = vehicleController.powertrain.wheels[i].wheelController;
                if (wc == null) continue;

                // The band is absolute slip, but peak slip varies ~5x across the shipped presets.
                // Cap the start of the band just below the peak of whatever surface is under the
                // wheel so the tire is never left unmodulated on the descending side of the curve.
                float wheelSlipThreshold = slipThreshold;
                FrictionPreset preset = wc.activeFrictionPreset;
                if (preset != null && preset.peakSlip > Vehicle.SMALL_NUMBER)
                {
                    float peakLimit = PEAK_SLIP_MARGIN * preset.peakSlip;
                    wheelSlipThreshold = wheelSlipThreshold > peakLimit ? peakLimit : wheelSlipThreshold;
                }

                // The module owns these three per-wheel values; anything serialized on the
                // WheelController is overwritten every step while an ABSModule is present.
                wc.stabilityControl.absEnabled = shouldEnable;
                wc.stabilityControl.absSlipThreshold = wheelSlipThreshold;
                wc.stabilityControl.absSlipRange = effectiveSlipRange;

                if (wc.absActive)
                {
                    active = true;
                }
            }

            // Rising edge only, so a one-shot listener fires once per stop and not 50 times a second.
            if (active && !_wasActive)
            {
                absActivated.Invoke();
            }

            _wasActive = active;
        }
    }
}

#if UNITY_EDITOR

namespace NWH.VehiclePhysics2.Modules.ABS
{
    [CustomPropertyDrawer(typeof(ABSModule))]
    public partial class ABSModuleDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Field("slipThreshold");
            drawer.Field("slipRange");
            drawer.Field("lowerSpeedThreshold", true, "m/s");
            drawer.Field("active",              false);

            drawer.BeginSubsection("Events");
            drawer.Field("absActivated");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif