// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

using System;
using UnityEngine;

namespace NWH.WheelController3D
{
    /// <summary>
    /// Cached Rigidbody state for physics substepping.
    /// Allows wheel physics to run at higher frequency than Unity's native physics rate.
    /// </summary>
    [Serializable]
    public class WheelControllerState
    {
        // Transform state
        /// <summary>World-space body position (m).</summary>
        public Vector3 position;
        /// <summary>World-space body rotation.</summary>
        public Quaternion rotation;
        /// <summary>Body-to-world transform matrix (scale 1).</summary>
        public Matrix4x4 localToWorldMatrix;
        /// <summary>World-to-body transform matrix (inverse of <see cref="localToWorldMatrix"/>).</summary>
        public Matrix4x4 worldToLocalMatrix;

        // Velocity state
        /// <summary>World-space linear velocity (m/s).</summary>
        public Vector3 velocity;
        /// <summary>World-space angular velocity (rad/s).</summary>
        public Vector3 angularVelocity;

        // Mass properties (cached, not integrated)
        /// <summary>Body mass (kg).</summary>
        public float mass;
        /// <summary>Reciprocal of <see cref="mass"/>.</summary>
        public float inverseMass;
        /// <summary>Diagonal inertia tensor in inertia space (kg*m^2).</summary>
        public Vector3 inertiaTensor;
        /// <summary>Per-component reciprocal of <see cref="inertiaTensor"/> (0 where the tensor is near zero).</summary>
        public Vector3 inverseInertiaTensor;
        /// <summary>Rotation of the inertia tensor relative to the body.</summary>
        public Quaternion inertiaTensorRotation;
        /// <summary>Center of mass in body-local space (m).</summary>
        public Vector3 centerOfMass;
        /// <summary>Center of mass in world space (m).</summary>
        public Vector3 worldCenterOfMass;
        /// <summary>Rigidbody motion constraints mirrored by the substep prediction.</summary>
        public RigidbodyConstraints constraints;

        /// <summary>
        /// Read current state from a Rigidbody.
        /// </summary>
        public void ReadFromRigidbody(Rigidbody rb)
        {
            position = rb.position;
            rotation = rb.rotation;
            velocity = rb.linearVelocity;
            angularVelocity = rb.angularVelocity;

            mass = rb.mass;
            inverseMass = 1f / mass;
            inertiaTensor = rb.inertiaTensor;
            inverseInertiaTensor = new Vector3(
                inertiaTensor.x > 0.0001f ? 1f / inertiaTensor.x : 0f,
                inertiaTensor.y > 0.0001f ? 1f / inertiaTensor.y : 0f,
                inertiaTensor.z > 0.0001f ? 1f / inertiaTensor.z : 0f);
            inertiaTensorRotation = rb.inertiaTensorRotation;
            centerOfMass = rb.centerOfMass;
            worldCenterOfMass = rb.worldCenterOfMass;
            constraints = rb.constraints;

            ApplyLinearConstraints();
            ApplyAngularConstraints();

            localToWorldMatrix = Matrix4x4.TRS(position, rotation, Vector3.one);
            WheelMathUtility.InvertAffineNoScale(in localToWorldMatrix, ref worldToLocalMatrix);
        }

        /// <summary>
        /// Calculate point velocity at world position.
        /// Matches Rigidbody.GetPointVelocity behavior.
        /// </summary>
        public Vector3 GetPointVelocity(Vector3 worldPoint)
        {
            float rx = worldPoint.x - worldCenterOfMass.x;
            float ry = worldPoint.y - worldCenterOfMass.y;
            float rz = worldPoint.z - worldCenterOfMass.z;
            // cross(angularVelocity, relativePos)
            Vector3 result;
            result.x = velocity.x + (angularVelocity.y * rz - angularVelocity.z * ry);
            result.y = velocity.y + (angularVelocity.z * rx - angularVelocity.x * rz);
            result.z = velocity.z + (angularVelocity.x * ry - angularVelocity.y * rx);
            return result;
        }

        /// <summary>
        /// Apply force at center of mass.
        /// </summary>
        public void ApplyForce(Vector3 force, float dt)
        {
            float scale = inverseMass * dt;
            velocity.x += force.x * scale;
            velocity.y += force.y * scale;
            velocity.z += force.z * scale;
            ApplyLinearConstraints();
        }

        /// <summary>
        /// Apply force at world position.
        /// </summary>
        public void ApplyForceAtPosition(Vector3 force, Vector3 worldPoint, float dt)
        {
            float scale = inverseMass * dt;
            velocity.x += force.x * scale;
            velocity.y += force.y * scale;
            velocity.z += force.z * scale;
            ApplyLinearConstraints();

            float rx = worldPoint.x - worldCenterOfMass.x;
            float ry = worldPoint.y - worldCenterOfMass.y;
            float rz = worldPoint.z - worldCenterOfMass.z;
            // cross(relativePos, force)
            Vector3 torque;
            torque.x = ry * force.z - rz * force.y;
            torque.y = rz * force.x - rx * force.z;
            torque.z = rx * force.y - ry * force.x;
            ApplyTorque(torque, dt);
        }

        /// <summary>
        /// Apply torque in world space.
        /// </summary>
        public void ApplyTorque(Vector3 torque, float dt)
        {
            // Compute worldToInertia = rotation * inertiaTensorRotation
            Quaternion worldToInertia;
            worldToInertia.x = rotation.w * inertiaTensorRotation.x + rotation.x * inertiaTensorRotation.w +
                               rotation.y * inertiaTensorRotation.z - rotation.z * inertiaTensorRotation.y;
            worldToInertia.y = rotation.w * inertiaTensorRotation.y - rotation.x * inertiaTensorRotation.z +
                               rotation.y * inertiaTensorRotation.w + rotation.z * inertiaTensorRotation.x;
            worldToInertia.z = rotation.w * inertiaTensorRotation.z + rotation.x * inertiaTensorRotation.y -
                               rotation.y * inertiaTensorRotation.x + rotation.z * inertiaTensorRotation.w;
            worldToInertia.w = rotation.w * inertiaTensorRotation.w - rotation.x * inertiaTensorRotation.x -
                               rotation.y * inertiaTensorRotation.y - rotation.z * inertiaTensorRotation.z;

            // Inverse of unit quaternion = conjugate
            Quaternion toInertiaSpace;
            toInertiaSpace.x = -worldToInertia.x;
            toInertiaSpace.y = -worldToInertia.y;
            toInertiaSpace.z = -worldToInertia.z;
            toInertiaSpace.w = worldToInertia.w;

            // Transform torque to inertia tensor space (q * v)
            WheelMathUtility.RotateVector(ref toInertiaSpace, ref torque, out Vector3 localTorque);

            // Apply inverse inertia tensor (component-wise scale)
            Vector3 localAngAccel;
            localAngAccel.x = localTorque.x * inverseInertiaTensor.x;
            localAngAccel.y = localTorque.y * inverseInertiaTensor.y;
            localAngAccel.z = localTorque.z * inverseInertiaTensor.z;

            // Transform back to world space
            WheelMathUtility.RotateVector(ref worldToInertia, ref localAngAccel, out Vector3 worldAngAccel);

            angularVelocity.x += worldAngAccel.x * dt;
            angularVelocity.y += worldAngAccel.y * dt;
            angularVelocity.z += worldAngAccel.z * dt;
            ApplyAngularConstraints();
        }

        /// <summary>
        /// Integrate position and rotation forward by dt.
        /// Call after all forces for this substep have been applied.
        /// </summary>
        public void IntegrateTransform(float dt)
        {
            EnforceVelocityConstraints();

            position.x += velocity.x * dt;
            position.y += velocity.y * dt;
            position.z += velocity.z * dt;

            // Integrate rotation using quaternion derivative
            // q' = q + 0.5 * omega_quat * q * dt
            float halfDt = dt * 0.5f;
            Quaternion omegaQuat = new Quaternion(
                angularVelocity.x * halfDt,
                angularVelocity.y * halfDt,
                angularVelocity.z * halfDt,
                0f);

            Quaternion deltaRot = new Quaternion(
                omegaQuat.w * rotation.x + omegaQuat.x * rotation.w + omegaQuat.y * rotation.z - omegaQuat.z * rotation.y,
                omegaQuat.w * rotation.y - omegaQuat.x * rotation.z + omegaQuat.y * rotation.w + omegaQuat.z * rotation.x,
                omegaQuat.w * rotation.z + omegaQuat.x * rotation.y - omegaQuat.y * rotation.x + omegaQuat.z * rotation.w,
                omegaQuat.w * rotation.w - omegaQuat.x * rotation.x - omegaQuat.y * rotation.y - omegaQuat.z * rotation.z);

            rotation = new Quaternion(
                rotation.x + deltaRot.x,
                rotation.y + deltaRot.y,
                rotation.z + deltaRot.z,
                rotation.w + deltaRot.w);

            // normalize against drift
            float magSq = rotation.x * rotation.x + rotation.y * rotation.y +
                          rotation.z * rotation.z + rotation.w * rotation.w;
            float invMag = 1f / Mathf.Sqrt(magSq);
            rotation.x *= invMag;
            rotation.y *= invMag;
            rotation.z *= invMag;
            rotation.w *= invMag;

            localToWorldMatrix = Matrix4x4.TRS(position, rotation, Vector3.one);
            WheelMathUtility.InvertAffineNoScale(in localToWorldMatrix, ref worldToLocalMatrix);

            worldCenterOfMass = localToWorldMatrix.MultiplyPoint3x4(centerOfMass);
        }


        internal void EnforceVelocityConstraints()
        {
            ApplyLinearConstraints();
            ApplyAngularConstraints();
        }


        private void ApplyLinearConstraints()
        {
            if ((constraints & RigidbodyConstraints.FreezePositionX) != 0) velocity.x = 0f;
            if ((constraints & RigidbodyConstraints.FreezePositionY) != 0) velocity.y = 0f;
            if ((constraints & RigidbodyConstraints.FreezePositionZ) != 0) velocity.z = 0f;
        }


        private void ApplyAngularConstraints()
        {
            if ((constraints & RigidbodyConstraints.FreezeRotation) == 0)
            {
                return;
            }

            // Unity applies rotation constraints in Rigidbody-local space while angularVelocity is world-space.
            Quaternion inverseRotation;
            inverseRotation.x = -rotation.x;
            inverseRotation.y = -rotation.y;
            inverseRotation.z = -rotation.z;
            inverseRotation.w = rotation.w;
            WheelMathUtility.RotateVector(ref inverseRotation, ref angularVelocity, out Vector3 localAngularVelocity);

            if ((constraints & RigidbodyConstraints.FreezeRotationX) != 0) localAngularVelocity.x = 0f;
            if ((constraints & RigidbodyConstraints.FreezeRotationY) != 0) localAngularVelocity.y = 0f;
            if ((constraints & RigidbodyConstraints.FreezeRotationZ) != 0) localAngularVelocity.z = 0f;

            WheelMathUtility.RotateVector(ref rotation, ref localAngularVelocity, out angularVelocity);
        }
    }
}
