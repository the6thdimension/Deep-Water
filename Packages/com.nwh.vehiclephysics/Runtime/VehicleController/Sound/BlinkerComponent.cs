// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using NWH.VehiclePhysics2.Effects;
using UnityEngine;
using UnityEngine.Audio;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    /// <summary>
    /// Rhythmic clicking sound of turn signal indicators.
    /// Plays distinct sounds for blinker on and off states, synchronized with the blinking lights.
    /// Requires two audio clips: first for the 'on' click, second for the 'off' click. Automatically
    /// triggered by left or right blinker light sources in the Lights Manager.
    /// </summary>
    [Serializable]
    public partial class BlinkerComponent : SoundComponent
    {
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
            get { return 180; }
        }


        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            baseVolume = 0.8f;
            // only fill the missing slots, an already assigned on-clip is kept
            if (clips.Count == 0)
            {
                AddDefaultClip("BlinkerOn");
            }

            if (clips.Count < 2)
            {
                AudioClip offClip = Resources.Load(VehicleController.DEFAULT_RESOURCES_PATH + "Sound/BlinkerOff") as AudioClip;
                if (offClip) clips.Add(offClip);
            }
        }


        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                if (vehicleController.effectsManager.lightsManager.leftBlinkers.lightSources.Count > 0)
                {
                    LightSource ls = vehicleController.effectsManager.lightsManager.leftBlinkers.lightSources[0];
                    ls.onLightTurnedOn.AddListener(PlayBlinkerOn);
                    ls.onLightTurnedOff.AddListener(PlayBlinkerOff);
                }

                if (vehicleController.effectsManager.lightsManager.rightBlinkers.lightSources.Count > 0)
                {
                    LightSource ls = vehicleController.effectsManager.lightsManager.rightBlinkers.lightSources[0];
                    ls.onLightTurnedOn.AddListener(PlayBlinkerOn);
                    ls.onLightTurnedOff.AddListener(PlayBlinkerOff);
                }

                return true;
            }

            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                if (vehicleController.effectsManager.lightsManager.leftBlinkers.lightSources.Count > 0)
                {
                    LightSource ls = vehicleController.effectsManager.lightsManager.leftBlinkers.lightSources[0];
                    ls.onLightTurnedOn.RemoveListener(PlayBlinkerOn);
                    ls.onLightTurnedOff.RemoveListener(PlayBlinkerOff);
                }

                if (vehicleController.effectsManager.lightsManager.rightBlinkers.lightSources.Count > 0)
                {
                    LightSource ls = vehicleController.effectsManager.lightsManager.rightBlinkers.lightSources[0];
                    ls.onLightTurnedOn.RemoveListener(PlayBlinkerOn);
                    ls.onLightTurnedOff.RemoveListener(PlayBlinkerOff);
                }

                return true;
            }

            return false;
        }


        private void PlayBlinkerOn()
        {
            SetVolume(baseVolume);
            Play(0);
        }


        private void PlayBlinkerOff()
        {
            SetVolume(baseVolume);
            Play(1);
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    [CustomPropertyDrawer(typeof(BlinkerComponent))]
    public partial class BlinkerComponentDrawer : SoundComponentDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.EndProperty();
            return true;
        }
    }
}
#endif