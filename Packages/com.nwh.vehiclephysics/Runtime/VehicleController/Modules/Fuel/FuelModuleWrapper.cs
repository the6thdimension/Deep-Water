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

namespace NWH.VehiclePhysics2.Modules.Fuel
{
    /// <summary>
    /// MonoBehaviour wrapper for the Fuel module.
    /// </summary>
    [Serializable]
    [DisallowMultipleComponent]
    public partial class FuelModuleWrapper : ModuleWrapper
    {
        /// <summary>
        /// The FuelModule instance managed by this wrapper.
        /// </summary>
        public FuelModule module = new();

        /// <summary>
        /// Returns the contained FuelModule as a VehicleComponent.
        /// </summary>
        /// <returns>The FuelModule instance cast to VehicleComponent.</returns>
        public override VehicleComponent GetModule()
        {
            return module;
        }

        /// <summary>
        /// Sets the contained module from a VehicleComponent reference.
        /// </summary>
        /// <param name="module">The VehicleComponent to set, must be a FuelModule instance.</param>
        public override void SetModule(VehicleComponent module)
        {
            this.module = module as FuelModule;
        }
    }
}