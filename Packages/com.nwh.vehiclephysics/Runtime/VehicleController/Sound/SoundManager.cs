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
using System.Linq;
using NWH.VehiclePhysics2.Sound.SoundComponents;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Serialization;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Sound
{
    /// <summary>
    /// Manages all vehicle sound effects (engine, transmission, impacts, etc.).
    /// Handles 3D audio, volume mixing, and camera-based interior/exterior filtering.
    /// </summary>
    [Serializable]
    public partial class SoundManager : ManagerVehicleComponent
    {
        /// <summary>
        /// Air brake release sound.
        /// </summary>
        [Tooltip("Sound of air brakes releasing air. Supports multiple clips.")]
        public AirBrakeComponent airBrakeComponent = new();

        /// <summary>
        /// Turn signal tick-tock sound.
        /// </summary>
        [Tooltip(
            "Tick-tock sound of a working blinker. First clip is played when blinker is turning on and second clip is played when blinker is turning off.")]
        public BlinkerComponent blinkerComponent = new();

        /// <summary>
        /// Collision impact sound.
        /// </summary>
        [Tooltip("Sound of a vehicle hitting other objects. Supports multiple clips.")]
        public CrashComponent crashComponent = new();

        /// <summary>
        /// Container for crash audio sources.
        /// </summary>
        [Tooltip("GameObject containing all the crash audio sources.")]
        public GameObject crashSourceGO;

        /// <summary>
        /// Doppler effect intensity (0 = off, 1 = full).
        /// </summary>
        [Tooltip("Intensity of doppler effect on vehicle audio sources.")]
        public float dopplerLevel;

        /// <summary>
        /// Engine cooling fan sound.
        /// </summary>
        [Tooltip(
            "Sound of the engine cooling fan. Can also be used to add additional sound layers to the engine instead.")]
        public EngineFanComponent engineFanComponent = new();

        /// <summary>
        /// Mixer group for all engine sounds.
        /// </summary>
        [Tooltip("Mixer group for all engine sounds.")]
        public AudioMixerGroup engineMixerGroup;
        // ***** COMPONENTS *****

        /// <summary>
        /// Granular engine audio synthesis across all RPMs.
        /// </summary>
        [Tooltip("Granular engine audio synthesis across all RPMs.")]
        public EngineRunningComponent engineRunningComponent = new();

        // ***** SOURCE CONTAINERS *****

        /// <summary>
        /// GameObject containing all the engine audio sources.
        /// </summary>
        [Tooltip("GameObject containing all the engine audio sources.")]
        public GameObject engineSourceGO;

        /// <summary>
        /// Engine start / stop component. The first clip is for starting and the second one is for stopping.
        /// </summary>
        [Tooltip("Engine start / stop component. The first clip is for starting and the second one is for stopping.")]
        public EngineStartStopComponent engineStartStopComponent = new();

        /// <summary>
        /// Sound of the engine popping on throttle release.
        /// </summary>
        [Tooltip("Sound of the engine popping on throttle release.")]
        public ExhaustPopComponent exhaustPopComponent = new();

        /// <summary>
        /// GameObject containing all the exhaust audio sources.
        /// </summary>
        [Tooltip("GameObject containing all the exhaust audio sources.")]
        public GameObject exhaustSourceGO;

        /// <summary>
        /// Sound from changing gears. Supports multiple clips.
        /// </summary>
        [Tooltip("Sound from changing gears. Supports multiple clips.")]
        public GearChangeComponent gearChangeComponent = new();

        /// <summary>
        /// Horn sound.
        /// </summary>
        [Tooltip("Horn sound.")]
        public HornComponent hornComponent = new();

        /// <summary>
        /// Sound attenuation in decibels when camera is inside the vehicle.
        /// Negative values reduce volume. Applied when the active camera enters the vehicle.
        /// </summary>
        [Tooltip("Sound attenuation inside the vehicle.")]
        public float interiorAttenuation = -5f;

        /// <summary>
        /// Low-pass filter cutoff frequency in Hz for interior audio.
        /// Frequencies above this value will be attenuated when camera is inside the vehicle.
        /// Lower values create a more muffled interior sound (typical range: 500-5000 Hz).
        /// </summary>
        [Tooltip("Frequencies above this frequency will be attenuated.")]
        public float lowPassFrequency = 1700f;

        /// <summary>
        /// Resonance quality factor of the low-pass filter.
        /// Determines how sharply frequencies drop off after the cutoff frequency.
        /// Lower values (0.1-1) create a gradual rolloff, higher values (1-10) create a sharper cutoff.
        /// </summary>
        [Range(0.01f, 10f)]
        [Tooltip(
            "    Determines the slope of the low pass filter, i.e. how fast the frequencies will drop off \r\n    after the low pass frequency.")]
        public float lowPassQ = 0.5f;

        /// <summary>
        /// Main mixer group, affecting all other groups.
        /// </summary>
        [Tooltip("Main mixer group, affecting all other groups.")]
        public AudioMixerGroup masterGroup;

        // ***** MASTER SETTINGS *****

        /// <summary>
        /// Master volume multiplier for all sound components on this vehicle.
        /// Range of 0 to 2 allows for volume boost beyond 100%.
        /// To adjust volume globally across all vehicles, use the Audio Mixer instead.
        /// </summary>
        [Range(0, 2)]
        [Tooltip(
            "    Master volume of a vehicle. To adjust volume of all vehicles or their components check audio mixer.")]
        public float masterVolume = 1f;

        // ***** MIXER GROUPS *****

        /// <summary>
        /// Optional custom mixer. If left empty, default will be used (VehicleAudioMixer in the Resources folder).
        /// </summary>
        [Tooltip(
            "    Optional custom mixer. If left empty default will be used (VehicleAudioMixer in Resources folder).")]
        public AudioMixer mixer;

        /// <summary>
        /// Mixer group for misc sounds.
        /// </summary>
        [Tooltip("Mixer group for misc sounds.")]
        public AudioMixerGroup otherMixerGroup;

        /// <summary>
        /// GameObject containing all other audio sources.
        /// </summary>
        [Tooltip("GameObject containing all other audio sources.")]
        public GameObject otherSourceGO;

        /// <summary>
        /// Reverse beep used as warning on most commercial vehicles.
        /// </summary>
        [Tooltip("Reverse beep used as warning on most commercial vehicles.")]
        public ReverseBeepComponent reverseBeepComponent = new();

        /// <summary>
        /// Spatial blend of all audio sources between 2D (0) and 3D (1).
        /// Higher values increase positional audio effect. Cannot be changed at runtime.
        /// </summary>
        [Range(0, 1)]
        [Tooltip("Spatial blend of all audio sources. Cannot be changed at runtime.")]
        public float spatialBlend = 0.6f;

        /// <summary>
        /// Mixer group for sounds caused by wheel interaction with the surface.
        /// </summary>
        [Tooltip("Mixer group for sounds caused by wheel interaction with the surface.")]
        public AudioMixerGroup surfaceNoiseMixerGroup;

        /// <summary>
        /// Sound from wheels hitting ground and/or obstacles. Supports multiple clips.
        /// </summary>
        [Tooltip("Sound from wheels hitting ground and/or obstacles. Supports multiple clips.")]
        public SuspensionBumpComponent suspensionBumpComponent = new();

        /// <summary>
        /// Mixer group for everything related to the transmission.
        /// </summary>
        [Tooltip("Mixer group for everything related to the transmission.")]
        public AudioMixerGroup transmissionMixerGroup;

        /// <summary>
        /// GameObject containing all transmission audio sources.
        /// </summary>
        [Tooltip("GameObject containing all transmission audio sources.")]
        public GameObject transmissionSourceGO;

        /// <summary>
        /// Transmission whine from straight cut gears or just a noisy gearbox.
        /// </summary>
        [Tooltip("Transmission whine from straight cut gears or just a noisy gearbox.")]
        public TransmissionWhineComponent transmissionWhineComponent = new();

        /// <summary>
        /// Sound of turbo's wastegate. Supports multiple clips.
        /// </summary>
        [Tooltip("Sound of turbo's wastegate. Supports multiple clips.")]
        public TurboFlutterComponent turboFlutterComponent = new();

        /// <summary>
        /// Forced induction whistle component. Can be used for air intake noise or supercharger if spool-up time is set to 0
        /// under engine settings.
        /// </summary>
        [FormerlySerializedAs("turboWhistleComponent")]
        [Tooltip(
            "Forced induction whistle component. Can be used for air intake noise or supercharger if spool up time is set to 0 under engine settings.")]
        public ForcedInductionComponent forcedInductionComponent = new();

        /// <summary>
        /// Sound produced by a wheel skidding over a surface. Tire squeal.
        /// </summary>
        [Tooltip("Sound produced by a wheel skidding over a surface. Tire squeal.")]
        public WheelSkidComponent wheelSkidComponent = new();

        /// <summary>
        /// Sound produced by a wheel rolling over a surface. Tire hum.
        /// </summary>
        [Tooltip("Sound produced by a wheel rolling over a surface. Tire hum.")]
        public WheelTireNoiseComponent wheelTireNoiseComponent = new();

        private sealed class CabinMixerState
        {
            public readonly List<SoundManager> activeManagers = new();
            public float attenuation;
            public float lowPassFrequency;
            public float lowPassQ;
        }

        private static readonly Dictionary<AudioMixer, CabinMixerState> CabinMixerStates = new();


        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCabinMixerStates()
        {
            CabinMixerStates.Clear();
        }


        protected override void VC_Initialize()
        {
            // Create container game objects for positional audio
            Vector3 enginePos = vehicleController.powertrain?.engine?.position ?? new Vector3(0f, 0.4f, 1.5f);
            Vector3 transmissionPos = vehicleController.powertrain?.transmission?.position ?? new Vector3(0f, 0.2f, 0.2f);
            Vector3 exhaustPos = vehicleController.powertrain?.engine?.exhaustPosition ?? new Vector3(0f, 0.1f, -2f);

            CreateSourceGO("EngineAudioSources", enginePos, vehicleController.transform,
                           ref engineSourceGO);
            CreateSourceGO("CrashAudioSources", Vector3.zero, vehicleController.transform,
                           ref crashSourceGO);
            CreateSourceGO("TransmissionAudioSources", transmissionPos,
                           vehicleController.transform, ref transmissionSourceGO);
            CreateSourceGO("ExhaustAudioSources", exhaustPos, vehicleController.transform,
                           ref exhaustSourceGO);
            CreateSourceGO("OtherAudioSources", new Vector3(0, 0.2f, 0), vehicleController.transform,
                           ref otherSourceGO);

            // Load and set up the mixer
            if (!mixer)
            {
                mixer = Resources.Load("NWH Vehicle Physics 2/Defaults/Sound/VehicleAudioMixer") as AudioMixer;
            }

            Debug.Assert(mixer, "Audio mixer is not assigned. Assign it under Sound tab.");

            if (mixer)
            {
                masterGroup            = mixer.FindMatchingGroups("Master").FirstOrDefault();
                engineMixerGroup       = mixer.FindMatchingGroups("Engine").FirstOrDefault();
                transmissionMixerGroup = mixer.FindMatchingGroups("Transmission").FirstOrDefault();
                surfaceNoiseMixerGroup = mixer.FindMatchingGroups("SurfaceNoise").FirstOrDefault();
                otherMixerGroup        = mixer.FindMatchingGroups("Other").FirstOrDefault();
                GetOrCreateCabinMixerState(mixer);
            }

            base.VC_Initialize();
        }


        /// <summary>
        /// Sets defaults to all the basic sound components when the script is first added or reset is called.
        /// </summary>
        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            if (!mixer)
            {
                mixer = Resources.Load<AudioMixer>(VehicleController.DEFAULT_RESOURCES_PATH +
                                                   "Sound/VehicleAudioMixer");
                if (!mixer)
                {
                    Debug.LogWarning("VehicleAudioMixer resource could not be loaded from resources.");
                }
            }
        }


        protected override void FillComponentList()
        {
            _components = new List<VehicleComponent>
            {
                engineStartStopComponent,
                engineRunningComponent,
                engineFanComponent,
                exhaustPopComponent,
                forcedInductionComponent,
                turboFlutterComponent,
                transmissionWhineComponent,
                gearChangeComponent,
                airBrakeComponent,
                blinkerComponent,
                hornComponent,
                wheelSkidComponent,
                wheelTireNoiseComponent,
                crashComponent,
                suspensionBumpComponent,
                reverseBeepComponent,
            };
        }


        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                SubscribeToCabinEvents();
                if (vehicleController.CameraInsideVehicle)
                {
                    ApplyInsideVehicleMixerSettings();
                }
                else
                {
                    ApplyOutsideVehicleMixerSettings();
                }
                return true;
            }

            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                ApplyOutsideVehicleMixerSettings();
                UnsubscribeFromCabinEvents();
                return true;
            }

            return false;
        }


        private void ApplyInsideVehicleMixerSettings()
        {
            if (!mixer) return;

            CabinMixerState mixerState = GetOrCreateCabinMixerState(mixer);
            mixerState.activeManagers.Remove(this);
            mixerState.activeManagers.Add(this);
            ApplyCabinMixerState(mixer, mixerState);
        }


        private void ApplyOutsideVehicleMixerSettings()
        {
            if (!mixer) return;

            if (!CabinMixerStates.TryGetValue(mixer, out CabinMixerState mixerState))
            {
                return;
            }

            mixerState.activeManagers.Remove(this);
            ApplyCabinMixerState(mixer, mixerState);
        }


        private void SubscribeToCabinEvents()
        {
            // Remove first so repeated enables cannot accumulate duplicate UnityEvent listeners.
            UnsubscribeFromCabinEvents();
            vehicleController.onCameraEnterVehicle.AddListener(ApplyInsideVehicleMixerSettings);
            vehicleController.onCameraExitVehicle.AddListener(ApplyOutsideVehicleMixerSettings);
            vehicleController.onDisable.AddListener(ApplyOutsideVehicleMixerSettings);
        }


        private void UnsubscribeFromCabinEvents()
        {
            vehicleController.onCameraEnterVehicle.RemoveListener(ApplyInsideVehicleMixerSettings);
            vehicleController.onCameraExitVehicle.RemoveListener(ApplyOutsideVehicleMixerSettings);
            vehicleController.onDisable.RemoveListener(ApplyOutsideVehicleMixerSettings);
        }


        private static CabinMixerState GetOrCreateCabinMixerState(AudioMixer targetMixer)
        {
            if (!CabinMixerStates.TryGetValue(targetMixer, out CabinMixerState mixerState))
            {
                mixerState = new CabinMixerState();
                targetMixer.GetFloat("attenuation",      out mixerState.attenuation);
                targetMixer.GetFloat("lowPassFrequency", out mixerState.lowPassFrequency);
                targetMixer.GetFloat("lowPassQ",         out mixerState.lowPassQ);
                CabinMixerStates.Add(targetMixer, mixerState);
            }

            return mixerState;
        }


        private static void ApplyCabinMixerState(AudioMixer targetMixer, CabinMixerState mixerState)
        {
            for (int i = mixerState.activeManagers.Count - 1; i >= 0; i--)
            {
                SoundManager manager = mixerState.activeManagers[i];
                if (manager == null || manager.vehicleController == null || !manager.IsActive)
                {
                    mixerState.activeManagers.RemoveAt(i);
                }
            }

            int managerCount = mixerState.activeManagers.Count;
            if (managerCount > 0)
            {
                SoundManager owner = mixerState.activeManagers[managerCount - 1];
                targetMixer.SetFloat("attenuation",      owner.interiorAttenuation);
                targetMixer.SetFloat("lowPassFrequency", owner.lowPassFrequency);
                targetMixer.SetFloat("lowPassQ",         owner.lowPassQ);
            }
            else
            {
                targetMixer.SetFloat("attenuation",      mixerState.attenuation);
                targetMixer.SetFloat("lowPassFrequency", mixerState.lowPassFrequency);
                targetMixer.SetFloat("lowPassQ",         mixerState.lowPassQ);
            }
        }


        /// <summary>
        /// Creates a GameObject container for audio sources at the specified position.
        /// Used internally to organize positional audio sources by category.
        /// </summary>
        /// <param name="name">Name of the container GameObject.</param>
        /// <param name="localPosition">Local position relative to the parent transform.</param>
        /// <param name="parent">Parent transform to attach the container to.</param>
        /// <param name="sourceGO">Reference to store the created GameObject.</param>
        public void CreateSourceGO(string name, Vector3 localPosition, Transform parent, ref GameObject sourceGO)
        {
            sourceGO = new GameObject
            {
                name = name,
            };
            sourceGO.transform.SetParent(parent);
            sourceGO.transform.localPosition = localPosition;
        }


        /// <summary>
        /// Registers an external sound component with the manager.
        /// Initializes the component, loads its state, and adds it to the component list.
        /// Use this to add custom sound components at runtime.
        /// </summary>
        /// <param name="component">The sound component to register.</param>
        public void RegisterExternalSoundComponent(SoundComponent component)
        {
            component.VC_Initialize(vehicleController);
            component.VC_LoadStateFromStateSettings();
            // enable creates the source and subscriptions, but only once the manager itself is
            // running and the source containers exist, otherwise the next manager enable pass handles it
            if (IsActive) component.VC_Enable(true);
            component.UpdateLOD();
            _components.Add(component);
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    [CustomPropertyDrawer(typeof(SoundManager))]
    public partial class SoundManagerDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.BeginSubsection("Master Settings");
            drawer.Field("masterVolume");
            drawer.Field("spatialBlend");
            drawer.Field("dopplerLevel");
            drawer.Field("mixer");
            drawer.EndSubsection();

            drawer.BeginSubsection("Interior Settings");
            drawer.Field("interiorAttenuation", true, "dB");
            drawer.Field("lowPassFrequency",    true, "Hz");
            drawer.Field("lowPassQ");
            drawer.EndSubsection();

            drawer.BeginSubsection("Positional Audio");
            drawer.Info("Go to 'Settings' tab to change component positions.");
            drawer.EndSubsection();

            drawer.BeginSubsection("Components");
            int index = drawer.HorizontalToolbar("soundTab",
                                                 new[]
                                                 {
                                                     "Engine",
                                                     "Engine Aux",
                                                     "Forced Ind.",
                                                     "Transmission",
                                                     "Suspension",
                                                     "Ground",
                                                     "Collision",
                                                     "Brakes",
                                                     "Blinkers",
                                                     "Misc",
                                                 });

            switch (index)
            {
                case 0:
                    drawer.Property("engineRunningComponent");
                    break;
                case 1:
                    drawer.Property("engineStartStopComponent");
                    drawer.Property("engineFanComponent");
                    drawer.Property("exhaustPopComponent");
                    break;
                case 2:
                    drawer.Property("forcedInductionComponent");
                    drawer.Property("turboFlutterComponent");
                    break;
                case 3:
                    drawer.Property("transmissionWhineComponent");
                    drawer.Property("gearChangeComponent");
                    break;
                case 4:
                    drawer.Property("suspensionBumpComponent");
                    break;
                case 5:
                    drawer.Property("wheelTireNoiseComponent");
                    drawer.Property("wheelSkidComponent");
                    break;
                case 6:
                    drawer.Property("crashComponent");
                    break;
                case 7:
                    drawer.Property("airBrakeComponent");
                    break;
                case 8:
                    drawer.Property("blinkerComponent");
                    break;
                case 9:
                    drawer.Property("hornComponent");
                    drawer.Property("reverseBeepComponent");
                    break;
                default:
                    drawer.Property("engineRunningComponent");
                    break;
            }

            drawer.EndSubsection();
            drawer.EndProperty();
            return true;
        }
    }
}

#endif
