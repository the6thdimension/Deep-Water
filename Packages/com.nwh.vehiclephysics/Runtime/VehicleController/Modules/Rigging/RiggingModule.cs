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
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules.Rigging
{
    /// <summary>
    /// Animates rigged vehicle models by moving their bones procedurally.
    /// </summary>
    /// <remarks>
    /// Drives bone transforms from the physics state each frame: control arms, axles and driveshafts,
    /// tie rods, shock bodies. Each entry in <see cref="bones"/> is one animated element, with its own
    /// transform, target transform or pair of targets, and LookAt and stretch options.
    /// See https://nwhcoding.com/VehiclePhysics/manual/RiggingModule.html
    /// </remarks>
    /// <seealso cref="Bone"/>
    /// <seealso cref="ModuleManager"/>
    /// <seealso cref="VehicleController"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.WheelComponent"/>
    [Serializable]
    public partial class RiggingModule : VehicleComponent
    {
        /// <summary>
        /// List of bones to be animated by the rigging system.
        /// </summary>
        public List<Bone> bones = new();


        /// <summary>
        /// Initializes all bones in the rigging system.
        /// </summary>
        /// <remarks>
        /// Each bone caches its authored distance and scale here; stretching is measured against it.
        /// </remarks>
        protected override void VC_Initialize()
        {
            foreach (Bone bone in bones)
            {
                if (bone == null) continue;
                bone.Initialize();
            }

            base.VC_Initialize();
        }


        /// <summary>
        /// Updates all bone transforms based on their target positions.
        /// </summary>
        /// <param name="DeltaTime">Frame delta time in seconds.</param>
        /// <remarks>
        /// Per bone: move to the target position (or the midpoint of two, for a double-sided bone),
        /// apply the LookAt rotation if enabled, then stretch to the target distance. The vehicle up
        /// vector is passed in so the roll reference follows the body.
        /// </remarks>
        public override void VC_Update(float DeltaTime)
        {
            base.VC_Update(DeltaTime);
            Vector3 up = vehicleController.vehicleTransform.up;
            foreach (Bone bone in bones)
            {
                if (bone == null) continue;
                bone.Update(up);
            }
        }
    }
}

#if UNITY_EDITOR

namespace NWH.VehiclePhysics2.Modules.Rigging
{
    [CustomPropertyDrawer(typeof(RiggingModule))]
    public partial class RiggingModuleDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.ReorderableList("bones");

            drawer.EndProperty();
            return true;
        }
    }
}

#endif