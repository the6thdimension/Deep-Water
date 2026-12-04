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
    /// Quaternion extension methods, including interpolation with control over rotation direction.
    /// </summary>
    public static class QuaternionExtensions
    {
        /// <summary>
        /// Linear interpolation between two quaternions with optional short/long path control.
        /// Unlike Unity's Quaternion.Lerp, this allows choosing rotation direction.
        /// </summary>
        /// <param name="p">Starting rotation.</param>
        /// <param name="q">Target rotation.</param>
        /// <param name="t">Interpolation factor (0 to 1).</param>
        /// <param name="shortWay">True for shortest rotation path, false for longest.</param>
        /// <returns>Interpolated quaternion.</returns>
        public static Quaternion Lerp(Quaternion p, Quaternion q, float t, bool shortWay)
        {
            t = Mathf.Clamp01(t);
            p = NormalizeSafe(p, Quaternion.identity);
            q = NormalizeSafe(q, p);

            float dot = Quaternion.Dot(p, q);
            if ((shortWay && dot < 0f) || (!shortWay && dot > 0f))
            {
                q = ScalarMultiply(q, -1f);
                dot = -dot;
            }

            if (dot < -0.9995f)
            {
                return SlerpPrepared(p, q, t, dot);
            }

            Quaternion result = Add(ScalarMultiply(p, 1f - t), ScalarMultiply(q, t));
            return NormalizeSafe(result, p);
        }


        /// <summary>
        /// Spherical linear interpolation for smooth rotation between two quaternions, with optional short/long path control.
        /// </summary>
        /// <param name="p">Starting rotation.</param>
        /// <param name="q">Target rotation.</param>
        /// <param name="t">Interpolation factor (0 to 1).</param>
        /// <param name="shortWay">True for shortest rotation path, false for longest.</param>
        /// <returns>Interpolated quaternion.</returns>
        public static Quaternion Slerp(Quaternion p, Quaternion q, float t, bool shortWay)
        {
            t = Mathf.Clamp01(t);
            p = NormalizeSafe(p, Quaternion.identity);
            q = NormalizeSafe(q, p);

            float dot = Quaternion.Dot(p, q);
            if ((shortWay && dot < 0f) || (!shortWay && dot > 0f))
            {
                q = ScalarMultiply(q, -1f);
                dot = -dot;
            }

            return SlerpPrepared(p, q, t, dot);
        }


        /// <summary>
        /// Multiplies all components of a quaternion by a scalar value.
        /// </summary>
        /// <param name="input">Input quaternion.</param>
        /// <param name="scalar">Scalar multiplier.</param>
        /// <returns>Scaled quaternion.</returns>
        public static Quaternion ScalarMultiply(Quaternion input, float scalar)
        {
            return new Quaternion(input.x * scalar, input.y * scalar, input.z * scalar, input.w * scalar);
        }


        /// <summary>
        /// Adds two quaternions component-wise.
        /// </summary>
        /// <param name="p">First quaternion.</param>
        /// <param name="q">Second quaternion.</param>
        /// <returns>Component-wise sum.</returns>
        public static Quaternion Add(Quaternion p, Quaternion q)
        {
            return new Quaternion(p.x + q.x, p.y + q.y, p.z + q.z, p.w + q.w);
        }


        private static Quaternion SlerpPrepared(Quaternion p, Quaternion q, float t, float dot)
        {
            if (t <= 0f)
            {
                return p;
            }

            if (t >= 1f)
            {
                return q;
            }

            dot = Mathf.Clamp(dot, -1f, 1f);
            if (dot > 0.9995f)
            {
                Quaternion linearResult = Add(ScalarMultiply(p, 1f - t), ScalarMultiply(q, t));
                return NormalizeSafe(linearResult, p);
            }

            Quaternion tangent = Add(q, ScalarMultiply(p, -dot));
            tangent = Quaternion.Dot(tangent, tangent) > 1e-8f
                          ? NormalizeSafe(tangent, FindOrthogonal(p))
                          : FindOrthogonal(p);

            float angle = Mathf.Acos(dot);
            Quaternion result = Add(ScalarMultiply(p, Mathf.Cos(angle * t)),
                                    ScalarMultiply(tangent, Mathf.Sin(angle * t)));
            return NormalizeSafe(result, p);
        }


        private static Quaternion FindOrthogonal(Quaternion input)
        {
            float ax = Mathf.Abs(input.x);
            float ay = Mathf.Abs(input.y);
            float az = Mathf.Abs(input.z);
            float aw = Mathf.Abs(input.w);

            Quaternion basis;
            if (ax <= ay && ax <= az && ax <= aw)
            {
                basis = new Quaternion(1f, 0f, 0f, 0f);
            }
            else if (ay <= az && ay <= aw)
            {
                basis = new Quaternion(0f, 1f, 0f, 0f);
            }
            else if (az <= aw)
            {
                basis = new Quaternion(0f, 0f, 1f, 0f);
            }
            else
            {
                basis = new Quaternion(0f, 0f, 0f, 1f);
            }

            Quaternion orthogonal = Add(basis, ScalarMultiply(input, -Quaternion.Dot(input, basis)));
            return NormalizeSafe(orthogonal, Quaternion.identity);
        }


        private static Quaternion NormalizeSafe(Quaternion input, Quaternion fallback)
        {
            float sqrMagnitude = Quaternion.Dot(input, input);
            if (!(sqrMagnitude > 1e-12f) || float.IsInfinity(sqrMagnitude))
            {
                return fallback;
            }

            return ScalarMultiply(input, 1f / Mathf.Sqrt(sqrMagnitude));
        }
    }
}
