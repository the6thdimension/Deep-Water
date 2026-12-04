// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using UnityEngine;

#endregion

namespace NWH.VehiclePhysics2.Modules.Trailer
{
    /// <summary>
    /// Routes trigger messages from the hitch detector itself to its owning wrapper.
    /// </summary>
    /// <remarks>
    /// Lives on the detector child, not on the vehicle Rigidbody GameObject. Unity sends trigger
    /// messages to the Rigidbody for every collider in a compound body, so these methods on the
    /// root wrapper would feed unrelated vehicle contacts into the trailer-hitch path.
    /// </remarks>
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    public sealed class TrailerHitchTriggerRelay : MonoBehaviour
    {
        [SerializeField]
        [HideInInspector]
        private TrailerHitchModuleWrapper _owner;

        /// <summary>
        /// Wrapper that owns this runtime-created detector.
        /// </summary>
        public TrailerHitchModuleWrapper Owner => _owner;


        internal void Bind(TrailerHitchModuleWrapper owner)
        {
            _owner = owner;
        }


        private void OnTriggerEnter(Collider other)
        {
            TrailerHitchModuleWrapper owner = _owner;
            if (owner != null)
            {
                owner.HandleTriggerEnter(other);
            }
        }


        private void OnTriggerExit(Collider other)
        {
            TrailerHitchModuleWrapper owner = _owner;
            if (owner != null)
            {
                owner.HandleTriggerExit(other);
            }
        }
    }
}
