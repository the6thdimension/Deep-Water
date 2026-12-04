// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.Common.ShiftingOrigin
{
    /// <summary>
    /// Prevents floating point precision errors by shifting all scene objects back toward world origin
    /// when the main camera exceeds the distance threshold.
    /// </summary>
    /// <remarks>
    /// Covers every loaded scene plus DontDestroyOnLoad, so use one instance per game. Components that cache
    /// world-space positions across frames must subscribe to the static OnShift event.
    /// </remarks>
    public class ShiftingOrigin : MonoBehaviour
    {
        public static ShiftingOrigin Instance;

        /// <summary>
        /// Distance from world origin in meters that triggers an origin shift.
        /// Default 500m works well for most scenarios.
        /// </summary>
        public float      distanceThreshold = 500f;

        /// <summary>
        /// Event invoked after the origin shift completes and physics is re-synced.
        /// </summary>
        public UnityEvent onAfterJump       = new();

        /// <summary>
        /// Event invoked before the origin shift begins. Rigidbody sleep thresholds are temporarily set to 0 so no
        /// body can fall asleep while the shift is in progress.
        /// </summary>
        public  UnityEvent                onBeforeJump = new();

        /// <summary>
        /// Raised after the origin shift with the offset that was applied to every object.
        /// Subscribe from components that cache world-space positions across frames.
        /// </summary>
        public static event Action<Vector3> OnShift;

        private Camera                    _cameraMain;
        private Vector3                   _cameraPosition;
        private Transform                 _cameraTransform;
        private ParticleSystem.Particle[] _particles;

        // Rebuilt at the start of every Jump; a jump happens at most once per distanceThreshold of travel.
        private List<Rigidbody>                _cachedRigidbodies       = new List<Rigidbody>();
        private List<float>                    _originalSleepThresholds = new List<float>();
        private List<RigidbodyInterpolation>   _originalInterpolations  = new List<RigidbodyInterpolation>();
        private List<ParticleSystem>           _cachedParticleSystems   = new List<ParticleSystem>();
        private HashSet<Transform>             _roots                   = new HashSet<Transform>();
        private int                            _cameraCheckFrameCounter = 0;

        /// <summary>
        /// Cumulative correction to add to a shifted world position to recover its pre-shift coordinate.
        /// Negation of the summed applied offsets; see OnShift for the per-jump delta.
        /// </summary>
        public Vector3 TotalOffset { get; private set; }


        // Domain reload can be disabled in the Editor; drop subscribers from the previous play session.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            OnShift  = null;
            Instance = null;
        }


        private void Awake()
        {
            Debug.Assert(Instance == null, "Only one ShiftingOrigin script can be present in a scene.");
            Instance = this;

            onBeforeJump.AddListener(BeforeJump);
            onAfterJump.AddListener(AfterJump);
        }


        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }


        private void Start()
        {
            _cameraMain = Camera.main;
            if (_cameraMain != null)
            {
                _cameraTransform = _cameraMain.transform;
            }

            RefreshCaches();
        }


        /// <summary>
        /// Refreshes cached references to Rigidbodies and ParticleSystems.
        /// Call this if new physics objects or particle systems are added to the scene at runtime.
        /// </summary>
        public void RefreshCaches()
        {
            _cachedRigidbodies.Clear();
            _originalSleepThresholds.Clear();
            _originalInterpolations.Clear();
            _cachedParticleSystems.Clear();

            // Cache rigidbodies, keep their original sleepThreshold and interpolation mode
            var rbs = FindObjects<Rigidbody>();
            foreach (var rb in rbs)
            {
                if (rb != null)
                {
                    _cachedRigidbodies.Add(rb);
                    _originalSleepThresholds.Add(rb.sleepThreshold);
                    _originalInterpolations.Add(rb.interpolation);
                }
            }

            var pss = FindObjects<ParticleSystem>();
            _cachedParticleSystems.AddRange(pss);
        }


        private void LateUpdate()
        {
            // Re-poll Camera.main every 60 frames in case the active camera changed
            _cameraCheckFrameCounter++;
            if (_cameraCheckFrameCounter >= 60)
            {
                Camera newCamera = Camera.main;
                if (newCamera != _cameraMain)
                {
                    _cameraMain = newCamera;
                    _cameraTransform = _cameraMain != null ? _cameraMain.transform : null;
                }
                _cameraCheckFrameCounter = 0;
            }

            if (_cameraMain == null)
            {
                return;
            }

            if (_cameraTransform == null)
            {
                return;
            }

            _cameraPosition  = _cameraTransform.position;

            if (_cameraPosition.magnitude > distanceThreshold)
            {
                Jump();
            }
        }


        private static List<T> FindObjects<T>() where T : UnityEngine.Object
        {
#if UNITY_6000_4_OR_NEWER
            return FindObjectsByType<T>(FindObjectsInactive.Include).ToList(); // Not the fastest solution
#else
            return FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None).ToList(); // Not the fastest solution
#endif
        }


        private void BeforeJump()
        {
            for (int i = 0; i < _cachedRigidbodies.Count; i++)
            {
                Rigidbody rb = _cachedRigidbodies[i];
                if (rb == null)
                {
                    continue;
                }

                // sleepThreshold is the energy BELOW which a body may sleep, so 0 is the never-sleep value.
                rb.sleepThreshold = 0f;
                // Interpolation blends between the last two physics poses, which would streak across the shift.
                rb.interpolation = RigidbodyInterpolation.None;
            }
        }


        private void AfterJump()
        {
            for (int i = 0; i < _cachedRigidbodies.Count; i++)
            {
                if (_cachedRigidbodies[i] != null && i < _originalSleepThresholds.Count)
                {
                    _cachedRigidbodies[i].sleepThreshold = _originalSleepThresholds[i];
                }
            }

            Physics.SyncTransforms();

            // Restored after the sync so the interpolation history is re-seeded from the shifted pose.
            for (int i = 0; i < _cachedRigidbodies.Count; i++)
            {
                if (_cachedRigidbodies[i] != null && i < _originalInterpolations.Count)
                {
                    _cachedRigidbodies[i].interpolation = _originalInterpolations[i];
                }
            }
        }


        private void Jump()
        {
            // Rebuilt per jump so runtime-spawned rigidbodies and particle systems are not missed.
            RefreshCaches();

            onBeforeJump.Invoke();

            TotalOffset += _cameraPosition;

            // Root set comes from a scene-independent query so DontDestroyOnLoad objects shift with the world.
            // SceneManager does not enumerate the DDOL scene, and leaving those objects behind runs the shift away.
            _roots.Clear();
            foreach (Transform t in FindObjects<Transform>())
            {
                if (t != null)
                {
                    _roots.Add(t.root);
                }
            }

            foreach (Transform root in _roots)
            {
                if (root != null)
                {
                    root.position -= _cameraPosition;
                }
            }

            // World-space particles are not children of any root, so they move separately.
            for (int pi = 0; pi < _cachedParticleSystems.Count; pi++)
            {
                ParticleSystem ps = _cachedParticleSystems[pi];
                if (ps == null)
                {
                    continue;
                }

                ParticleSystem.MainModule main = ps.main;

                if (main.simulationSpace != ParticleSystemSimulationSpace.World)
                {
                    continue;
                }

                int maxParticles = main.maxParticles;

                if (maxParticles == 0)
                {
                    continue;
                }

                bool wasPlaying = ps.isPlaying;

                if (wasPlaying)
                {
                    ps.Pause();
                }

                if (_particles == null || _particles.Length < maxParticles)
                {
                    _particles = new ParticleSystem.Particle[maxParticles];
                }

                int num = ps.GetParticles(_particles);

                for (int i = 0; i < num; i++)
                {
                    _particles[i].position -= _cameraPosition;
                }

                ps.SetParticles(_particles, num);

                if (wasPlaying)
                {
                    ps.Play();
                }
            }

            onAfterJump.Invoke();
            OnShift?.Invoke(-_cameraPosition);
        }
    }
}

#if UNITY_EDITOR
namespace NWH.Common.ShiftingOrigin
{
    [CustomEditor(typeof(ShiftingOrigin))]
    public class ShiftingOriginEditor : NUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            drawer.Field("distanceThreshold");
            drawer.Field("onBeforeJump");
            drawer.Field("onAfterJump");

            drawer.EndEditor(this);
            return true;
        }
    }
}
#endif