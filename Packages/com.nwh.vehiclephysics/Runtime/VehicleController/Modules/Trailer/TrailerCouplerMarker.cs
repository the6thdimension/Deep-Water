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
    /// Identifies the package-owned trailer coupler collider and its owning module wrapper.
    /// </summary>
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    public sealed class TrailerCouplerMarker : MonoBehaviour
    {
        [SerializeField]
        [HideInInspector]
        private TrailerModuleWrapper _owner;

        /// <summary>
        /// Wrapper whose attachment point this coupler represents.
        /// </summary>
        public TrailerModuleWrapper Owner => _owner;


        internal void Bind(TrailerModuleWrapper owner)
        {
            _owner = owner;
        }
    }
}
