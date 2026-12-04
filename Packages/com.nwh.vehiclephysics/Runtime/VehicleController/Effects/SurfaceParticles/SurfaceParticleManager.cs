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
using NWH.VehiclePhysics2.Powertrain;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Effects
{
    /// <summary>
    /// Owns one SurfaceParticleSystem per wheel: smoke on slip, dust when rolling over loose surfaces.
    /// </summary>
    /// <remarks>
    /// The coefficients here scale all wheels on this vehicle. Look and per-surface rates live in
    /// the SurfacePresets.
    /// </remarks>
    [Serializable]
    public partial class SurfaceParticleManager : Effect
    {
        /// <summary>
        /// When enabled, smoke either fully emits or does not, with no interpolation.
        /// Only affects surfaces whose SurfacePreset particleType is Smoke.
        /// Dust presets derive emission from speed and ignore this flag.
        /// </summary>
        [Tooltip(
            "When enabled the particle system will either emit or not emit, with no in-between. Also removes any smoothing.\r\nOnly applies when the surface particle type is Smoke.")]
        public bool binaryEmission;

        /// <summary>
        /// Per-vehicle emission rate multiplier applied to all wheels. Per-surface rates live in
        /// the SurfacePresets.
        /// </summary>
        [Range(0, 2)]
        [Tooltip(
            "Emission rate multiplier specific to this vehicle.\r\nUse to adjust emission on per-vehicle basis.\r\nFor global emission adjustment for individual surfaces check SurfacePresets.")]
        public float emissionRateCoeff = 1f;

        /// <summary>
        /// How much lateral slip feeds emission. Smoke presets only; dust emits off speed instead.
        /// </summary>
        [Range(0, 5)]
        [Tooltip(
            "How much will lateral slip contribute to the particle emission.\r\nIgnored when particle type for the surface is set to other than Smoke.")]
        public float lateralSlipParticleCoeff = 1f;

        /// <summary>
        /// How much longitudinal slip (wheelspin, lockup) feeds emission. Smoke presets only;
        /// dust emits off speed instead.
        /// </summary>
        [Range(0, 5)]
        [Tooltip(
            "How much will longitudinal slip contribute to the particle emission.\r\nIgnored when particle type for the surface is set to other than Smoke.")]
        public float longitudinalSlipParticleCoeff = 1f;

        /// <summary>
        /// Per-vehicle particle size multiplier applied to all wheels. Per-surface sizes live in
        /// the SurfacePresets.
        /// </summary>
        [Range(0, 2)]
        [Tooltip(
            "Particle size multiplier specific to this vehicle.\r\nUse to adjust particle size on per-vehicle basis.\r\nFor global particle size adjustment for individual surfaces check SurfacePresets.")]
        public float particleSizeCoeff = 1f;

        [SerializeField]
        private List<SurfaceParticleSystem> particleSystems = new();

        private float _prevLongitudinalSlipParticleCoeff;
        private float _prevLateralSlipParticleCoeff;
        private float _prevParticleSizeCoeff;
        private float _prevEmissionRateCoeff;
        private bool _prevBinaryEmission;
        private bool _coeffsDirty = true;


        protected override void VC_Initialize()
        {
            // Destroy any systems spawned by a prior init so re-init doesn't leak child GameObjects.
            for (int i = 0; i < particleSystems.Count; i++)
            {
                particleSystems[i].Destroy();
            }
            particleSystems.Clear();

            for (int i = 0; i < vehicleController.powertrain.wheels.Count; i++)
            {
                WheelComponent        wheelWrapper          = vehicleController.powertrain.wheels[i];
                SurfaceParticleSystem surfaceParticleSystem = new();
                surfaceParticleSystem.Initialize(vehicleController, wheelWrapper);
                particleSystems.Add(surfaceParticleSystem);
            }

            _coeffsDirty = true;
            base.VC_Initialize();
        }


        public override void VC_Update(float DeltaTime)
        {
            base.VC_Update(DeltaTime);

            // Push to the per-wheel systems only when a coefficient actually moved.
            if (longitudinalSlipParticleCoeff != _prevLongitudinalSlipParticleCoeff ||
                lateralSlipParticleCoeff != _prevLateralSlipParticleCoeff ||
                particleSizeCoeff != _prevParticleSizeCoeff ||
                emissionRateCoeff != _prevEmissionRateCoeff ||
                binaryEmission != _prevBinaryEmission)
            {
                _coeffsDirty = true;
                _prevLongitudinalSlipParticleCoeff = longitudinalSlipParticleCoeff;
                _prevLateralSlipParticleCoeff = lateralSlipParticleCoeff;
                _prevParticleSizeCoeff = particleSizeCoeff;
                _prevEmissionRateCoeff = emissionRateCoeff;
                _prevBinaryEmission = binaryEmission;
            }

            if (_coeffsDirty)
            {
                int psCount = particleSystems.Count;
                for (int i = 0; i < psCount; i++)
                {
                    SurfaceParticleSystem sps = particleSystems[i];
                    sps.longitudinalSlipCoeff = longitudinalSlipParticleCoeff;
                    sps.lateralSlipCoeff      = lateralSlipParticleCoeff;
                    sps.particleSizeCoeff     = particleSizeCoeff;
                    sps.emissionRateCoeff     = emissionRateCoeff;
                    sps.binaryEmission        = binaryEmission;
                }
                _coeffsDirty = false;
            }
        }


        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                int psCount = particleSystems.Count;
                for (int i = 0; i < psCount; i++)
                {
                    particleSystems[i].Enable();
                }

                return true;
            }

            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                int psCount = particleSystems.Count;
                for (int i = 0; i < psCount; i++)
                {
                    particleSystems[i].Disable();
                }

                return true;
            }

            return false;
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Effects
{
    [CustomPropertyDrawer(typeof(SurfaceParticleManager))]
    public partial class SurfaceParticleManagerDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Field("longitudinalSlipParticleCoeff");
            drawer.Field("lateralSlipParticleCoeff");
            drawer.Field("particleSizeCoeff");
            drawer.Field("emissionRateCoeff");
            drawer.Field("binaryEmission");
            drawer.Info("Surface specific particle settings are adjusted through SurfacePresets.");

            drawer.EndProperty();
            return true;
        }
    }
}

#endif