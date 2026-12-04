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
    /// Pneumatic brake release hiss, as heard on trucks and buses. Plays only while
    /// the engine is running and chooses randomly from the assigned audio clips.
    /// </summary>
    [Serializable]
    public partial class AirBrakeComponent : SoundComponent
    {
        /// <summary>
        /// Minimum time in seconds that must elapse between successive air brake hiss sounds.
        /// Prevents rapid repeated sounds during frequent brake applications.
        /// </summary>
        [Tooltip("Minimum time between two plays.")]
        public float minInterval = 4f;

        private float _timer;

        public override GameObject ContainerGO
        {
            get { return vehicleController.soundManager.otherSourceGO; }
        }

        public override AudioMixerGroup AudioMixerGroup
        {
            get { return vehicleController.soundManager.otherMixerGroup; }
        }

        public override int Priority
        {
            get { return 150; }
        }


        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            baseVolume = 0.1f;
            if (!Clip)
            {
                AddDefaultClip("AirBrakes");
            }
        }


        public override void VC_Update(float DeltaTime)
        {
            base.VC_Update(DeltaTime);
            _timer += Time.deltaTime;
        }


        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                vehicleController.brakes.onBrakesDeactivate.AddListener(PlayBrakeHiss);
                return true;
            }

            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                vehicleController.brakes.onBrakesDeactivate.RemoveListener(PlayBrakeHiss);
                return true;
            }

            return false;
        }


        /// <summary>
        /// Plays the air brake hiss sound when brakes are released.
        /// Only plays if minimum interval has elapsed and engine is running. Volume is randomized for variation.
        /// </summary>
        public void PlayBrakeHiss()
        {
            if (!source || !HasPlayableClip || _timer < minInterval ||
                !vehicleController.powertrain.engine.isRunning)
            {
                return;
            }

            SetVolume(Random.Range(0.8f, 1.2f) * baseVolume);
            if (source && !source.isPlaying)
            {
                PlayRandomClip();
            }

            _timer = 0f;
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    [CustomPropertyDrawer(typeof(AirBrakeComponent))]
    public partial class AirBrakeComponentDrawer : SoundComponentDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Field("minInterval", true, "s");

            drawer.EndProperty();
            return true;
        }
    }
}
#endif
