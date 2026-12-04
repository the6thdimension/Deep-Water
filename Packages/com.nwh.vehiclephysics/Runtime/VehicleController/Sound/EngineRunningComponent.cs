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
using UnityEngine;
using UnityEngine.Audio;
using NWH.VehiclePhysics2.Powertrain;

#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif
#endregion

namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    /// <summary>
    /// Granular engine audio synthesis using per-vehicle AudioSources.
    /// Crossfades multiple RPM samples and controls source-local lowpass, distortion, and dry-level gain.
    /// </summary>
    [Serializable]
    public partial class EngineRunningComponent : SoundComponent
    {
        /// <summary>
        /// SmoothDamp time for RPM and Load transitions.
        /// </summary>
        public float smoothing = 0.1f;

        /// <summary>
        /// Volume reduction when engine is unloaded (coasting).
        /// </summary>
        public float loadVolumeBias = 0.4f;

        /// <summary>
        /// Pitch increase when engine is under load.
        /// </summary>
        public float loadPitchBias = 0.02f;

        /// <summary>
        /// Lower bound for sample playback pitch.
        /// </summary>
        public float minPitch = 0.1f;

        /// <summary>
        /// Upper bound for sample playback pitch.
        /// </summary>
        public float maxPitch = 3.0f;

        /// <summary>
        /// Doppler amount applied to the granular engine sources.
        /// </summary>
        public float dopplerLevel = 0f;

        /// <summary>
        /// Legacy AudioMixer exposed parameter name retained for serialized asset compatibility.
        /// </summary>
        public string mixerVolumeParam = "EngineVolume";

        /// <summary>
        /// Legacy AudioMixer exposed parameter name retained for serialized asset compatibility.
        /// </summary>
        public string mixerLowPassParam = "EngineLowPass";

        /// <summary>
        /// Legacy AudioMixer exposed parameter name retained for serialized asset compatibility.
        /// </summary>
        public string mixerDistortionParam = "EngineDistortion";

        /// <summary>
        /// Legacy AudioMixer exposed parameter name retained for serialized asset compatibility.
        /// </summary>
        public string mixerReverbParam = "EngineReverb";

        /// <summary>
        /// Lowpass filter frequency at idle RPM (Hz).
        /// </summary>
        public float minLowPass = 500f;

        /// <summary>
        /// Lowpass filter frequency at max RPM (Hz).
        /// </summary>
        public float maxLowPass = 18000f;

        /// <summary>
        /// Maximum distortion level (0-1) at full load.
        /// </summary>
        public float maxDistortion = 0.25f;

        /// <summary>
        /// Legacy reverb dry-signal level in millibels when under load.
        /// </summary>
        public float minReverbDB = -1000f;

        /// <summary>
        /// Legacy reverb dry-signal level in millibels when coasting.
        /// </summary>
        public float maxReverbDB = 0f;

        /// <summary>
        /// Additional lowpass frequency (Hz) added when engine is under load.
        /// </summary>
        public float loadLowPassBoost = 6000f;

        /// <summary>
        /// Engine mixer volume ceiling in dB. Volume swells up to this and never exceeds it.
        /// </summary>
        public float maxVolumeDB = 0f;

        /// <summary>
        /// Volume swing in dB between coasting and full load, below the ceiling.
        /// </summary>
        public float loadVolumeBoostDB = 4f;

        /// <summary>
        /// Volume swing in dB between idle and max RPM, below the ceiling.
        /// </summary>
        public float rpmVolumeBoostDB = 0f;

        /// <summary>
        /// Volume falloff curve for crossfading between RPM samples.
        /// </summary>
        // equal-power taper so overlapping layers hold constant loudness
        public AnimationCurve crossfadeCurve = new AnimationCurve(
            new Keyframe(0f, 1f),
            new Keyframe(0.25f, 0.924f),
            new Keyframe(0.5f, 0.707f),
            new Keyframe(0.75f, 0.383f),
            new Keyframe(1f, 0f)
        );

        /// <summary>
        /// RPM-based audio samples for granular synthesis.
        /// </summary>
        public List<EngineSample> engineSamples = new List<EngineSample>();

        /// <summary>
        /// Single RPM sample with associated AudioSource.
        /// </summary>
        [Serializable]
        public class EngineSample
        {
            [HideInInspector] public string name;

            /// <summary>
            /// Audio clip for this RPM range.
            /// </summary>
            public AudioClip clip;

            /// <summary>
            /// RPM at which this sample is recorded.
            /// </summary>
            public float baseRPM = 1000f;

            /// <summary>
            /// Volume multiplier for this sample.
            /// </summary>
            [Range(0f, 2f)]
            public float volume = 1f;

            /// <summary>
            /// Runtime AudioSource instance.
            /// </summary>
            [HideInInspector] public AudioSource source;

            [NonSerialized] public AudioLowPassFilter lowPassFilter;
            [NonSerialized] public AudioDistortionFilter distortionFilter;
        }

        private GameObject _sourcesContainer;
        [NonSerialized] private List<EngineSample> _runtimeSamples;
        private static readonly Dictionary<AudioMixer, HashSet<string>> NeutralizedMixerConfigurations = new();
        private static readonly Dictionary<AudioMixer, HashSet<string>> WarnedMixerConfigurations = new();
        private float _smoothedRPM;
        private float _rpmVelocity;
        private float _smoothedLoad;
        private float _loadVelocity;
        private float _maxRPM = 8000f;
        private float _sourceEffectsVolume = 1f;
        private bool _sourceEffectsEnabled = true;
        private AudioMixerGroup _granularMixerGroup;

        private List<EngineSample> RuntimeSamples => _runtimeSamples ??= new List<EngineSample>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetMixerNeutralizationState()
        {
            NeutralizedMixerConfigurations.Clear();
            WarnedMixerConfigurations.Clear();
        }

        public override GameObject ContainerGO => vehicleController.soundManager.engineSourceGO;
        public override AudioMixerGroup AudioMixerGroup => vehicleController.soundManager.engineMixerGroup;
        public override int Priority => 10;
        public override bool InitLoop => false;
        public override bool InitializeWithNoClips => true; // Uses engineSamples instead of clips

        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();
            baseVolume = 0.6f;
            smoothing = 0.1f;
            if (engineSamples.Count == 0)
            {
                engineSamples.Add(new EngineSample { baseRPM = 1000, clip = null });
            }
        }

        public override bool VC_Enable(bool calledByParent)
        {
            MigrateFromClipsIfNeeded();

            if (base.VC_Enable(calledByParent))
            {
                // sources must exist before PlayAll, an already running engine sends no start event
                InitializeGranularSources();

                if (vehicleController.powertrain.engine != null)
                {
                    _maxRPM = vehicleController.powertrain.engine.revLimiterRPM;

                    vehicleController.powertrain.engine.onStart.AddListener(PlayAll);
                    vehicleController.powertrain.engine.onStop.AddListener(StopAll);

                    if (vehicleController.powertrain.engine.isRunning)
                    {
                        PlayAll();
                    }
                }

                return true;
            }
            return false;
        }

        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                if (vehicleController.powertrain.engine != null)
                {
                    vehicleController.powertrain.engine.onStart.RemoveListener(PlayAll);
                    vehicleController.powertrain.engine.onStop.RemoveListener(StopAll);
                }
                StopAll();
                CleanupSources();
                return true;
            }
            return false;
        }

        /// <summary>
        /// Migrates audio clips from the legacy clips array to engineSamples for backwards compatibility.
        /// </summary>
        /// <returns>True when serialized data was migrated.</returns>
        internal bool MigrateFromClipsIfNeeded()
        {
            // vehicleController is [NonSerialized], so this resolves the engine only at play time.
            // The editor path passes it in explicitly - see the overload below.
            return MigrateFromClipsIfNeeded(vehicleController != null ? vehicleController.powertrain.engine : null);
        }


        /// <summary>
        /// Migration entry point for the editor, which persists the result and so needs the engine
        /// the back-reference cannot supply outside play mode.
        /// </summary>
        /// <returns>True when serialized data was migrated.</returns>
        internal bool MigrateFromClipsIfNeeded(EngineComponent engine)
        {
            engineSamples ??= new List<EngineSample>();

            bool hasValidEngineSamples = false;
            foreach (var sample in engineSamples)
            {
                if (sample != null && sample.clip != null)
                {
                    hasValidEngineSamples = true;
                    break;
                }
            }

            if (hasValidEngineSamples)
            {
                return false;
            }

            if (clips == null || clips.Count == 0)
            {
                return false;
            }

            int validLegacyClipCount = 0;
            for (int i = 0; i < clips.Count; i++)
            {
                if (clips[i] != null)
                {
                    validLegacyClipCount++;
                }
            }
            if (validLegacyClipCount == 0)
            {
                return false;
            }

            // Spread legacy clips evenly over the engine's own rev range, falling back to 7000 rpm
            // only when the engine is not resolvable yet.
            engineSamples.Clear();
            float maxRpm = engine != null && engine.revLimiterRPM > 0f ? engine.revLimiterRPM : 7000f;
            float rpmStep = maxRpm / (clips.Count + 1);
            for (int i = 0; i < clips.Count; i++)
            {
                if (clips[i] != null)
                {
                    engineSamples.Add(new EngineSample
                    {
                        clip = clips[i],
                        baseRPM = rpmStep * (i + 1)
                    });
                }
            }

            // clips is kept. The guard above already makes this run once, and the guessed baseRPM
            // values are a starting point the user has to be able to redo from the original list.
            Debug.Log($"[NWH Engine Audio] Migrated {engineSamples.Count} clips from the legacy clips list to engineSamples, spread over 0-{maxRpm:F0} rpm. Check the base RPM of each sample and save the asset.");
            return engineSamples.Count > 0;
        }

        /// <summary>
        /// Creates AudioSource GameObjects for each EngineSample.
        /// </summary>
        private void InitializeGranularSources()
        {
            CleanupSources();

            _sourcesContainer = new GameObject("GranularEngineSources");
            _sourcesContainer.transform.SetParent(ContainerGO.transform, false);

            foreach (EngineSample sample in engineSamples)
            {
                if (sample != null && sample.clip != null)
                {
                    RuntimeSamples.Add(sample);
                }
            }

            RuntimeSamples.Sort((a, b) => a.baseRPM.CompareTo(b.baseRPM));
            SelectGranularMixerRoute();

            foreach (EngineSample sample in RuntimeSamples)
            {
                GameObject go = new GameObject($"SubSource_{sample.baseRPM}");
                go.transform.SetParent(_sourcesContainer.transform, false);

                AudioSource src = CreateAndRegisterAudioSource(_granularMixerGroup, go);
                if (!src)
                {
                    continue;
                }

                src.clip = sample.clip;
                src.loop = true;
                src.playOnAwake = false;
                src.spatialBlend = InitSpatialBlend;
                src.dopplerLevel = dopplerLevel;
                src.priority = Priority;
                src.volume = 0f;

                sample.source = src;
                if (_sourceEffectsEnabled)
                {
                    sample.lowPassFilter = go.AddComponent<AudioLowPassFilter>();
                    sample.distortionFilter = go.AddComponent<AudioDistortionFilter>();
                }
            }
        }

        private void SelectGranularMixerRoute()
        {
            AudioMixerGroup engineGroup = AudioMixerGroup;
            AudioMixerGroup masterGroup = vehicleController.soundManager.masterGroup;

            _granularMixerGroup = engineGroup ? engineGroup : masterGroup;
            _sourceEffectsEnabled = true;

            if (!engineGroup || NeutralizeLegacyMixerEffects(engineGroup.audioMixer))
            {
                return;
            }

            if (masterGroup)
            {
                // A custom Engine group with non-exposed effects cannot be neutralized safely. Bypass
                // that group while retaining any intentional fixed/global processing on Master.
                _granularMixerGroup = masterGroup;
                return;
            }

            // With no alternate parent route, keep the custom Engine bus audible but do not stack another
            // low-pass/distortion shaping on top of unknown processing.
            _sourceEffectsEnabled = false;
        }

        private bool NeutralizeLegacyMixerEffects(AudioMixer mixer)
        {
            if (!mixer)
            {
                return false;
            }

            string[] parameters =
            {
                mixerVolumeParam,
                mixerLowPassParam,
                mixerDistortionParam,
                mixerReverbParam,
            };
            float[] neutralValues = { 0f, 22000f, 0f, 0f };

            var distinctParameters = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < parameters.Length; i++)
            {
                if (string.IsNullOrEmpty(parameters[i]) || !distinctParameters.Add(parameters[i]))
                {
                    WarnMixerFallbackOnce(mixer, parameters, "parameter names must be non-empty and distinct");
                    return false;
                }
            }

            string configuration = string.Join("|", parameters);
            if (ContainsMixerConfiguration(NeutralizedMixerConfigurations, mixer, configuration))
            {
                return true;
            }

            var previousValues = new float[parameters.Length];
            for (int i = 0; i < parameters.Length; i++)
            {
                if (!mixer.GetFloat(parameters[i], out previousValues[i]))
                {
                    WarnMixerFallbackOnce(mixer, parameters, $"parameter '{parameters[i]}' is not exposed");
                    return false;
                }
            }

            for (int i = 0; i < parameters.Length; i++)
            {
                if (mixer.SetFloat(parameters[i], neutralValues[i]))
                {
                    continue;
                }

                for (int restoreIndex = 0; restoreIndex < parameters.Length; restoreIndex++)
                {
                    mixer.SetFloat(parameters[restoreIndex], previousValues[restoreIndex]);
                }
                WarnMixerFallbackOnce(mixer, parameters, $"parameter '{parameters[i]}' rejected its neutral value");
                return false;
            }

            AddMixerConfiguration(NeutralizedMixerConfigurations, mixer, configuration);
            return true;
        }

        private static void WarnMixerFallbackOnce(AudioMixer mixer, string[] parameters, string reason)
        {
            string configuration = string.Join("|", parameters);
            if (!ContainsMixerConfiguration(WarnedMixerConfigurations, mixer, configuration))
            {
                AddMixerConfiguration(WarnedMixerConfigurations, mixer, configuration);
                Debug.LogWarning($"[NWH Engine Audio] Could not neutralize legacy mixer effects on '{mixer.name}': " +
                                 $"{reason}. Selecting a safe fallback route.");
            }
        }

        private static bool ContainsMixerConfiguration(
            Dictionary<AudioMixer, HashSet<string>> configurations,
            AudioMixer mixer,
            string configuration)
        {
            return configurations.TryGetValue(mixer, out HashSet<string> mixerConfigurations) &&
                   mixerConfigurations.Contains(configuration);
        }

        private static void AddMixerConfiguration(
            Dictionary<AudioMixer, HashSet<string>> configurations,
            AudioMixer mixer,
            string configuration)
        {
            if (!configurations.TryGetValue(mixer, out HashSet<string> mixerConfigurations))
            {
                mixerConfigurations = new HashSet<string>(StringComparer.Ordinal);
                configurations.Add(mixer, mixerConfigurations);
            }

            mixerConfigurations.Add(configuration);
        }

        /// <summary>
        /// Destroys the AudioSource container GameObject.
        /// </summary>
        private void CleanupSources()
        {
            foreach (EngineSample sample in RuntimeSamples)
            {
                sample.source = null;
                sample.lowPassFilter = null;
                sample.distortionFilter = null;
            }
            RuntimeSamples.Clear();
            _granularMixerGroup = null;
            _sourceEffectsEnabled = true;

            if (_sourcesContainer != null)
            {
                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(_sourcesContainer);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(_sourcesContainer);
                }
            }

            _sourcesContainer = null;
        }

        /// <summary>
        /// Starts playback on all AudioSources.
        /// </summary>
        private void PlayAll()
        {
            foreach (EngineSample s in RuntimeSamples) if(s.source)
            {
                s.source.Play();
            }
        }

        /// <summary>
        /// Stops playback on all AudioSources.
        /// </summary>
        private void StopAll()
        {
            foreach (EngineSample s in RuntimeSamples) if (s.source)
            {
                s.source.Stop();
            }
        }

        public override void VC_Update(float DeltaTime)
        {
            if (RuntimeSamples.Count == 0 || !_sourcesContainer)
            {
                return;
            }

            var engine = vehicleController.powertrain.engine;
            float targetRPM = engine.OutputRPM;
            float targetLoad = engine.load; 

            _smoothedRPM = Mathf.SmoothDamp(_smoothedRPM, targetRPM, ref _rpmVelocity, smoothing);
            _smoothedLoad = Mathf.SmoothDamp(_smoothedLoad, targetLoad, ref _loadVelocity, smoothing);

            UpdateSourceEffects();
            UpdateGranularSources();
        }

        /// <summary>
        /// Updates per-source filters and volume based on this vehicle's RPM and load.
        /// </summary>
        private void UpdateSourceEffects()
        {
            if (!_sourceEffectsEnabled)
            {
                _sourceEffectsVolume = 1f;
                return;
            }

            float rpmRatio = Mathf.Clamp01(_smoothedRPM / Mathf.Max(_maxRPM, 1f));
            float cutoff = Mathf.Lerp(minLowPass, maxLowPass, rpmRatio);
            cutoff = Mathf.Clamp(cutoff + _smoothedLoad * loadLowPassBoost, 10f, 22000f);
            float distortion = Mathf.Clamp01(Mathf.Lerp(0f, maxDistortion, _smoothedLoad));
            float dryLevelMillibels = Mathf.Clamp(Mathf.Lerp(maxReverbDB, minReverbDB, _smoothedLoad), -10000f, 0f);

            float swellDB = Mathf.Lerp(0f, loadVolumeBoostDB, _smoothedLoad);
            swellDB += Mathf.Lerp(0f, rpmVolumeBoostDB, rpmRatio);
            float volumeDB = maxVolumeDB - (loadVolumeBoostDB + rpmVolumeBoostDB) + swellDB;
            float volumeGain = Mathf.Pow(10f, Mathf.Min(volumeDB, maxVolumeDB) / 20f);
            float dryGain = DryLevelMillibelsToGain(dryLevelMillibels);
            _sourceEffectsVolume = volumeGain * dryGain;

            foreach (EngineSample sample in RuntimeSamples)
            {
                if (sample.lowPassFilter)
                {
                    sample.lowPassFilter.cutoffFrequency = cutoff;
                }
                if (sample.distortionFilter)
                {
                    sample.distortionFilter.distortionLevel = distortion;
                }
            }
        }

        private static float DryLevelMillibelsToGain(float dryLevelMillibels)
        {
            // Unity's SFX Reverb Dry Level is expressed in millibels (-10000..0), despite the
            // legacy serialized field names ending in "DB". 2000 mB is 20 dB.
            return Mathf.Pow(10f, dryLevelMillibels / 2000f);
        }

        /// <summary>
        /// Updates volume and pitch for each AudioSource based on RPM crossfading.
        /// </summary>
        private void UpdateGranularSources()
        {
            int count = RuntimeSamples.Count;
            
            float loadVolFactor = 1f - (loadVolumeBias * (1f - _smoothedLoad));
            float finalVolMaster = baseVolume * loadVolFactor;

            for (int i = 0; i < count; i++)
            {
                EngineSample sample = RuntimeSamples[i];
                if (sample.source == null)
                {
                    continue;
                }

                float prevPeak = (i == 0) ? 0 : RuntimeSamples[i - 1].baseRPM;
                float nextPeak = (i == count - 1) ? Mathf.Max(_maxRPM * 1.5f, sample.baseRPM + 2000) : RuntimeSamples[i + 1].baseRPM;

                float vol = 0f;

                // only crossfade samples whose neighbour band covers current RPM
                if (_smoothedRPM >= prevPeak && _smoothedRPM <= nextPeak)
                {
                    float dist = Mathf.Abs(_smoothedRPM - sample.baseRPM);
                    float range = (_smoothedRPM < sample.baseRPM) ? (sample.baseRPM - prevPeak) : (nextPeak - sample.baseRPM);
                    if (range < 0.1f)
                    {
                        range = 1f;
                    }

                    float t = Mathf.Clamp01(dist / range);
                    vol = crossfadeCurve.Evaluate(t);
                }

                vol = vol * finalVolMaster * _sourceEffectsVolume * sample.volume * vehicleController.soundManager.masterVolume;

                if (vol > 0.001f)
                {
                    // pitch = current RPM relative to the sample's recorded RPM
                    float baseP = sample.baseRPM <= 1 ? 1000 : sample.baseRPM;
                    float pitch = _smoothedRPM / baseP;
                    pitch += _smoothedLoad * loadPitchBias;
                    
                    sample.source.pitch = Mathf.Clamp(pitch, minPitch, maxPitch);
                    sample.source.volume = vol;
                }
                else
                {
                    sample.source.volume = 0f;
                }
            }
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    [CustomPropertyDrawer(typeof(EngineRunningComponent))]
    public partial class EngineRunningComponentDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Field("baseVolume");
            drawer.Field("smoothing");
            drawer.Field("crossfadeCurve");
            drawer.Field("minPitch");
            drawer.Field("maxPitch");
            drawer.Field("dopplerLevel");

            drawer.BeginSubsection("Load Settings");
            drawer.Field("maxVolumeDB", true, "dB");
            drawer.Field("loadVolumeBias");
            drawer.Field("loadVolumeBoostDB", true, "dB");
            drawer.Field("rpmVolumeBoostDB", true, "dB");
            drawer.Field("loadLowPassBoost", true, "Hz");
            drawer.Field("maxDistortion");
            drawer.Field("loadPitchBias");
            drawer.EndSubsection();

            drawer.BeginSubsection("Per-Source Effects");
            drawer.Field("minLowPass");
            drawer.Field("maxLowPass");
            drawer.Field("minReverbDB");
            drawer.Field("maxReverbDB");
            drawer.EndSubsection();
            
            drawer.BeginSubsection("Mixer Parameters");
            drawer.Field("mixerVolumeParam");
            drawer.Field("mixerLowPassParam");
            drawer.Field("mixerDistortionParam");
            drawer.Field("mixerReverbParam");
            drawer.EndSubsection();

            drawer.BeginSubsection("Samples");
            drawer.ReorderableList("engineSamples");
            drawer.EndSubsection();

            drawer.BeginSubsection("Legacy Clips");
            drawer.Info("Pre-14.0 clip list. Contents are copied into Samples on the first Play, with a " +
                        "guessed base RPM per clip. Empty this once the sample base RPMs are set.");
            drawer.ReorderableList("clips");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}
#endif
