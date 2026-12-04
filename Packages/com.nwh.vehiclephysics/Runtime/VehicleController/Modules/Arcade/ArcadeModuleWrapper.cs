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

namespace NWH.VehiclePhysics2.Modules.ArcadeModule
{
    /// <summary>
    /// MonoBehaviour wrapper for the Arcade module.
    /// </summary>
    /// <remarks>
    /// Carries the MonoBehaviour lifecycle and serialization; the assist logic lives in
    /// <see cref="module"/>, which is also where runtime tuning and the drift angle read go.
    /// Add via Add Component > NWH > Vehicle Physics 2 > Modules > Arcade Module.
    /// </remarks>
    [Serializable]
    [DisallowMultipleComponent]
    public partial class ArcadeModuleWrapper : ModuleWrapper
    {
        /// <summary>
        /// The ArcadeModule instance managed by this wrapper.
        /// </summary>
        public ArcadeModule module = new();


        /// <summary>
        /// Returns the contained ArcadeModule as a VehicleComponent.
        /// </summary>
        /// <returns>The ArcadeModule instance cast to VehicleComponent.</returns>
        public override VehicleComponent GetModule()
        {
            return module;
        }


        /// <summary>
        /// Sets the contained module from a VehicleComponent reference.
        /// </summary>
        /// <param name="module">The VehicleComponent to set, must be an ArcadeModule instance.</param>
        public override void SetModule(VehicleComponent module)
        {
            this.module = module as ArcadeModule;
        }
    }
}