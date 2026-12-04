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

#endregion

namespace NWH.WheelController3D
{
    /// <summary>
    /// Contact information for a grounded wheel - updated every physics frame.
    /// Used for friction, suspension, surface detection, and effects.
    /// Only valid when WheelController.isGrounded is true. Vectors are world space unless noted as "local".
    /// </summary>
    [Serializable]
    public struct WheelHit
    {
        /// <summary>
        /// Collider the wheel is touching. Can be TerrainCollider, MeshCollider, etc.
        /// Retains the last contacted collider once the wheel leaves the ground, so read it together with
        /// WheelController.isGrounded. Used for surface type detection, terrain texture sampling, and effects.
        /// </summary>
        [Tooltip("Ground collider the wheel is touching. Keeps the last contact while airborne - check isGrounded.")]
        [NonSerialized]
        public Collider collider;

        /// <summary>
        /// Surface normal in world space (normalized). Points away from ground - (0,1,0) on flat surfaces.
        /// Used for suspension force direction, slope detection, and friction calculations.
        /// </summary>
        [NonSerialized]
        [Tooltip("Surface normal in world space. Points away from ground.")]
        public Vector3 normal;

        /// <summary>
        /// Surface normal in wheel local space. (0,1,0) when upright on flat ground.
        /// Changes with steering and lean angle.
        /// </summary>
        [NonSerialized]
        [Tooltip("Surface normal in wheel local space. Relative to wheel orientation.")]
        public Vector3 localNormal;

        /// <summary>
        /// Contact point in world space. With 3D detection this is the nearest of the arc casts, not an average.
        /// Used for force application, particle spawning, and sound positioning.
        /// </summary>
        [NonSerialized]
        [Tooltip("Contact point in world space. Where wheel touches ground.")]
        public Vector3 point;

        /// <summary>
        /// Contact point in wheel local space. Y = vertical position, Z = forward/backward on tire.
        /// Used internally for suspension compression calculations.
        /// </summary>
        [NonSerialized]
        [Tooltip("Contact point in wheel local space. Used for suspension calculations.")]
        public Vector3 localPoint;

        /// <summary>
        /// Velocity of the wheel's contact point on the vehicle body, relative to the contacted surface (m/s).
        /// Wheel rotation is not included, so a fully gripping wheel still reports its road speed forward.
        /// For the slip quantity see WheelController.frictionSlip. Adjusted for moving platforms automatically.
        /// </summary>
        [NonSerialized]
        [Tooltip("Body velocity at the contact point relative to the surface. Wheel spin not included.")]
        public Vector3 contactVelocity;

        /// <summary>
        /// Velocity of contacted Rigidbody at hit point (m/s). Zero for static objects.
        /// Used for moving platform support. Subtracted from wheel velocity for slip calculation.
        /// </summary>
        [NonSerialized]
        [Tooltip("Velocity of hit object at contact point. Zero for static objects.")]
        public Vector3 hitRigidbodyVelocity;

        /// <summary>
        /// Rigidbody of contacted object, or null for static geometry.
        /// Forces applied to it if otherBodyForceScale > 0. Enables moving platform support.
        /// </summary>
        [NonSerialized]
        [Tooltip("Rigidbody of hit object. Null for static geometry.")]
        public Rigidbody hitRigidbody;
    }
}