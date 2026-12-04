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

namespace NWH.VehiclePhysics2.Effects
{
    /// <summary>
    /// One cross-section of a skidmark mesh: position, orientation and appearance at a sample point.
    /// </summary>
    /// <remarks>
    /// Two consecutive rects are connected into a quad (2 triangles); the generator interpolates between them.
    /// </remarks>
    [Serializable]
    public struct SkidmarkRect
    {
        /// <summary>Surface normal at this sample point, used for mesh normals.</summary>
        public Vector3 normal;

        /// <summary>World space position at the center of the tire contact patch.</summary>
        public Vector3 position;

        /// <summary>Forward direction of tire motion at this sample point.</summary>
        public Vector3 forwardDirection;

        /// <summary>
        /// Cross(forwardDirection, normal), so it points toward the wheel's left in world space.
        /// Only its axis and half-wheel-width length are used, to offset the two edge vertices.
        /// </summary>
        public Vector3 rightDirection;

        /// <summary>Mark intensity (0-1) based on slip magnitude, used for vertex alpha.</summary>
        public float   intensity;

        /// <summary>Vertex color for the mark. The generator writes white with alpha from intensity; per-surface look comes from the preset's skidmarkMaterial.</summary>
        public Color   color;

        /// <summary>Surface map index to detect surface type changes.</summary>
        public int     surfaceMapIndex;
    }
}