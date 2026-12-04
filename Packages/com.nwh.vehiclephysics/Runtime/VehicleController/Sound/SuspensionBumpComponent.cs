// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using System.Collections.Generic;
using NWH.VehiclePhysics2.Powertrain;
using NWH.WheelController3D;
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
    /// Impact sound played when a wheel makes contact with the ground or obstacles.
    /// Triggered when wheels transition from airborne to grounded state. Volume scales with the wheel load
    /// relative to its load rating. Common during jumps, drops, or hitting bumps. Includes a 2-second
    /// startup delay to prevent false triggers when the vehicle spawns.
    /// </summary>
    [Serializable]
    public partial class SuspensionBumpComponent : SoundComponent
    {
        private const float BUMP_SUPPRESSION_DURATION = 2f;

        private List<bool> wheelWasGrounded = new();
        private float      _timeSinceEnable;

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
            get { return 160; }
        }


        /// <summary>
        /// Initializes the legacy grounded-state buffer. Retained as an override for subclasses
        /// compiled against Beta 2; enable-time initialization still owns runtime reset behavior.
        /// </summary>
        protected override void VC_Initialize()
        {
            wheelWasGrounded = new List<bool>();
            foreach (WheelComponent unused in vehicleController.powertrain.wheels)
            {
                wheelWasGrounded.Add(true);
            }

            base.VC_Initialize();
        }


        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                _timeSinceEnable = 0f;
                wheelWasGrounded.Clear();
                foreach (WheelComponent wheel in vehicleController.powertrain.wheels)
                {
                    WheelController wheelController = wheel?.wheelController;
                    wheelWasGrounded.Add(!wheelController || wheelController.isGrounded);
                }

                return true;
            }

            return false;
        }


        public override void VC_FixedUpdate(float DeltaTime)
        {
            base.VC_FixedUpdate(DeltaTime);

            bool suppressBumps = _timeSinceEnable < BUMP_SUPPRESSION_DURATION;
            _timeSinceEnable += DeltaTime;

            List<WheelComponent> wheels = vehicleController.powertrain.wheels;
            if (wheelWasGrounded.Count > wheels.Count)
            {
                wheelWasGrounded.RemoveRange(wheels.Count, wheelWasGrounded.Count - wheels.Count);
            }

            for (int i = 0; i < wheels.Count; i++)
            {
                WheelController wheelController = wheels[i]?.wheelController;
                if (i >= wheelWasGrounded.Count)
                {
                    wheelWasGrounded.Add(true);
                }

                // Keep missing slots grounded so restoring a wheel cannot trigger a false impact.
                bool isGrounded  = !wheelController || wheelController.isGrounded;
                bool wasGrounded = wheelWasGrounded[i];
                if (wheelController && !suppressBumps && isGrounded && !wasGrounded)
                {
                    PlayBumpSound(wheelController);
                }

                wheelWasGrounded[i] = isGrounded;
            }
        }


        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            baseVolume = 0.4f;
            if (!Clip)
            {
                AddDefaultClip("SuspensionBump");
            }
        }


        private void PlayBumpSound(WheelController wheel)
        {
            float newPitch  = Random.Range(0.7f, 1.3f);
            float newVolume = baseVolume * Mathf.Clamp01(wheel.load / wheel.loadRating);

            SetPitch(newPitch);
            SetVolume(newVolume);
            PlayRandomClip();
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    [CustomPropertyDrawer(typeof(SuspensionBumpComponent))]
    public partial class SuspensionBumpComponentDrawer : SoundComponentDrawer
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
