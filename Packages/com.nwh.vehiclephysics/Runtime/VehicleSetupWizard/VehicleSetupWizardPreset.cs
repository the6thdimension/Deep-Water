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
using UnityEngine.Serialization;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.SetupWizard
{
    /// <summary>
    /// Configuration preset for VehicleSetupWizard that defines vehicle-type-specific settings.
    /// Contains parameters for physical properties, powertrain, suspension, and dimensions.
    /// Create via Assets > Create > NWH > Vehicle Physics 2 > Vehicle Setup Wizard Preset.
    /// </summary>
    [Serializable]
    [CreateAssetMenu(fileName = "NWH Vehicle Physics 2", menuName = "NWH/Vehicle Physics 2/Vehicle Setup Wizard Preset",
                     order = 1)]
    public partial class VehicleSetupWizardPreset : ScriptableObject
    {
        /// <summary>
        /// Defines which wheels receive power from the engine.
        /// </summary>
        public enum DrivetrainConfiguration
        {
            /// <summary>Front-wheel drive - power sent to front wheels only.</summary>
            FWD,
            /// <summary>All-wheel drive - power distributed to all wheels.</summary>
            AWD,
            /// <summary>Rear-wheel drive - power sent to rear wheels only.</summary>
            RWD,
        }

        /// <summary>
        /// Predefined vehicle types that determine default behavior and characteristics.
        /// </summary>
        public enum VehicleType
        {
            /// <summary>Standard passenger car with balanced handling.</summary>
            Car,
            /// <summary>High-performance car with increased power and responsive handling.</summary>
            SportsCar,
            /// <summary>Off-road capable vehicle with longer suspension travel.</summary>
            OffRoad,
            /// <summary>Large vehicle with extreme suspension travel and ground clearance.</summary>
            MonsterTruck,
            /// <summary>Heavy truck with powerful engine and multiple gears.</summary>
            SemiTruck,
            /// <summary>Unpowered trailer meant to be towed by another vehicle.</summary>
            Trailer,
            /// <summary>Two-wheeled vehicle with specialized physics and narrow tires.</summary>
            Motorcycle,
        }

        /// <summary>
        /// Determines which wheels receive power from the engine.
        /// </summary>
        [Tooltip("Drivetrain")]
        public DrivetrainConfiguration drivetrainConfiguration = DrivetrainConfiguration.RWD;

        /// <summary>
        /// Maximum engine RPM before the rev limiter activates.
        /// </summary>
        public float engineMaxRPM = 6000f;

        /// <summary>
        /// Maximum engine power output in kilowatts (kW).
        /// </summary>
        [Range(10, 600)]
        [Tooltip("Engine")]
        public float enginePower = 110f;

        /// <summary>
        /// Vehicle height in meters.
        /// </summary>
        public float height = 1.4f;

        /// <summary>
        /// Vehicle length in meters.
        /// </summary>
        public float length = 4.5f;

        /// <summary>
        /// Total mass of the vehicle in kilograms (kg).
        /// </summary>
        [Tooltip("Physical properties")]
        public float mass = 1500f;

        /// <summary>
        /// Multiplier for suspension stiffness. Values above 1 make suspension stiffer, below 1 make it softer.
        /// </summary>
        [FormerlySerializedAs("suspensionStiffness")]
        public float suspensionStiffnessCoeff = 1f;

        /// <summary>
        /// Multiplier for suspension travel distance. Values above 1 increase travel, below 1 decrease it.
        /// Longer travel is better for off-road, shorter for racing.
        /// </summary>
        [FormerlySerializedAs("suspensionTravel")]
        public float suspensionTravelCoeff = 1f;

        /// <summary>
        /// Final gear ratio multiplier. Values above 1 result in shorter gearing (better acceleration, lower top speed),
        /// below 1 result in longer gearing (lower acceleration, higher top speed).
        /// </summary>
        [Tooltip("Transmission")]
        public float transmissionGearing = 1f;

        /// <summary>
        /// Type of vehicle, which determines default configuration for powertrain, suspension, and other characteristics.
        /// </summary>
        [Tooltip("General")]
        public VehicleType vehicleType = VehicleType.Car;

        /// <summary>
        /// Vehicle width in meters.
        /// </summary>
        public float width = 1.8f;
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.SetupWizard
{
    [CustomEditor(typeof(VehicleSetupWizardPreset))]
    [CanEditMultipleObjects]
    public partial class VehicleSetupWizardPresetEditor : VehiclePhysicsNUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            drawer.BeginSubsection("General");
            drawer.Field("vehicleType");
            drawer.EndSubsection();

            drawer.BeginSubsection("Physical Properties");
            drawer.Field("mass",   true, "kg");
            drawer.Field("width",  true, "m");
            drawer.Field("length", true, "m");
            drawer.Field("height", true, "m");
            drawer.EndSubsection();

            drawer.BeginSubsection("Powertrain");
            drawer.Field("enginePower", true, "kW");
            drawer.Field("engineMaxRPM");
            drawer.FloatSlider("transmissionGearing", 0.5f, 1.5f, "Long", "Short");
            drawer.Field("drivetrainConfiguration");
            drawer.EndSubsection();

            drawer.BeginSubsection("Suspension");
            drawer.FloatSlider("suspensionTravelCoeff",    0.5f, 2f,   "Short", "Long");
            drawer.FloatSlider("suspensionStiffnessCoeff", 0.6f, 1.4f, "Soft",  "Stiff");
            drawer.EndSubsection();

            drawer.EndEditor(this);
            return true;
        }


        public override bool UseDefaultMargins()
        {
            return false;
        }
    }
}

#endif