// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System.Collections.Generic;
using UnityEngine;

#endregion

namespace NWH.VehiclePhysics2.Effects
{
    /// <summary>
    /// Trigger volume in which surface particles get faded out.
    /// Place over the cabin so dust does not show through the glass - glass writes no depth and can not occlude
    /// particles behind it. Picked up by SurfaceParticleSystem on vehicle initialization; vehicles without
    /// a volume are unaffected.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class ParticleMaskVolume : MonoBehaviour
    {
        private Collider _maskCollider;

        /// <summary>
        /// Trigger collider defining the volume.
        /// </summary>
        public Collider MaskCollider
        {
            get
            {
                if (_maskCollider == null)
                {
                    _maskCollider = GetComponent<Collider>();
                }

                return _maskCollider;
            }
        }


        private void Reset()
        {
            GetComponent<Collider>().isTrigger = true;
        }
    }


    /// <summary>
    /// Fades out particles while they are inside a ParticleMaskVolume.
    /// Added at runtime by SurfaceParticleSystem, not intended for manual use.
    /// </summary>
    [RequireComponent(typeof(ParticleSystem))]
    public class ParticleMaskFade : MonoBehaviour
    {
        // Alpha retention at 60 Hz while inside. Converted to the current simulation step below.
        private const float FADE_RATE = 0.55f;

        private readonly List<ParticleSystem.Particle> _inside = new List<ParticleSystem.Particle>();

        private ParticleSystem _ps;


        private void Awake()
        {
            _ps = GetComponent<ParticleSystem>();
        }


        private void OnParticleTrigger()
        {
            ParticleSystem.MainModule main = _ps.main;
            float deltaTime = main.useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;
            float simulationDeltaTime = deltaTime * Mathf.Max(0f, main.simulationSpeed);
            float alphaRetention = Mathf.Pow(FADE_RATE, simulationDeltaTime * 60f);

            int count = _ps.GetTriggerParticles(ParticleSystemTriggerEventType.Inside, _inside);
            for (int i = 0; i < count; i++)
            {
                ParticleSystem.Particle particle = _inside[i];
                Color32 startColor = particle.startColor;
                startColor.a        = (byte)(startColor.a * alphaRetention);
                particle.startColor = startColor;
                _inside[i]          = particle;
            }

            _ps.SetTriggerParticles(ParticleSystemTriggerEventType.Inside, _inside);
        }
    }
}
