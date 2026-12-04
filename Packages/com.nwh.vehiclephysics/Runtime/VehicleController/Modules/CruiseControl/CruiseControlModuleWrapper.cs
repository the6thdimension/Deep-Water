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

namespace NWH.VehiclePhysics2.Modules.CruiseControl
{
    /// <summary>
    /// MonoBehaviour wrapper that attaches CruiseControlModule to a VehicleController GameObject.
    /// The module uses a PID controller for automatic speed control.
    /// </summary>
    [Serializable]
    [DisallowMultipleComponent]
    public partial class CruiseControlModuleWrapper : ModuleWrapper
    {
        /// <summary>
        /// The cruise control module instance that handles automatic speed maintenance.
        /// </summary>
        public CruiseControlModule module = new();


        /// <summary>
        /// Gets the cruise control module instance.
        /// </summary>
        /// <returns>The CruiseControlModule instance as a VehicleComponent.</returns>
        public override VehicleComponent GetModule()
        {
            return module;
        }


        /// <summary>
        /// Sets the cruise control module instance.
        /// </summary>
        /// <param name="module">The VehicleComponent to set as the cruise control module.</param>
        public override void SetModule(VehicleComponent module)
        {
            this.module = module as CruiseControlModule;
        }
    }
}