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

namespace NWH.Common.Utility
{
    /// <summary>
    /// Extension methods for AnimationCurve manipulation and processing.
    /// </summary>
    public static class AnimationCurveExtensions
    {
        /// <summary>
        /// Smooths a scripting-generated AnimationCurve by calculating tangents for smooth keyframe transitions.
        /// </summary>
        /// <param name="inCurve">The curve to smooth.</param>
        /// <returns>A new smoothed AnimationCurve.</returns>
        public static AnimationCurve MakeSmooth(this AnimationCurve inCurve)
        {
            Keyframe[] keys = inCurve.keys;
            AnimationCurve outCurve = new(keys)
            {
                preWrapMode  = inCurve.preWrapMode,
                postWrapMode = inCurve.postWrapMode
            };

            for (int i = 0; i < keys.Length; i++)
            {
                outCurve.SmoothTangents(i, 0f);
            }

            return outCurve;
        }


        /// <summary>
        /// Samples an AnimationCurve at regular intervals and returns the values as an array.
        /// Useful for pre-calculating curve values for performance-critical code.
        /// </summary>
        /// <param name="self">The curve to sample.</param>
        /// <param name="resolution">Number of samples to take. Higher values provide more precision.</param>
        /// <returns>Array of resolution samples taken at j/resolution, so the domain is [0, 1) and 1 itself is never sampled.</returns>
        public static float[] GenerateCurveArray(this AnimationCurve self, int resolution = 256)
        {
            float[] returnArray = new float[resolution];
            for (int j = 0; j < resolution; j++)
            {
                returnArray[j] = self.Evaluate(j / (float)resolution);
            }

            return returnArray;
        }
    }
}
