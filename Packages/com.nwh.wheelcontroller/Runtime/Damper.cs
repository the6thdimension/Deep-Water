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
using UnityEngine.Serialization;

#endregion

namespace NWH.WheelController3D
{
    /// <summary>
    /// Suspension damper (shock absorber) controlling spring oscillation. Uses dual-slope damping:
    /// slow speeds for body control (cornering), fast speeds for bump absorption.
    /// Bump = compression (wheel up), Rebound = extension (wheel down).
    /// Start rates at 5-20% of spring maxForce. Bump typically equals or slightly less than rebound.
    /// </summary>
    [Serializable]
    public class Damper
    {
        /// <summary>
        /// Velocity (m/s) where bump damping switches from slow to fast.
        /// Lower (0.02-0.04): softer over bumps. Higher (0.08-0.15): more body control.
        /// </summary>
        [Range(0f, 0.2f)]
        [Tooltip("Velocity threshold for bump damping transition. Lower = softer over bumps.")]
        public float bumpDivisionVelocity = 0.03f;

        /// <summary>
        /// Bump damping rate (Ns/m). Comfort: 1000-2000, Sport: 2000-4000, Race: 3000-6000.
        /// Too high = harsh impacts. Too low = excessive dive under braking.
        /// </summary>
        [FormerlySerializedAs("maxBumpForce")]
        [Tooltip("Bump damping rate in Ns/m. Higher = stiffer compression damping.")]
        public float bumpRate = 3000f;

        /// <summary>
        /// High-speed bump coefficient. 0.3-0.6: soft (comfort/off-road), 0.6-1.0: balanced, 1.0-2.0: stiff (racing).
        /// Lower = better bump absorption, higher = more chassis stability.
        /// </summary>
        [Range(0f, 3f)]
        [Tooltip("High-speed bump damping coefficient. Lower = better bump absorption.")]
        public float fastBump = 0.3f;

        /// <summary>
        /// High-speed rebound coefficient. Controls wheel return speed after compression.
        /// 0.3-0.6: quick return, 0.6-1.0: balanced, 1.0-2.0: slow return.
        /// Match or slightly exceed fastBump for stability.
        /// </summary>
        [Range(0f, 3f)]
        [Tooltip("High-speed rebound damping coefficient. Controls wheel return speed.")]
        public float fastRebound = 0.4f;

        /// <summary>
        /// Current damping force (N). Positive = bump, negative = rebound.
        /// </summary>
        [NonSerialized]
        [ShowInTelemetry]
        [Tooltip("Current damping force in Newtons. Positive=bump, Negative=rebound.")]
        public float forceMagnitude;

        /// <summary>
        /// Velocity (m/s) where rebound switches from slow to fast.
        /// Typically slightly lower than bumpDivisionVelocity.
        /// </summary>
        [Range(0f, 0.2f)]
        [Tooltip("Velocity threshold for rebound damping transition. Affects tire contact.")]
        public float reboundDivisionVelocity = 0.025f;

        /// <summary>
        /// Rebound damping rate (Ns/m). Typically equal to or slightly higher than bump rate.
        /// Comfort: 1000-2500, Sport: 2500-4500, Race: 4000-7000.
        /// Too high = packs down, too low = oscillates.
        /// </summary>
        [FormerlySerializedAs("maxReboundForce")]
        [Tooltip("Rebound damping rate in Ns/m. Controls suspension extension speed.")]
        public float reboundRate = 3000f;

        /// <summary>
        /// Low-speed bump coefficient for body control (roll, dive).
        /// 0.8-1.2: comfort (default), 1.2-1.6: balanced, 1.6-2.5: sport/race.
        /// </summary>
        [Range(0f, 3f)]
        [Tooltip("Low-speed bump damping. Controls body roll and dive. Higher = less body movement.")]
        public float slowBump = 0.8f;

        /// <summary>
        /// Low-speed rebound coefficient. Should be slightly higher than slowBump to prevent oscillation.
        /// 1.0-1.4: quick return (default), 1.4-1.8: balanced, 1.8-2.5: slow/stable.
        /// </summary>
        [Range(0f, 3f)]
        [Tooltip("Low-speed rebound damping. Controls body motion recovery. Higher = slower return.")]
        public float slowRebound = 1.2f;


        /// <summary>
        /// Damping force for a suspension velocity, picking the bump or rebound dual-slope curve
        /// by the sign of the velocity.
        /// </summary>
        /// <param name="velocity">Suspension velocity in m/s. Positive = compression, Negative = extension</param>
        /// <returns>Damping force in Newtons. Opposes the suspension movement direction</returns>
        public float CalculateDamperForce(in float velocity)
        {
            if (velocity > 0f)
            {
                return CalculateBumpForce(velocity);
            }

            return CalculateReboundForce(velocity);
        }


        /// <summary>
        /// Calculates bump (compression) damping force.
        /// Uses dual-slope curve: slow bump for body control, fast bump for impact absorption.
        /// </summary>
        /// <param name="velocity">Compression velocity in m/s (must be positive)</param>
        /// <returns>Bump damping force in Newtons, or 0 if not compressing</returns>
        private float CalculateBumpForce(in float velocity)
        {
            if (velocity < 0f)
            {
                return 0f; // in rebound
            }

            float y = DualSlopeDamping(velocity, bumpDivisionVelocity, slowBump, fastBump);
            return y * bumpRate;
        }


        /// <summary>
        /// Calculates rebound (extension) damping force.
        /// Uses dual-slope curve: slow rebound for body control, fast rebound for quick extension.
        /// </summary>
        /// <param name="velocity">Extension velocity in m/s (must be negative)</param>
        /// <returns>Rebound damping force in Newtons (negative), or 0 if not extending</returns>
        private float CalculateReboundForce(in float velocity)
        {
            if (velocity > 0f)
            {
                return 0f; // in bump
            }

            float y = DualSlopeDamping(-velocity, reboundDivisionVelocity, slowRebound, fastRebound);
            return -y * reboundRate;
        }


        // dual-slope damper curve with hermite-smoothed slope break; shared by bump and rebound
        private static float DualSlopeDamping(float x, float divisionVelocity, float slowCoeff, float fastCoeff)
        {
            const float blendZone = 0.005f;
            float transitionStart = divisionVelocity - blendZone;
            float transitionEnd = divisionVelocity + blendZone;

            if (x < transitionStart)
            {
                return x * slowCoeff;
            }
            if (x > transitionEnd)
            {
                return divisionVelocity * slowCoeff + (x - divisionVelocity) * fastCoeff;
            }
            // hermite smoothstep across the blend zone
            float t = (x - transitionStart) / (2f * blendZone);
            float smoothT = t * t * (3f - 2f * t);
            float yLow = x * slowCoeff;
            float yHigh = divisionVelocity * slowCoeff + (x - divisionVelocity) * fastCoeff;
            return yLow + (yHigh - yLow) * smoothT;
        }
    }
}