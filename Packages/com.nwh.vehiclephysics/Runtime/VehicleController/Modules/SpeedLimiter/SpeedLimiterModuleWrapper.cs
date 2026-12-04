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

namespace NWH.VehiclePhysics2.Modules.SpeedLimiter
{
    /// <summary>
    /// MonoBehaviour wrapper for the SpeedLimiter module.
    /// </summary>
    [Serializable]
    [DisallowMultipleComponent]
    public partial class SpeedLimiterModuleWrapper : ModuleWrapper
    {
        /// <summary>
        /// The SpeedLimiterModule instance managed by this wrapper.
        /// </summary>
        public SpeedLimiterModule module = new();


        /// <summary>
        /// Returns the contained SpeedLimiterModule as a VehicleComponent.
        /// </summary>
        /// <returns>The SpeedLimiterModule instance cast to VehicleComponent.</returns>
        public override VehicleComponent GetModule()
        {
            return module;
        }


        /// <summary>
        /// Sets the contained module from a VehicleComponent reference.
        /// </summary>
        /// <param name="module">The VehicleComponent to set, must be a SpeedLimiterModule instance.</param>
        public override void SetModule(VehicleComponent module)
        {
            this.module = module as SpeedLimiterModule;
        }
    }
}