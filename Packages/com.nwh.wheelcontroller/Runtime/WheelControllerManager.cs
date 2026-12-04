// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace NWH.WheelController3D
{
    /// <summary>
    /// Centralized physics manager for high-frequency wheel substepping.
    /// Runs N substeps per FixedUpdate to improve wheel physics stability.
    /// </summary>
    [DefaultExecutionOrder(110)]
    public class WheelControllerManager : MonoBehaviour
    {
        private static WheelControllerManager _instance;
        private static bool _isQuitting;

        /// <summary>
        /// Singleton instance. Auto-creates if not present.
        /// </summary>
        public static WheelControllerManager Instance
        {
            get
            {
                if (_isQuitting) return null;

                if (_instance == null)
                {
                    _instance = FindAnyObjectByType<WheelControllerManager>();
                    if (_instance == null)
                    {
                        GameObject go = new GameObject("WheelControllerManager");
                        _instance = go.AddComponent<WheelControllerManager>();
                        DontDestroyOnLoad(go);
                    }
                }
                return _instance;
            }
        }

        /// <summary>
        /// Target effective physics rate in Hz. The substep count rounds up and is clamped to 1..8, so
        /// the target is met until it would need more than eight substeps and is capped from there on.
        /// 200 Hz at 50 Hz physics = 4 substeps (200 Hz); at 60 Hz physics = 4 substeps (240 Hz).
        /// The eight-substep clamp puts the ceiling at 400 Hz on 50 Hz physics; higher targets are
        /// accepted but not reached.
        /// </summary>
        [Tooltip("Target effective physics rate. Substeps are auto-calculated from fixedDeltaTime, " +
                 "rounding up, and clamped to 8 - that caps the effective rate at 400 Hz on 50 Hz physics.")]
        public float targetEffectiveRate = 200f;

        /// <summary>
        /// Current number of substeps (computed from targetEffectiveRate and fixedDeltaTime). Substep
        /// count is per group, so outside the substep loop this holds the last group's value.
        /// </summary>
        [NonSerialized] public int substepCount = 4;

        // Ceiling on a single substep dt. The wheel and the body integrate with the same dt, so the
        // count carries the bound rather than each side clamping locally.
        private const float MAX_SUBSTEP_DT = 0.05f;
        private const int MAX_SUBSTEP_COUNT = 8;

        /// <summary>
        /// Global physics tick counter for synchronization.
        /// </summary>
        public static int physicsFrameCount;

        /// <summary>
        /// Current substep index within the current FixedUpdate (0 to substepCount-1).
        /// </summary>
        public static int currentSubstep;

        /// <summary>
        /// Current substep delta time. Valid only inside the substep loop; substep count is per group,
        /// so outside the loop this holds whatever the last group used.
        /// </summary>
        public static float substepDeltaTime;

        /// <summary>
        /// Frame physics timestep (cached Time.fixedDeltaTime).
        /// </summary>
        public static float FixedDeltaTime;

        /// <summary>
        /// Physics.gravity cached for the current FixedUpdate. Constant within a tick, so wheels read
        /// this instead of the native property to skip a per-wheel-per-substep read and magnitude sqrt.
        /// </summary>
        public static Vector3 Gravity;

        /// <summary>
        /// Magnitude of <see cref="Gravity"/>, cached per FixedUpdate.
        /// </summary>
        public static float GravityMagnitude;

        // Double, because a float physics clock stops resolving one 60 Hz step past ~72 h of
        // continuous play and the tick counter would then advance at roughly half rate.
        private static double _lastFixedTime;

        // Rigidbody groups indexed by Rigidbody instance ID
        private Dictionary<Rigidbody, WheelControllerGroup> _rigidbodyGroups = new Dictionary<Rigidbody, WheelControllerGroup>();
        private List<WheelControllerGroup> _activeGroups = new List<WheelControllerGroup>();
        private List<WheelControllerGroup> _steppingGroups = new List<WheelControllerGroup>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            physicsFrameCount = 0;
            currentSubstep = 0;
            substepDeltaTime = 0f;
            FixedDeltaTime = 0f;
            Gravity = Physics.gravity;
            GravityMagnitude = Gravity.magnitude;
            _lastFixedTime = 0d;
            _instance = null;
            _isQuitting = false;
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Debug.LogWarning(
                    $"Ignoring duplicate {nameof(WheelControllerManager)} on '{name}'. " +
                    $"The active manager on '{_instance.name}' remains authoritative.",
                    this);
                Destroy(this);
                return;
            }
            _instance = this;
        }

        private void OnApplicationQuit()
        {
            _isQuitting = true;
        }

        private void OnDestroy()
        {
            if (_instance != this)
            {
                _rigidbodyGroups.Clear();
                _activeGroups.Clear();
                _steppingGroups.Clear();
                return;
            }

            _instance = null;

            // A scene-authored manager is destroyed when its scene unloads, but its wheels can live
            // on under DontDestroyOnLoad. Move their groups intact to a dedicated persistent manager
            // so suspension, friction and callback state continue on the next physics tick.
            if (!_isQuitting && Application.isPlaying && _activeGroups.Count > 0)
            {
                GameObject replacementObject = new GameObject("WheelControllerManager");
                replacementObject.SetActive(false);

                WheelControllerManager replacement = replacementObject.AddComponent<WheelControllerManager>();
                replacement.targetEffectiveRate = targetEffectiveRate;
                replacement._rigidbodyGroups = _rigidbodyGroups;
                replacement._activeGroups = _activeGroups;

                _rigidbodyGroups = new Dictionary<Rigidbody, WheelControllerGroup>();
                _activeGroups = new List<WheelControllerGroup>();

                _instance = replacement;
                DontDestroyOnLoad(replacementObject);
                replacementObject.SetActive(true);
            }

            _rigidbodyGroups.Clear();
            _activeGroups.Clear();
            _steppingGroups.Clear();
        }


        /// <summary>
        /// Substep count for a target effective rate and frame timestep. Rounds up so the substep dt
        /// never exceeds 1/targetRate, then raises the count further until the substep dt is within the
        /// integrator's ceiling. Bounded to 1..8.
        /// </summary>
        public static int CalculateSubstepCount(float targetRate, float fixedDt)
        {
            if (fixedDt <= 0f) return 1;

            // tolerance so an exact-integer ratio does not round up a whole substep on float error
            int count = Mathf.CeilToInt(targetRate * fixedDt - 0.001f);

            int dtCeilingCount = Mathf.CeilToInt(fixedDt / MAX_SUBSTEP_DT);
            if (count < dtCeilingCount) count = dtCeilingCount;

            return Mathf.Clamp(count, 1, MAX_SUBSTEP_COUNT);
        }

        private void FixedUpdate()
        {
            // once per physics tick
            if (Time.fixedTimeAsDouble != _lastFixedTime)
            {
                physicsFrameCount++;
                _lastFixedTime = Time.fixedTimeAsDouble;
            }

            // cache gravity for the tick; constant within a FixedUpdate
            Gravity = Physics.gravity;
            GravityMagnitude = Gravity.magnitude;

            if (_activeGroups.Count == 0)
            {
                return;
            }

            float fixedDt = Time.fixedDeltaTime;
            FixedDeltaTime = fixedDt;

            // Iterate a snapshot. The substep callback runs game code, and anything that disables the
            // last WheelController of a group removes that group from _activeGroups mid-loop.
            _steppingGroups.Clear();
            _steppingGroups.AddRange(_activeGroups);
            int groupCount = _steppingGroups.Count;

            // READ PHASE
            for (int g = 0; g < groupCount; g++)
            {
                WheelControllerGroup readGroup = _steppingGroups[g];
                readGroup.isAsleep = readGroup.EvaluateSleepSkip();
                if (!readGroup.isAsleep)
                {
                    readGroup.BeginFrame();
                }
            }

            // PER-GROUP SUBSTEP LOOP - each group can have different substep count
            for (int g = 0; g < groupCount; g++)
            {
                WheelControllerGroup group = _steppingGroups[g];
                if (group.isAsleep) continue;

                // adaptive substep count, per group
                float effectiveRate = group.targetEffectiveRateOverride > 0f
                    ? group.targetEffectiveRateOverride
                    : targetEffectiveRate;
                int groupSubstepCount = CalculateSubstepCount(effectiveRate, fixedDt);
                float groupSubstepDt = fixedDt / groupSubstepCount;

                // mirror into globals (holds last group's values)
                substepCount = groupSubstepCount;
                substepDeltaTime = groupSubstepDt;

                for (int substep = 0; substep < groupSubstepCount; substep++)
                {
                    currentSubstep = substep;
                    group.BeginSubstep(groupSubstepDt);

                    // wake all wheels if any has motor torque, before stepping
                    group.CheckEarlyWakeConditions();

                    // runs before wheels; may step them internally for fresh counterTorque
                    group.substepCallback?.OnBeforeSubstep(groupSubstepDt, group);

                    // Step all wheels in this group
                    int wheelCount = group.WheelCount;
                    for (int w = 0; w < wheelCount; w++)
                    {
                        WheelController wc = group.wheels[w];

                        // skip if Powertrain already stepped it this substep
                        if (wc.steppedThisSubstep)
                        {
                            continue;
                        }

                        wc.SubStep(groupSubstepDt, group.state, group);
                    }

                    // after all wheels stepped
                    group.CoordinateStaticFrictionBreak();

                    // ARB needs fresh spring data from all wheels
                    group.CalculateARB(groupSubstepDt);

                    // integrate state
                    group.EndSubstep(groupSubstepDt);
                }
            }

            // WRITE PHASE - a group emptied mid-loop still runs, or the substep gravity injected into
            // its state is never taken back out of the Rigidbody
            for (int g = 0; g < groupCount; g++)
            {
                WheelControllerGroup group = _steppingGroups[g];
                if (group.isAsleep) continue;
                group.EndFrame();
                group.ApplyWheelTransforms();
                group.ApplyHitBodyForces();
            }

            _steppingGroups.Clear();
        }

        /// <summary>
        /// Register a wheel with the physics manager.
        /// </summary>
        public void Register(WheelController wheel)
        {
            if (wheel == null || wheel.targetRigidbody == null) return;

            Rigidbody rb = wheel.targetRigidbody;

            _rigidbodyGroups.TryGetValue(rb, out WheelControllerGroup group);

            WheelControllerGroup previousGroup = wheel.rigidbodyGroup;
            if (previousGroup != null && !ReferenceEquals(previousGroup, group))
            {
                if (!OwnsGroup(previousGroup))
                {
                    Debug.LogWarning(
                        $"Could not register '{wheel.name}' with '{name}' because it belongs to another manager.",
                        wheel);
                    return;
                }

                RemoveWheelFromGroup(wheel, previousGroup);
            }

            if (group == null)
            {
                group = new WheelControllerGroup(rb);
                _rigidbodyGroups[rb] = group;
                _activeGroups.Add(group);
            }

            group.Register(wheel);
            wheel.rigidbodyGroup = group;
        }

        /// <summary>
        /// Deregister a wheel from the physics manager.
        /// </summary>
        public void Deregister(WheelController wheel)
        {
            if (wheel == null) return;

            // the group the wheel actually registered with; targetRigidbody can change after Register
            WheelControllerGroup group = wheel.rigidbodyGroup;
            if (group == null) return;

            // Do not let a stale/foreign group remove this manager's dictionary entry for the same body.
            if (!OwnsGroup(group)) return;

            RemoveWheelFromGroup(wheel, group);
        }


        private bool OwnsGroup(WheelControllerGroup group)
        {
            return group != null && _activeGroups.Contains(group);
        }


        private void RemoveWheelFromGroup(WheelController wheel, WheelControllerGroup group)
        {
            group.Deregister(wheel);
            if (ReferenceEquals(wheel.rigidbodyGroup, group))
            {
                wheel.rigidbodyGroup = null;
            }

            // Remove empty groups
            if (group.WheelCount == 0)
            {
                if (_rigidbodyGroups.TryGetValue(group.rigidbody, out WheelControllerGroup registeredGroup) &&
                    ReferenceEquals(registeredGroup, group))
                {
                    _rigidbodyGroups.Remove(group.rigidbody);
                }
                _activeGroups.Remove(group);
            }
        }

        /// <summary>
        /// Get the rigidbody group for a specific rigidbody.
        /// </summary>
        public WheelControllerGroup GetGroup(Rigidbody rb)
        {
            if (rb == null) return null;
            _rigidbodyGroups.TryGetValue(rb, out WheelControllerGroup group);
            return group;
        }

        /// <summary>
        /// Force static friction break on all wheels of a rigidbody group. One wheel waking has to
        /// wake the rest, and a trailer has to wake with the towing vehicle.
        /// </summary>
        public void BreakAllStaticFriction(Rigidbody rb, bool clearFilterHistory = true)
        {
            var group = GetGroup(rb);
            group?.BreakAllStaticFriction(clearFilterHistory);
        }

        /// <summary>
        /// Clear runtime wheel state on all wheels of a rigidbody group - spring travel, wheel spin,
        /// load and contact state. Call after a teleport or respawn, otherwise the wheels still carry
        /// the pose and the spin from before the jump.
        /// </summary>
        public void ResetWheelState(Rigidbody rb)
        {
            GetGroup(rb)?.ResetWheelState();
        }
    }
}

#if UNITY_EDITOR
namespace NWH.WheelController3D
{
    using UnityEditor;
    using NWH.NUI;

    [CustomEditor(typeof(WheelControllerManager))]
    [CanEditMultipleObjects]
    public class WheelControllerManagerEditor : WheelController3DNUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            WheelControllerManager manager = (WheelControllerManager)target;

            // Get runtime stats via reflection
            int groupCount = manager.GetType()
                .GetField("_activeGroups", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                ?.GetValue(manager) is List<WheelControllerGroup> groups ? groups.Count : 0;

            float physicsRate = Time.fixedDeltaTime > 0 ? 1f / Time.fixedDeltaTime : 50f;
            int computedSubsteps = WheelControllerManager.CalculateSubstepCount(manager.targetEffectiveRate, Time.fixedDeltaTime);
            float effectiveRate = physicsRate * computedSubsteps;

            drawer.BeginSubsection("Configuration");
            drawer.Field("targetEffectiveRate", true, "Hz");
            drawer.EndSubsection();

            drawer.BeginSubsection("Runtime Status");
            drawer.Label($"Active Groups: {groupCount}");
            drawer.Label($"Physics Rate: {physicsRate:F0} Hz");
            drawer.Label($"Substeps: {computedSubsteps}");
            drawer.Label($"Effective Rate: {effectiveRate:F0} Hz");
            drawer.EndSubsection();

            drawer.EndEditor(this);
            return true;
        }
    }
}
#endif
