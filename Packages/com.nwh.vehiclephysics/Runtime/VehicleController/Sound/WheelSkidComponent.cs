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
    /// Tire skid sound. Plays while a wheel slips laterally or longitudinally past the skid
    /// threshold, with volume scaled by slip and speed. Clip and settings come from the dominant
    /// surface's SurfacePreset and swap when the dominant surface changes.
    /// </summary>
    [Serializable]
    public partial class WheelSkidComponent : SoundComponent
    {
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
            get { return 60; }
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

            if (vehicleController.groundDetection.state.isEnabled)
            {
                float         newVolume             = 0f;
                SurfacePreset dominantSurfacePreset = vehicleController.groundDetection.dominantSurfacePreset;

                if (dominantSurfacePreset && dominantSurfacePreset.skidSoundClip &&
                    dominantSurfacePreset.playSkidSounds)
                {
                    source.clip = dominantSurfacePreset.skidSoundClip;
                    SetPitch(dominantSurfacePreset.skidSoundPitch);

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
                        bool isGrounded = wheelController.isGrounded;
                        if (!isGrounded)
                        {
                            continue;
                        }

                        bool isSkidding = wheelController.isSkiddingLaterally ||
                                          wheelController.isSkiddingLongitudinally;
                        if (!isSkidding)
                        {
                            continue;
                        }

                        // Loudest skidding wheel wins.
                        float slipPercent = Mathf.Clamp01(wheelController.normalizedSlip.y +
                                                          wheelController.normalizedSlip.x);
                        float speedCoeff = Mathf.Clamp01(
                            vehicleController.VelocityMagnitude * 0.33f +
                            Mathf.Abs(wheelController.wheel.angularVelocity) * 0.05f);
                        float wheelVolume = slipPercent * dominantSurfacePreset.skidSoundVolume * speedCoeff;
                        newVolume = newVolume > wheelVolume ? newVolume : wheelVolume;
                    }

                    if (!hasWheel)
                    {
                        Stop();
                        SetVolume(0f);
                        _prevVolume = 0f;
                        return;
                    }

                    newVolume = Mathf.Lerp(_prevVolume, newVolume, vehicleController.deltaTime * 10f);
                    SetVolume(newVolume);
                    _prevVolume = newVolume;

                    if (newVolume < Vehicle.KINDA_SMALL_NUMBER && source.isPlaying)
                    {
                        Stop();
                    }
                    else if (newVolume >= Vehicle.KINDA_SMALL_NUMBER && !source.isPlaying)
                    {
                        Play();
                    }
                }
                else
                {
                    Stop();
                    _prevVolume = 0f;
                }
            }
            else
            {
                // No ground detection, no surface to skid on.
                Stop();
                _prevVolume = 0f;
            }
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                _prevVolume = 0f;
                return true;
            }

            return false;
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    [CustomPropertyDrawer(typeof(WheelSkidComponent))]
    public partial class WheelSkidComponentDrawer : SoundComponentDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Info("Check SurfaceMaps to change per-surface clips and settings.");

            drawer.EndProperty();
            return true;
        }
    }
}
#endif
