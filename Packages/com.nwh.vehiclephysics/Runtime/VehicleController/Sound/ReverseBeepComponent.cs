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
using UnityEngine;
using UnityEngine.Audio;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    /// <summary>
    /// Repeating beep warning sound played when vehicle is reversing.
    /// Commonly heard on trucks, buses, and construction vehicles. Beeps once per second when active.
    /// Can be triggered by reverse gear engagement or backward movement regardless of gear.
    /// </summary>
    [Serializable]
    public partial class ReverseBeepComponent : SoundComponent
    {
        /// <summary>
        /// When enabled, beeping occurs whenever the vehicle is moving backward (negative velocity),
        /// regardless of the current gear selection. Useful for vehicles that can roll backward in neutral.
        /// </summary>
        [Tooltip("Should beeping happen on negative velocity, ignoring the current gear?")]
        public bool beepOnNegativeVelocity = true;

        /// <summary>
        /// When enabled, beeping occurs when the transmission is in reverse gear (gear less than 0),
        /// even if the vehicle is not yet moving backward.
        /// </summary>
        [Tooltip("Should beeping happen when in reverse?")]
        public bool beepOnReverseGear = true;

        private Coroutine _beepCoroutine;

        public override GameObject ContainerGO
        {
            get { return vehicleController.soundManager.otherSourceGO; }
        }

        public override AudioMixerGroup AudioMixerGroup
        {
            get { return vehicleController.soundManager.otherMixerGroup; }
        }

        public override bool InitLoop
        {
            get { return false; }
        }

        public override int Priority
        {
            get { return 160; }
        }


        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            if (!Clip)
            {
                AddDefaultClip("ReverseBeep");
            }
        }


        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                _beepCoroutine = vehicleController.StartCoroutine(BeepCoroutine());
                return true;
            }

            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                if (_beepCoroutine != null)
                {
                    vehicleController.StopCoroutine(_beepCoroutine);
                }

                return true;
            }

            return false;
        }


        private IEnumerator BeepCoroutine()
        {
            WaitForSeconds wait = new WaitForSeconds(1f);
            while (true)
            {
                int  gear                 = vehicleController.powertrain.transmission.Gear;
                bool beepReverse          = beepOnReverseGear && gear < 0;
                bool beepNegativeVelocity = beepOnNegativeVelocity && vehicleController.localForwardVelocity < -0.2f;

                if (beepReverse || beepNegativeVelocity)
                {
                    SetVolume(baseVolume);
                    Play();
                }
                else
                {
                    Stop();
                }

                yield return wait;
            }
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    [CustomPropertyDrawer(typeof(ReverseBeepComponent))]
    public partial class ReverseBeepComponentDrawer : SoundComponentDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Field("beepOnReverseGear");
            drawer.Field("beepOnNegativeVelocity");

            drawer.EndProperty();
            return true;
        }
    }
}

#endif