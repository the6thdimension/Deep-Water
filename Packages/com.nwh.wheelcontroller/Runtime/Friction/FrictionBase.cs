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
    /// Base for tire friction models. Turns slip ratio, slip angle, normal load and the
    /// FrictionPreset curve into longitudinal and lateral tire forces. StandardFriction is the
    /// default implementation.
    /// </summary>
    /// <remarks>
    /// Forces are computed once per solver substep and reach the Rigidbody through
    /// WheelControllerManager, which owns accumulation and application order.
    /// </remarks>
    public abstract class FrictionBase : MonoBehaviour
    {
        // Runtime-only state. The anchor these describe lives in private, non-serialized fields of
        // the implementation, so persisting them would restore a "holding" flag with no anchor
        // behind it - on a pooled clone or after a domain reload the wheel holds against a position
        // it never visited.
        /// <summary>
        /// Indicates whether the tire is currently in static friction mode (anchored).
        /// </summary>
        [System.NonSerialized]
        public bool isStaticActive;

        /// <summary>
        /// Set to true when static friction breaks this physics frame.
        /// Used by WheelControllerGroup to coordinate break across all wheels.
        /// Reset at the start of each UpdateFriction call.
        /// </summary>
        [System.NonSerialized]
        public bool brokeStaticThisFrame;

        /// <summary>
        /// Seconds remaining before static friction can re-engage after being broken.
        /// Counted down with the substep dt, so the delay does not move with the solver rate.
        /// </summary>
        [System.NonSerialized]
        public float staticReEntryCooldown;

        // Substep dt the per-substep static knobs - anchor relax rate and re-entry cooldown - are
        // authored against (default WheelControllerManager rate).
        protected const float SUBSTEP_REF_DT = 0.005f;

        /// <summary>
        /// Forces the tire to exit static friction mode. Called by WheelControllerGroup
        /// when coordinating static friction break across all wheels on a vehicle.
        /// </summary>
        /// <param name="cooldownFrames">Substeps at the reference substep dt to wait before re-entry; the
        /// base converts it to seconds. Substituting a configured default when it is 0 is the
        /// implementation's job (StandardFriction falls back to staticFrictionCooldownFrames).</param>
        /// <param name="clearFilterHistory">If true, also zero the relaxation-filter history so the
        /// next dynamic substep starts from a clean baseline. Use for external breaks (vehicle reset,
        /// teleport) where the prior _prev force values are no longer meaningful. Cascading breaks
        /// from CoordinateStaticFrictionBreak should keep the default (false) so the in-substep
        /// seeding done inside ProcessStaticFriction is preserved.</param>
        public virtual void BreakStaticFriction(int cooldownFrames = 0, bool clearFilterHistory = false)
        {
            isStaticActive = false;
            staticReEntryCooldown = cooldownFrames * SUBSTEP_REF_DT;
        }

        /// <summary>
        /// Calculates and updates tire friction forces based on current wheel slip and load conditions.
        /// Called once per solver substep, not once per FixedUpdate, to determine longitudinal and lateral tire forces.
        /// Implementation should update wheel.angularVelocity, frictionForceMagnitude, frictionSlip, and frictionForce.
        /// </summary>
        /// <param name="wc">WheelController instance containing current state: slip data, load, speed, and tire properties</param>
        /// <param name="deltaTime">Substep duration in seconds, roughly Time.fixedDeltaTime divided by the substep count. Derive every rate term from this value, never from Time.fixedDeltaTime.</param>
        /// <remarks>
        /// An implementation has to: integrate wheel.angularVelocity from motor torque, brake torque
        /// and friction; write wc.frictionForceMagnitude in Newtons and wc.frictionSlip normalized,
        /// both X=longitudinal Y=lateral; and write wc.counterTorque for powertrain feedback.
        /// Inputs: wc.frictionSpeed (contact point velocity, X=forward Y=sideways), wc.load,
        /// wc.loadRating, wc.activeFrictionPreset, wc.motorTorque, wc.brakeTorque,
        /// wc.wheel.angularVelocity.
        /// </remarks>
        public abstract void UpdateFriction(WheelController wc, float deltaTime);
    }
}