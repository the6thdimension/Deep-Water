// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using NWH.VehiclePhysics2.Modules.NOS;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules
{
    /// <summary>
    /// Nitrous Oxide System (NOS) module for NWH Vehicle Physics 2.
    /// </summary>
    /// <remarks>
    /// Registers a power modifier on the engine that multiplies output while boost input is held,
    /// draining a finite bottle at the configured flow rate. Optional lockouts cover reverse and
    /// off-throttle use. Drives the exhaust flash effect while active.
    /// </remarks>
    /// <seealso cref="ModuleManager"/>
    /// <seealso cref="VehicleController"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.EngineComponent"/>
    /// <seealso cref="NOS.NOSSoundComponent"/>
    /// <seealso cref="NWH.VehiclePhysics2.Effects.ExhaustFlash"/>
    [Serializable]
    public partial class NOSModule : VehicleComponent
    {
        /// <summary>
        /// Maximum capacity of the NOS bottle in kilograms.
        /// </summary>
        /// <remarks>
        /// Refill by setting charge back to capacity. At the default 0.1 kg/s flow: 0.5-1.0 kg is a
        /// small bottle (5-10 s), 2.0-3.0 kg standard (20-30 s), 5.0-10.0 kg large (50-100 s).
        /// </remarks>
        [Tooltip("Maximum capacity of the NOS bottle in kilograms.")]
        public float capacity = 2f;

        /// <summary>
        /// Current amount of NOS remaining in the bottle in kilograms.
        /// </summary>
        /// <remarks>
        /// Drains at the flow rate while active and blocks boost once it hits zero. Writable at
        /// runtime for refills and partial bottles.
        /// </remarks>
        [Tooltip("Current amount of NOS remaining in the bottle in kilograms.")]
        public float charge = 2f;

        /// <summary>
        /// Prevents NOS activation when the vehicle is in reverse gear.
        /// </summary>
        [Tooltip("Prevents NOS activation when the vehicle is in reverse gear.")]
        public bool disableInReverse = true;

        /// <summary>
        /// Prevents NOS activation when throttle input is below 50%.
        /// </summary>
        /// <remarks>
        /// Stands in for the engine load a real system needs before injection is safe. Requires
        /// throttle above 0.5.
        /// </remarks>
        [Tooltip("Prevents NOS activation when throttle input is below 50%.")]
        public bool disableOffThrottle = true;

        /// <summary>
        /// Unused multiplier for engine sound volume during NOS activation.
        /// </summary>
        /// <remarks>
        /// Retained for serialization compatibility. Not read by any runtime component.
        /// </remarks>
        [Range(1, 3)]
        [Tooltip("Serialized for compatibility. Not read at runtime.")]
        public float engineVolumeCoefficient = 1.5f;

        /// <summary>
        /// Unused multiplier for exhaust smoke particle emission during NOS activation.
        /// </summary>
        /// <remarks>
        /// Retained for serialization compatibility. Not read by any runtime component.
        /// </remarks>
        [Range(1, 3)]
        [Tooltip("Serialized for compatibility. Not read at runtime.")]
        public float exhaustEmissionCoefficient = 2f;

        /// <summary>
        /// Rate of NOS consumption in kilograms per second.
        /// </summary>
        /// <remarks>
        /// Duration is capacity / flow, so 2 kg at 0.1 kg/s gives 20 s of boost. 0.05 kg/s is a long
        /// economy run, 0.1 kg/s standard, 0.2-0.3 kg/s a short high-flow burst.
        /// </remarks>
        [Tooltip("Rate of NOS consumption in kilograms per second.")]
        public float flow = 0.1f;

        /// <summary>
        /// Sound component for NOS-specific audio effects.
        /// </summary>
        /// <remarks>
        /// Registered with the vehicle's SoundManager by VC_Initialize.
        /// </remarks>
        [SerializeField]
        public NOSSoundComponent nosSoundComponent = new();

        /// <summary>
        /// Engine power multiplier applied when NOS is active.
        /// </summary>
        /// <remarks>
        /// 1.5 is a mild system (+50%), 2.0 standard (+100%), 3.0-5.0 competition (+200 to +400%).
        /// </remarks>
        [Range(1, 5)]
        [Tooltip(
            "Engine power multiplier applied when NOS is active. 2.0 = double power, 3.0 = triple power, etc.")]
        public float powerCoefficient = 2f;

        /// <summary>
        /// Indicates whether NOS is currently being used.
        /// </summary>
        /// <remarks>
        /// True only when the module is enabled, boost is held, charge remains, the engine is
        /// running, and the reverse and off-throttle lockouts allow it.
        /// </remarks>
        public bool IsUsingNOS
        {
            get
            {
                return state.isEnabled
                       && vehicleController.input.Boost
                       && charge > 0
                       && vehicleController.powertrain.engine.isRunning
                       && !(vehicleController.powertrain.transmission.Gear < 0 && disableInReverse)
                       && !(vehicleController.input.InputSwappedThrottle < 0.5f && disableOffThrottle);
            }
        }


        /// <summary>
        /// Initializes the NOS module and registers the sound component.
        /// </summary>
        protected override void VC_Initialize()
        {
            nosSoundComponent.nosModule = this;
            vehicleController.soundManager.AddAndOnboardNewComponent(nosSoundComponent);

            base.VC_Initialize();
        }


        /// <summary>
        /// Sets default values for the NOS module and its sound component.
        /// </summary>
        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            nosSoundComponent.VC_SetDefaults();
        }


        /// <summary>
        /// Enables the NOS module and registers the power modifier with the engine.
        /// </summary>
        /// <param name="calledByParent">True if called by parent component, false otherwise.</param>
        /// <returns>True if successfully enabled, false otherwise.</returns>
        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                vehicleController.powertrain.engine.powerModifiers.Add(NOSPowerModifier);
                return true;
            }

            return false;
        }


        /// <summary>
        /// Disables the NOS module and unregisters the power modifier from the engine.
        /// </summary>
        /// <param name="calledByParent">True if called by parent component, false otherwise.</param>
        /// <returns>True if successfully disabled, false otherwise.</returns>
        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                vehicleController.powertrain.engine.powerModifiers.Remove(NOSPowerModifier);
                return true;
            }

            return false;
        }


        /// <summary>
        /// Calculates the engine power modifier based on NOS activation state.
        /// </summary>
        /// <param name="DeltaTime">Physics time step in seconds</param>
        /// <returns>
        /// Power multiplier to be applied to engine output. powerCoefficient while NOS is active, scaled
        /// down on the final step when the remaining charge covers only part of it, 1.0 otherwise.
        /// </returns>
        /// <remarks>
        /// Registered on the engine's power modifiers list. Also drains charge and triggers the
        /// exhaust flash.
        /// </remarks>
        public float NOSPowerModifier(float DeltaTime)
        {
            if (!IsUsingNOS)
            {
                return 1f;
            }

            float demand   = flow * DeltaTime;
            float consumed = demand > charge ? charge : demand;
            charge -= consumed;
            charge =  charge < 0 ? 0 : charge > capacity ? capacity : charge;

            if (vehicleController.effectsManager.exhaustFlash.IsActive)
            {
                vehicleController.effectsManager.exhaustFlash.Flash(false);
            }

            // The final step gets the share of the boost the remaining charge pays for
            float fraction = demand > 0f ? consumed / demand : 1f;
            return 1f + (powerCoefficient - 1f) * fraction;
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Modules.NOS
{
    [CustomPropertyDrawer(typeof(NOSModule))]
    public partial class NOSModuleDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Field("capacity");
            drawer.Field("charge");
            drawer.Field("flow");
            drawer.Field("powerCoefficient");
            drawer.Field("disableOffThrottle");
            drawer.Field("disableInReverse");
            drawer.Property("nosSoundComponent");

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
