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

namespace NWH.VehiclePhysics2.Modules.ESC
{
    /// <summary>
    /// MonoBehaviour wrapper for Electronic Stability Control (ESC).
    /// Lets ESCModule be attached to a VehicleController GameObject.
    /// </summary>
    [Serializable]
    [DisallowMultipleComponent]
    public partial class ESCModuleWrapper : ModuleWrapper
    {
        /// <summary>
        /// The ESC module instance that handles electronic stability control functionality.
        /// </summary>
        public ESCModule module = new();


        /// <summary>
        /// Gets the ESC module instance.
        /// </summary>
        /// <returns>The ESCModule instance as a VehicleComponent.</returns>
        public override VehicleComponent GetModule()
        {
            return module;
        }


        /// <summary>
        /// Sets the ESC module instance.
        /// </summary>
        /// <param name="module">The VehicleComponent to set as the ESC module.</param>
        public override void SetModule(VehicleComponent module)
        {
            this.module = module as ESCModule;
        }
    }
}