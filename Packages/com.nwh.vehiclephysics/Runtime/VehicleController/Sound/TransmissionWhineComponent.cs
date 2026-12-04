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
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Serialization;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    /// <summary>
    /// Straight-cut gearbox whine sound.
    /// Pitch follows RPM, volume follows load.
    /// </summary>
    [Serializable]
    public partial class TransmissionWhineComponent : SoundComponent
    {
        /// <summary>
        /// Pitch at idle RPM.
        /// </summary>
        [Tooltip("Pitch at idle RPM.")]
        [FormerlySerializedAs("basePitch")]
        public float startPitch = 0.3f;

        /// <summary>
        /// Engine RPM at which the pitch reaches the top of the range.
        /// </summary>
        [Tooltip("The Engine RPM at which the pitch reaches the top of the range.")]
        public float referenceMaxRPM = 7500f;

        /// <summary>
        /// How much pitch is added from idle to redline.
        /// </summary>
        [Range(0f, 5f)]
        [Tooltip("How much pitch is added from Idle to Redline.")]
        public float pitchRange = 1.4f;

        /// <summary>
        /// Base whine intensity at idle (no load).
        /// </summary>
        [Tooltip("Base whine intensity at idle (no load).")]
        [Range(0, 1)]
        public float rpmIntensity = 0.2f;

        /// <summary>
        /// Whine intensity under acceleration.
        /// </summary>
        [Tooltip("Whine intensity under acceleration.")]
        [Range(0, 1)]
        public float accelerationIntensity = 0.6f;

        /// <summary>
        /// Whine intensity when coasting/engine braking.
        /// </summary>
        [Tooltip("Whine intensity when coasting/engine braking.")]
        [Range(0, 1)]
        public float coastIntensity = 0.8f;

        /// <summary>
        /// Smoothing speed for pitch and volume changes.
        /// </summary>
        [Tooltip("Smoothing speed for pitch and volume changes.")]
        [Range(0f, 1f)]
        public float smoothing = 0.15f;

        // Internal state
        private float _currentPitch;
        private float _currentVolume;
        private float _pitchVelocity;
        private float _volumeVelocity;

        public override GameObject ContainerGO => vehicleController.soundManager.transmissionSourceGO;
        public override AudioMixerGroup AudioMixerGroup => vehicleController.soundManager.transmissionMixerGroup;
        public override bool InitPlayOnAwake => false;
        public override int Priority => 90;
        public override bool InitLoop => true;

        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            baseVolume = 0.05f;
            
            startPitch = 0.3f;
            pitchRange = 1.4f;
            referenceMaxRPM = 7500f;
            
            // intensity coefficients [0,1], shape the mix not the loudness
            rpmIntensity = 0.1f;
            accelerationIntensity = 0.5f;
            coastIntensity = 0.8f;
            
            if (!Clip)
            {
                AddDefaultClip("TransmissionWhine");
            }
        }

        public override void VC_Update(float DeltaTime)
        {
            base.VC_Update(DeltaTime);
            if (!source) return;

            if (!source || !source.clip)
            {
                return;
            }

            float rpm = vehicleController.powertrain.engine.OutputRPM;
            float absRpm = Mathf.Abs(rpm);
            // floored so a zeroed reference RPM cannot produce 0/0 and latch NaN into the smoothing state
            float refRPM = referenceMaxRPM > 1f ? referenceMaxRPM : 1f;
            float rpmPercent = Mathf.Clamp01(absRpm / refRPM);

            // throttle, not load: load fluctuates near 0 when coasting
            bool isCoasting = vehicleController.input.InputSwappedThrottle < 0.05f && rpmPercent > 0.05f;
            float load = vehicleController.powertrain.engine.load;

            float targetPitch = startPitch + (rpmPercent * pitchRange);

            float targetIntensity = 0f;

            // base whine from rpm
            targetIntensity += rpmPercent * rpmIntensity;

            if (isCoasting)
            {
                // coasting whine scales with rpm
                targetIntensity += rpmPercent * coastIntensity;
            }
            else
            {
                // drive whine scales with engine load
                targetIntensity += load * accelerationIntensity;
            }

            targetIntensity = Mathf.Clamp01(targetIntensity);

            float finalVolume = baseVolume * targetIntensity;

            // mute in neutral or near-zero rpm
            if (vehicleController.powertrain.transmission.Gear == 0 || rpmPercent < 0.02f)
            {
                finalVolume = 0f;
            }

            _currentPitch = Mathf.SmoothDamp(_currentPitch, targetPitch, ref _pitchVelocity, smoothing);
            _currentVolume = Mathf.SmoothDamp(_currentVolume, finalVolume, ref _volumeVelocity, smoothing);

            SetPitch(_currentPitch);
            SetVolume(_currentVolume);

            if (_currentVolume > 0.0001f)
            {
                if (!source.isPlaying) Play();
            }
            else
            {
                if (source.isPlaying) Stop();
            }
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    [CustomPropertyDrawer(typeof(TransmissionWhineComponent))]
    public partial class TransmissionWhineComponentDrawer : SoundComponentDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }
            
            drawer.BeginSubsection("Volume Mix");
            drawer.FloatSlider("rpmIntensity", 0f, 1f, "Low", "High");
            drawer.FloatSlider("accelerationIntensity", 0f, 1f, "Low", "High");
            drawer.FloatSlider("coastIntensity", 0f, 1f, "Low", "High");
            drawer.FloatSlider("smoothing", 0f, 1f, "Instant", "Smooth");
            drawer.EndSubsection();

            drawer.BeginSubsection("Pitch Mix");
            drawer.Field("startPitch");
            drawer.FloatSlider("pitchRange", 0f, 5f, "Narrow", "Wide");
            drawer.Field("referenceMaxRPM");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}
#endif
