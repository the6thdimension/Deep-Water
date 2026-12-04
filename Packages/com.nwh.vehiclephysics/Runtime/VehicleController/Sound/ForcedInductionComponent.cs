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
    /// Turbocharger or supercharger whine sound.
    /// Volume and pitch scale with boost level. Includes spool-up/down inertia.
    /// </summary>
    [Serializable]
    public partial class ForcedInductionComponent : SoundComponent
    {
        /// <summary>
        /// Pitch increase based on boost level.
        /// </summary>
        [Range(0, 5)]
        [Tooltip("Pitch range added to the base pitch depending on the turbo's RPM.")]
        public float pitchRange = 0.9f;

        /// <summary>
        /// Minimum pitch at low boost (prevents pitch 0 at idle).
        /// </summary>
        [Range(0, 2)]
        [Tooltip("The starting pitch of the sound when boost is effectively zero but engine is running.")]
        public float minPitch = 0.4f;

        /// <summary>
        /// Spool-up speed (higher = more responsive).
        /// </summary>
        [Range(0.1f, 20f)]
        [Tooltip("Simulates the inertia of the turbine spooling up.")]
        public float spoolUpSpeed = 3.0f;

        /// <summary>
        /// Spool-down speed (lower = longer wind-down).
        /// </summary>
        [Range(0.1f, 20f)]
        [Tooltip("Simulates the inertia of the turbine slowing down. Lower values mean longer wind-down.")]
        public float spoolDownSpeed = 1.0f;

        /// <summary>
        /// Shapes the boost-to-pitch curve. The applied exponent is 1 / this value, so 1 is linear,
        /// higher values rise early and flatten, lower values hold pitch low then rise steeply.
        /// </summary>
        [Range(0.5f, 3f)]
        [Tooltip("Boost-to-pitch curve shape. Applied exponent is 1/value: 1 = linear, higher = rises early then flattens, lower = holds low then rises steeply.")]
        public float pitchCurveExponent = 1.6f;

        private float _smoothedBoost;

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
            get { return 40; }
        }

        public override bool InitLoop
        {
            get { return true; }
        }

        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            baseVolume = 0.05f;
            pitchRange = 1.2f;
            minPitch = 0.4f;
            spoolUpSpeed = 5f;
            spoolDownSpeed = 1.5f;
            pitchCurveExponent = 1.6f;

            if (!Clip)
            {
                AddDefaultClip("TurboWhistle");
            }
        }

        public override void VC_Update(float DeltaTime)
        {
            base.VC_Update(DeltaTime);

            if (!source || !source.clip)
            {
                return;
            }

            bool engineRunning = vehicleController.powertrain.engine.isRunning;
            bool fiEnabled = vehicleController.powertrain.engine.forcedInduction.useForcedInduction;

            if (engineRunning && fiEnabled)
            {
                float targetBoost = Mathf.Clamp01(vehicleController.powertrain.engine.forcedInduction.boost);
                float speed = targetBoost > _smoothedBoost ? spoolUpSpeed : spoolDownSpeed;
                _smoothedBoost = Mathf.Lerp(_smoothedBoost, targetBoost, DeltaTime * speed);

                // volume = boost^1.5
                float volFactor = Mathf.Pow(_smoothedBoost, 1.5f);
                SetVolume(Mathf.Clamp01(baseVolume * volFactor));

                // pitch shaped by inverse exponent
                float curvedBoost = Mathf.Pow(_smoothedBoost, 1f / pitchCurveExponent);
                float pitch = minPitch + (pitchRange * curvedBoost);
                SetPitch(Mathf.Max(0.1f, pitch));

                if (source && !source.isPlaying)
                {
                    Play();
                }
            }
            else
            {
                if (_smoothedBoost > 0.01f)
                {
                    _smoothedBoost = Mathf.Lerp(_smoothedBoost, 0f, DeltaTime * 5f);
                    // same boost^1.5 gain law as the running branch, so the fade-out does not step up
                    SetVolume(Mathf.Clamp01(baseVolume * Mathf.Pow(_smoothedBoost, 1.5f)));
                    float curvedBoost = Mathf.Pow(_smoothedBoost, 1f / pitchCurveExponent);
                    SetPitch(Mathf.Max(0.1f, minPitch + (pitchRange * curvedBoost)));
                }
                else if (source && source.isPlaying)
                {
                    SetVolume(0);
                    Stop();
                }
            }
        }
    }
}

#if UNITY_EDITOR

namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    [CustomPropertyDrawer(typeof(ForcedInductionComponent))]
    public partial class ForcedInductionComponentDrawer : SoundComponentDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.FloatSlider("pitchRange", 0f, 5f, "Narrow", "Wide");
            drawer.FloatSlider("minPitch", 0f, 2f, "Low", "High");
            drawer.FloatSlider("pitchCurveExponent", 0.5f, 3f, "Late Rise", "Early Rise");
            drawer.FloatSlider("spoolUpSpeed", 0.1f, 20f, "Slow", "Fast");
            drawer.FloatSlider("spoolDownSpeed", 0.1f, 20f, "Slow", "Fast");

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
