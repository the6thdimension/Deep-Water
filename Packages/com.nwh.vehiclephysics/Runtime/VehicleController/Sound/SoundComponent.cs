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
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Serialization;
using Random = UnityEngine.Random;

#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    /// <summary>
    /// Base class for vehicle sound components. Creates and owns one AudioSource on the container
    /// GameObject, routes it through the mixer group, and applies the SoundManager master volume.
    /// </summary>
    /// <remarks>
    /// Derived classes supply the container, mixer group and priority, and override the Init*
    /// properties for loop, clip, volume, spatial blend and doppler. Set volume through SetVolume,
    /// not source.volume, or the master volume is skipped.
    /// </remarks>
    /// <seealso cref="SoundManager"/>
    /// <seealso cref="VehicleComponent"/>
    /// <seealso cref="VehicleController"/>
    [Serializable]
    public abstract class SoundComponent : VehicleComponent
    {
        /// <summary>
        /// Base volume level for this sound component before master volume is applied.
        /// </summary>
        [FormerlySerializedAs("volume")]
        [Range(0f, 1f)]
        [Tooltip("Base volume of the sound component.")]
        public float baseVolume = 0.1f;

        /// <summary>
        /// List of audio clips this component can use.
        /// Components that support multiple clips will choose randomly from this list for variation.
        /// Single-clip components will only use the first clip in the list.
        /// </summary>
        [Tooltip(
            "List of audio clips this component can use. Some components can use multiple clips in which case they will be chosen at random, and some components can use only one " +
            "in which case only the first clip will be selected. Check manual for more details.")]
        public List<AudioClip> clips = new();

        /// <summary>
        /// The Unity AudioSource component used by this sound component.
        /// Created automatically during initialization.
        /// </summary>
        [NonSerialized]
        [Tooltip("Audio source for this component.")]
        public AudioSource source;

        [NonSerialized]
        private bool _hasWarnedMissingClip;

        /// <summary>
        /// Gets whether this component can be initialized without any audio clips assigned.
        /// Most components require at least one clip to function.
        /// </summary>
        public virtual bool InitializeWithNoClips
        {
            get { return false; }
        }

        /// <summary>
        /// Gets the GameObject container where the AudioSource should be created.
        /// Used to position audio sources at specific locations on the vehicle.
        /// </summary>
        public abstract GameObject ContainerGO { get; }

        /// <summary>
        /// Gets the Audio Mixer Group this component's AudioSource should output to.
        /// Used to route audio through the vehicle's audio mixer for processing and mixing.
        /// </summary>
        public abstract AudioMixerGroup AudioMixerGroup { get; }

        /// <summary>
        /// Gets the priority level for the AudioSource.
        /// Lower values indicate higher priority. Range is 0 (highest) to 256 (lowest).
        /// Used by Unity's audio system when the maximum number of audio sources is reached.
        /// </summary>
        public abstract int Priority { get; }

        /// <summary>
        /// Gets or sets the first clip in the clip list.
        /// </summary>
        public AudioClip Clip
        {
            get { return clips.Count > 0 ? clips[0] : null; }
            set
            {
                if (clips.Count > 0)
                {
                    clips[0] = value;
                }
                else
                {
                    clips.Add(value);
                }
            }
        }

        /// <summary>
        /// Gets whether the AudioSource should loop continuously.
        /// Override in derived classes to enable looping for continuous sounds like engine running.
        /// </summary>
        public virtual bool InitLoop
        {
            get { return false; }
        }

        /// <summary>
        /// Gets the initial audio clip to assign to the AudioSource during initialization.
        /// </summary>
        public virtual AudioClip InitClip
        {
            get { return Clip; }
        }

        /// <summary>
        /// Gets the initial volume for the AudioSource.
        /// </summary>
        public virtual float InitVolume
        {
            get { return baseVolume; }
        }

        /// <summary>
        /// Gets the initial spatial blend value between 2D (0) and 3D (1) audio.
        /// </summary>
        public virtual float InitSpatialBlend
        {
            get { return vehicleController.soundManager.spatialBlend; }
        }

        /// <summary>
        /// Gets the initial doppler level for the AudioSource.
        /// </summary>
        public virtual float InitDopplerLevel
        {
            get { return vehicleController.soundManager.dopplerLevel; }
        }

        /// <summary>
        /// Gets whether the AudioSource should automatically play on awake.
        /// </summary>
        public virtual bool InitPlayOnAwake
        {
            get { return false; }
        }

        /// <summary>
        /// Gets a random clip from the clips list.
        /// </summary>
        public AudioClip RandomClip
        {
            get { return clips == null || clips.Count == 0 ? null : clips[Random.Range(0, clips.Count)]; }
        }


        protected bool HasPlayableClip
        {
            get
            {
                if (clips == null)
                {
                    return false;
                }

                for (int i = 0; i < clips.Count; i++)
                {
                    if (clips[i])
                    {
                        return true;
                    }
                }

                return false;
            }
        }


        protected override void VC_Initialize()
        {
            if (!InitializeWithNoClips && !HasPlayableClip)
            {
                if (!_hasWarnedMissingClip)
                {
                    Debug.LogWarning($"{GetType().Name} on {vehicleController.name} requires an AudioClip.");
                    _hasWarnedMissingClip = true;
                }

                return;
            }

            _hasWarnedMissingClip = false;

            source = CreateAndRegisterAudioSource(AudioMixerGroup, ContainerGO);
            if (!source)
            {
                Debug.LogWarning($"AudioSource could not be created on {GetType().Name}! " +
                                 "Make sure that the Project Settings > Audio > Disable Unity Audio is not ticked" +
                                 " and that the mixer (if assigned) has the required audio groups.");
                return;
            }

            source.priority = Priority;

            if (InitPlayOnAwake)
            {
                Play();
            }
            else
            {
                Stop();
            }

            base.VC_Initialize();
        }


        /// <summary>
        /// Adds an AudioSource to the container and applies the Init* properties to it.
        /// </summary>
        /// <param name="mixerGroup">The Audio Mixer Group to route the audio through.</param>
        /// <param name="container">The GameObject to attach the AudioSource to.</param>
        /// <returns>The created and configured AudioSource, or null if creation failed.</returns>
        protected AudioSource CreateAndRegisterAudioSource(AudioMixerGroup mixerGroup, GameObject container)
        {
            if (!mixerGroup)
            {
                Debug.LogError($"Trying to setup an AudioSource with null mixer group on {vehicleController.name}.");
                return null;
            }

            if (!container)
            {
                Debug.LogError("Trying to use a null container.");
                return null;
            }

            AudioSource audioSource = container.AddComponent<AudioSource>();
            if (!audioSource)
            {
                Debug.LogError("Failed to create AudioSource.");
                return null;
            }

            audioSource.outputAudioMixerGroup = mixerGroup;
            audioSource.spatialBlend          = InitSpatialBlend;
            audioSource.playOnAwake           = InitPlayOnAwake;
            audioSource.loop                  = InitLoop;
            audioSource.volume                = InitVolume * vehicleController.soundManager.masterVolume;
            audioSource.clip                  = InitClip;
            audioSource.priority              = 100;
            audioSource.dopplerLevel          = InitDopplerLevel;
            return audioSource;
        }


        /// <summary>
        /// Enables the AudioSource belonging to this SoundComponent.
        /// </summary>
        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                if (source) source.enabled = true;
                return true;
            }

            return false;
        }


        /// <summary>
        /// Stops and disables the AudioSource belonging to this SoundComponent.
        /// </summary>
        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                Stop();
                if (source) source.enabled = false;
                return true;
            }

            return false;
        }


        /// <summary>
        /// Plays a randomly selected clip from the clips list.
        /// </summary>
        public virtual void PlayRandomClip()
        {
            if (clips == null || clips.Count == 0)
            {
                return;
            }

            Play(Random.Range(0, clips.Count));
        }


        /// <summary>
        /// Coroutine that plays a specific clip for a fixed duration then stops.
        /// </summary>
        /// <param name="clipIndex">Index of the clip to play from the clips list.</param>
        /// <param name="duration">Duration in seconds to play the clip before stopping.</param>
        /// <returns>Coroutine enumerator.</returns>
        public IEnumerator PlayForDurationCoroutine(int clipIndex, float duration)
        {
            Play(clipIndex);
            yield return new WaitForSeconds(duration);
            Stop();
        }


        /// <summary>
        /// Plays the currently assigned audio clip.
        /// Does nothing if the source is disabled or already playing.
        /// </summary>
        public virtual void Play()
        {
            if (!source || !source.enabled)
            {
                return;
            }

            if (source.isPlaying)
            {
                return;
            }

            source.Play();
        }


        /// <summary>
        /// Plays the audio clip at the specified index from the clips list.
        /// </summary>
        /// <param name="clipIndex">Index of the clip to play.</param>
        public virtual void Play(int clipIndex)
        {
            if (!source) return;

            if (clipIndex >= 0 && clipIndex < clips.Count)
            {
                source.clip = clips[clipIndex];
            }
            else
            {
                return;
            }

            Play();
        }


        /// <summary>
        /// Sets the pitch of the AudioSource.
        /// Pitch affects playback speed and perceived frequency. Values are clamped between 0 and 5.
        /// </summary>
        /// <param name="pitch">Pitch value where 1 is normal speed, 2 is double speed, 0.5 is half speed.</param>
        public virtual void SetPitch(float pitch)
        {
            if (!source) return;
            pitch        = pitch < 0 ? 0 : pitch > 5 ? 5 : pitch;
            source.pitch = pitch;
        }


        /// <summary>
        /// Sets AudioSource volume with the master volume applied. Use this rather than writing
        /// source.volume directly.
        /// </summary>
        /// <param name="volume">Base volume level before master volume multiplication.</param>
        public virtual void SetVolume(float volume)
        {
            if (!source) return;
            source.volume = volume * vehicleController.soundManager.masterVolume;
        }


        /// <summary>
        /// Stops playback of the AudioSource if it is currently playing.
        /// </summary>
        public virtual void Stop()
        {
            if (!source || !source.isPlaying)
            {
                return;
            }

            source.Stop();
        }


        /// <summary>
        /// Loads a clip from the default resources Sound folder and assigns it as the first clip.
        /// </summary>
        /// <param name="clipName">Name of the audio clip file in the default resources Sound folder.</param>
        public virtual void AddDefaultClip(string clipName)
        {
            Clip = Resources.Load(VehicleController.DEFAULT_RESOURCES_PATH + "Sound/" + clipName) as AudioClip;
            if (!Clip)
            {
                Debug.LogWarning(
                    $"Audio Clip for sound component {GetType().Name} could not be loaded from resources. " +
                    "Source will not play." +
                    "Assign an AudioClip manually.");
            }
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Sound.SoundComponents
{
    [CustomPropertyDrawer(typeof(SoundComponent), true)]
    public partial class SoundComponentDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.FloatSlider("baseVolume", 0f, 1f, "Quiet", "Loud");
            drawer.ReorderableList("clips");

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
