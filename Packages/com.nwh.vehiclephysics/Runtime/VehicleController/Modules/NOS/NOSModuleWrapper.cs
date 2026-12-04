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

namespace NWH.VehiclePhysics2.Modules.NOS
{
    /// <summary>
    /// MonoBehaviour wrapper for the NOS module. Goes on a GameObject that already has a
    /// VehicleController; registration and lifecycle are handled by ModuleWrapper.
    /// </summary>
    [Serializable]
    [DisallowMultipleComponent]
    public partial class NOSModuleWrapper : ModuleWrapper
    {
        /// <summary>
        /// The wrapped NOS module instance. Holds all NOS config and runtime state.
        /// </summary>
        public NOSModule module = new();


        /// <summary>
        /// Gets the wrapped module as a VehicleComponent.
        /// </summary>
        /// <returns>The NOSModule instance cast to VehicleComponent</returns>
        public override VehicleComponent GetModule()
        {
            return module;
        }


        /// <summary>
        /// Sets the wrapped module from a VehicleComponent reference.
        /// </summary>
        /// <param name="module">The VehicleComponent to wrap, must be a NOSModule instance</param>
        public override void SetModule(VehicleComponent module)
        {
            this.module = module as NOSModule;
        }
    }
}