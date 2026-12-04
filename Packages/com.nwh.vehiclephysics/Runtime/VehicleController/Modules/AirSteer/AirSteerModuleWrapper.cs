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

namespace NWH.VehiclePhysics2.Modules.AirSteer
{
    /// <summary>
    /// MonoBehaviour wrapper for the AirSteer module. Goes on the GameObject that has the
    /// VehicleController; handles MonoBehaviour lifecycle and serialization while the
    /// contained module does the aerial control.
    /// </summary>
    [Serializable]
    [DisallowMultipleComponent]
    public partial class AirSteerModuleWrapper : ModuleWrapper
    {
        /// <summary>
        /// The air steer module instance that handles aerial vehicle control.
        /// </summary>
        public AirSteerModule module = new();


        /// <summary>
        /// Gets the air steer module instance.
        /// </summary>
        /// <returns>The AirSteerModule instance as a VehicleComponent.</returns>
        public override VehicleComponent GetModule()
        {
            return module;
        }


        /// <summary>
        /// Sets the air steer module instance.
        /// </summary>
        /// <param name="module">The VehicleComponent to set as the air steer module.</param>
        public override void SetModule(VehicleComponent module)
        {
            this.module = module as AirSteerModule;
        }
    }
}
