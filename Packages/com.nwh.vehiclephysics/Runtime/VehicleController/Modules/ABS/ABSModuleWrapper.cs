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

namespace NWH.VehiclePhysics2.Modules.ABS
{
    /// <summary>
    /// MonoBehaviour wrapper that attaches ABSModule to a VehicleController GameObject.
    /// </summary>
    [Serializable]
    [DisallowMultipleComponent]
    public partial class ABSModuleWrapper : ModuleWrapper
    {
        /// <summary>
        /// The ABS module instance that handles anti-lock braking functionality.
        /// </summary>
        public ABSModule module = new();


        /// <summary>
        /// Gets the ABS module instance.
        /// </summary>
        /// <returns>The ABSModule instance as a VehicleComponent.</returns>
        public override VehicleComponent GetModule()
        {
            return module;
        }


        /// <summary>
        /// Sets the ABS module instance.
        /// </summary>
        /// <param name="inModule">The VehicleComponent to set as the ABS module.</param>
        public override void SetModule(VehicleComponent inModule)
        {
            module = inModule as ABSModule;
        }
    }
}