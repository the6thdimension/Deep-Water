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
#if UNITY_EDITOR
using NWH.NUI;
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// A single Level of Detail band. Distant vehicles run fewer active components and cheaper
    /// updates, so each LOD holds the distance at which the vehicle drops to that detail level.
    /// </summary>
    /// <remarks>
    /// Entries are ordered ascending by distance, highest detail first. For example LOD0 at
    /// 0-50m, LOD1 at 50-100m, LOD2 beyond 100m.
    /// </remarks>
    /// <seealso cref="StateSettings"/>
    /// <seealso cref="StateDefinition"/>
    /// <seealso cref="VehicleComponent"/>
    [Serializable]
    [CreateAssetMenu(fileName = "NWH Vehicle Physics 2", menuName = "NWH/Vehicle Physics 2/LOD",
                     order = 1)]
    public partial class LOD : ScriptableObject
    {
        /// <summary>
        /// Upper edge of this LOD's distance band, in meters. This LOD is used while the vehicle is
        /// closer to the camera than this distance and past the previous entry's distance.
        /// Entries are ordered ascending; the last assigned entry is used for everything beyond it.
        /// </summary>
        public float distance;
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// Editor for LOD.
    /// </summary>
    [CustomEditor(typeof(LOD))]
    [CanEditMultipleObjects]
    public partial class LODEditor : VehiclePhysicsNUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            drawer.BeginSubsection("Settings");
            drawer.Field("distance");
            drawer.EndSubsection();

            drawer.EndEditor(this);
            return true;
        }
    }
}
#endif