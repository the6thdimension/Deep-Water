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

namespace NWH.VehiclePhysics2.Modules.MotorcycleModule
{
    /// <summary>
    /// MonoBehaviour wrapper for the Motorcycle module.
    /// </summary>
    /// <remarks>
    /// Goes on a GameObject with a VehicleController. The powertrain must have exactly 2 wheels,
    /// front at index 0 and rear at index 1; the module asserts this on initialization.
    /// </remarks>
    [Serializable]
    [DisallowMultipleComponent]
    public partial class MotorcycleModuleWrapper : ModuleWrapper
    {
        /// <summary>
        /// The MotorcycleModule instance managed by this wrapper.
        /// </summary>
        public MotorcycleModule module = new();

        /// <summary>
        /// Returns the contained MotorcycleModule as a VehicleComponent.
        /// </summary>
        /// <returns>The MotorcycleModule instance cast to VehicleComponent.</returns>
        public override VehicleComponent GetModule()
        {
            return module;
        }

        /// <summary>
        /// Sets the contained module from a VehicleComponent reference.
        /// </summary>
        /// <param name="module">The VehicleComponent to set, must be a MotorcycleModule instance.</param>
        public override void SetModule(VehicleComponent module)
        {
            this.module = module as MotorcycleModule;
        }
    }
}