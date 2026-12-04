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
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Effects
{
    /// <summary>
    /// Controls particle emitters that represent exhaust smoke based on engine state.
    /// </summary>
    /// <remarks>
    /// Emission rate, start size and start speed scale from the authored values by rpmPercent up to
    /// their max multipliers. Scaling is anchored at zero RPM, so idle already sits above the
    /// authored values. Colour lerps from normalColor toward sootColor with engine load times
    /// sootIntensity. The particle systems play and stop with the engine.
    /// </remarks>
    [Serializable]
    public partial class ExhaustSmoke : Effect
    {
        /// <summary>
        /// Maximum multiplier for particle emission rate at redline RPM.
        /// Multiplier is 1.0 at zero RPM and scales linearly with rpmPercent to this value at the rev limiter.
        /// </summary>
        [Range(1, 10)]
        [Tooltip("Particle emission rate is multiplied by this value based on engine RPM.")]
        public float maxRateMultiplier = 5f;

        /// <summary>
        /// Maximum multiplier for particle start size at redline RPM.
        /// Multiplier is 1.0 at zero RPM and scales linearly with rpmPercent to this value at the rev limiter.
        /// </summary>
        [Range(1, 5)]
        [Tooltip("Particle start size is multiplied by this value based on engine RPM.")]
        public float maxSizeMultiplier = 1.2f;

        /// <summary>
        /// Maximum multiplier for particle start speed at redline RPM.
        /// Multiplier is 1.0 at zero RPM and scales linearly with rpmPercent to this value at the rev limiter.
        /// </summary>
        [Range(1, 5)]
        [Tooltip("Particle start speed is multiplied by this value based on engine RPM.")]
        public float maxSpeedMultiplier = 1.4f;

        /// <summary>
        /// Colour at zero engine load: idle, coasting, light throttle. Lerps toward sootColor as load
        /// comes on.
        /// </summary>
        [Tooltip("Normal particle start color. Used when there is no throttle - engine is under no load.")]
        public Color normalColor = new(0.6f, 0.6f, 0.6f, 0.3f);

        /// <summary>
        /// List of exhaust particle systems.
        /// </summary>
        [Tooltip("List of exhaust particle systems.")]
        public List<ParticleSystem> particleSystems = new();

        /// <summary>
        /// Colour at full engine load. Reached only when sootIntensity is 1; otherwise the lerp stops
        /// short of it.
        /// </summary>
        [Tooltip("Soot particle start color. Used under heavy throttle - engine is under load.")]
        public Color sootColor = new(0.1f, 0.1f, 0.1f);

        /// <summary>
        /// How far the colour travels toward sootColor at full load. 0 pins the smoke at normalColor.
        /// Raise it for diesels and older engines that visibly smoke under acceleration.
        /// </summary>
        [Range(0, 1)]
        [Tooltip("How much soot is emitted when the throttle is pressed?")]
        public float sootIntensity = 0.4f;

        private ParticleSystem.EmissionModule  _emissionModule;
        private ParticleSystem.MinMaxCurve[]   _initRateOverTime;
        private ParticleSystem.MinMaxCurve[]   _initStartSize;
        private ParticleSystem.MinMaxCurve[]   _initStartSpeed;
        private ParticleSystem.MainModule      _mainModule;
        private ParticleSystem.MinMaxCurve     _minMaxCurve;
        private float                          _sootAmount;


        protected override void VC_Initialize()
        {
            foreach (ParticleSystem ps in particleSystems)
            {
                if (!ps)
                {
                    Debug.LogError(
                        $"One or more of the exhaust ParticleSystems on the vehicle {vehicleController.name} is null.");
                }
            }

            // Drop null entries so the per-frame loops don't deref them.
            particleSystems.RemoveAll(ps => !ps);

            if (particleSystems == null || particleSystems.Count == 0)
            {
                return;
            }

            int psCount = particleSystems.Count;
            _initStartSpeed   = new ParticleSystem.MinMaxCurve[psCount];
            _initStartSize    = new ParticleSystem.MinMaxCurve[psCount];
            _initRateOverTime = new ParticleSystem.MinMaxCurve[psCount];

            for (int i = 0; i < psCount; i++)
            {
                _mainModule     = particleSystems[i].main;
                _emissionModule = particleSystems[i].emission;

                _initStartSpeed[i]   = _mainModule.startSpeed;
                _initStartSize[i]    = _mainModule.startSize;
                _initRateOverTime[i] = _emissionModule.rateOverTime;
            }

            maxRateMultiplier  = Mathf.Clamp(maxRateMultiplier,  1f, Mathf.Infinity);
            maxSizeMultiplier  = Mathf.Clamp(maxSizeMultiplier,  1f, Mathf.Infinity);
            maxSpeedMultiplier = Mathf.Clamp(maxSpeedMultiplier, 1f, Mathf.Infinity);

            base.VC_Initialize();
        }


        public override void VC_Update(float DeltaTime)
        {
            base.VC_Update(DeltaTime);
            if (vehicleController.powertrain.IsActive && vehicleController.powertrain.engine.isRunning)
            {
                float engineLoad = vehicleController.powertrain.engine.load;
                float rpmPercent = vehicleController.powertrain.engine.rpmPercent;
                _sootAmount = engineLoad * sootIntensity;

                for (int i = 0; i < particleSystems.Count; i++)
                {
                    ParticleSystem ps = particleSystems[i];
                    if (!ps.isPlaying)
                    {
                        ps.Play();
                    }

                    ParticleSystem.EmissionModule emissionModule = ps.emission;
                    ParticleSystem.MainModule mainModule = ps.main;

                    if (!emissionModule.enabled)
                    {
                        emissionModule.enabled = true;
                    }

                    mainModule.startColor = Color.Lerp(
                        mainModule.startColor.color,
                        Color.Lerp(normalColor, sootColor, _sootAmount),
                        DeltaTime * 7f);

                    // Live struct is the write base so the authored curve mode survives.
                    float speedMultiplier = 1f + rpmPercent * (maxSpeedMultiplier - 1f);
                    _minMaxCurve                 = mainModule.startSpeed;
                    _minMaxCurve.constantMin     = _initStartSpeed[i].constantMin     * speedMultiplier;
                    _minMaxCurve.constantMax     = _initStartSpeed[i].constantMax     * speedMultiplier;
                    _minMaxCurve.curveMultiplier = _initStartSpeed[i].curveMultiplier * speedMultiplier;
                    mainModule.startSpeed        = _minMaxCurve;

                    float sizeMultiplier = 1f + rpmPercent * (maxSizeMultiplier - 1f);
                    _minMaxCurve                 = mainModule.startSize;
                    _minMaxCurve.constantMin     = _initStartSize[i].constantMin     * sizeMultiplier;
                    _minMaxCurve.constantMax     = _initStartSize[i].constantMax     * sizeMultiplier;
                    _minMaxCurve.curveMultiplier = _initStartSize[i].curveMultiplier * sizeMultiplier;
                    mainModule.startSize         = _minMaxCurve;

                    float rateMultiplier = 1f + rpmPercent * (maxRateMultiplier - 1f);
                    _minMaxCurve                 = emissionModule.rateOverTime;
                    _minMaxCurve.constantMin     = _initRateOverTime[i].constantMin     * rateMultiplier;
                    _minMaxCurve.constantMax     = _initRateOverTime[i].constantMax     * rateMultiplier;
                    _minMaxCurve.curveMultiplier = _initRateOverTime[i].curveMultiplier * rateMultiplier;
                    emissionModule.rateOverTime  = _minMaxCurve;
                }
            }
            else
            {
                foreach (ParticleSystem ps in particleSystems)
                {
                    if (ps.isPlaying)
                    {
                        ps.Stop();
                    }

                    ParticleSystem.EmissionModule emission = ps.emission;
                    emission.enabled = false;
                }
            }
        }


        public override bool VC_Enable(bool calledByParent)
        {
            if (!base.VC_Enable(calledByParent))
            {
                return false;
            }

            foreach (ParticleSystem ps in particleSystems)
            {
                ps.Play();
            }

            return true;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (!base.VC_Disable(calledByParent))
            {
                return false;
            }

            foreach (ParticleSystem ps in particleSystems)
            {
                ps.Stop();
            }

            return true;
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Effects
{
    [CustomPropertyDrawer(typeof(ExhaustSmoke))]
    public partial class ExhaustSmokeDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.BeginSubsection("Particle Settings");
            drawer.Field("normalColor");
            drawer.Field("sootColor");
            drawer.Field("sootIntensity");
            drawer.Field("maxSizeMultiplier");
            drawer.Field("maxSpeedMultiplier");
            drawer.Field("maxRateMultiplier");
            drawer.ReorderableList("particleSystems");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif