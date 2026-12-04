// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System.Runtime.CompilerServices;
using UnityEngine;

#endregion

namespace NWH.WheelController3D
{
    /// <summary>
    /// Garbage-free matrix, quaternion and vector math for the wheel physics loop. Results are
    /// written through ref/out parameters instead of returned, and everything is AggressiveInlining.
    /// </summary>
    public static class WheelMathUtility
    {
        /// <summary>
        /// Branchless absolute value.
        /// </summary>
        /// <param name="value">Input value.</param>
        /// <returns>Absolute value of <paramref name="value"/>.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Abs(float value)
        {
            return value >= 0f ? value : -value;
        }

        /// <summary>
        /// Sign of a value. Returns +1 for zero.
        /// </summary>
        /// <param name="value">Input value.</param>
        /// <returns>+1 when <paramref name="value"/> is zero or positive, -1 when negative.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Sign(float value)
        {
            return value >= 0f ? 1f : -1f;
        }

        /// <summary>
        /// Clamps a value to the [0, 1] range.
        /// </summary>
        /// <param name="value">Input value.</param>
        /// <returns><paramref name="value"/> clamped to [0, 1].</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Clamp01(float value)
        {
            return value < 0f ? 0f : (value > 1f ? 1f : value);
        }

        /// <summary>
        /// Fast power function using exp(y * ln(x)).
        /// ~30% faster than Mathf.Pow for typical physics exponents (0.8-2.0).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float FastPow(float x, float y)
        {
            return Mathf.Exp(y * Mathf.Log(x));
        }

        /// <summary>
        /// Deterministic 2D value noise in [0, 1]. Bilinear interpolation of hashed lattice
        /// values with smoothstep weights. Same input always yields the same output.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float ValueNoise2D(float x, float y)
        {
            int x0 = x >= 0f ? (int)x : (int)x - 1;
            int y0 = y >= 0f ? (int)y : (int)y - 1;
            float fx = x - x0;
            float fy = y - y0;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);

            float v00 = Hash01(x0, y0);
            float v10 = Hash01(x0 + 1, y0);
            float v01 = Hash01(x0, y0 + 1);
            float v11 = Hash01(x0 + 1, y0 + 1);

            float a = v00 + (v10 - v00) * fx;
            float b = v01 + (v11 - v01) * fx;
            return a + (b - a) * fy;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float Hash01(int x, int y)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393) ^ (uint)(y * 668265263);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return h * (1f / 4294967295f);
            }
        }

        /// <summary>
        /// Inline cross product. Writes result to out parameter, avoiding Vector3 allocation.
        /// Components are written as they are computed, so result must be a different variable than a and b.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Cross(ref Vector3 a, ref Vector3 b, out Vector3 result)
        {
            result.x = a.y * b.z - a.z * b.y;
            result.y = a.z * b.x - a.x * b.z;
            result.z = a.x * b.y - a.y * b.x;
        }

        /// <summary>
        /// Inline cross product with float components. Writes result to out parameter.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Cross(float ax, float ay, float az, float bx, float by, float bz,
            out float rx, out float ry, out float rz)
        {
            rx = ay * bz - az * by;
            ry = az * bx - ax * bz;
            rz = ax * by - ay * bx;
        }

        /// <summary>
        /// Inline dot product.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Dot(ref Vector3 a, ref Vector3 b)
        {
            return a.x * b.x + a.y * b.y + a.z * b.z;
        }

        /// <summary>
        /// Inline component-wise scale (Vector3.Scale equivalent).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Scale(ref Vector3 a, ref Vector3 b, out Vector3 result)
        {
            result.x = a.x * b.x;
            result.y = a.y * b.y;
            result.z = a.z * b.z;
        }

        /// <summary>
        /// Rotate vector by quaternion inline. Equivalent to q * v.
        /// Components are written as they are computed, so result must be a different variable than v.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void RotateVector(ref Quaternion q, ref Vector3 v, out Vector3 result)
        {
            float x = q.x * 2f;
            float y = q.y * 2f;
            float z = q.z * 2f;
            float xx = q.x * x;
            float yy = q.y * y;
            float zz = q.z * z;
            float xy = q.x * y;
            float xz = q.x * z;
            float yz = q.y * z;
            float wx = q.w * x;
            float wy = q.w * y;
            float wz = q.w * z;

            result.x = (1f - (yy + zz)) * v.x + (xy - wz) * v.y + (xz + wy) * v.z;
            result.y = (xy + wz) * v.x + (1f - (xx + zz)) * v.y + (yz - wx) * v.z;
            result.z = (xz - wy) * v.x + (yz + wx) * v.y + (1f - (xx + yy)) * v.z;
        }

        /// <summary>
        /// Extracts matrix.rotation into an existing Quaternion reference without allocating memory.
        /// </summary>
        /// <param name="matrix">Source transformation matrix</param>
        /// <param name="rotation">Output quaternion to populate with the extracted rotation</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ExtractRotationFromMatrix(ref Matrix4x4 matrix, out Quaternion rotation)
        {
            float trace = matrix.m00 + matrix.m11 + matrix.m22;

            if (trace > 0)
            {
                float s = Mathf.Sqrt(trace + 1.0f) * 2.0f;
                float invS = 1f / s;
                rotation.w = 0.25f * s;
                rotation.x = (matrix.m21 - matrix.m12) * invS;
                rotation.y = (matrix.m02 - matrix.m20) * invS;
                rotation.z = (matrix.m10 - matrix.m01) * invS;
            }
            else if (matrix.m00 > matrix.m11 && matrix.m00 > matrix.m22)
            {
                float s = Mathf.Sqrt(1.0f + matrix.m00 - matrix.m11 - matrix.m22) * 2.0f;
                float invS = 1f / s;
                rotation.w = (matrix.m21 - matrix.m12) * invS;
                rotation.x = 0.25f * s;
                rotation.y = (matrix.m01 + matrix.m10) * invS;
                rotation.z = (matrix.m02 + matrix.m20) * invS;
            }
            else if (matrix.m11 > matrix.m22)
            {
                float s = Mathf.Sqrt(1.0f + matrix.m11 - matrix.m00 - matrix.m22) * 2.0f;
                float invS = 1f / s;
                rotation.w = (matrix.m02 - matrix.m20) * invS;
                rotation.x = (matrix.m01 + matrix.m10) * invS;
                rotation.y = 0.25f * s;
                rotation.z = (matrix.m12 + matrix.m21) * invS;
            }
            else
            {
                float s = Mathf.Sqrt(1.0f + matrix.m22 - matrix.m00 - matrix.m11) * 2.0f;
                float invS = 1f / s;
                rotation.w = (matrix.m10 - matrix.m01) * invS;
                rotation.x = (matrix.m02 + matrix.m20) * invS;
                rotation.y = (matrix.m12 + matrix.m21) * invS;
                rotation.z = 0.25f * s;
            }
        }


        /// <summary>
        /// Creates a rotation matrix from an angle and axis without allocations.
        /// Equivalent to Matrix4x4.Rotate(Quaternion.AngleAxis(...)).
        /// </summary>
        /// <param name="angle">Rotation angle in degrees</param>
        /// <param name="axis">Rotation axis (will be normalized internally)</param>
        /// <param name="result">Output matrix to populate with the rotation</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void CreateAngleAxisRotationMatrix(float angle, ref Vector3 axis, ref Matrix4x4 result)
        {
            // Built straight from angle and axis, no intermediate quaternion
            float rad         = angle * Mathf.Deg2Rad;
            float cos         = Mathf.Cos(rad);
            float sin         = Mathf.Sin(rad);
            float oneMinusCos = 1.0f - cos;

            float x = axis.x;
            float y = axis.y;
            float z = axis.z;

            float length = Mathf.Sqrt(x * x + y * y + z * z);
            if (length <= 0.0001f)
            {
                // Zero-length axis: return identity matrix
                result.m00 = 1.0f;
                result.m01 = 0.0f;
                result.m02 = 0.0f;
                result.m03 = 0.0f;

                result.m10 = 0.0f;
                result.m11 = 1.0f;
                result.m12 = 0.0f;
                result.m13 = 0.0f;

                result.m20 = 0.0f;
                result.m21 = 0.0f;
                result.m22 = 1.0f;
                result.m23 = 0.0f;

                result.m30 = 0.0f;
                result.m31 = 0.0f;
                result.m32 = 0.0f;
                result.m33 = 1.0f;
                return;
            }

            x /= length;
            y /= length;
            z /= length;

            result.m00 = cos + x * x * oneMinusCos;
            result.m01 = x * y * oneMinusCos - z * sin;
            result.m02 = x * z * oneMinusCos + y * sin;
            result.m03 = 0.0f;

            result.m10 = y * x * oneMinusCos + z * sin;
            result.m11 = cos + y * y * oneMinusCos;
            result.m12 = y * z * oneMinusCos - x * sin;
            result.m13 = 0.0f;

            result.m20 = z * x * oneMinusCos - y * sin;
            result.m21 = z * y * oneMinusCos + x * sin;
            result.m22 = cos + z * z * oneMinusCos;
            result.m23 = 0.0f;

            result.m30 = 0.0f;
            result.m31 = 0.0f;
            result.m32 = 0.0f;
            result.m33 = 1.0f;
        }


        /// <summary>
        /// Copies all values from one matrix to another without creating new objects.
        /// Faster than destination = source when matrices are already allocated.
        /// </summary>
        /// <param name="source">Source matrix to copy from</param>
        /// <param name="destination">Destination matrix to copy to</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void CopyMatrix(ref Matrix4x4 source, ref Matrix4x4 destination)
        {
            destination.m00 = source.m00;
            destination.m01 = source.m01;
            destination.m02 = source.m02;
            destination.m03 = source.m03;
            destination.m10 = source.m10;
            destination.m11 = source.m11;
            destination.m12 = source.m12;
            destination.m13 = source.m13;
            destination.m20 = source.m20;
            destination.m21 = source.m21;
            destination.m22 = source.m22;
            destination.m23 = source.m23;
            destination.m30 = source.m30;
            destination.m31 = source.m31;
            destination.m32 = source.m32;
            destination.m33 = source.m33;
        }


        /// <summary>
        /// Updates an existing quaternion with angle-axis values without allocating memory.
        /// Equivalent to result = Quaternion.AngleAxis(...) but modifies in place.
        /// </summary>
        /// <param name="angle">Rotation angle in degrees</param>
        /// <param name="axis">Rotation axis (should be normalized)</param>
        /// <param name="result">Quaternion to update with the angle-axis rotation</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void UpdateAngleAxisQuaternion(float angle, ref Vector3 axis, ref Quaternion result)
        {
            float halfAngle = angle * 0.5f * Mathf.Deg2Rad;
            float s         = Mathf.Sin(halfAngle);

            result.x = axis.x * s;
            result.y = axis.y * s;
            result.z = axis.z * s;
            result.w = Mathf.Cos(halfAngle);
        }


        /// <summary>
        /// Applies a quaternion rotation to a vector, modifying the vector in place.
        /// Equivalent to vector = rotation * vector but without creating a new Vector3.
        /// </summary>
        /// <param name="rotation">Rotation to apply</param>
        /// <param name="vector">Vector to rotate (modified in place)</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ApplyRotationToVector(ref Quaternion rotation, ref Vector3 vector)
        {
            float x  = rotation.x * 2f;
            float y  = rotation.y * 2f;
            float z  = rotation.z * 2f;
            float xx = rotation.x * x;
            float yy = rotation.y * y;
            float zz = rotation.z * z;
            float xy = rotation.x * y;
            float xz = rotation.x * z;
            float yz = rotation.y * z;
            float wx = rotation.w * x;
            float wy = rotation.w * y;
            float wz = rotation.w * z;

            float tempX = (1f - (yy + zz)) * vector.x + (xy - wz) * vector.y + (xz + wy) * vector.z;
            float tempY = (xy + wz) * vector.x + (1f - (xx + zz)) * vector.y + (yz - wx) * vector.z;
            float tempZ = (xz - wy) * vector.x + (yz + wx) * vector.y + (1f - (xx + yy)) * vector.z;

            vector.x = tempX;
            vector.y = tempY;
            vector.z = tempZ;
        }


        /// <summary>
        /// Multiplies two quaternions and returns the result.
        /// Alternative to Quaternion operator * that may reduce overhead in performance-critical paths.
        /// </summary>
        /// <param name="a">First quaternion (left side of multiplication)</param>
        /// <param name="b">Second quaternion (right side of multiplication)</param>
        /// <returns>Result of a * b</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Quaternion MultiplyQuaternions(ref Quaternion a, ref Quaternion b)
        {
            Quaternion result;
            result.x = a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y;
            result.y = a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x;
            result.z = a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w;
            result.w = a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z;
            return result;
        }


        /// <summary>
        /// Multiplies two quaternions and writes result to existing quaternion (avoids return value copy).
        /// Components are written as they are computed, so result must be a different variable than a and b.
        /// Use MultiplyQuaternions for in-place accumulation.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void MultiplyQuaternionsNoAlloc(ref Quaternion a, ref Quaternion b, ref Quaternion result)
        {
            result.x = a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y;
            result.y = a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x;
            result.z = a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w;
            result.w = a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z;
        }


        /// <summary>
        /// Multiplies two matrices and stores the result in a third matrix without allocating memory.
        /// Equivalent to result = lhs * rhs but modifies result in place.
        /// </summary>
        /// <param name="lhs">Left matrix</param>
        /// <param name="rhs">Right matrix</param>
        /// <param name="result">Output matrix to store lhs * rhs. Must be a different variable than lhs and
        /// rhs - elements are written as they are computed.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void MultiplyMatricesNoAlloc(ref Matrix4x4 lhs, ref Matrix4x4 rhs, ref Matrix4x4 result)
        {
            // First row
            result.m00 = lhs.m00 * rhs.m00 + lhs.m01 * rhs.m10 + lhs.m02 * rhs.m20 + lhs.m03 * rhs.m30;
            result.m01 = lhs.m00 * rhs.m01 + lhs.m01 * rhs.m11 + lhs.m02 * rhs.m21 + lhs.m03 * rhs.m31;
            result.m02 = lhs.m00 * rhs.m02 + lhs.m01 * rhs.m12 + lhs.m02 * rhs.m22 + lhs.m03 * rhs.m32;
            result.m03 = lhs.m00 * rhs.m03 + lhs.m01 * rhs.m13 + lhs.m02 * rhs.m23 + lhs.m03 * rhs.m33;

            // Second row
            result.m10 = lhs.m10 * rhs.m00 + lhs.m11 * rhs.m10 + lhs.m12 * rhs.m20 + lhs.m13 * rhs.m30;
            result.m11 = lhs.m10 * rhs.m01 + lhs.m11 * rhs.m11 + lhs.m12 * rhs.m21 + lhs.m13 * rhs.m31;
            result.m12 = lhs.m10 * rhs.m02 + lhs.m11 * rhs.m12 + lhs.m12 * rhs.m22 + lhs.m13 * rhs.m32;
            result.m13 = lhs.m10 * rhs.m03 + lhs.m11 * rhs.m13 + lhs.m12 * rhs.m23 + lhs.m13 * rhs.m33;

            // Third row
            result.m20 = lhs.m20 * rhs.m00 + lhs.m21 * rhs.m10 + lhs.m22 * rhs.m20 + lhs.m23 * rhs.m30;
            result.m21 = lhs.m20 * rhs.m01 + lhs.m21 * rhs.m11 + lhs.m22 * rhs.m21 + lhs.m23 * rhs.m31;
            result.m22 = lhs.m20 * rhs.m02 + lhs.m21 * rhs.m12 + lhs.m22 * rhs.m22 + lhs.m23 * rhs.m32;
            result.m23 = lhs.m20 * rhs.m03 + lhs.m21 * rhs.m13 + lhs.m22 * rhs.m23 + lhs.m23 * rhs.m33;

            // Fourth row
            result.m30 = lhs.m30 * rhs.m00 + lhs.m31 * rhs.m10 + lhs.m32 * rhs.m20 + lhs.m33 * rhs.m30;
            result.m31 = lhs.m30 * rhs.m01 + lhs.m31 * rhs.m11 + lhs.m32 * rhs.m21 + lhs.m33 * rhs.m31;
            result.m32 = lhs.m30 * rhs.m02 + lhs.m31 * rhs.m12 + lhs.m32 * rhs.m22 + lhs.m33 * rhs.m32;
            result.m33 = lhs.m30 * rhs.m03 + lhs.m31 * rhs.m13 + lhs.m32 * rhs.m23 + lhs.m33 * rhs.m33;
        }


        /// <summary>
        /// Computes the inverse of an affine TRS matrix with scale=1.
        /// Faster than general Matrix4x4.inverse since rotation block is orthonormal (inverse = transpose).
        /// </summary>
        /// <param name="src">Source matrix (must be TRS with scale=1)</param>
        /// <param name="dst">Destination matrix for the inverse. Must be a different variable than src -
        /// elements are written as they are computed.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void InvertAffineNoScale(in Matrix4x4 src, ref Matrix4x4 dst)
        {
            // Transpose 3x3 rotation block (inverse of orthonormal = transpose)
            dst.m00 = src.m00; dst.m01 = src.m10; dst.m02 = src.m20;
            dst.m10 = src.m01; dst.m11 = src.m11; dst.m12 = src.m21;
            dst.m20 = src.m02; dst.m21 = src.m12; dst.m22 = src.m22;
            // Inverse translation = -R^T * t
            dst.m03 = -(dst.m00 * src.m03 + dst.m01 * src.m13 + dst.m02 * src.m23);
            dst.m13 = -(dst.m10 * src.m03 + dst.m11 * src.m13 + dst.m12 * src.m23);
            dst.m23 = -(dst.m20 * src.m03 + dst.m21 * src.m13 + dst.m22 * src.m23);
            // Bottom row of affine matrix
            dst.m30 = 0f; dst.m31 = 0f; dst.m32 = 0f; dst.m33 = 1f;
        }


        /// <summary>
        /// Integrates linear and angular velocity into a transformation matrix over a timestep.
        /// Used for predicting future positions/orientations based on current velocities.
        /// </summary>
        /// <param name="matrix">Starting transformation matrix</param>
        /// <param name="velocity">Linear velocity in m/s</param>
        /// <param name="angularVelocity">Angular velocity in rad/s</param>
        /// <param name="deltaTime">Time step in seconds</param>
        /// <returns>New transformation matrix after applying velocities</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Matrix4x4 ApplyVelocity(Matrix4x4 matrix, Vector3 velocity, Vector3 angularVelocity,
            float                                       deltaTime)
        {
            Vector3 position = matrix.GetPosition();

            // Per-column scale, handles non-uniform scale
            Vector3 scale = new Vector3(
                Mathf.Sqrt(matrix.m00 * matrix.m00 + matrix.m10 * matrix.m10 + matrix.m20 * matrix.m20),
                Mathf.Sqrt(matrix.m01 * matrix.m01 + matrix.m11 * matrix.m11 + matrix.m21 * matrix.m21),
                Mathf.Sqrt(matrix.m02 * matrix.m02 + matrix.m12 * matrix.m12 + matrix.m22 * matrix.m22)
            );

            // A mirrored basis has no proper rotation, so the flip rides in the X scale instead.
            float determinant = matrix.m00 * (matrix.m11 * matrix.m22 - matrix.m12 * matrix.m21)
                              - matrix.m01 * (matrix.m10 * matrix.m22 - matrix.m12 * matrix.m20)
                              + matrix.m02 * (matrix.m10 * matrix.m21 - matrix.m11 * matrix.m20);
            if (determinant < 0f)
            {
                scale.x = -scale.x;
            }

            // ExtractRotationFromMatrix assumes an orthonormal block, so divide the measured column
            // lengths out first. A degenerate column keeps its identity axis.
            Matrix4x4 basis = Matrix4x4.identity;
            if (scale.x > 1e-9f || scale.x < -1e-9f)
            {
                float invX = 1f / scale.x;
                basis.m00 = matrix.m00 * invX;
                basis.m10 = matrix.m10 * invX;
                basis.m20 = matrix.m20 * invX;
            }
            if (scale.y > 1e-9f)
            {
                float invY = 1f / scale.y;
                basis.m01 = matrix.m01 * invY;
                basis.m11 = matrix.m11 * invY;
                basis.m21 = matrix.m21 * invY;
            }
            if (scale.z > 1e-9f)
            {
                float invZ = 1f / scale.z;
                basis.m02 = matrix.m02 * invZ;
                basis.m12 = matrix.m12 * invZ;
                basis.m22 = matrix.m22 * invZ;
            }

            // No-alloc rotation extract
            Quaternion rotation;
            ExtractRotationFromMatrix(ref basis, out rotation);

            position += velocity * deltaTime;

            // Angular velocity (rad/s) folded into the rotation, no-alloc
            float angularMagnitude = angularVelocity.magnitude;
            if (angularMagnitude > 0.0001f)
            {
                Vector3 axis = angularVelocity / angularMagnitude;
                float angleDegrees = angularMagnitude * Mathf.Rad2Deg * deltaTime;
                Quaternion angularRotation = Quaternion.identity;
                UpdateAngleAxisQuaternion(angleDegrees, ref axis, ref angularRotation);
                rotation = MultiplyQuaternions(ref angularRotation, ref rotation);
            }

            Matrix4x4 newMatrix = Matrix4x4.TRS(position, rotation, scale);

            return newMatrix;
        }
    }
}