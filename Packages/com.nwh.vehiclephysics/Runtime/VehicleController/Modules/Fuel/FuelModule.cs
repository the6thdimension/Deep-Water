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
using UnityEngine;
using UnityEngine.Events;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules.Fuel
{
    /// <summary>
    /// Fuel tank and consumption. Burn rate comes from generated engine power over efficiency,
    /// floored at the idle fraction, and stops the engine when the tank hits zero.
    /// </summary>
    /// <remarks>
    /// Energy content is fixed at 36 MJ/L (gasoline). Other fuels are covered by adjusting
    /// efficiency and consumptionMultiplier.
    /// </remarks>
    /// <seealso cref="ModuleManager"/>
    /// <seealso cref="VehicleController"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.EngineComponent"/>
    [Serializable]
    public partial class FuelModule : VehicleComponent
    {
        /// <summary>
        /// Fuel in the tank, in liters. Writable at runtime for refueling, clamped to 0..capacity.
        /// At 0 the engine stops and will not restart until fuel is added.
        /// </summary>
        [Tooltip("Current amount of fuel in liters.")]
        public float amount = 50f;

        /// <summary>
        /// Tank capacity in liters.
        /// </summary>
        [Tooltip("Fuel capacity in liters.")]
        public float capacity = 50f;

        /// <summary>
        /// Scales the computed burn rate. 1 is the physical model; below 1 stretches range,
        /// above 1 shortens it.
        /// </summary>
        [Tooltip(
            "In case you do not need physically accurate fuel consumption you can lower/rise the consumption in here.")]
        public float consumptionMultiplier = 1f;

        /// <summary>
        /// Fraction of fuel energy that becomes mechanical work, 0 to 1. Gasoline sits near
        /// 0.25-0.35, diesel near 0.35-0.45. Higher efficiency burns less for the same power.
        /// </summary>
        [Tooltip(
            "Engine efficiency as a 0 to 1 fraction. 1 would mean that all the energy contained in fuel would go into output power.")]
        public float efficiency = 0.3f;

        /// <summary>
        /// Floor on consumption while the engine runs unloaded, as a fraction of maxConsumptionPerHour.
        /// 0.05 is 5%.
        /// </summary>
        [Tooltip("Consumption when idling indicated in percentage of max consumption. 0.05f = 5% out of maximum.")]
        public float idleConsumption = 0.1f;

        /// <summary>
        /// Consumption in L/h at full engine power, derived from engine maxPower and efficiency.
        /// The idle floor is a fraction of this.
        /// </summary>
        [System.NonSerialized]
        public float maxConsumptionPerHour;

        /// <summary>
        /// Fired once on the transition from having fuel to empty. The engine is already stopped
        /// by then.
        /// </summary>
        [Tooltip("Called when vehicle runs out of fuel.")]
        public UnityEvent onOutOfFuel = new UnityEvent();

        private float _consumptionThisFrame;
        private float _distanceTraveled;
        private float _prevAmount;

        /// <summary>
        /// Consumption in L/100km, recomputed each physics frame from fuel used and distance covered.
        /// Serialized for the inspector readout.
        /// </summary>
        [SerializeField]
        private float consumptionLPer100km;

        /// <summary>
        /// Consumption in L/h from engine power, efficiency and consumptionMultiplier, floored at
        /// the idle rate.
        /// </summary>
        [SerializeField]
        private float consumptionPerHour;

        /// <summary>
        /// Consumption in km/L. 0 when stationary or with the engine off.
        /// </summary>
        public float ConsumptionKilometersPerLiter
        {
            get
            {
                return consumptionLPer100km > 0f
                           ? UnitConverter.L100kmToKml(consumptionLPer100km)
                           : 0f;
            }
        }

        /// <summary>
        /// Consumption in L/100km.
        /// </summary>
        public float ConsumptionLitersPer100Kilometers
        {
            get { return consumptionLPer100km; }
        }

        /// <summary>
        /// Instantaneous fuel flow in L/s.
        /// </summary>
        public float ConsumptionLitersPerSecond
        {
            get { return consumptionPerHour / 3600f; }
        }

        /// <summary>
        /// Consumption in miles per imperial gallon, matching UnitConverter.L100kmToMpg. Not US MPG.
        /// </summary>
        public float ConsumptionMPG
        {
            get
            {
                return consumptionLPer100km > 0f
                           ? UnitConverter.L100kmToMpg(consumptionLPer100km)
                           : 0f;
            }
        }

        /// <summary>
        /// Tank level as a 0 to 1 fraction of capacity.
        /// </summary>
        public float FuelPercentage
        {
            get { return capacity <= 0f ? 0f : Mathf.Clamp01(amount / capacity); }
        }

        /// <summary>
        /// True when the tank has fuel, or when the module is inactive. While false the engine
        /// cannot start and stops if running.
        /// </summary>
        public bool HasFuel
        {
            get
            {
                if (!IsActive)
                {
                    return true;
                }

                if (amount > 0)
                {
                    return true;
                }

                return false;
            }
        }


        /// <summary>
        /// Burns fuel for this step, refreshes the consumption readouts, and stops the engine and
        /// fires onOutOfFuel when the tank empties.
        /// </summary>
        /// <param name="DeltaTime">Time since last fixed update in seconds.</param>
        public override void VC_FixedUpdate(float DeltaTime)
        {
            base.VC_FixedUpdate(DeltaTime);

            if (vehicleController.powertrain.engine.isRunning)
            {
                // Assuming fuel has 36 MJ/L. 1KWh = 3.6MJ. 1L = 36MJ = 10kWH.
                maxConsumptionPerHour =
                    vehicleController.powertrain.engine.maxPower / (Mathf.Max(efficiency, 0.01f) * 10f);

                consumptionPerHour = vehicleController.powertrain.engine.maxPower <= 0f
                                         ? 0f
                                         : vehicleController.powertrain.engine.generatedPower /
                                           vehicleController.powertrain.engine.maxPower *
                                           maxConsumptionPerHour;
                consumptionPerHour =
                    Mathf.Clamp(consumptionPerHour, maxConsumptionPerHour * idleConsumption, Mathf.Infinity) *
                    consumptionMultiplier;
                // Negative multiplier or idle fraction would otherwise put fuel back into the tank.
                consumptionPerHour = Mathf.Max(consumptionPerHour, 0f);

                // Reduce fuel amount until empty.
                amount -= consumptionPerHour / 3600 * DeltaTime;
                amount =  Mathf.Clamp(amount, 0f, capacity);

                if (amount == 0)
                {
                    vehicleController.powertrain.engine.StopEngine();
                }

                // Calculate consumption per distance for mpg, km/l and l/100km values.
                _distanceTraveled     = vehicleController.Speed * DeltaTime;
                _consumptionThisFrame = consumptionPerHour / 3600f * Time.fixedDeltaTime;

                float framesPerHour       = 3600f / Time.fixedDeltaTime;
                float measuredConsPerHour = _consumptionThisFrame * framesPerHour;
                float measuredDistPerHour = _distanceTraveled * framesPerHour / 100000f;
                consumptionLPer100km = measuredDistPerHour == 0
                                           ? 0
                                           : Mathf.Clamp(measuredConsPerHour / measuredDistPerHour, 0f, 99.9f);
            }
            else
            {
                consumptionPerHour   = 0f;
                consumptionLPer100km = 0;
            }

            if (amount == 0 && _prevAmount > 0)
            {
                onOutOfFuel?.Invoke();
            }

            _prevAmount = amount;
        }


        /// <summary>
        /// Installs the FuelAvailable engine run modifier and seeds the empty-tank edge detector.
        /// </summary>
        /// <param name="calledByParent">True if called by parent component, false otherwise.</param>
        /// <returns>True if successfully enabled, false otherwise.</returns>
        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                // Remove first so an unusual repeated enable cannot install the same gate twice.
                vehicleController.powertrain.engine.runModifiers.Remove(FuelAvailable);
                vehicleController.powertrain.engine.runModifiers.Add(FuelAvailable);
                _prevAmount = amount;
                return true;
            }

            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                vehicleController.powertrain.engine.runModifiers.Remove(FuelAvailable);
                return true;
            }

            return false;
        }


        private bool FuelAvailable()
        {
            return HasFuel;
        }
    }
}

#if UNITY_EDITOR

namespace NWH.VehiclePhysics2.Modules.Fuel
{
    [CustomPropertyDrawer(typeof(FuelModule))]
    public partial class FuelModuleDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.BeginSubsection("Settings");
            drawer.Field("capacity", true, "L");
            drawer.Field("amount",   true, "L");
            drawer.Field("efficiency");
            drawer.Field("idleConsumption");
            drawer.Field("consumptionMultiplier");
            drawer.EndSubsection();

            drawer.BeginSubsection("Debug");
            drawer.Field("consumptionLPer100km", false);
            drawer.Field("consumptionPerHour",   false);
            drawer.EndSubsection();

            drawer.BeginSubsection("Events");
            drawer.Field("onOutOfFuel");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
