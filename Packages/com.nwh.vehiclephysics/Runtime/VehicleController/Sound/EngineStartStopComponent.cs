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
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    /// <summary>
    /// Starter and shutdown sounds, driven by the engine onStart/onStop events. Clip 0 is the
    /// start sound, pitched by cranking RPM; clip 1 is the optional shutdown sound.
    /// </summary>
    [Serializable]
    public partial class EngineStartStopComponent : SoundComponent
    {
        /// <summary>
        /// Base pitch multiplier for the start/stop sounds. Scaled by cranking speed while starting.
        /// </summary>
        [Range(0.1f, 2f)]
        public float pitch = 1f;

        private bool _startClipPlaying;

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
            get { return 50; }
        }


        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            baseVolume = 0.2f;
            if (Clip == null)
            {
                AddDefaultClip("EngineStart");
            }
        }


        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                vehicleController.powertrain.engine.onStart.AddListener(PlayStarting);
                vehicleController.powertrain.engine.onStop.AddListener(PlayStopping);

                return true;
            }

            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                vehicleController.powertrain.engine.onStart.RemoveListener(PlayStarting);
                vehicleController.powertrain.engine.onStop.RemoveListener(PlayStopping);
                _startClipPlaying = false;

                return true;
            }

            return false;
        }


        public override void VC_Update(float DeltaTime)
        {
            base.VC_Update(DeltaTime);

            if (vehicleController.powertrain.engine.starterActive)
            {
                float newPitch = vehicleController.powertrain.engine.OutputRPM /
                                 vehicleController.powertrain.engine.idleRPM;
                newPitch = Mathf.Clamp01(newPitch) * pitch;
                SetPitch(newPitch);
            }
            else if (_startClipPlaying)
            {
                _startClipPlaying = false;
                Stop();
            }
        }


        /// <summary>
        /// Plays the engine starting sound (clip at index 0).
        /// Automatically called when the engine starts. With a starter the clip runs until the starter
        /// releases, otherwise for the configured startDuration.
        /// </summary>
        public virtual void PlayStarting()
        {
            SetVolume(baseVolume);
            SetPitch(pitch);

            // No starter arms on flying start or electric, so keep the fixed-duration playback there.
            if (vehicleController.powertrain.engine.flyingStartEnabled)
            {
                vehicleController.StartCoroutine(
                    PlayForDurationCoroutine(0, vehicleController.powertrain.engine.startDuration));
                return;
            }

            Play(0);
            _startClipPlaying = true;
        }


        /// <summary>
        /// Plays the engine stopping sound (clip at index 1) if available.
        /// Automatically called when the engine is turned off.
        /// </summary>
        public virtual void PlayStopping()
        {
            if (source == null || !vehicleController.powertrain.engine.isRunning)
            {
                return;
            }

            SetVolume(baseVolume);
            SetPitch(pitch);
            if (source.enabled)
            {
                Play(1);
            }
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    [CustomPropertyDrawer(typeof(EngineStartStopComponent))]
    public partial class EngineStartStopComponentDrawer : SoundComponentDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Field("pitch");

            drawer.EndProperty();
            return true;
        }
    }
}

#endif