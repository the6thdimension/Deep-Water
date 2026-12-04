// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using UnityEngine;

#endregion

namespace NWH.WheelController3D
{
    /// <summary>
    /// Utility methods for WheelController3D: procedural wheel mesh generation.
    /// </summary>
    public static class WheelControllerUtility
    {
        /// <summary>
        /// Creates a procedural cylinder mesh for wheel visualization.
        /// Generates vertices and triangles for a cylinder oriented along the X-axis.
        /// </summary>
        /// <param name="subdivisions">Number of radial segments for the cylinder (higher = smoother)</param>
        /// <param name="height">Length of the cylinder along X-axis (wheel width)</param>
        /// <param name="radius">Radius of the cylinder (wheel radius)</param>
        /// <returns>Generated Unity Mesh with cylinder geometry</returns>
        public static Mesh CreateCylinderMesh(int subdivisions, float height, float radius)
        {
            // fewer than 3 segments divides by zero in angleStep and gives degenerate geometry
            if (subdivisions < 3)
            {
                subdivisions = 3;
            }

            Mesh mesh = new();

            int leftCentre  = subdivisions * 2;
            int rightCentre = subdivisions * 2 + 1;

            Vector3[] vertices  = new Vector3[subdivisions * 2 + 2];
            int[]     triangles = new int[subdivisions * 12];

            // Create vertices - one rim per cap plus a centre each
            float angleStep = 2 * Mathf.PI / subdivisions;
            for (int i = 0; i < subdivisions; i++)
            {
                float angle = i * angleStep;
                float y     = Mathf.Cos(angle) * radius;
                float z     = Mathf.Sin(angle) * radius;
                vertices[i]                = new Vector3(-height / 2, y, z);
                vertices[i + subdivisions] = new Vector3(height / 2,  y, z);
            }

            vertices[leftCentre]  = new Vector3(-height / 2, 0f, 0f);
            vertices[rightCentre] = new Vector3(height / 2,  0f, 0f);

            // Create triangles - two per side quad, one per cap segment, caps wound outward
            for (int i = 0; i < subdivisions; i++)
            {
                int next = (i + 1) % subdivisions;
                int t    = i * 12;

                triangles[t + 0] = i;
                triangles[t + 1] = next;
                triangles[t + 2] = i + subdivisions;
                triangles[t + 3] = next;
                triangles[t + 4] = next + subdivisions;
                triangles[t + 5] = i + subdivisions;

                triangles[t + 6] = leftCentre;
                triangles[t + 7] = next;
                triangles[t + 8] = i;

                triangles[t + 9]  = rightCentre;
                triangles[t + 10] = i + subdivisions;
                triangles[t + 11] = next + subdivisions;
            }

            mesh.vertices  = vertices;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();

            return mesh;
        }
    }
}