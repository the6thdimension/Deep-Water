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
using NWH.Common.Vehicles;
using NWH.VehiclePhysics2.GroundDetection;
using NWH.VehiclePhysics2.Powertrain;
using NWH.WheelController3D;
using UnityEngine;
using Object = UnityEngine.Object;

#if UNITY_EDITOR
#endif

#endregion

namespace NWH.VehiclePhysics2.Effects
{
    /// <summary>
    /// Tire smoke, surface dust and debris chunks for one wheel.
    /// </summary>
    /// <remarks>
    /// Smoke is slip driven, off the larger of longitudinal and lateral slip, for hard surfaces.
    /// Dust is speed driven, for loose surfaces. Chunks scale with wheel angular velocity and slip.
    /// Colour, size and lifetime come from the ground SurfacePreset, whose particleType picks
    /// between the smoke and dust paths.
    /// </remarks>
    [Serializable]
    public partial class SurfaceParticleSystem
    {
        /// <summary>
        /// Smoke emission ramp rate in 1/s. Matches the SkidmarkManager.intensitySmoothing default so
        /// smoke and skidmarks respond to a slide on the same time constant.
        /// </summary>
        private const float SMOKE_SMOOTHING_RATE = 15f;

        /// <summary>
        /// Lower bound on particle lifetime in seconds, capped by the preset's maxParticleLifetime.
        /// particleLifeDistance alone gives sub-second lifetimes above ~12 m/s, too short to look like smoke from a skid.
        /// </summary>
        private const float MIN_PARTICLE_LIFETIME = 2f;

        /// <summary>
        /// When true, smoke emits at full rate or not at all with no gradual transition.
        /// Only affects surfaces whose SurfacePreset particleType is Smoke.
        /// Dust presets derive emission from speed and ignore this flag.
        /// </summary>
        [Tooltip("    Makes the particle either emit or not emit with no in-between.")]
        public bool binaryEmission;

        /// <summary>
        /// Prefab for the chunks kicked up by the wheel.
        /// </summary>
        public GameObject     chunkPrefab;
        
        /// <summary>
        /// Particle system for chunks kicked up by the wheel
        /// </summary>
        public ParticleSystem chunkPS;

        /// <summary>
        /// Multiplier applied to the base emission rate from the SurfacePreset.
        /// Values above 1 produce more particles, below 1 produce fewer. Set by SurfaceParticleManager.
        /// </summary>
        [Tooltip("    Coefficient by which the emission rate will be multiplied.")]
        public float emissionRateCoeff = 1f;

        /// <summary>
        /// Multiplier for lateral (sideways) slip contribution to smoke emission.
        /// Higher values produce more smoke during drifting and cornering. Only affects Smoke type particles.
        /// Set by SurfaceParticleManager.
        /// </summary>
        [Tooltip(
            "Coefficient by which the lateral slip will be multiplied.\r\nIncrease the value to emit more particles when there is lateral slip (wheel skid / drift).")]
        public float lateralSlipCoeff = 0.5f;

        /// <summary>
        /// Multiplier for longitudinal (forward/backward) slip contribution to smoke emission.
        /// Higher values produce more smoke during wheelspin and hard braking. Only affects Smoke type particles.
        /// Set by SurfaceParticleManager.
        /// </summary>
        [Tooltip(
            "Coefficient by which the longitudinal slip will be multiplied.\r\nIncrease the value to emit more particles when there is longitudinal slip (wheel spin).")]
        public float longitudinalSlipCoeff = 0.5f;

        /// <summary>
        /// Smoke particles prefab
        /// </summary>
        public GameObject particlePrefab;

        /// <summary>
        /// Smoke particles particle system
        /// </summary>
        public ParticleSystem particlePS;

        /// <summary>
        /// Multiplier applied to the base particle size from the SurfacePreset.
        /// Values above 1 create larger particles, below 1 create smaller ones. Set by SurfaceParticleManager.
        /// </summary>
        [Tooltip("    Coefficient by which the particle start size will be multiplied.")]
        public float particleSizeCoeff = 1f;

        /// <summary>
        /// Surface preset for this SurfaceParticleSystem
        /// </summary>
        [SerializeField]
        public SurfacePreset surfacePreset;

        private Coroutine                     _chunkCoroutine;
        private ParticleSystem.EmissionModule _emissionModule;
        private ParticleSystem.MainModule     _mainModule;
        private ParticleSystem.MinMaxGradient _minMaxGradient;
        private Color                         _particleColor;
        private Coroutine                     _particleCoroutine;
        private float                         _rateOverDistance;
        private float                         _rateOverTime;
        private ParticleSystem.ShapeModule    _shapeModule;
        private float                         _smokeEmissionRate;
        private float                         _smokeEmissionRateVelocity;
        private VehicleController             _vc;
        private WheelComponent                _wheelComponent;


        /// <summary>
        /// Initializes the particle system by instantiating particle and chunk prefabs as children of the wheel.
        /// </summary>
        /// <param name="vc">The parent vehicle controller.</param>
        /// <param name="wheelComponent">The wheel this particle system is attached to.</param>
        public void Initialize(VehicleController vc, WheelComponent wheelComponent)
        {
            _vc             = vc;
            _wheelComponent = wheelComponent;

            if (wheelComponent == null || wheelComponent.wheelController == null ||
                !vc.groundDetection.state.isEnabled || vc.groundDetection.groundDetectionPreset == null)
            {
                return;
            }

            // Instantiate particle prefab
            if (_vc.groundDetection.groundDetectionPreset.particlePrefab != null)
            {
                particlePrefab = Object.Instantiate(
                    _vc.groundDetection.groundDetectionPreset.particlePrefab,
                    wheelComponent.wheelController.transform,
                    true);
                particlePrefab.transform.localPosition =
                    -Vector3.up * (wheelComponent.wheelController.spring.maxLength +
                                   0.5f * wheelComponent.wheelController.wheel.radius);
                particlePrefab.transform.localRotation = Quaternion.identity;
                particlePS                             = particlePrefab.GetComponent<ParticleSystem>();

                if (particlePS == null)
                {
                    Debug.LogWarning(
                        $"Smoke prefab {particlePrefab.name} has no ParticleSystem on the root object, wheel slip will not produce particles.");
                    Object.Destroy(particlePrefab);
                    particlePrefab = null;
                }
                else
                {
                    particlePS.name = "SurfaceParticles";

                    _shapeModule        = particlePS.shape;
                    _shapeModule.radius = wheelComponent.wheelController.wheel.width;

                    // Fade dust inside cabin mask volumes so it does not show through the glass
                    ParticleMaskVolume[] maskVolumes = vc.GetComponentsInChildren<ParticleMaskVolume>();
                    if (maskVolumes.Length > 0)
                    {
                        ParticleSystem.TriggerModule triggerModule = particlePS.trigger;
                        triggerModule.enabled = true;
                        triggerModule.inside  = ParticleSystemOverlapAction.Callback;
                        foreach (ParticleMaskVolume maskVolume in maskVolumes)
                        {
                            if (maskVolume.MaskCollider != null)
                            {
                                triggerModule.AddCollider(maskVolume.MaskCollider);
                            }
                        }

                        particlePrefab.AddComponent<ParticleMaskFade>();
                    }
                }
            }
            else
            {
                Debug.LogWarning("Smoke Prefab is null, wheel slip will not produce particles.");
            }

            // Instantiate chunk prefab
            if (_vc.groundDetection.groundDetectionPreset.chunkPrefab != null)
            {
                chunkPrefab = Object.Instantiate(
                    _vc.groundDetection.groundDetectionPreset.chunkPrefab,
                    wheelComponent.wheelController.transform,
                    true);
                chunkPrefab.transform.localPosition =
                    -Vector3.up * (wheelComponent.wheelController.spring.maxLength +
                                   wheelComponent.wheelController.wheel.radius);
                chunkPrefab.transform.localRotation = Quaternion.identity;
                chunkPS                             = chunkPrefab.GetComponent<ParticleSystem>();

                if (chunkPS == null)
                {
                    Debug.LogWarning(
                        $"Chunk prefab {chunkPrefab.name} has no ParticleSystem on the root object, there will be no surface chunks.");
                    Object.Destroy(chunkPrefab);
                    chunkPrefab = null;
                }
                else
                {
                    chunkPS.name = "SurfaceChunks";

                    _shapeModule        = chunkPS.shape;
                    _shapeModule.radius = wheelComponent.wheelController.wheel.width;
                }
            }
            else
            {
                Debug.LogWarning("Dust Prefab is null, there will be no surface dust.");
            }
        }


        /// <summary>
        /// Starts the particle and chunk update coroutines and begins playing the particle systems.
        /// </summary>
        public void Enable()
        {
            if (_wheelComponent == null || _wheelComponent.wheelController == null)
            {
                StopParticleEmission();
                StopChunkEmission();
                return;
            }

            _particleCoroutine = _vc.StartCoroutine(UpdateParticlesCoroutine());
            _chunkCoroutine    = _vc.StartCoroutine(UpdateChunksCoroutine());

            if (particlePS != null)
            {
                particlePS.Play();
            }

            if (chunkPS != null)
            {
                chunkPS.Play();
            }
        }


        /// <summary>
        /// Stops the particle and chunk update coroutines and stops playing the particle systems.
        /// </summary>
        public void Disable()
        {
            if (_particleCoroutine != null)
            {
                _vc.StopCoroutine(_particleCoroutine);
            }

            if (_chunkCoroutine != null)
            {
                _vc.StopCoroutine(_chunkCoroutine);
            }

            if (particlePS != null)
            {
                particlePS.Stop();
            }

            if (chunkPS != null)
            {
                chunkPS.Stop();
            }
        }


        /// <summary>
        /// Stops coroutines and destroys the spawned particle and chunk GameObjects so re-init doesn't orphan them.
        /// </summary>
        public void Destroy()
        {
            Disable();

            if (particlePrefab != null)
            {
                Object.Destroy(particlePrefab);
            }

            if (chunkPrefab != null)
            {
                Object.Destroy(chunkPrefab);
            }
        }


        private IEnumerator UpdateParticlesCoroutine()
        {
            const float tickInterval = 0.05f;
            const float maxTickDt    = 0.25f;

            WaitForSeconds wait     = new WaitForSeconds(tickInterval);
            float          prevTime = Time.time;

            while (true)
            {
                yield return wait;

                // WaitForSeconds resumes on a frame boundary, so the real interval is a frame multiple
                // of tickInterval, not tickInterval. Clamped so a hitch cannot snap the ramp.
                float now = Time.time;
                float dt  = Mathf.Min(now - prevTime, maxTickDt);
                prevTime = now;

                WheelController wheelController = _wheelComponent?.wheelController;
                bool            isGrounded      = wheelController != null && wheelController.isGrounded;
                surfacePreset = wheelController != null ? _wheelComponent.surfacePreset : null;

                if (surfacePreset == null || !surfacePreset.emitParticles || !isGrounded)
                {
                    // Decay the ramp instead of dropping it, so a bump or a surface seam does not
                    // restart the build-up from zero
                    _smokeEmissionRate *= Mathf.Exp(-SMOKE_SMOOTHING_RATE * dt);
                    StopParticleEmission();
                    continue;
                }

                if (particlePS == null)
                {
                    continue;
                }

                // Emit just above the contact patch so billboards don't clip the ground
                particlePS.gameObject.transform.localPosition =
                    -Vector3.up * (wheelController.spring.length +
                                   0.5f * wheelController.wheel.radius);

                ParticleSystem.MainModule mainModule = particlePS.main;
                mainModule.startColor = surfacePreset.particleColor;
                mainModule.startSize  = surfacePreset.particleSize * particleSizeCoeff;

                // Set lifetime based on speed, floored at 0.01 to avoid divide-by-zero
                float frictionSpeedX = wheelController.frictionSpeed.x;
                frictionSpeedX = frictionSpeedX > 0.01f ? frictionSpeedX : (frictionSpeedX < -0.01f ? -frictionSpeedX : 0.01f);
                float startLifetime = surfacePreset.particleLifeDistance / frictionSpeedX;
                // maxParticleLifetime 0 = no cap, and the floor never exceeds the cap
                float maxLifetime = surfacePreset.maxParticleLifetime > 0f ? surfacePreset.maxParticleLifetime : float.MaxValue;
                startLifetime            = Mathf.Clamp(startLifetime, Mathf.Min(MIN_PARTICLE_LIFETIME, maxLifetime), maxLifetime);
                mainModule.startLifetime = startLifetime;

                // SMOKE
                if (surfacePreset.particleType == SurfacePreset.ParticleType.Smoke)
                {
                    bool isSkidding = wheelController.isSkiddingLaterally ||
                                      wheelController.isSkiddingLongitudinally;

                    // Parked with the wheels barely turning, nothing to throw up
                    bool isStationary = Mathf.Abs(_wheelComponent.outputAngularVelocity) < 4.0f &&
                                        _vc.VelocityMagnitude < 0.5f &&
                                        _vc.AngularVelocityMagnitude < 0.5f;

                    Vector2 slip = wheelController.normalizedSlip;
                    float slipAmount = Mathf.Max(
                        Mathf.Clamp01(slip.x * longitudinalSlipCoeff),
                        Mathf.Clamp01(Mathf.Abs(slip.y * lateralSlipCoeff))
                    );

                    // The skid flags come off per-substep slip sampled at 20 Hz here, so they chatter
                    // around the threshold. Drive them into the ramp as a zero target rather than
                    // cutting emission outright, or a single dropped tick strobes the smoke.
                    if (!isSkidding || isStationary)
                    {
                        slipAmount = 0f;
                    }

                    // Calculate emission rate
                    if (!binaryEmission)
                    {
                        // Gradual emission (slip-based; asphalt, concrete). Slip above the skid
                        // threshold spans the full 0-1 range, so a locked wheel reaches the preset's
                        // particleMaxAlpha and max emission rate rather than 60% of them.
                        const float slipRange = 1f - WheelController.SLIP_THRESHOLD;
                        float newSmokeEmissionRate =
                            Mathf.Clamp01((slipAmount - WheelController.SLIP_THRESHOLD) / slipRange);
                        // rate-to-weight conversion, so the ramp is in 1/s and not the tick length
                        _smokeEmissionRate = Mathf.Lerp(_smokeEmissionRate, newSmokeEmissionRate,
                                                        1f - Mathf.Exp(-SMOKE_SMOOTHING_RATE * dt));
                    }
                    else
                    {
                        // Slip-independent emission
                        float latEmission = wheelController.isSkiddingLaterally ? lateralSlipCoeff : 0;
                        float lngEmission = wheelController.isSkiddingLongitudinally
                                                ? longitudinalSlipCoeff
                                                : 0;
                        float newSmokeEmissionRate = isStationary
                                                         ? 0f
                                                         : Mathf.Clamp01(latEmission + lngEmission);
                        _smokeEmissionRate = newSmokeEmissionRate;
                    }

                    if (_smokeEmissionRate < Vehicle.KINDA_SMALL_NUMBER)
                    {
                        StopParticleEmission();
                        continue;
                    }

                    // Set start color alpha value
                    mainModule = particlePS.main;
                    _particleColor  = mainModule.startColor.color;
                    _minMaxGradient = mainModule.startColor;
                    _minMaxGradient.color = new Color(_particleColor.r, _particleColor.g, _particleColor.b,
                                                      Mathf.Clamp01(_smokeEmissionRate) *
                                                      surfacePreset.particleMaxAlpha);
                    mainModule.startColor = _minMaxGradient;

                    // Set particle size
                    mainModule.startSize =
                        mainModule.startSize.constant * (slipAmount + WheelController.SLIP_THRESHOLD);

                    // Set emission rates
                    ParticleSystem.EmissionModule emissionModule = particlePS.emission;
                    float speedBias = Mathf.Clamp01(_vc.VelocityMagnitude * 0.1f);
                    float maxEmissionRate = surfacePreset.maxParticleEmissionRateOverDistance;

                    // maxParticleEmissionRateOverDistance is particles per metre, so the time channel
                    // needs a speed to convert it. Rubber sliding over ground is what makes the smoke,
                    // so use the contact patch slide speed - a standing burnout has no travel but a
                    // large slide, and gets the same particle density as a rolling skid.
                    float slideSpeedX = wheelController.wheel.angularVelocity * wheelController.wheel.radius -
                                        wheelController.frictionSpeed.x;
                    float slideSpeedY = wheelController.frictionSpeed.y;
                    float slideSpeed  = Mathf.Sqrt(slideSpeedX * slideSpeedX + slideSpeedY * slideSpeedY);

                    _rateOverDistance                = speedBias * _smokeEmissionRate * maxEmissionRate;
                    _rateOverTime                    = (1f - speedBias) * _smokeEmissionRate * maxEmissionRate * slideSpeed;
                    emissionModule.rateOverDistance = _rateOverDistance * emissionRateCoeff;
                    emissionModule.rateOverTime     = _rateOverTime * emissionRateCoeff;
                }
                // DUST
                else
                {
                    // Calculate emission rate
                    float dustEmissionRate = 0f;
                    if (wheelController.isGrounded)
                    {
                        dustEmissionRate = Mathf.Clamp01(_vc.VelocityMagnitude * 0.125f - 0.05f) *
                                           surfacePreset.maxParticleEmissionRateOverDistance;
                    }

                    // Set start color alpha value
                    mainModule = particlePS.main;
                    _particleColor  = mainModule.startColor.color;
                    _minMaxGradient = mainModule.startColor;
                    _minMaxGradient.color = new Color(_particleColor.r, _particleColor.g, _particleColor.b,
                                                      Mathf.Clamp01(dustEmissionRate * 2f) *
                                                      surfacePreset.particleMaxAlpha);
                    mainModule.startColor = _minMaxGradient;

                    // Set emission rates
                    ParticleSystem.EmissionModule emissionModule = particlePS.emission;
                    emissionModule.rateOverTime     = 0;
                    emissionModule.rateOverDistance = dustEmissionRate * emissionRateCoeff;
                }
            }
        }


        private IEnumerator UpdateChunksCoroutine()
        {
            WaitForSeconds wait = new WaitForSeconds(0.1f);
            while (true)
            {
                yield return wait;

                WheelController wheelController = _wheelComponent?.wheelController;
                bool            isGrounded      = wheelController != null && wheelController.isGrounded;
                surfacePreset = wheelController != null ? _wheelComponent.surfacePreset : null;

                if (!surfacePreset || !surfacePreset.emitChunks || !isGrounded)
                {
                    StopChunkEmission();
                    continue;
                }

                if (!chunkPS)
                {
                    continue;
                }

                chunkPS.gameObject.transform.localPosition =
                    -Vector3.up * (wheelController.spring.length +
                                   wheelController.wheel.radius);

                ParticleSystem.MainModule mainModule = chunkPS.main;
                ParticleSystem.EmissionModule emissionModule = chunkPS.emission;

                // Set lifetime based on speed, floored at 0.01 to avoid divide-by-zero
                float chunkFrictionSpeedX = wheelController.frictionSpeed.x;
                chunkFrictionSpeedX = chunkFrictionSpeedX > 0.01f ? chunkFrictionSpeedX : (chunkFrictionSpeedX < -0.01f ? -chunkFrictionSpeedX : 0.01f);
                float startLifetime = surfacePreset.chunkLifeDistance / chunkFrictionSpeedX;
                startLifetime             = Mathf.Clamp(startLifetime, 0.2f, surfacePreset.maxChunkLifetime);
                mainModule.startLifetime = startLifetime;

                float angVel    = _wheelComponent.outputAngularVelocity;
                float absAngVel = angVel < 0 ? -angVel : angVel;
                if (absAngVel < 5f)
                {
                    emissionModule.rateOverTime     = 0;
                    emissionModule.rateOverDistance = 0;
                }
                else
                {
                    // Set speed based on wheel angular velocity
                    float tangentialWheelSpeed = absAngVel * wheelController.wheel.radius;
                    mainModule.startSpeed       = tangentialWheelSpeed * 0.2f;
                    emissionModule.rateOverTime = 0;
                    emissionModule.rateOverDistance = (wheelController.normalizedSlip.x * 0.7f +
                                                        wheelController.normalizedSlip.y * 0.3f)
                                                       * surfacePreset.maxChunkEmissionRateOverDistance;
                }
            }
        }


        private void StopParticleEmission()
        {
            if (particlePS == null)
            {
                return;
            }

            // Only silences the module. The ramp is owned by the caller so a one-tick dropout
            // does not throw away the build-up.
            ParticleSystem.EmissionModule emissionModule = particlePS.emission;
            emissionModule.rateOverDistance = 0;
            emissionModule.rateOverTime     = 0;
        }


        private void StopChunkEmission()
        {
            if (chunkPS == null)
            {
                return;
            }

            ParticleSystem.EmissionModule emissionModule = chunkPS.emission;
            emissionModule.rateOverDistance = 0;
            emissionModule.rateOverTime     = 0;
        }
    }
}
