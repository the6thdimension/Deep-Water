// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using UnityEngine;
using UnityEngine.Events;

#endregion

namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// VehicleController collision handling. Forwards Unity's OnCollisionEnter to a
    /// UnityEvent the damage system and any gameplay code can subscribe to.
    /// </summary>
    public partial class VehicleController
    {
        /// <summary>
        /// Fired when the vehicle collides with another object. Carries the Unity Collision,
        /// so contact points, relative velocity and the other collider are all available.
        /// </summary>
        [Tooltip("Called when a collision happens.")]
        public UnityEvent<Collision> onCollision = new();


        private void OnCollisionEnter(Collision other)
        {
            #if NVP2_DEBUG
            Debug.Log($"OnCollisionEnter called on {name}.");
            #endif

            onCollision.Invoke(other);
        }
    }
}