// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using System.Collections;
using System.Collections.Generic;
using NWH.Common.ShiftingOrigin;
using NWH.VehiclePhysics2.GroundDetection;
using NWH.VehiclePhysics2.Powertrain;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Effects
{
    /// <summary>
    /// Manages per-wheel skidmark generation, appearance, and lifetime for the vehicle.
    /// </summary>
    [Serializable]
    public partial class SkidmarkManager : Effect
    {
        /// <summary>
        /// Material used when the current surface has no skidmark material assigned or the surface is null.
        /// </summary>
        [Tooltip("Material that will be used if no material is assigned to current surface or current surface is null.")]
        public Material fallbackMaterial;

        /// <summary>
        /// Higher value gives darker skidmarks for the same slip.
        /// </summary>
        [Range(0, 5)]
        [Tooltip("Higher value will give darker skidmarks for the same slip.")]
        public float globalSkidmarkIntensity = 1.0f;

        /// <summary>
        /// Height above ground at which skidmarks are drawn.
        /// </summary>
        [Tooltip("Height above ground at which skidmarks will be drawn.")]
        public float groundOffset = 0.02f;

        /// <summary>
        /// Below this skidmark alpha the skidmark mesh is not generated.
        /// </summary>
        [Tooltip("When the skidmark alpha value is below this value, skidmark mesh will not be generated.")]
        public float lowerIntensityThreshold = 0.01f;

        /// <summary>
        /// Max skidmark texture alpha.
        /// </summary>
        [Range(0, 1)]
        [Tooltip("Max skidmark texture alpha.")]
        public float maxSkidmarkAlpha = 1.0f;

        /// <summary>
        /// How fast the skidmark fades in/out. Higher is faster, 10-20 is a good range.
        /// </summary>
        [Tooltip("Controls how fast the skidmark fades in/out. Higher = faster response. 10-20 is good.")]
        public float intensitySmoothing = 15f;

        /// <summary>
        /// Total skidmark mesh triangles per wheel before the oldest section is destroyed.
        /// </summary>
        [Tooltip("Total number of skidmark mesh triangles per wheel before the oldest skidmark section gets destroyed.")]
        public int maxTotalTris = 1440;

        /// <summary>
        /// Triangles drawn per section before the mesh is saved and a new one is generated.
        /// </summary>
        [Tooltip("Number of triangles that will be drawn per one section, before mesh is saved and new one is generated.")]
        public int maxTrisPerSection = 300;

        /// <summary>
        /// Distance from the last skidmark section needed to generate a new one.
        /// </summary>
        [Tooltip("Distance from the last skidmark section needed to generate a new one.")]
        public float minDistance = 0.12f;

        /// <summary>
        /// Length in meters over which the skidmark texture tiles along the mark.
        /// </summary>
        [Tooltip("Length in meters over which the skidmark texture tiles along the mark.")]
        public float textureLengthMeters = 1.0f;

        /// <summary>
        /// Cheap shading path for URP Low / mobile - no specular, procedural relief or breakup.
        /// </summary>
        [Tooltip("Cheap shading path for low-end/mobile. Disables specular, procedural relief and breakup.")]
        public bool simplifiedShading = false;

        /// <summary>
        /// Game object that contains all the skidmark objects.
        /// </summary>
        [Tooltip("Game object that contains all the skidmark objects.")]
        public GameObject skidmarkContainer;

        /// <summary>
        /// Skidmarks are deleted when their distance from the parent vehicle exceeds this.
        /// </summary>
        [Tooltip("Skidmarks get deleted when the distance from the parent vehicle is higher than this.")]
        public float skidmarkDestroyDistance = 100f;

        /// <summary>
        /// Time after which the skidmark is destroyed. Set to 0 to disable.
        /// </summary>
        [Tooltip("Time after which the skidmark will get destroyed. Set to 0 to disable.")]
        public float skidmarkDestroyTime;

        private int                     _prevWheelCount;
        private bool                    _missingPresetLogged;
        private List<SkidmarkGenerator> _skidmarkGenerators = new();
        private Coroutine               _updateCoroutine;
        private float                   _effectiveDestroyDistance;
        private int                     _effectiveMaxTotalTris;

        /// <summary>
        /// Destroy distance the generators run with. Floored at the length of a full section so a
        /// section cannot be culled while it is still being drawn.
        /// </summary>
        public float EffectiveSkidmarkDestroyDistance
        {
            get { return _effectiveDestroyDistance; }
        }

        /// <summary>
        /// Triangle budget the generators run with. Floored at two sections so trimming cannot delete
        /// the section currently being written.
        /// </summary>
        public int EffectiveMaxTotalTris
        {
            get { return _effectiveMaxTotalTris; }
        }


        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                InitializeSkidmarks();

                // paired with the -= in VC_Disable; the -= here also makes a repeated enable idempotent
                ShiftingOrigin.OnShift -= OnOriginShift;
                ShiftingOrigin.OnShift += OnOriginShift;

                _updateCoroutine = vehicleController.StartCoroutine(SkidmarkUpdateCoroutine());
                return true;
            }
            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                ShiftingOrigin.OnShift -= OnOriginShift;

                if (_updateCoroutine != null)
                {
                    vehicleController.StopCoroutine(_updateCoroutine);
                    _updateCoroutine = null;
                }
                FinalizeGenerators();
                return true;
            }
            return false;
        }


        /// <summary>
        /// Offsets the generators' cached world-space positions after an origin shift.
        /// NWH.Common.ShiftingOrigin passes the delta already applied to every root, so it is added.
        /// </summary>
        private void OnOriginShift(Vector3 offset)
        {
            for (int i = 0; i < _skidmarkGenerators.Count; i++)
            {
                _skidmarkGenerators[i].ApplyOriginShift(offset);
            }
        }


        private void InitializeSkidmarks()
        {
            if (!vehicleController.groundDetection.groundDetectionPreset)
            {
                // init is retried each tick while the preset is missing, so warn only on the first failure
                if (!_missingPresetLogged)
                {
                    Debug.LogWarning($"SkidmarkManager: No GroundDetectionPreset on {vehicleController.name}");
                    _missingPresetLogged = true;
                }
                return;
            }

            _missingPresetLogged = false;

            if (!skidmarkContainer)
            {
                skidmarkContainer = GameObject.Find("SkidContainer");
                if (!skidmarkContainer)
                {
                    // Not marked static: the container carries no Renderer of its own, and it is a
                    // scene root, so ShiftingOrigin translates it on every origin shift. The meshes
                    // live on the per-section objects SkidmarkGenerator spawns and destroys.
                    skidmarkContainer = new GameObject("SkidContainer");
                }
            }

            SurfacePreset fallbackSurfacePreset =
                vehicleController.groundDetection.groundDetectionPreset.fallbackSurfacePreset;
            if (fallbackSurfacePreset && fallbackSurfacePreset.skidmarkMaterial)
            {
                // Prefer the preset material when available, but keep an explicitly assigned fallback if the
                // optional preset link or its skidmark material is missing.
                fallbackMaterial = fallbackSurfacePreset.skidmarkMaterial;
            }

            // Clamped into runtime values the generators read, leaving the serialized fields showing
            // what the user typed. Computed before the generators so the first section uses them too.
            float minPersistentDistance = maxTrisPerSection * minDistance * 0.75f;
            _effectiveDestroyDistance = Mathf.Max(skidmarkDestroyDistance, minPersistentDistance);
            _effectiveMaxTotalTris    = Mathf.Max(maxTotalTris, maxTrisPerSection * 2 + 1);

            FinalizeGenerators();
            _skidmarkGenerators = new List<SkidmarkGenerator>();
            for (int i = 0; i < vehicleController.powertrain.wheelCount; i++)
            {
                WheelComponent    wheelComponent    = vehicleController.powertrain.wheels[i];
                SkidmarkGenerator skidmarkGenerator = new();
                skidmarkGenerator.Initialize(this, wheelComponent);
                _skidmarkGenerators.Add(skidmarkGenerator);
            }

            _prevWheelCount = vehicleController.powertrain.wheelCount;
        }


        private void FinalizeGenerators()
        {
            if (_skidmarkGenerators == null)
            {
                return;
            }

            for (int i = 0; i < _skidmarkGenerators.Count; i++)
            {
                _skidmarkGenerators[i]?.FinalizeCurrentSection();
            }
        }


        /// <summary>
        /// Per-tick loop that computes slip-based intensity per wheel and drives each generator.
        /// </summary>
        public IEnumerator SkidmarkUpdateCoroutine()
        {
            const float tickInterval = 0.02f;
            const float maxTickDt    = 0.1f;

            WaitForSeconds waitObj  = new WaitForSeconds(tickInterval);
            float          prevTime = Time.time;

            while (true)
            {
                yield return waitObj;

                // WaitForSeconds resumes on a frame boundary, so the real interval is a frame multiple
                // of tickInterval, not tickInterval. Clamped so a hitch cannot stretch one quad.
                float now = Time.time;
                float dt  = Mathf.Min(now - prevTime, maxTickDt);
                prevTime = now;

                if (!IsActive || !vehicleController.groundDetection.state.isEnabled)
                {
                    continue;
                }

                if (_prevWheelCount != vehicleController.powertrain.wheelCount ||
                    _skidmarkGenerators.Count != vehicleController.powertrain.wheelCount)
                {
                    InitializeSkidmarks();
                }

                _prevWheelCount = vehicleController.powertrain.wheelCount;

                // Bound by the shorter list: an init that bailed leaves the generator count stale.
                int n = Mathf.Min(_skidmarkGenerators.Count, vehicleController.powertrain.wheels.Count);
                for (int i = 0; i < n; i++)
                {
                    WheelComponent wheelComponent = vehicleController.powertrain.wheels[i];
                    if (wheelComponent == null || wheelComponent.wheelController == null)
                    {
                        _skidmarkGenerators[i].Update(-1, 0f, dt);
                        continue;
                    }

                    SurfacePreset  surfacePreset  = wheelComponent.surfacePreset;
                    float          intensity      = 0f;

                    if (surfacePreset && surfacePreset.drawSkidmarks)
                    {
                        float latFactor = Mathf.Max(0, wheelComponent.wheelController.normalizedSlip.y - vehicleController.lateralSlipThreshold);
                        float lonFactor = Mathf.Max(0, wheelComponent.wheelController.normalizedSlip.x - vehicleController.longitudinalSlipThreshold);

                        float slipIntensity = latFactor + lonFactor;

                        // loadRating divides here. Same floor the friction and tyre wear paths apply.
                        float loadRating  = wheelComponent.wheelController.loadRating > 0.1f ? wheelComponent.wheelController.loadRating : 0.1f;
                        float weightCoeff = Mathf.Clamp(wheelComponent.wheelController.load * 3f / loadRating, 0f, 1f);
                        
                        slipIntensity *= wheelComponent.surfacePreset.slipFactor * weightCoeff;

                        intensity = Mathf.Clamp(wheelComponent.surfacePreset.skidmarkBaseIntensity + slipIntensity, 0f, 1f);
                        intensity *= globalSkidmarkIntensity;
                        intensity =  Mathf.Clamp(intensity, 0f, maxSkidmarkAlpha);
                    }

                    // generator smooths (Lerp) toward this intensity
                    _skidmarkGenerators[i].Update(wheelComponent.surfaceMapIndex, intensity, dt);
                }
            }
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Effects
{
    [CustomPropertyDrawer(typeof(SkidmarkManager))]
    public partial class SkidmarkManagerDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label)) return false;

            drawer.BeginSubsection("References");
            drawer.Field("skidmarkContainer");
            drawer.Field("fallbackMaterial");
            drawer.Info("Container is found or created on enable when left empty. The ground detection preset's " +
                        "fallback material wins over an assigned one when it is present.");
            drawer.EndSubsection();

            drawer.BeginSubsection("Geometry");
            drawer.Field("minDistance",  true, "m");
            drawer.Field("groundOffset", true, "m");
            drawer.Field("textureLengthMeters", true, "m");
            drawer.EndSubsection();

            drawer.BeginSubsection("Lifetime");
            drawer.Field("maxTrisPerSection");
            drawer.Field("maxTotalTris");
            drawer.Field("skidmarkDestroyTime");
            drawer.Field("skidmarkDestroyDistance");
            drawer.EndSubsection();

            drawer.BeginSubsection("Appearance");
            drawer.Field("globalSkidmarkIntensity");
            drawer.Field("maxSkidmarkAlpha");
            drawer.Field("lowerIntensityThreshold");
            drawer.Field("intensitySmoothing");
            drawer.Field("simplifiedShading");
            drawer.Info("To change appearance of skidmarks on different surfaces, check GroundDetection preset.");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}
#endif
