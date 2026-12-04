// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using System.Collections.Generic;
using UnityEngine;

#endregion

namespace NWH.VehiclePhysics2.Modules.ModuleTemplate
{
    /// <summary>
    /// Template for a custom vehicle module. Copy it and fill in the lifecycle methods.
    /// </summary>
    /// <remarks>
    /// Call order: VC_Initialize() once at setup, VC_Enable() on enable, then VC_Update() per
    /// frame and VC_FixedUpdate() per physics step while active, VC_Disable() on disable.
    /// Vehicle data is reached through the inherited vehicleController reference.
    /// </remarks>
    [Serializable]
    public partial class ModuleTemplate : VehicleComponent
    {
        // EXAMPLE FIELDS

        /// <summary>
        /// Example serialized field. [Range] gives it a slider in the inspector.
        /// </summary>
        [Range(0, 1)]
        [Tooltip("Example float field.")]
        public float floatExample;

        /// <summary>
        /// Example list field. Initialized with new() so it is never null.
        /// </summary>
        [Tooltip("Example list field.")]
        public List<int> listExample = new();


        /// <summary>
        /// One-time setup: cache references, validate configuration. Call base.VC_Initialize()
        /// last, once the setup has succeeded.
        /// </summary>
        protected override void VC_Initialize()
        {
            // Run initialization code here and return before the base call
            // if initialization failed.

            base.VC_Initialize();
        }


        /// <summary>
        /// Fixed physics step while the module is active. Forces, torques and wheel changes
        /// belong here.
        /// </summary>
        /// <param name="DeltaTime">Time elapsed since the last fixed update.</param>
        public override void VC_FixedUpdate(float DeltaTime)
        {
            base.VC_FixedUpdate(DeltaTime);
        }


        /// <summary>
        /// Per-frame update while the module is active. Input, visuals and animation belong here.
        /// </summary>
        /// <param name="DeltaTime">Time elapsed since the last frame.</param>
        public override void VC_Update(float DeltaTime)
        {
            base.VC_Update(DeltaTime);
        }
    }
}