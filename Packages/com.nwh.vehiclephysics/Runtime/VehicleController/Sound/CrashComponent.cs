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
    /// Plays a vehicle collision sound at the contact point, with volume scaled by
    /// collision velocity magnitude. Chooses randomly from the assigned audio clips.
    /// </summary>
    [Serializable]
    public partial class CrashComponent : SoundComponent
    {
        /// <summary>
        /// Amount of random pitch variation applied to each collision sound.
        /// Randomizes pitch in range [basePitch * (1 ± pitchRandomness)] to make impacts sound unique.
        /// Value of 0.4 allows pitch variation between 0.6x and 1.4x base pitch.
        /// </summary>
        [Range(0, 0.5f)]
        [Tooltip(
            "Different random pitch in range [basePitch + (1 +- pitchRandomness)] is set each time a collision happens.")]
        public float pitchRandomness = 0.4f;

        /// <summary>
        /// Scales collision velocity into a 0-1 volume ramp, so volume reaches baseVolume at
        /// 5 / velocityMagnitudeEffect m/s and every harder impact plays at that same volume.
        /// Lower values stretch the ramp and keep volume varying up to higher impact speeds.
        /// </summary>
        [Range(0, 5)]
        [Tooltip("Higher values result in collisions getting louder for the given collision velocity magnitude.")]
        public float velocityMagnitudeEffect = 1f;

        public override GameObject ContainerGO
        {
            get { return vehicleController.soundManager.crashSourceGO; }
        }

        public override AudioMixerGroup AudioMixerGroup
        {
            get { return vehicleController.soundManager.otherMixerGroup; }
        }

        public override int Priority
        {
            get { return 80; }
        }


        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            baseVolume = 0.4f;
            if (!Clip)
            {
                AddDefaultClip("Crash");
            }
        }


        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                vehicleController.onCollision.AddListener(PlayCollisionSound);
                return true;
            }

            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                vehicleController.onCollision.RemoveListener(PlayCollisionSound);
                return true;
            }

            return false;
        }


        /// <summary>
        /// Plays a collision sound based on impact parameters.
        /// Volume is calculated from the collision's relative velocity magnitude and the velocityMagnitudeEffect multiplier.
        /// Pitch is randomized based on pitchRandomness. Sound position is set to the first contact point.
        /// </summary>
        /// <param name="collision">Unity collision data containing contact points and relative velocity.</param>
        public void PlayCollisionSound(Collision collision)
        {
            if (!IsActive)
            {
                return;
            }

            if (collision == null || collision.contactCount == 0)
            {
                return;
            }

            vehicleController.soundManager.crashSourceGO.transform.position = collision.GetContact(0).point;

            float newVolume =
                Mathf.Clamp01(collision.relativeVelocity.magnitude * 0.2f * velocityMagnitudeEffect) *
                baseVolume;
            newVolume = Mathf.Clamp01(newVolume);
            float newPitch = Random.Range(1f - pitchRandomness, 1f + pitchRandomness);

            SetVolume(newVolume);
            SetPitch(newPitch);
            PlayRandomClip();
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    [CustomPropertyDrawer(typeof(CrashComponent))]
    public partial class CrashComponentDrawer : SoundComponentDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Field("pitchRandomness");
            drawer.Field("velocityMagnitudeEffect");

            drawer.EndProperty();
            return true;
        }
    }
}

#endif