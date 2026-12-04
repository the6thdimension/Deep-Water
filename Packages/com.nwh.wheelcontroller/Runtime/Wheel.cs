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
using UnityEngine;

#endregion

namespace NWH.WheelController3D
{
    /// <summary>
    /// The wheel and tire assembly: geometry (radius, width, mass), the rotating and non-rotating
    /// visual containers, and runtime spin state. Inertia is INERTIA_COEFFICIENT * mass * radius².
    /// Call WheelController.Initialize() after changing any physical property.
    /// </summary>
    [Serializable]
    public class Wheel
    {
        /// <summary>
        /// Wheel angular velocity in rad/s, positive is forward. linear_speed = angularVelocity * radius.
        /// Driven by motor torque, brake torque and ground friction, damped by inertia.
        /// </summary>
        [NonSerialized]
        [Tooltip("Wheel rotation speed in rad/s. Positive = forward rotation.")]
        public float angularVelocity;

        /// <summary>
        /// Cumulative rotation around the axle in degrees, driving the visual mesh. Rotation axis is
        /// the wheel's local X. Wrapped back into 0-360 periodically so the float does not blow up.
        /// </summary>
        [NonSerialized]
        [Tooltip("Cumulative wheel rotation angle in degrees. Used for visual rotation.")]
        public float axleAngle;

        /// <summary>
        /// Rotational inertia in kg⋅m², from CalculateInertia(): INERTIA_COEFFICIENT * mass * radius².
        /// Higher inertia is slower to spin up or brake and holds momentum; lower feels more arcade.
        /// Do not write it directly, change mass/radius and call Initialize().
        /// </summary>
        [Tooltip("Wheel rotational inertia in kg⋅m². Higher = slower to change speed.")]
        [ShowInTelemetry]
        public float inertia;

        /// <summary>
        /// Rotation of the wheel including axle rotation, camber rotation, damage rotation, and any other rotation
        /// around the wheel axle. Does not include steer rotation.
        /// </summary>
        [NonSerialized]
        [Tooltip(
            "Rotation of the wheel including axle rotation, camber rotation, damage rotation, and any other rotation\r\naround the wheel axle. Does not include steer rotation.")]
        public Quaternion localAxleRotation;

        /// <summary>
        /// When true, mass is auto-calculated from radius and width.
        /// When false, mass is used as authored.
        /// </summary>
        /// <remarks>
        /// Defaults off. Pre-14.0 data has no key for this, so an on-by-default would recalculate
        /// over the authored mass on import.
        /// </remarks>
        [SerializeField]
        [Tooltip("Automatically calculate mass from wheel dimensions. Disable to set manually.")]
        public bool autoCalculateMass;

        /// <summary>
        /// Mass of the wheel assembly (rim + tire) in kilograms [kg].
        /// Auto-calculated from radius and width when autoCalculateMass is true.
        /// Used to calculate rotational inertia but does NOT affect vehicle weight.
        /// </summary>
        [SerializeField]
        [Tooltip("Wheel mass in kg. Auto-calculated or manually set.")]
        [ShowInTelemetry]
        public float mass = 30f;

        /// <summary>
        /// Density coefficient for wheel mass calculation.
        /// Empirically tuned so that a standard wheel (r=0.35m, w=0.25m) weighs ~30kg.
        /// </summary>
        public const float MASS_DENSITY_COEFFICIENT = 980f;

        /// <summary>
        /// Calculates expected wheel mass from radius and width.
        /// Formula: mass = MASS_DENSITY_COEFFICIENT * radius² * width
        /// </summary>
        public float CalculateMass()
        {
            return MASS_DENSITY_COEFFICIENT * radius * radius * width;
        }

        /// <summary>
        /// Radius-of-gyration coefficient for wheel inertia. Tire+rim mass sits between a solid
        /// disc (0.5) and a thin ring (1.0); 0.65 reflects mass biased toward the rim/tread.
        /// </summary>
        public const float INERTIA_COEFFICIENT = 0.65f;

        /// <summary>
        /// Calculates wheel rotational inertia from mass and radius.
        /// Formula: inertia = INERTIA_COEFFICIENT * mass * radius²
        /// </summary>
        public float CalculateInertia()
        {
            return INERTIA_COEFFICIENT * mass * radius * radius;
        }

        /// <summary>
        /// Auto-generated cylinder MeshCollider that catches collisions the suspension cannot hold:
        /// vehicle upside down or on its side, suspension bottomed out, or no suspension travel at
        /// all. Zero friction, so all friction stays in WheelController.
        /// Managed by WheelController, do not modify or remove it.
        /// </summary>
        [Tooltip("Auto-generated collider for edge cases. Do not modify manually.")]
        public MeshCollider meshCollider;

        /// <summary>
        /// Container for parts that follow suspension travel and steering but do not spin: brake
        /// calipers, suspension-mounted fenders, control arms, springs, wheel speed sensors.
        /// Created as a "NonRotating" child when left unassigned.
        /// </summary>
        [Tooltip("Container for non-rotating parts like brake calipers. Follows suspension but doesn't spin.")]
        public Transform nonRotatingContainer;

        /// <summary>
        /// !OBSOLETE! - Check the v11 to v12 upgrade notes! Parent the visual to the rotatingContainer instead.
        /// Object representing non-rotating part of the wheel. This could be things such as brake calipers, external fenders,
        /// etc.
        /// </summary>
        [Obsolete]
        [Tooltip(
            "!OBSOLETE! - Check the v11 to v12 upgrade notes! Parent the visual to the rotatingContainer instead." +
            "Object representing non-rotating part of the wheel. This could be things such as brake calipers, external fenders, etc.")]
        public GameObject nonRotatingVisual;

        /// <summary>
        /// Rim + tire radius in meters, axle center to tread surface. Larger means more speed at the
        /// same RPM, less torque at the ground, and more clearance.
        /// Motorcycles 0.25-0.35m, small cars 0.28-0.32m, standard cars 0.30-0.38m, SUVs and trucks
        /// 0.35-0.50m, monster trucks 0.60-1.00m.
        /// Call WheelController.Initialize() after changing.
        /// </summary>
        [Min(0.001f)]
        [ShowInTelemetry]
        [Tooltip("Wheel radius in meters. Affects speed, torque, and clearance. Call Initialize() after changing!")]
        public float radius = 0.35f;

        /// <summary>
        /// Lateral offset of the wheel centre from the WheelController transform in meters, positive
        /// outwards. Steering pivots at the transform, so this is also the scrub radius.
        /// Wheels on the vehicle centreline ignore it.
        /// </summary>
        [Tooltip("Wheel offset from the WheelController transform in meters, positive outwards. Also the scrub radius.")]
        public float rimOffset = 0.1f;

        /// <summary>
        /// Container for everything that spins with the wheel: wheel mesh, brake discs, bolts,
        /// hubcaps. Carries spin, suspension travel, steer angle and camber.
        /// Created as a "Rotating" child when left unassigned; put the main wheel mesh first so
        /// auto-sizing picks it up.
        /// </summary>
        [Tooltip("Container for rotating parts like wheel mesh and brake discs. Spins with wheel.")]
        public Transform rotatingContainer;

        /// <summary>
        /// Wheel speed in RPM, positive is forward: RPM = angularVelocity * 9.55.
        /// vehicle_speed ≈ (RPM / 60) * 2π * radius.
        /// </summary>
        [ShowInTelemetry(format: "0", unit: "RPM")]
        [Tooltip("Wheel rotation speed in RPM. Positive = forward.")]
        public float rpm;

        /// <summary>
        /// !OBSOLETE! - Check the v11 to v12 upgrade notes! Parent the visual(s) to the rotatingContainer instead.
        /// GameObject representing the visual aspect of the wheel / wheel mesh.
        /// Should not have any physics colliders attached to it.
        /// </summary>
        [Obsolete]
        [Tooltip(
            "!OBSOLETE! - Check the v11 to v12 upgrade notes! Parent the visual(s) to the rotatingContainer instead." +
            "GameObject representing the visual aspect of the wheel / wheel mesh.\r\nShould not have any physics colliders attached to it.")]
        public GameObject visual;

        /// <summary>
        /// Tire tread width in meters. Ground detection samples across the full width, so wider means
        /// a larger contact patch, more grip and stability, and more rolling resistance.
        /// Motorcycles 0.08-0.20m, small cars 0.155-0.195m (155-195mm tires), standard cars
        /// 0.195-0.255m, sports cars 0.225-0.335m, SUVs and trucks 0.235-0.355m.
        /// Call WheelController.Initialize() after changing.
        /// </summary>
        [Min(0.001f)]
        [Tooltip("Tire width in meters. Affects contact patch. Call Initialize() after changing!")]
        public float width = 0.25f;
    }
}
