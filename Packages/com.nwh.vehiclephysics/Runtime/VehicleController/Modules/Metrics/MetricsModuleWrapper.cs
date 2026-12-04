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

namespace NWH.VehiclePhysics2.Modules.Metrics
{
    /// <summary>
    /// MonoBehaviour wrapper for the Metrics module. Goes on the GameObject that has the
    /// VehicleController; handles MonoBehaviour lifecycle and serialization while the
    /// contained module does the tracking.
    /// </summary>
    [Serializable]
    [DisallowMultipleComponent]
    public partial class MetricsModuleWrapper : ModuleWrapper
    {
        /// <summary>
        /// The MetricsModule instance managed by this wrapper. Tracked values live on its
        /// public Metric fields.
        /// </summary>
        public MetricsModule module = new();

        /// <summary>
        /// Returns the contained MetricsModule as a VehicleComponent.
        /// </summary>
        /// <returns>The MetricsModule instance cast to VehicleComponent.</returns>
        public override VehicleComponent GetModule()
        {
            return module;
        }

        /// <summary>
        /// Sets the contained module from a VehicleComponent reference.
        /// </summary>
        /// <param name="module">The VehicleComponent to set, must be a MetricsModule instance.</param>
        public override void SetModule(VehicleComponent module)
        {
            this.module = module as MetricsModule;
        }
    }
}