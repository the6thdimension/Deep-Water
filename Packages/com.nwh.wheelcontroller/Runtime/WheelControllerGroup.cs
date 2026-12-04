// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

using System;
using System.Collections.Generic;
using NWH.Common.Vehicles;
using UnityEngine;

namespace NWH.WheelController3D
{
    /// <summary>
    /// Callback interface for per-substep powertrain updates.
    /// Implement this on VehicleController to receive callbacks before each wheel substep.
    /// </summary>
    public interface ISubstepCallback
    {
        /// <summary>
        /// Called before each wheel substep. Use this to run powertrain solver with substep delta time.
        /// The group is provided so the powertrain can step wheels internally for immediate counterTorque.
        /// </summary>
        /// <param name="substepDt">The delta time for this substep.</param>
        /// <param name="group">The rigidbody group containing state and wheel list.</param>
        void OnBeforeSubstep(float substepDt, WheelControllerGroup group);
    }

    /// <summary>
    /// Represents a paired set of wheels for anti-roll bar calculation.
    /// Wheels are automatically paired by similar Z (fore-aft) and opposite X (left-right) positions.
    /// </summary>
    public struct ARBPair
    {
        /// <summary>Left (negative local X) wheel of the pair.</summary>
        public WheelController leftWheel;
        /// <summary>Right (positive local X) wheel of the pair.</summary>
        public WheelController rightWheel;
        /// <summary>Lateral distance between the two wheels, in meters.</summary>
        public float trackWidth;
        /// <summary>Roll angle from the previous substep, used for roll angular velocity.</summary>
        public float prevRollAngle;
        /// <summary>Grounded state of <see cref="leftWheel"/> on the previous substep.</summary>
        public bool prevLeftGrounded;
        /// <summary>Grounded state of <see cref="rightWheel"/> on the previous substep.</summary>
        public bool prevRightGrounded;
        /// <summary>True when the pair was matched and can be processed.</summary>
        public bool isValid;
    }

    /// <summary>
    /// Groups wheels belonging to the same Rigidbody for coordinated physics updates.
    /// Handles force accumulation and state integration during substepping.
    /// </summary>
    public class WheelControllerGroup
    {
        /// <summary>Rigidbody shared by all wheels in this group.</summary>
        public Rigidbody rigidbody;
        /// <summary>Cached Rigidbody state integrated during substepping.</summary>
        public WheelControllerState state = new WheelControllerState();
        /// <summary>Wheels belonging to this group.</summary>
        public List<WheelController> wheels = new List<WheelController>();
        /// <summary>Membership set mirroring <see cref="wheels"/> for fast duplicate checks.</summary>
        public HashSet<WheelController> wheelsSet = new HashSet<WheelController>();

        /// <summary>
        /// Override targetEffectiveRate for this group. Values of zero or less use global rate.
        /// Not set by any built-in system; available to game code for per-vehicle rates.
        /// </summary>
        public float targetEffectiveRateOverride = -1f;

        // Substep force accumulators
        /// <summary>Net force accumulated from all wheels this substep, in world space (N).</summary>
        public Vector3 substepForce;
        /// <summary>Net torque accumulated from all wheels this substep, about the center of mass (Nm).</summary>
        public Vector3 substepTorque;

        /// <summary>
        /// World-space force (N) from outside the wheel solver (aero, buoyancy, lean torque), applied
        /// to the cached state every substep. Held until overwritten, like motorTorque, so the producer
        /// writes it every FixedUpdate; writing before execution order 110 lands it in the same tick's
        /// suspension solve. Do not also push it through Rigidbody.AddForce: EndFrame writes the
        /// integrated velocity back, so it would count twice.
        /// </summary>
        public Vector3 externalForce;
        /// <summary>World-space torque (Nm) about the center of mass. See <see cref="externalForce"/>.</summary>
        public Vector3 externalTorque;

        // Cached per frame in BeginFrame; the substep gravity injection and its EndFrame removal are
        // both gated on it, so a gravity-free body is simulated gravity-free throughout.
        private bool _useGravity = true;

        // ARB pairing
        private ARBPair[] _arbPairs;
        private int _arbPairCount;
        private const float ARB_Z_TOLERANCE = 0.1f;
        private const float ARB_CENTER_THRESHOLD = Vehicle.KINDA_SMALL_NUMBER;
        // Minimum lateral wheel spacing (m) an ARB pair may have. ARB force scales as 1/track^2, so a
        // numerical epsilon here lets a mis-authored rig produce tens of kN of vertical force pair.
        private const float MIN_ARB_TRACK_WIDTH = 0.2f;
        private bool _narrowPairWarned;

        /// <summary>
        /// Optional callback invoked before each substep. Set by VehicleController to run powertrain.
        /// </summary>
        public ISubstepCallback substepCallback;

        /// <summary>
        /// Fired when static friction breaks on any wheel and propagates to all wheels.
        /// </summary>
        public event Action OnStaticFrictionBroke;

        /// <summary>
        /// Fired after each substep completes (EndSubstep has applied accumulated forces and
        /// integrated state). Passes the substep dt. Lets subscribers see per-substep behaviour
        /// that end-of-FixedUpdate snapshots alias away (sub-frame limit cycles).
        /// </summary>
        public event Action<float> OnSubstepComplete;

        /// <summary>
        /// True when rigidbody linear and angular velocity are low enough for all wheels to capture
        /// their static-friction anchor at a consistent pose. Avoids the 4-anchor-mismatch where
        /// wheels enter static across different substeps/poses, leaving residual multi-kN spring
        /// forces that cancel in the sum but net to a slow sideways drift. Set in BeginSubstep.
        /// </summary>
        public bool rigidBodyReadyForStaticEntry;

        /// <summary>
        /// True when any grounded wheel's net drive torque (motor minus slope-hold) exceeds its
        /// brakes. Same condition that makes CheckEarlyWakeConditions break static every substep.
        /// Fresh static entry is blocked while set: an undriven wheel that entered would be broken
        /// again next substep, pulsing force at the substep rate (low-speed creep shake).
        /// </summary>
        public bool groupDriveActive;

        /// <summary>
        /// True when the rig is at rest AND a brake/handbrake is applied: the driver is commanding a
        /// hold, not a launch. Under StaticDriveBreakMode.DemandGated, drive does not break static then,
        /// so the vehicle holds still under handbrake+throttle on a slope. Cleared when the brake releases
        /// or the rig moves, so launches are unaffected. Set in CheckEarlyWakeConditions.
        /// </summary>
        public bool groupHoldIntent;

        // Brake torque (Nm) above which a wheel counts as "braked" for hold-intent. Excludes rolling
        // resistance (wc.brakeTorque already does); real service/handbrake torques are far larger.
        private const float BRAKE_HOLD_THRESHOLD = 1f;

        /// <summary>
        /// True while a dynamic rigidbody sleeps and no wheel torque demands a wake. The manager skips
        /// the whole group so the EndFrame velocity write can't keep the body awake.
        /// </summary>
        public bool isAsleep;

        // Brake torque sampled while the body was last awake. Keep the value latched throughout the
        // sleeping phase so a gradual brake/handbrake release still accumulates into a wake request.
        private float _brakeTorqueBeforeSleep;
        private bool _brakeTorqueSnapshotValid;

        // Synchronized static entry thresholds (m/s, rad/s). Linear bound matches
        // StandardFriction.staticFrictionSpeedThreshold (0.4 m/s); per-substep motion at this speed
        // is ~1 mm, cleaned up by staticFrictionAnchorRelaxRate.
        private const float STATIC_ENTRY_LIN_VEL_SQ = 0.16f;  // (0.4 m/s)^2
        private const float STATIC_ENTRY_ANG_VEL_SQ = 0.25f;  // (0.5 rad/s)^2
        // Heavy vehicles on soft suspension keep oscillating angular velocity for seconds after a
        // landing while linearly at rest. Per-wheel contact-speed already blocks sliding wheels, so
        // once linear velocity stays low for this long allow entry regardless of angular velocity.
        private const float SETTLED_TIME_FOR_ENTRY = 0.05f;
        private float _linearSettledTime;

        // Measure the static-entry settle speed relative to a moving platform (ferry/flatbed) instead
        // of world. Without it the chassis world velocity equals the platform's and static never enters.
        // Reduces to the world-frame gate on static ground; false restores the old behavior.
        private const bool RELATIVIZE_STATIC_ENTRY = true;

        /// <summary>Number of wheels in this group.</summary>
        public int WheelCount => wheels.Count;

        /// <summary>Creates a group bound to the given Rigidbody.</summary>
        public WheelControllerGroup(Rigidbody rb)
        {
            rigidbody = rb;
        }

        /// <summary>
        /// Begin a new FixedUpdate cycle - read state from Rigidbody.
        /// </summary>
        public void BeginFrame()
        {
            state.ReadFromRigidbody(rigidbody);
            _useGravity = rigidbody.useGravity;
        }

        /// <summary>
        /// Decides whether this group is skipped this frame. Wakes a sleeping rigidbody when a
        /// wheel has pending motor torque or brakes have been released since the body was last awake.
        /// </summary>
        public bool EvaluateSleepSkip()
        {
            if (rigidbody == null) return true;
            if (rigidbody.isKinematic) return false;

            int wheelCount = wheels.Count;
            float totalBrakeTorque = 0f;
            bool hasMotorTorque = false;
            for (int i = 0; i < wheelCount; i++)
            {
                WheelController wheel = wheels[i];

                float brakeAbs = wheel.brakeTorque;
                if (brakeAbs < 0f) brakeAbs = -brakeAbs;
                totalBrakeTorque += brakeAbs;

                float motorAbs = wheel.motorTorque;
                if (motorAbs < 0f) motorAbs = -motorAbs;
                if (motorAbs > 0.1f)
                {
                    hasMotorTorque = true;
                }
            }

            if (!rigidbody.IsSleeping())
            {
                _brakeTorqueBeforeSleep = totalBrakeTorque;
                _brakeTorqueSnapshotValid = true;
                return false;
            }

            bool brakesReleased = _brakeTorqueSnapshotValid &&
                                  totalBrakeTorque + BRAKE_HOLD_THRESHOLD < _brakeTorqueBeforeSleep;
            if (hasMotorTorque || brakesReleased)
            {
                rigidbody.WakeUp();
                _brakeTorqueBeforeSleep = totalBrakeTorque;
                _brakeTorqueSnapshotValid = true;
                return false;
            }

            if (!_brakeTorqueSnapshotValid)
            {
                _brakeTorqueBeforeSleep = totalBrakeTorque;
                _brakeTorqueSnapshotValid = true;
            }

            return true;
        }

        /// <summary>
        /// Begin a new substep - reset substep accumulators and wheel stepped flags.
        /// </summary>
        public void BeginSubstep(float substepDt)
        {
            substepForce = Vector3.zero;
            substepTorque = Vector3.zero;

            // Synchronized static entry gate. Linear bound is strict per-substep; angular bound
            // falls back to a rolling settled-window on linear velocity (chassis roll/pitch keeps
            // ringing for seconds after a landing while the vehicle is at rest).
            // Settle gate runs in the platform's frame when the rig rests on one moving body, so a car
            // at rest relative to a ferry/flatbed enters static. referenceVelocity is zero on static ground.
            Vector3 referenceVelocity = RELATIVIZE_STATIC_ENTRY ? ComputeSharedPlatformVelocity() : Vector3.zero;
            Vector3 relVel = state.velocity - referenceVelocity;
            bool linearSettled = relVel.sqrMagnitude < STATIC_ENTRY_LIN_VEL_SQ;
            bool angularSettled = state.angularVelocity.sqrMagnitude < STATIC_ENTRY_ANG_VEL_SQ;
            if (linearSettled)
            {
                // both settled: enter immediately, otherwise accumulate toward the window
                if (angularSettled) _linearSettledTime = SETTLED_TIME_FOR_ENTRY;
                else if (_linearSettledTime < SETTLED_TIME_FOR_ENTRY) _linearSettledTime += substepDt;
            }
            else
            {
                _linearSettledTime = 0f;
            }
            rigidBodyReadyForStaticEntry = linearSettled && _linearSettledTime >= SETTLED_TIME_FOR_ENTRY;

            int wheelCount = wheels.Count;
            for (int i = 0; i < wheelCount; i++)
            {
                wheels[i].steppedThisSubstep = false;
            }
        }

        /// <summary>
        /// Platform velocity for the static-entry gate, or zero unless every grounded wheel rests on the
        /// same moving body (a wheel on static ground or a split across bodies keeps the world-frame gate).
        /// hitRigidbodyVelocity is the platform velocity at each contact point; averaging cancels the
        /// platform-spin term, approximating its velocity at the chassis center.
        /// </summary>
        private Vector3 ComputeSharedPlatformVelocity()
        {
            Rigidbody shared = null;
            Vector3 sum = Vector3.zero;
            int count = 0;
            int wheelCount = wheels.Count;
            for (int i = 0; i < wheelCount; i++)
            {
                WheelController wc = wheels[i];
                if (!wc.isGrounded) continue;

                Rigidbody hitRb = wc.wheelHit.hitRigidbody;
                if (hitRb == null || hitRb == rigidbody) return Vector3.zero;
                if (shared == null) shared = hitRb;
                else if (hitRb != shared) return Vector3.zero;

                sum.x += wc.wheelHit.hitRigidbodyVelocity.x;
                sum.y += wc.wheelHit.hitRigidbodyVelocity.y;
                sum.z += wc.wheelHit.hitRigidbodyVelocity.z;
                count++;
            }

            if (count == 0) return Vector3.zero;
            float inv = 1f / count;
            sum.x *= inv; sum.y *= inv; sum.z *= inv;
            return sum;
        }

        /// <summary>
        /// Accumulate suspension force from a wheel.
        /// </summary>
        public void AccumulateSuspensionForce(Vector3 force, Vector3 applicationPoint)
        {
            substepForce.x += force.x;
            substepForce.y += force.y;
            substepForce.z += force.z;

            float rx = applicationPoint.x - state.worldCenterOfMass.x;
            float ry = applicationPoint.y - state.worldCenterOfMass.y;
            float rz = applicationPoint.z - state.worldCenterOfMass.z;
            substepTorque.x += ry * force.z - rz * force.y;
            substepTorque.y += rz * force.x - rx * force.z;
            substepTorque.z += rx * force.y - ry * force.x;
        }

        /// <summary>
        /// Accumulate friction force from a wheel.
        /// </summary>
        public void AccumulateFrictionForce(Vector3 force, Vector3 contactPoint)
        {
            substepForce.x += force.x;
            substepForce.y += force.y;
            substepForce.z += force.z;

            float rx = contactPoint.x - state.worldCenterOfMass.x;
            float ry = contactPoint.y - state.worldCenterOfMass.y;
            float rz = contactPoint.z - state.worldCenterOfMass.z;
            substepTorque.x += ry * force.z - rz * force.y;
            substepTorque.y += rz * force.x - rx * force.z;
            substepTorque.z += rx * force.y - ry * force.x;
        }

        /// <summary>
        /// End substep - apply accumulated forces to state and integrate.
        /// </summary>
        public void EndSubstep(float substepDt)
        {
            // gravity per substep for correct suspension load
            if (_useGravity)
            {
                Vector3 gravity = WheelControllerManager.Gravity;
                state.velocity.x += gravity.x * substepDt;
                state.velocity.y += gravity.y * substepDt;
                state.velocity.z += gravity.z * substepDt;
            }

            Vector3 force;
            force.x = substepForce.x + externalForce.x;
            force.y = substepForce.y + externalForce.y;
            force.z = substepForce.z + externalForce.z;

            Vector3 torque;
            torque.x = substepTorque.x + externalTorque.x;
            torque.y = substepTorque.y + externalTorque.y;
            torque.z = substepTorque.z + externalTorque.z;

            state.ApplyForce(force, substepDt);
            state.ApplyTorque(torque, substepDt);
            state.IntegrateTransform(substepDt);

            OnSubstepComplete?.Invoke(substepDt);
        }

        /// <summary>
        /// End frame - apply velocity changes to actual Rigidbody.
        /// </summary>
        public void EndFrame()
        {
            if (rigidbody == null) return;
            if (rigidbody.isKinematic) return;

            Vector3 vel = state.velocity;
            if (_useGravity)
            {
                // remove the gravity added during substeps - Unity reapplies it after FixedUpdate
                Vector3 gravity = WheelControllerManager.Gravity;
                float dt = WheelControllerManager.FixedDeltaTime;
                vel.x -= gravity.x * dt;
                vel.y -= gravity.y * dt;
                vel.z -= gravity.z * dt;
            }

            // Gravity removal happens after the substep state's normal constraint clamp. Reapply constraints here so
            // a frozen translation axis does not receive the inverse of one frame's gravity at write-back.
            state.velocity = vel;
            state.EnforceVelocityConstraints();
            rigidbody.linearVelocity = state.velocity;
            rigidbody.angularVelocity = state.angularVelocity;
        }

        /// <summary>
        /// Apply forces to other rigidbodies that wheels contacted.
        /// </summary>
        public void ApplyHitBodyForces()
        {
            int wheelCount = wheels.Count;
            for (int i = 0; i < wheelCount; i++)
            {
                WheelController wheel = wheels[i];

                // Gate on accumulated force, not the last substep's isGrounded: hitRigidbodyForce is the
                // frame mean over the substeps in contact and is zeroed when none were, so gating on
                // grounded drops the whole frame's reaction when the wheel lifts on the final substep.
                // wheelHit.hitRigidbody survives the airborne branch and still names the contacted body.
                Vector3 force = wheel.hitRigidbodyForce;
                if (force.x == 0f && force.y == 0f && force.z == 0f) continue;

                Rigidbody hitRb = wheel.wheelHit.hitRigidbody;
                if (hitRb != null && hitRb != rigidbody)
                {
                    hitRb.AddForceAtPosition(force, wheel.hitRigidbodyForcePosition);
                }
            }
        }

        /// <summary>
        /// Apply wheel transforms to Unity Transform components.
        /// Called once per frame after all substeps - deferred to reduce API calls.
        /// </summary>
        public void ApplyWheelTransforms()
        {
            int wheelCount = wheels.Count;
            for (int i = 0; i < wheelCount; i++)
            {
                wheels[i].ApplyTransforms();
            }
        }

        /// <summary>
        /// Coordinate static friction break across all wheels in this group.
        /// When any grounded wheel breaks out of static friction, all other
        /// grounded wheels in static mode must also break.
        /// </summary>
        public bool CoordinateStaticFrictionBreak()
        {
            int wheelCount = wheels.Count;

            // Check if any grounded wheel broke out of static friction this frame
            bool anyBroke = false;
            for (int i = 0; i < wheelCount; i++)
            {
                WheelController wc = wheels[i];
                if (!wc.isGrounded) continue;

                FrictionBase friction = wc.friction;
                if (friction != null && friction.brokeStaticThisFrame)
                {
                    anyBroke = true;
                    break;
                }
            }

            if (anyBroke)
            {
                // Force all other grounded wheels to break as well
                for (int i = 0; i < wheelCount; i++)
                {
                    WheelController wc = wheels[i];
                    if (!wc.isGrounded) continue;

                    FrictionBase friction = wc.friction;
                    if (friction != null && friction.isStaticActive)
                    {
                        friction.BreakStaticFriction();

                        float radius = wc.wheel.radius;
                        if (radius > Vehicle.KINDA_SMALL_NUMBER)
                        {
                            wc.wheel.angularVelocity = wc.frictionSpeed.x / radius;
                        }
                    }
                }

                OnStaticFrictionBroke?.Invoke();
                return true;
            }

            return false;
        }

        /// <summary>
        /// Force all grounded wheels to exit static friction mode.
        /// </summary>
        public void BreakAllStaticFriction(bool clearFilterHistory = true)
        {
            int wheelCount = wheels.Count;
            for (int i = 0; i < wheelCount; i++)
            {
                WheelController wc = wheels[i];
                if (!wc.isGrounded) continue;

                FrictionBase friction = wc.friction;
                if (friction != null && friction.isStaticActive)
                {
                    // clearFilterHistory for reset/teleport callers; moving-vehicle breaks keep
                    // _prevForce so the first dynamic substep starts from sane data
                    friction.BreakStaticFriction(0, clearFilterHistory: clearFilterHistory);

                    float radius = wc.wheel.radius;
                    if (radius > Vehicle.KINDA_SMALL_NUMBER)
                    {
                        wc.wheel.angularVelocity = wc.frictionSpeed.x / radius;
                    }
                }
            }
        }

        /// <summary>
        /// Clears runtime state on every wheel of the group and drops the group's own settle and drive
        /// latches. Call after a teleport, respawn or any discontinuous change of the body pose -
        /// otherwise spring length and wheel spin still describe the old pose and speed.
        /// </summary>
        public void ResetWheelState()
        {
            int wheelCount = wheels.Count;
            for (int i = 0; i < wheelCount; i++)
            {
                wheels[i].ResetState();
            }

            // reseeds prevRollAngle from the reset spring lengths
            RebuildARBPairs();

            _linearSettledTime = 0f;
            rigidBodyReadyForStaticEntry = false;
            groupDriveActive = false;
            groupHoldIntent = false;
            substepForce = Vector3.zero;
            substepTorque = Vector3.zero;
        }

        /// <summary>
        /// Wakes all wheels if any wheel's motor torque would break static friction, so unpowered
        /// wheels (e.g. front wheels on RWD) wake together with the powered ones.
        /// </summary>
        public void CheckEarlyWakeConditions()
        {
            int wheelCount = wheels.Count;
            bool anyMotorActive = false;

            // Hold-intent pre-scan: is a brake/handbrake applied, and does the group use DemandGated?
            bool anyBraked = false;
            bool demandGated = false;
            for (int i = 0; i < wheelCount; i++)
            {
                WheelController wc = wheels[i];
                if (!wc.isGrounded) continue;
                float brakeAbs = wc.brakeTorque < 0 ? -wc.brakeTorque : wc.brakeTorque;
                if (brakeAbs > BRAKE_HOLD_THRESHOLD) anyBraked = true;
                if (!demandGated && wc.friction is StandardFriction sf
                    && sf.staticDriveBreakMode == StaticDriveBreakMode.DemandGated)
                {
                    demandGated = true;
                }
            }

            // Driver is holding (handbrake/brake at rest), not launching: keep static so the vehicle
            // holds still under handbrake+throttle on a slope. Static doesn't transmit drive, so this
            // is only safe while a brake co-holds; releasing it (or moving) resumes the drive-break.
            groupHoldIntent = demandGated && anyBraked && rigidBodyReadyForStaticEntry;

            if (!groupHoldIntent)
            {
                for (int i = 0; i < wheelCount; i++)
                {
                    WheelController wc = wheels[i];
                    if (!wc.isGrounded) continue;

                    float motorAbs = wc.motorTorque < 0 ? -wc.motorTorque : wc.motorTorque;
                    float brakeAbs = wc.brakeTorque < 0 ? -wc.brakeTorque : wc.brakeTorque;
                    // Rolling resistance holds the wheel like a brake does. Without it the residual
                    // driveline torque left after a stop (inter-axle wind-up, a few Nm) breaks the hold
                    // the moment the brake pedal comes off.
                    float rollingAbs = wc.EffectiveRollingResistanceTorque;
                    if (rollingAbs < 0f) rollingAbs = -rollingAbs;
                    brakeAbs += rollingAbs;

                    // slope-aware: break static only if motor drive exceeds the slope-hold torque
                    float slopeTorqueThreshold = 0f;
                    if (wc.wheelHit.normal.y > 0.01f)
                    {
                        float normalY = wc.wheelHit.normal.y;
                        float sinTheta = Mathf.Sqrt(Mathf.Max(0f, 1f - normalY * normalY));
                        float massPerWheel = state.mass / (wheelCount > 0 ? wheelCount : 1);
                        float gravMag = WheelControllerManager.GravityMagnitude;
                        slopeTorqueThreshold = massPerWheel * gravMag * sinTheta * wc.wheel.radius;
                    }

                    float netDriveTorque = motorAbs - slopeTorqueThreshold;
                    if (netDriveTorque > brakeAbs && netDriveTorque > 0.1f)
                    {
                        anyMotorActive = true;
                        break;
                    }
                }
            }

            groupDriveActive = anyMotorActive;

            if (anyMotorActive)
            {
                // moving-vehicle break: keep _prevForce so the held static force decays through
                // the relaxation filter instead of dropping to zero in one substep
                BreakAllStaticFriction(clearFilterHistory: false);
            }
        }

        /// <summary>
        /// Build anti-roll bar wheel pairs based on position.
        /// Pairs wheels with similar Z (fore-aft) and opposite X (left-right).
        /// Called during registration when wheel count changes.
        /// </summary>
        public void RebuildARBPairs()
        {
            int maxPairs = wheels.Count / 2;
            if (_arbPairs == null || _arbPairs.Length < maxPairs)
            {
                _arbPairs = new ARBPair[Mathf.Max(4, maxPairs)];
            }

            _arbPairCount = 0;

            // Track which wheels are already paired
            HashSet<WheelController> paired = new HashSet<WheelController>();

            int wheelCount = wheels.Count;
            for (int i = 0; i < wheelCount; i++)
            {
                WheelController wcA = wheels[i];
                if (paired.Contains(wcA)) continue;

                // transform read, not the runtime localPosition field: pairs are rebuilt on
                // Register (OnEnable), before Initialize populates the field.
                Vector3 posA = wcA.transform.localPosition;

                // Skip center wheels
                if (WheelMathUtility.Abs(posA.x) < ARB_CENTER_THRESHOLD) continue;

                // Find pair candidate
                for (int j = i + 1; j < wheelCount; j++)
                {
                    WheelController wcB = wheels[j];
                    if (paired.Contains(wcB)) continue;

                    Vector3 posB = wcB.transform.localPosition;

                    // Skip center wheels
                    if (WheelMathUtility.Abs(posB.x) < ARB_CENTER_THRESHOLD) continue;

                    // Check opposite sides
                    if (posA.x * posB.x >= 0) continue;

                    // Check Z proximity
                    if (WheelMathUtility.Abs(posA.z - posB.z) > ARB_Z_TOLERANCE) continue;

                    float trackWidth = WheelMathUtility.Abs(posA.x - posB.x);
                    if (trackWidth < MIN_ARB_TRACK_WIDTH)
                    {
                        if (!_narrowPairWarned)
                        {
                            _narrowPairWarned = true;
                            Debug.LogWarning($"WheelController anti-roll bar: '{wcA.name}' and '{wcB.name}' are " +
                                             $"{trackWidth:F3} m apart laterally, below the {MIN_ARB_TRACK_WIDTH} m " +
                                             "minimum track. The pair is skipped and neither wheel gets an ARB.");
                        }
                        continue;
                    }

                    // Valid pair found
                    WheelController left = posA.x < 0 ? wcA : wcB;
                    WheelController right = posA.x < 0 ? wcB : wcA;

                    // seed roll angle from current travel, otherwise the first damping term
                    // sees the whole angle as a one-substep step change
                    float leftLength = left.isGrounded ? left.spring.length : left.spring.maxLength;
                    float rightLength = right.isGrounded ? right.spring.length : right.spring.maxLength;

                    _arbPairs[_arbPairCount] = new ARBPair
                    {
                        leftWheel = left,
                        rightWheel = right,
                        trackWidth = trackWidth,
                        prevRollAngle = (leftLength - rightLength) / trackWidth,
                        prevLeftGrounded = left.isGrounded,
                        prevRightGrounded = right.isGrounded,
                        isValid = true
                    };
                    _arbPairCount++;

                    paired.Add(wcA);
                    paired.Add(wcB);
                    break;
                }
            }
        }

        /// <summary>
        /// Axle coupling for all wheel pairs: anti-roll bar plus geometric roll-center load transfer.
        /// Called once per substep after all wheels have updated spring and friction data.
        /// </summary>
        public void CalculateARB(float substepDt)
        {
            // Per-substep accumulators, consumed by TickSuspension next substep. Cleared for every
            // wheel so a wheel that lost its pair does not keep a stale transfer.
            int groupWheelCount = wheels.Count;
            for (int i = 0; i < groupWheelCount; i++)
            {
                wheels[i].axleLoadTransfer = 0f;
            }

            if (_arbPairs == null || _arbPairCount == 0) return;

            // Cache body up vector once per substep - inline rotation * (0,1,0)
            Quaternion q = state.rotation;
            float upX = 2f * (q.x * q.y - q.w * q.z);
            float upY = 1f - 2f * (q.x * q.x + q.z * q.z);
            float upZ = 2f * (q.y * q.z + q.w * q.x);

            for (int i = 0; i < _arbPairCount; i++)
            {
                ref ARBPair pair = ref _arbPairs[i];
                if (!pair.isValid) continue;

                WheelController left = pair.leftWheel;
                WheelController right = pair.rightWheel;

                if (pair.trackWidth < MIN_ARB_TRACK_WIDTH) continue;

                // Roll angle and derivative update before any early-out, so a pair resuming after a skip
                // doesn't differentiate the whole accumulated change over one substep. Airborne travel
                // substitutes maxLength, a step at lift-off and touchdown, so the derivative is reseeded
                // whenever grounded state changes.
                float leftLength = left.isGrounded ? left.spring.length : left.spring.maxLength;
                float rightLength = right.isGrounded ? right.spring.length : right.spring.maxLength;
                float rollAngle = (leftLength - rightLength) / pair.trackWidth;

                if (left.isGrounded != pair.prevLeftGrounded || right.isGrounded != pair.prevRightGrounded)
                {
                    pair.prevRollAngle = rollAngle;
                    pair.prevLeftGrounded = left.isGrounded;
                    pair.prevRightGrounded = right.isGrounded;
                }

                float rollAngularVelocity = (rollAngle - pair.prevRollAngle) / substepDt;
                pair.prevRollAngle = rollAngle;

                // At least one wheel must be grounded
                if (!left.isGrounded && !right.isGrounded) continue;

                // Geometric load transfer: the share of lateral force reacting through the links
                // at roll-center height reaches the wheels instantly, without waiting for body roll.
                // Positive Fy points right, so a right turn loads the left (outside) wheel.
                float geometricRollMoment = 0f;
                if (left.isGrounded && left.rollCenterHeight > 0.001f)
                {
                    geometricRollMoment += left.frictionForceMagnitude.y * left.rollCenterHeight;
                }

                if (right.isGrounded && right.rollCenterHeight > 0.001f)
                {
                    geometricRollMoment += right.frictionForceMagnitude.y * right.rollCenterHeight;
                }

                if (geometricRollMoment != 0f)
                {
                    float geometricTransfer = geometricRollMoment / pair.trackWidth;
                    left.axleLoadTransfer += geometricTransfer;
                    right.axleLoadTransfer -= geometricTransfer;
                }

                // Get effective stiffness/damping (average or use non-zero)
                float stiffness = GetEffectiveARBValue(left.arbStiffness, right.arbStiffness);
                float damping = GetEffectiveARBValue(left.arbDamping, right.arbDamping);

                if (stiffness <= 0f) continue;

                // Clamp velocity to prevent spikes
                rollAngularVelocity = rollAngularVelocity < -2f ? -2f : (rollAngularVelocity > 2f ? 2f : rollAngularVelocity);

                // Spring + damper torque, positive resists roll. Each half gets its own implicit
                // correction (k*dt^2/I spring, c*dt/I damper), both dimensionless, so delivered torque
                // doesn't move with substep count or roll inertia. Roll inertia is about forward/Z.
                float effectiveInertia = state.inertiaTensor.z;
                if (effectiveInertia < 1f)
                    effectiveInertia = state.mass * pair.trackWidth * pair.trackWidth * 0.25f;
                float invInertia = 1f / effectiveInertia;

                float springTorque = rollAngle * stiffness / (1f + stiffness * substepDt * substepDt * invInertia);
                float damperTorque = rollAngularVelocity * damping / (1f + damping * substepDt * invInertia);
                float arbTorque = springTorque + damperTorque;

                // One arm at full droop can only react against its droop stop, so the bar can transmit
                // no more than the unsprung weight on that arm. Without the bound the airborne wheel
                // pays nothing (TickSuspension zeroes its load) and the axle gains phantom tyre load.
                if (left.isGrounded != right.isGrounded)
                {
                    WheelController airborne = left.isGrounded ? right : left;
                    float maxTorque = airborne.wheel.mass * WheelControllerManager.GravityMagnitude * pair.trackWidth;
                    if (arbTorque > maxTorque) arbTorque = maxTorque;
                    else if (arbTorque < -maxTorque) arbTorque = -maxTorque;
                }

                // ARB as an equal-and-opposite vertical force pair at the wheel positions: same
                // net roll moment as a pure body torque, but the load transfer now reaches the
                // wheels. Positive rollAngle = right side compressed = right wheel gains load.
                float arbForce = arbTorque / pair.trackWidth;

                Vector3 pairForce;
                pairForce.x = upX * arbForce;
                pairForce.y = upY * arbForce;
                pairForce.z = upZ * arbForce;
                AccumulateSuspensionForce(pairForce, right.wheelWorldPosition);
                pairForce.x = -pairForce.x;
                pairForce.y = -pairForce.y;
                pairForce.z = -pairForce.z;
                AccumulateSuspensionForce(pairForce, left.wheelWorldPosition);

                right.axleLoadTransfer += arbForce;
                left.axleLoadTransfer -= arbForce;
            }
        }

        /// <summary>
        /// Get effective value for ARB parameter from wheel pair.
        /// Uses average if both non-zero, otherwise uses the non-zero value.
        /// </summary>
        private static float GetEffectiveARBValue(float a, float b)
        {
            if (a > 0f && b > 0f) return (a + b) * 0.5f;
            return a > 0f ? a : b;
        }

        /// <summary>
        /// Add a wheel to the group and rebuild ARB pairs.
        /// </summary>
        /// <param name="wheel">Wheel to add.</param>
        public void Register(WheelController wheel)
        {
            if (wheelsSet.Add(wheel))
            {
                wheels.Add(wheel);
                RefreshWheelCounts();
                RebuildARBPairs();
            }
        }

        /// <summary>
        /// Remove a wheel from the group and rebuild ARB pairs.
        /// </summary>
        /// <param name="wheel">Wheel to remove.</param>
        public void Deregister(WheelController wheel)
        {
            if (wheelsSet.Remove(wheel))
            {
                wheels.Remove(wheel);
                RefreshWheelCounts();
                RebuildARBPairs();
            }
        }


        private void RefreshWheelCounts()
        {
            int wheelCount = wheels.Count;
            for (int i = 0; i < wheelCount; i++)
            {
                wheels[i].RefreshRegisteredWheelCount(wheelCount);
            }
        }
    }
}
