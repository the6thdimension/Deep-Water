// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using UnityEngine;
using UnityEngine.Audio;
using Random = UnityEngine.Random;

#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    /// <summary>
    /// Turbo flutter and wastegate release sound.
    /// Triggered when wastegate opens.
    /// </summary>
    [Serializable]
    public partial class TurboFlutterComponent : SoundComponent
    {
        /// <summary>
        /// Base pitch.
        /// </summary>
        [Tooltip("Base pitch.")]
        [Range(0.5f, 3f)]
        public float basePitch = 1.0f;

        /// <summary>
        /// Random pitch variation per trigger.
        /// </summary>
        [Tooltip("Random pitch variation per trigger.")]
        [Range(0f, 0.5f)]
        public float pitchRandomness = 0.1f;

        /// <summary>
        /// Boost pressure pitch modifier.
        /// </summary>
        [Tooltip("Boost pressure pitch modifier.")]
        [Range(0f, 1f)]
        public float boostPitchModifier = 0.2f;

        /// <summary>
        /// Cooldown between flutter triggers (prevents audio phasing).
        /// </summary>
        [Tooltip("Cooldown between flutter triggers (prevents audio phasing).")]
        public float minTimeBetweenFlutters = 0.15f;

        private float _lastFlutterTime;

        public override GameObject ContainerGO
        {
            get { return vehicleController.soundManager.engineSourceGO; }
        }

        public override AudioMixerGroup AudioMixerGroup
        {
            get { return vehicleController.soundManager.engineMixerGroup; }
        }

        public override int Priority
        {
            get { return 120; }
        }

        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            baseVolume = 0.4f; 
            basePitch = 1.0f;
            
            if (!Clip)
            {
                AddDefaultClip("TurboFlutter");
            }
        }

        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                vehicleController.powertrain.engine.forcedInduction.onWastegateRelease.AddListener(PlayFlutterSound);
                return true;
            }

            return false;
        }

        public override bool VC_Disable(bool calledByParent)
        {
            if (!base.VC_Disable(calledByParent))
            {
                return false;
            }

            if (vehicleController != null && vehicleController.powertrain != null)
            {
                vehicleController.powertrain.engine.forcedInduction.onWastegateRelease.RemoveListener(PlayFlutterSound);
            }
            return true;
        }

        private void PlayFlutterSound(float wastegateBoost)
        {
            if (!source)
            {
                return;
            }

            if (Time.time < _lastFlutterTime + minTimeBetweenFlutters)
            {
                return;
            }

            float volumePressureFactor = wastegateBoost * wastegateBoost; 
            
            if (volumePressureFactor < 0.01f) 
            {
                return;
            }

            float newVolume = baseVolume * volumePressureFactor * Random.Range(0.8f, 1.2f);
            SetVolume(Mathf.Clamp01(newVolume));

            float pressurePitch = wastegateBoost * boostPitchModifier;
            float randomPitch = Random.Range(-pitchRandomness, pitchRandomness);
            
            float newPitch = basePitch + pressurePitch + randomPitch;
            
            SetPitch(Mathf.Clamp(newPitch, 0.5f, 3.0f));

            PlayRandomClip();
            
            _lastFlutterTime = Time.time;
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    [CustomPropertyDrawer(typeof(TurboFlutterComponent))]
    public partial class TurboFlutterComponentDrawer : SoundComponentDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }
            
            drawer.Field("basePitch");
            drawer.Field("pitchRandomness");
            drawer.Field("boostPitchModifier");
            drawer.Field("minTimeBetweenFlutters");

            drawer.EndProperty();
            return true;
        }
    }
}
#endif