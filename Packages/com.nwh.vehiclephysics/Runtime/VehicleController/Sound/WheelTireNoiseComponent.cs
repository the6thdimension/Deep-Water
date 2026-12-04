// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using NWH.Common.Vehicles;
using NWH.VehiclePhysics2.GroundDetection;
using NWH.VehiclePhysics2.Powertrain;
using NWH.WheelController3D;
using UnityEngine;
using UnityEngine.Audio;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    /// <summary>
    /// Continuous tire rolling noise. Plays while wheels are grounded, volume and pitch scaling
    /// with speed and optionally with lateral slip. Clip and levels come from the dominant
    /// SurfacePreset, so the clip switches when the dominant surface changes.
    /// </summary>
    [Serializable]
    public partial class WheelTireNoiseComponent : SoundComponent
    {
        private float _prevPitch;
        private float _prevVolume;

        public override GameObject ContainerGO
        {
            get { return vehicleController.soundManager.otherSourceGO; }
        }

        public override AudioMixerGroup AudioMixerGroup
        {
            get { return vehicleController.soundManager.surfaceNoiseMixerGroup; }
        }

        public override int Priority
        {
            get { return 90; }
        }

        public override bool InitPlayOnAwake
        {
            get { return true; }
        }

        public override bool InitLoop
        {
            get { return true; }
        }

        public override bool InitializeWithNoClips
        {
            get { return true; }
        }


        public override void VC_Update(float DeltaTime)
        {
            base.VC_Update(DeltaTime);
            if (!source) return;
            if (!vehicleController.groundDetection.state.isEnabled)
            {
                Stop();
                _prevVolume = 0f;
                _prevPitch  = 0f;
                return;
            }

            float newVolume = 0f;
            float newPitch  = 0f;

            SurfacePreset dominantSurfacePreset = vehicleController.groundDetection.dominantSurfacePreset;
            if (!dominantSurfacePreset || !dominantSurfacePreset.surfaceSoundClip ||
                !dominantSurfacePreset.playSurfaceSounds)
            {
                Stop();
                _prevVolume = 0f;
                _prevPitch  = 0f;
                return;
            }

            source.clip = dominantSurfacePreset.surfaceSoundClip;

            bool hasWheel = false;
            for (int i = 0; i < vehicleController.powertrain.wheels.Count; i++)
            {
                WheelComponent wheelComponent = vehicleController.powertrain.wheels[i];
                WheelController wheelController = wheelComponent?.wheelController;
                if (!wheelController)
                {
                    continue;
                }

                hasWheel = true;
                if (wheelController.isGrounded)
                {
                    float surfaceModifier = 1f;
                    if (dominantSurfacePreset.slipSensitiveSurfaceSound)
                    {
                        // The configured surface volume is the rolling-noise baseline. Slip adds up
                        // to another baseline share instead of muting normal straight-line driving.
                        float slipThreshold = Mathf.Max(vehicleController.lateralSlipThreshold, 0.001f);
                        surfaceModifier += Mathf.Clamp01(
                            Mathf.Abs(wheelController.frictionSlip.y) / slipThreshold);
                    }

                    float speedCoeff = vehicleController.Speed * 0.03f;
                    speedCoeff = Mathf.Clamp01(speedCoeff);

                    float wheelVolume = dominantSurfacePreset.surfaceSoundVolume * surfaceModifier * speedCoeff;
                    wheelVolume = Mathf.Clamp01(wheelVolume);
                    newVolume   = Mathf.Max(newVolume, wheelVolume);

                    float wheelPitch = dominantSurfacePreset.surfaceSoundPitch * 0.5f + speedCoeff;
                    newPitch = Mathf.Max(newPitch, wheelPitch);
                }
            }

            if (!hasWheel)
            {
                Stop();
                SetVolume(0f);
                SetPitch(0f);
                _prevVolume = 0f;
                _prevPitch = 0f;
                return;
            }

            newVolume = Mathf.Lerp(_prevVolume, newVolume, vehicleController.deltaTime * 20f);
            SetVolume(newVolume);
            _prevVolume = newVolume;

            newPitch = Mathf.Lerp(_prevPitch, newPitch, vehicleController.deltaTime * 20f);
            SetPitch(newPitch);
            _prevPitch = newPitch;

            if (newVolume < Vehicle.KINDA_SMALL_NUMBER && source.isPlaying)
            {
                Stop();
            }
            else if (newVolume >= Vehicle.KINDA_SMALL_NUMBER && !source.isPlaying)
            {
                Play();
            }
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    [CustomPropertyDrawer(typeof(WheelTireNoiseComponent))]
    public partial class WheelTireNoiseComponentDrawer : SoundComponentDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Info("Volume, pitch and clip come from the SurfacePresets in the SurfaceMap. Base Volume and Clips are unused by this component.");

            drawer.EndProperty();
            return true;
        }
    }
}
#endif
