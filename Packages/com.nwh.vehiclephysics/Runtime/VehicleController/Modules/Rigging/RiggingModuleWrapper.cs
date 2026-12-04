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

namespace NWH.VehiclePhysics2.Modules.Rigging
{
    /// <summary>
    /// MonoBehaviour wrapper for the RiggingModule, procedural bone animation for suspension
    /// arms, axles and steering linkages. Goes on a GameObject that has a VehicleController.
    /// </summary>
    [Serializable]
    [DisallowMultipleComponent]
    public partial class RiggingModuleWrapper : ModuleWrapper
    {
        /// <summary>
        /// The wrapped RiggingModule instance. Holds the bone definitions and their
        /// animation settings.
        /// </summary>
        public RiggingModule module = new();


        /// <summary>
        /// Gets the wrapped module as a VehicleComponent.
        /// </summary>
        /// <returns>The RiggingModule instance cast to VehicleComponent</returns>
        public override VehicleComponent GetModule()
        {
            return module;
        }


        /// <summary>
        /// Sets the wrapped module from a VehicleComponent reference.
        /// </summary>
        /// <param name="module">The VehicleComponent to wrap, must be a RiggingModule instance</param>
        public override void SetModule(VehicleComponent module)
        {
            this.module = module as RiggingModule;
        }
    }
}