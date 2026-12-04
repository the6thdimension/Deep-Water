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
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules.SpeedLimiter
{
    /// <summary>
    /// Limits maximum vehicle speed by controlling engine power.
    /// </summary>
    /// <remarks>
    /// Registers a power modifier on the engine and rolls power off linearly over
    /// <see cref="rollOffBand"/> below the limit, reaching 0 at the limit. No brakes are applied, so
    /// the vehicle coasts down on drag and gravity can still push it past the limit downhill.
    /// Absolute speed, so it holds in reverse too, and it can be toggled at runtime.
    /// </remarks>
    /// <seealso cref="ModuleManager"/>
    /// <seealso cref="VehicleController"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.EngineComponent"/>
    [Serializable]
    public partial class SpeedLimiterModule : VehicleComponent
    {
        /// <summary>
        /// Speed unit options for the speed limiter configuration.
        /// </summary>
        public enum SpeedUnits
        {
            /// <summary>Meters per second (m/s) - Unity's native speed unit.</summary>
            ms,
            /// <summary>Kilometers per hour (km/h) - Common in most countries.</summary>
            kmh,
            /// <summary>Miles per hour (mph) - Common in US and UK.</summary>
            mph,
        }

        /// <summary>
        /// Indicates whether the speed limiter is currently limiting power.
        /// </summary>
        /// <remarks>
        /// <para>
        /// True whenever the power multiplier is below 1, i.e. anywhere inside <see cref="rollOffBand"/>
        /// below the limit, not only at or above it. Stays true for a decoupled ICE (neutral or open
        /// clutch), where the limiter reports active but returns full power so the idle governor is
        /// left alone. Only written from the engine power-modifier callback, so it holds its last
        /// value while the engine is not running.
        /// </para>
        /// </remarks>
        public bool active;

        /// <summary>
        /// Maximum allowed speed before the limiter cuts engine power.
        /// </summary>
        /// <remarks>
        /// Read in the unit named by <see cref="speedUnits"/>. 0 turns the limiter off entirely.
        /// Typical km/h figures: 90-110 delivery vans, 80-100 buses, 40-60 construction vehicles.
        /// </remarks>
        [Tooltip("Speed limit above which the throttle will be cut.")]
        public float speedLimit;

        /// <summary>
        /// Unit of measurement for the <see cref="speedLimit"/> value.
        /// </summary>
        [Tooltip("Units which will be used for speed limiter. Defaults to m/s.")]
        public SpeedUnits speedUnits;

        /// <summary>
        /// Width (m/s) of the band below the limit over which engine power is rolled off to zero.
        /// </summary>
        /// <remarks>
        /// A band gives the limiter a stable equilibrium. Cutting power outright at the limit makes
        /// it a relay: torque toggles on and off at the physics rate and the driveline rings.
        /// The vehicle settles slightly below the limit, where the remaining power matches drag.
        /// </remarks>
        [Tooltip("Speed band below the limit over which engine power is rolled off. Always in m/s.")]
        public float rollOffBand = 1f;


        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                vehicleController.powertrain.engine.powerModifiers.Add(SpeedPowerLimiter);
                return true;
            }

            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                active = false;
                vehicleController.powertrain.engine.powerModifiers.Remove(SpeedPowerLimiter);
                return true;
            }

            return false;
        }


        /// <summary>
        /// Power modifier callback that restricts engine power when speed limit is exceeded.
        /// </summary>
        /// <param name="DeltaTime">Time step for the current frame (unused in this modifier).</param>
        /// <returns>Power multiplier in [0, 1], rolling off linearly over <see cref="rollOffBand"/> below the limit.</returns>
        /// <remarks>
        /// Runs once per physics frame as an engine power modifier. The limit is converted to m/s on
        /// every call, so changing <see cref="speedLimit"/> or <see cref="speedUnits"/> at runtime
        /// takes effect immediately.
        /// </remarks>
        public float SpeedPowerLimiter(float DeltaTime)
        {
            if (!IsActive || speedLimit <= 0f)
            {
                active = false;
                return 1f;
            }

            float msSpeedLimit = 0;
            if (speedUnits == SpeedUnits.ms)
            {
                msSpeedLimit = speedLimit;
            }
            else if (speedUnits == SpeedUnits.kmh)
            {
                msSpeedLimit = UnitConverter.Speed_kmhToMs(speedLimit);
            }
            else if (speedUnits == SpeedUnits.mph)
            {
                msSpeedLimit = UnitConverter.Speed_mphToMs(speedLimit);
            }

            // Proportional roll-off rather than a hard cut: a relay with no band has no equilibrium
            // and toggles full engine torque at the physics rate while the vehicle sits at the limit.
            float band     = rollOffBand > Vehicle.SMALL_NUMBER ? rollOffBand : Vehicle.SMALL_NUMBER;
            float modifier = Mathf.Clamp01((msSpeedLimit - vehicleController.Speed) / band);

            active = modifier < 1f;

            // A limiter has nothing to restrain while an ICE is mechanically decoupled. Letting its
            // modifier reach zero in neutral or with an open clutch also suppresses the idle governor,
            // while friction losses remain and eventually stall the engine.
            var powertrain = vehicleController.powertrain;
            if (powertrain.engine.engineType == Powertrain.EngineComponent.EngineType.ICE
                && (powertrain.transmission.Gear == 0 || powertrain.clutch.Engagement <= 0.01f))
            {
                return 1f;
            }

            return modifier;
        }
    }
}

#if UNITY_EDITOR

namespace NWH.VehiclePhysics2.Modules.SpeedLimiter
{
    [CustomPropertyDrawer(typeof(SpeedLimiterModule))]
    public partial class SpeedLimiterModuleDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Field("speedLimit");
            drawer.Field("speedUnits");
            drawer.Field("rollOffBand", true, "m/s");
            drawer.Field("active", false);

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
