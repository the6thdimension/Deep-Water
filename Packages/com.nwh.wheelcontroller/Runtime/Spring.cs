// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using NWH.Common.Vehicles;
using UnityEngine;

#endregion

namespace NWH.WheelController3D
{
    /// <summary>
    /// Suspension spring with configurable force and compression characteristics.
    /// Force = MaxForce * Compression^Progressiveness. Set progressiveness to 1.0 for linear springs,
    /// &gt;1.0 for progressive (stiffer when compressed), &lt;1.0 for digressive (softer when compressed).
    /// MaxForce should support ~3x static wheel load with spring resting at ~30% compression.
    /// </summary>
    [Serializable]
    public class Spring
    {
        /// <summary>
        /// Compression from 0 (extended) to 1 (bottomed out). Should rest around 0.3 under static load.
        /// Values near 1.0 indicate suspension is bottoming out.
        /// </summary>
        [NonSerialized]
        [ShowInTelemetry(min: 0f, max: 1f, format: "0.00")]
        [Tooltip("Spring compression from 0 (extended) to 1 (bottomed out). Should rest around 0.3.")]
        public float compression;

        /// <summary>
        /// Compression rate in m/s. Positive = compressing, negative = extending.
        /// Used by damper for velocity-dependent forces.
        /// </summary>
        [NonSerialized]
        [ShowInTelemetry]
        [Tooltip("Spring compression speed in m/s. Positive = compressing, Negative = extending.")]
        public float compressionVelocity;

        /// <summary>
        /// Extension from 0 (compressed) to 1 (extended). Inverse of compression.
        /// </summary>
        [NonSerialized]
        [Tooltip("Spring extension from 0 (compressed) to 1 (extended). Inverse of compression.")]
        public float extension;

        /// <summary>
        /// Current spring force in Newtons. At rest, should equal ~(mass * gravity / wheelCount).
        /// </summary>
        [NonSerialized]
        [Tooltip("Current spring force in Newtons. Pushes wheel away from vehicle body.")]
        public float forceMagnitude;

        /// <summary>
        /// Current spring length in meters, between 0 and maxLength.
        /// </summary>
        [NonSerialized]
        [ShowInTelemetry]
        [Tooltip("Current spring length in meters. Determines wheel vertical position.")]
        public float length;

        /// <summary>
        /// Maximum force at full compression (N). Start with (mass * g * 3) / wheelCount.
        /// 8000-20000N for cars, 20000-50000N for trucks. Adjust until spring rests at ~30% compression.
        /// </summary>
        [Tooltip("Maximum spring force in Newtons when fully compressed. Higher = stiffer suspension.")]
        public float maxForce = 16000.0f;

        /// <summary>
        /// Maximum spring length (m). Sports cars: 0.05-0.15m. Passenger cars: 0.15-0.25m.
        /// SUVs: 0.25-0.40m. Off-road: 0.30-0.60m. Longer = better bump absorption but more body roll.
        /// </summary>
        [Tooltip("Maximum spring length in meters. Defines total suspension travel available.")]
        public float maxLength = 0.35f;

        /// <summary>
        /// Previous frame's spring length - used internally to calculate compression velocity.
        /// </summary>
        [NonSerialized]
        [Tooltip("Previous frame's spring length. Used to calculate compression velocity.")]
        public float prevLength;

        /// <summary>
        /// Spring curve shape. 1.0 = linear. Below 1.0 = digressive (comfort). Above 1.0 = progressive (sport).
        /// 0.5-0.8: luxury, 1.0: road cars, 1.2-1.5: sports cars, 1.5-2.0: racing.
        /// </summary>
        [Range(0.5f, 2.0f)]
        [Tooltip("Spring curve shape. 1.0=linear, <1.0=comfort (digressive), >1.0=sport (progressive).")]
        public float progressiveness = 1.0f;
    }
}