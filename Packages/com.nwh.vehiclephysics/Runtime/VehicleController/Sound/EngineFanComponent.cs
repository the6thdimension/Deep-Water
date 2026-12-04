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
    /// Simulates cooling fan or air induction noise that varies with engine RPM.
    /// Volume increases quadratically with RPM to simulate fan speed, while pitch increases linearly.
    /// Commonly used for commercial vehicles, off-road vehicles with clutch-driven fans,
    /// or to add air intake/induction noise to the engine sound.
    /// </summary>
    [Serializable]
    public partial class EngineFanComponent : SoundComponent
    {
        /// <summary>
        /// Base pitch value at idle RPM.
        /// The final pitch is calculated as basePitch + (pitchRange * RPM percentage).
        /// </summary>
        [Tooltip("Starting sound pitch at idle RPM.")]
        public float basePitch = 1f;

        /// <summary>
        /// Additional pitch added at maximum RPM.
        /// At redline, the pitch will be basePitch + pitchRange.
        /// Lower values (0.2-0.5) suit cooling fans, higher values (1-2) work better for induction noise.
        /// </summary>
        [Range(0, 4)]
        [Tooltip("Pitch range, redline pitch equals basePitch + pitchRange.")]
        public float pitchRange = 0.5f;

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
            get { return 100; }
        }

        public override bool InitLoop
        {
            get { return true; }
        }


        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            baseVolume = 0.05f;
            if (!Clip)
            {
                AddDefaultClip("EngineFan");
            }
        }


        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                vehicleController.powertrain.engine.onStart.AddListener(Play);
                vehicleController.powertrain.engine.onStop.AddListener(Stop);

                if (vehicleController.powertrain.engine.isRunning)
                {
                    Play();
                }
                else
                {
                    Stop();
                }

                return true;
            }

            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                vehicleController.powertrain.engine.onStart.RemoveListener(Play);
                vehicleController.powertrain.engine.onStop.RemoveListener(Stop);

                return true;
            }

            return false;
        }


        public override void VC_Update(float DeltaTime)
        {
            base.VC_Update(DeltaTime);
            float rpmPercent = vehicleController.powertrain.engine.rpmPercent;
            SetVolume(rpmPercent * rpmPercent * baseVolume);
            SetPitch(basePitch + pitchRange * rpmPercent);
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    [CustomPropertyDrawer(typeof(EngineFanComponent))]
    public partial class EngineFanComponentDrawer : SoundComponentDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Field("basePitch");
            drawer.Field("pitchRange");

            drawer.EndProperty();
            return true;
        }
    }
}
#endif