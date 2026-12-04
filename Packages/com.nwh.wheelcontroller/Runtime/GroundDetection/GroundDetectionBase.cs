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
    /// Base for wheel ground detection implementations in WheelController3D.
    /// </summary>
    /// <remarks>
    /// StandardGroundDetection is the default: sphere or ray casts across the wheel's width and
    /// circumference, so curbs, rocks and terrain irregularities are picked up where single-point
    /// detection misses them. Subclass for voxel or heightmap ground, custom surface queries, or a
    /// cheaper cast pattern.
    /// An implementation has to account for wheel radius and width, return the nearest hit within
    /// the cast distance, filter out the vehicle's own colliders, and populate the contact geometry
    /// documented on <see cref="WheelCast"/>.
    /// </remarks>
    [RequireComponent(typeof(WheelController))]
    public abstract class GroundDetectionBase : MonoBehaviour
    {
        /// <summary>
        /// Performs a collision cast to detect ground contact beneath the wheel.
        /// Called once per wheel simulation substep.
        /// </summary>
        /// <param name="origin">Cast starting point in world space (typically wheel suspension origin)</param>
        /// <param name="direction">Cast direction in world space (typically vehicle's down vector)</param>
        /// <param name="distance">Sweep distance in meters measured from <paramref name="origin"/>. The wheel radius is
        /// excluded; implementations must offset their probes to cover the tire boundary.</param>
        /// <param name="wheelRadius">Wheel radius in meters, defines the wheel's circular boundary</param>
        /// <param name="wheelWidth">Wheel width in meters, defines the lateral extent of the tire</param>
        /// <param name="result">WheelHit structure to populate with contact data if ground is detected</param>
        /// <param name="layerMask">Physics layer mask determining which layers can be detected</param>
        /// <returns>True if ground was detected within the cast distance, false if wheel is airborne</returns>
        /// <remarks>
        /// On true, result must carry:
        /// - point: world-space contact point
        /// - normal: unit surface normal at the contact point
        /// - collider: the Collider that was hit
        /// - localPoint: contact point through the WheelController's current world-to-local matrix.
        ///   The suspension solver reads its Y and Z components directly. Required.
        /// - localNormal: optional, for diagnostics and custom consumers; the core solver ignores it.
        ///
        /// Detect only the bottom hemisphere (top collisions are handled elsewhere), skip the
        /// vehicle's own colliders, return the closest hit, and ignore hits outside the tire width.
        /// Offset probes by the wheel radius so the swept envelope starts at the tire surface and
        /// runs through <paramref name="distance"/> of suspension travel.
        /// </remarks>
        public abstract bool WheelCast(in Vector3 origin, in  Vector3  direction, in float  distance, in float wheelRadius,
            in                            float   wheelWidth,  ref WheelHit result,    LayerMask layerMask);
    }
}
