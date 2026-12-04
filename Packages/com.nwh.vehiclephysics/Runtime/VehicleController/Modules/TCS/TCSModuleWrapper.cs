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

namespace NWH.VehiclePhysics2.Modules.TCS
{
    /// <summary>
    /// MonoBehaviour wrapper that lets TCSModule be attached to a VehicleController GameObject.
    /// </summary>
    [Serializable]
    [DisallowMultipleComponent]
    public partial class TCSModuleWrapper : ModuleWrapper
    {
        /// <summary>
        /// The TCS module instance that handles traction control functionality.
        /// </summary>
        public TCSModule module = new();


        /// <summary>
        /// Gets the TCS module instance.
        /// </summary>
        /// <returns>The TCSModule instance as a VehicleComponent.</returns>
        public override VehicleComponent GetModule()
        {
            return module;
        }


        /// <summary>
        /// Sets the TCS module instance.
        /// </summary>
        /// <param name="module">The VehicleComponent to set as the TCS module.</param>
        public override void SetModule(VehicleComponent module)
        {
            this.module = module as TCSModule;
        }
    }
}