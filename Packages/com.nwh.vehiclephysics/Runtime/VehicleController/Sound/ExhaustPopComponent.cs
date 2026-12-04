// // ╔════════════════════════════════════════════════════════════════╗
// // ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// // ║    Licensed under Unity Asset Store Terms of Service:          ║
// // ║        https://unity.com/legal/as-terms                        ║
// // ║    Use permitted only in compliance with the License.          ║
// // ║    Distributed "AS IS", without warranty of any kind.          ║
// // ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using NWH.Common.Vehicles;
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
    /// Exhaust popping and backfire sound.
    /// Triggered during deceleration, gear shifts, or when hitting rev limiter.
    /// </summary>
    [Serializable]
    public partial class ExhaustPopComponent : SoundComponent
    {
        /// <summary>
        /// Defines the trigger source for exhaust pop sounds.
        /// </summary>
        public enum PopSource
        {
            /// <summary>
            /// Pops are triggered when the engine hits the rev limiter.
            /// </summary>
            RevLimiter,

            /// <summary>
            /// Pops are triggered by exhaust flash visual effects. Requires ExhaustFlash effect to be configured.
            /// </summary>
            ExhaustFlash,
        }

        /// <summary>
        /// Multiplier for pop frequency during deceleration (throttle off, RPM > 40%).
        /// </summary>
        [Tooltip("The number of pops under deceleration.")]
        public float decelerationPopChanceCoeff = 1f;

        /// <summary>
        /// Probability of pop per trigger event (0.1 = 10% chance).
        /// </summary>
        [Tooltip("Each time there is an exhaust flash or rev limiter is hit, what is the chance of exhaust pop?")]
        public float popChance = 1.0f;

        /// <summary>
        /// Minimum time in seconds between consecutive pops, across all trigger sources.
        /// </summary>
        [Tooltip(
            "Minimum seconds between pops, shared by every trigger (deceleration, shift, rev limiter). The rev limiter re-arms each cutoff cycle, so without a floor holding throttle on the limiter sprays a continuous burble. Default 0.25 caps the rate at ~4/s while keeping crackle.")]
        public float minPopInterval = 0.25f;

        /// <summary>
        /// Enable random pops during deceleration (throttle off, RPM > 40%).
        /// </summary>
        [Tooltip("Should pops happen randomly when the vehicle is decelerating with the throttle released?")]
        public bool popOnDeceleration = true;

        /// <summary>
        /// Enable pops during gear shifts.
        /// </summary>
        [Tooltip("Should pops happen when the transmission shifts gears under load?")]
        public bool popOnShift = true;

        /// <summary>
        /// Event that triggers pops (ExhaustFlash or RevLimiter).
        /// </summary>
        [Tooltip(
            "The source for the pop trigger. \r\nIf ExhaustFlash is selected, ExhaustFlash effect needs to be set up for this to work.")]
        public PopSource popSource = PopSource.ExhaustFlash;

        public override GameObject ContainerGO
        {
            get { return vehicleController.soundManager.exhaustSourceGO; }
        }

        public override AudioMixerGroup AudioMixerGroup
        {
            get { return vehicleController.soundManager.engineMixerGroup; }
        }

        public override bool InitLoop
        {
            get { return false; }
        }

        public override int Priority
        {
            get { return 160; }
        }


        public override void VC_FixedUpdate(float DeltaTime)
        {
            base.VC_FixedUpdate(DeltaTime);

            if (vehicleController == null || vehicleController.powertrain == null || vehicleController.powertrain.engine == null)
            {
                return;
            }

            var engine = vehicleController.powertrain.engine;

            // No backfire from an engine that isn't combusting: cranking, stalled, or coasting with
            // ignition off all leave throttlePosition at 0 and can carry rpmPercent above the gate.
            if (popOnDeceleration && engine.isRunning && !engine.starterActive &&
                engine.throttlePosition < Vehicle.INPUT_DEADZONE &&
                engine.rpmPercent > 0.4f)
            {
                // chance rolled here against dt; force=true skips the roll in TriggerPop
                if (Random.Range(0f, 1f) < popChance * decelerationPopChanceCoeff * DeltaTime)
                {
                    // quieter, lower pitch than rev limiter pops
                    TriggerPop(0.6f, 0.9f, true);
                }
            }
        }


        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            baseVolume = 0.3f;

            if (!Clip)
            {
                AddDefaultClip("ExhaustPop");
            }
        }


        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                if (popSource == PopSource.RevLimiter && vehicleController.powertrain?.engine != null)
                {
                    vehicleController.powertrain.engine.onRevLimiter.AddListener(OnRevLimiterEvent);
                }
                else if (popSource == PopSource.ExhaustFlash && vehicleController.effectsManager?.exhaustFlash != null)
                {
                    vehicleController.effectsManager.exhaustFlash.onFlash.AddListener(OnRevLimiterEvent);
                }

                if (popOnShift && vehicleController.powertrain?.transmission != null)
                {
                    vehicleController.powertrain.transmission.onShift.AddListener(OnShiftEvent);
                }

                return true;
            }

            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                if (vehicleController.powertrain?.engine != null)
                {
                    vehicleController.powertrain.engine.onRevLimiter.RemoveListener(OnRevLimiterEvent);
                }

                if (vehicleController.effectsManager?.exhaustFlash != null)
                {
                    vehicleController.effectsManager.exhaustFlash.onFlash.RemoveListener(OnRevLimiterEvent);
                }

                if (vehicleController.powertrain?.transmission != null)
                {
                    vehicleController.powertrain.transmission.onShift.RemoveListener(OnShiftEvent);
                }

                return true;
            }

            return false;
        }

        // rpm fraction below which a pop is not a combustion event (idle, or D/N/R selection at a standstill)
        private const float MinPopRpmPercent = 0.4f;

        private void OnRevLimiterEvent()
        {
            var engine = vehicleController.powertrain.engine;

            // No flash-driven pop from a dead or idling engine, e.g. shuffling D/N/R while stopped.
            // Rev limiter and high-rev shift flashes still pass.
            if (!engine.isRunning || engine.starterActive || engine.rpmPercent < MinPopRpmPercent)
            {
                return;
            }

            // louder, higher pitch; not forced so popChance still applies
            TriggerPop(1.2f, 1.1f, false);
        }

        private void OnShiftEvent()
        {
            if (!popOnShift) return;

            // input throttle, not engine throttle, which the transmission cuts to 0 during the shift
            if (vehicleController.powertrain.engine.rpmPercent > 0.5f &&
                vehicleController.input.Throttle > 0.5f)
            {
                TriggerPop(1.3f, 1.0f, false);
            }
        }

        /// <summary>
        /// Plays an exhaust pop with randomized volume and pitch.
        /// Skips the popChance roll; the minPopInterval rate floor still applies.
        /// </summary>
        public void Pop()
        {
            TriggerPop(1f, 1f, true);
        }

        private float _lastPopTime = -999f;

        private void TriggerPop(float volumeMult, float pitchMult, bool force)
        {
            // Rate floor shared by every trigger. Stops the rev limiter (which re-arms each cutoff
            // cycle while RPM sits at the limit) from spraying a continuous burble when throttle is held.
            if (minPopInterval > 0f && Time.time - _lastPopTime < minPopInterval)
            {
                return;
            }

            // event triggers roll popChance here unless already rolled by the caller
            if (!force && Random.Range(0f, 1f) > popChance)
            {
                return;
            }

            if (clips.Count == 0 || source == null) return;

            _lastPopTime = Time.time;

            // higher pitch towards redline
            float rpmPitch = Mathf.Lerp(0.8f, 1.1f, vehicleController.powertrain.engine.rpmPercent);
            float randomPitch = Random.Range(0.9f, 1.1f);

            SetPitch(rpmPitch * randomPitch * pitchMult);

            float randomVol = Random.Range(0.8f, 1.2f);
            SetVolume(baseVolume);

            // PlayOneShot so overlapping pops burble instead of cutting each other off
            source.PlayOneShot(clips[Random.Range(0, clips.Count)], randomVol * volumeMult);
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    [CustomPropertyDrawer(typeof(ExhaustPopComponent))]
    public partial class ExhaustPopComponentDrawer : SoundComponentDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Field("popSource");
            drawer.Field("popChance");
            drawer.Field("minPopInterval", true, "s");
            drawer.Field("popOnDeceleration");
            drawer.Field("decelerationPopChanceCoeff");
            drawer.Field("popOnShift");

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
