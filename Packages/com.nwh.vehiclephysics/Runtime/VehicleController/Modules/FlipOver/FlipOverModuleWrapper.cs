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

namespace NWH.VehiclePhysics2.Modules.FlipOver
{
    /// <summary>
    /// MonoBehaviour wrapper for the FlipOver module.
    /// </summary>
    /// <remarks>
    /// Goes on a GameObject with a VehicleController. Holds the MonoBehaviour lifecycle and the
    /// serialized data; the flip-over logic itself lives in the module. Read
    /// <see cref="FlipOverModule.flippedOver"/> through <see cref="module"/> to drive a UI prompt.
    /// </remarks>
    [Serializable]
    [DisallowMultipleComponent]
    public partial class FlipOverModuleWrapper : ModuleWrapper
    {
        /// <summary>
        /// The FlipOverModule instance managed by this wrapper.
        /// </summary>
        public FlipOverModule module = new();

        /// <summary>
        /// Returns the contained FlipOverModule as a VehicleComponent.
        /// </summary>
        /// <returns>The FlipOverModule instance cast to VehicleComponent.</returns>
        public override VehicleComponent GetModule()
        {
            return module;
        }

        /// <summary>
        /// Sets the contained module from a VehicleComponent reference.
        /// </summary>
        /// <param name="module">The VehicleComponent to set, must be a FlipOverModule instance.</param>
        public override void SetModule(VehicleComponent module)
        {
            this.module = module as FlipOverModule;
        }
    }
}
