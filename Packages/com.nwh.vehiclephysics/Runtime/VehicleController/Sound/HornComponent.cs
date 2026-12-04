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
    /// Loops the horn sound while horn input is active and stops immediately on release,
    /// allowing both short beeps and sustained honks.
    /// </summary>
    [Serializable]
    public partial class HornComponent : SoundComponent
    {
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
            get { return true; }
        }

        public override int Priority
        {
            get { return 200; }
        }


        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            if (!Clip)
            {
                AddDefaultClip("Horn");
            }
        }


        public override void VC_Update(float DeltaTime)
        {
            base.VC_Update(DeltaTime);

            if (source == null) return;

            if (vehicleController.input.Horn)
            {
                SetVolume(baseVolume);
                if (!source.isPlaying)
                {
                    Play();
                }
            }
            else if (source.isPlaying)
            {
                Stop();
            }
        }
    }
}

#if UNITY_EDITOR

namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    [CustomPropertyDrawer(typeof(HornComponent))]
    public partial class HornComponentDrawer : SoundComponentDrawer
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