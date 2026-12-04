// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using NWH.VehiclePhysics2.Sound.SoundComponents;
using UnityEngine;
using UnityEngine.Audio;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules.NOS
{
    /// <summary>
    /// Looping 'hiss' while NOS is injecting, using the engine source GameObject and mixer group.
    /// </summary>
    [Serializable]
    public partial class NOSSoundComponent : SoundComponent
    {
        /// <summary>
        /// Parent NOS module, read for the activation state. Set by NOSModule during initialization.
        /// </summary>
        [NonSerialized]
        public NOSModule nosModule;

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
            get { return 90; }
        }

        public override bool InitLoop
        {
            get { return true; }
        }


        /// <summary>
        /// Sets base volume and loads the default NOS clip from resources when none is assigned.
        /// </summary>
        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            baseVolume = 0.2f;
            if (Clip == null)
            {
                Clip = Resources.Load(VehicleController.DEFAULT_RESOURCES_PATH + "Sound/NOS") as AudioClip;
                if (Clip == null)
                {
                    Debug.LogWarning(
                        $"Audio Clip for sound component {GetType().Name} could not be loaded from resources. Source will not play.");
                }
            }
        }


        /// <summary>
        /// Plays while the NOS module is injecting, stops otherwise.
        /// </summary>
        /// <param name="DeltaTime">Time since last update in seconds.</param>
        public override void VC_Update(float DeltaTime)
        {
            base.VC_Update(DeltaTime);

            if (nosModule == null || !source) return;

            if (nosModule.IsUsingNOS)
            {
                SetVolume(baseVolume);
                Play();
            }
            else
            {
                Stop();
            }
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Modules.NOS
{
    [CustomPropertyDrawer(typeof(NOSSoundComponent))]
    public partial class NOSSoundComponentDrawer : SoundComponentDrawer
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
