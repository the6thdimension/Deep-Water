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

namespace NWH.VehiclePhysics2.Modules.Aerodynamics
{
    /// <summary>
    /// MonoBehaviour wrapper for the Aerodynamics module.
    /// </summary>
    /// <remarks>
    /// The computed drag forces are inspector-only readouts in newtons and have no public accessor.
    /// </remarks>
    [Serializable]
    [DisallowMultipleComponent]
    public partial class AerodynamicsModuleWrapper : ModuleWrapper
    {
        /// <summary>
        /// The aerodynamics module instance that handles drag and downforce calculations.
        /// </summary>
        public AerodynamicsModule module = new();


        /// <summary>
        /// Gets the aerodynamics module instance.
        /// </summary>
        /// <returns>The AerodynamicsModule instance as a VehicleComponent.</returns>
        public override VehicleComponent GetModule()
        {
            return module;
        }


        /// <summary>
        /// Sets the aerodynamics module instance.
        /// </summary>
        /// <param name="module">The VehicleComponent to set as the aerodynamics module.</param>
        public override void SetModule(VehicleComponent module)
        {
            this.module = module as AerodynamicsModule;
        }
    }
}
