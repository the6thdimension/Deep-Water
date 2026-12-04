// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using NWH.Common.Vehicles;
using UnityEngine;
using UnityEngine.Serialization;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.GroundDetection
{
    /// <summary>
    /// ScriptableObject defining a surface type's friction, particles, skidmarks, and audio.
    /// Applied to wheels via SurfaceMaps based on terrain texture or object tag.
    /// FrictionPreset assignment is required for proper grip - everything else is optional.
    /// Create via: Right-click > Create > NWH > Vehicle Physics 2 > Surface Preset
    /// </summary>
    [Serializable]
    [CreateAssetMenu(fileName = "NWH Vehicle Physics 2", menuName = "NWH/Vehicle Physics 2/Surface Preset", order = 1)]
    public partial class SurfacePreset : ScriptableObject
    {
        /// <summary>
        /// Determines particle emission behavior.
        /// </summary>
        public enum ParticleType
        {
            /// <summary>
            /// Smoke particles emitted based on wheel slip (skidding). Best for hard surfaces like asphalt or concrete.
            /// No emission during normal rolling - only when wheels are sliding or spinning.
            /// </summary>
            Smoke,

            /// <summary>
            /// Dust particles emitted based on wheel speed regardless of slip. Best for loose surfaces like sand, gravel, or dirt.
            /// Continuously emits particles when the wheel is moving, creating constant dust clouds.
            /// </summary>
            Dust,
        }

        /// <summary>
        /// Max distance chunks can travel from the wheel before despawning.
        /// 2-3m: subtle, 3-5m: moderate (default), 5-10m: dramatic.
        /// </summary>
        [Tooltip("Determines maximum distance from the wheel that the chunk can stay alive.")]
        public float chunkLifeDistance = 3f;

        /// <summary>
        /// Draw skidmarks on this surface. Disable for water, loose sand, grass where marks wouldn't show.
        /// </summary>
        [Tooltip("Should skid/thread marks be drawn on this surface?")]
        public bool drawSkidmarks = true;

        /// <summary>
        /// Emit debris chunks behind wheels. For loose surfaces (gravel, dirt, sand) only.
        /// Requires chunkPrefab in GroundDetectionPreset.
        /// </summary>
        [Tooltip("Should dirt chunks / stones be thrown behind the wheel on this surface type?")]
        public bool emitChunks;

        /// <summary>
        /// Emit dust/smoke particles. Smoke (hard surfaces) emits on slip; dust (loose) emits on speed.
        /// Requires particlePrefab in GroundDetectionPreset.
        /// </summary>
        [Tooltip("Should the particles be emitted on this surface type?")]
        public bool emitParticles = true;

        /// <summary>
        /// WC3D friction preset defining grip characteristics. Runtime grip comes from the
        /// assigned preset's generated longitudinal and lateral curves.
        /// </summary>
        [Tooltip(
            "Friction preset of WC3D that will be used for this surface. More presets can be added in WheelController.FrictionPresets.")]
        public FrictionPreset frictionPreset;

        /// <summary>
        /// Chunks emitted per distance traveled. 0.5-1: sparse, 1-2: moderate (default: 1), 2-5: heavy.
        /// </summary>
        [Tooltip("Maximum number of chunks emitted over distance.")]
        public float maxChunkEmissionRateOverDistance = 1f;

        /// <summary>
        /// Chunk lifetime in seconds. 0.3-0.5s: brief, 0.5-1s: moderate (default: 0.5), 1-2s: dramatic.
        /// </summary>
        [FormerlySerializedAs("maxChunkLifeTime")]
        [Tooltip("Maximum lifetime of an emitted chunk.")]
        public float maxChunkLifetime = 0.5f;

        /// <summary>
        /// Particles emitted per distance. 0.1-0.2: subtle, 0.2-0.4: moderate (default: 0.36), 0.4-2: heavy.
        /// </summary>
        [Range(0, 2)]
        [Tooltip("Maximum number of particles emitted over distance.")]
        public float maxParticleEmissionRateOverDistance = 0.36f;

        /// <summary>
        /// Upper bound on particle lifetime in seconds (default: 3.5). Lifetime comes from particleLifeDistance
        /// over the slip speed, floored at 2 s then capped here. A value below 2 s wins over the floor and
        /// pins lifetime at every speed; 0 removes the cap but not the floor.
        /// Longer lifetimes = more active particles = higher performance cost.
        /// </summary>
        [Tooltip("Maximum particle start lifetime.")]
        public float maxParticleLifetime = 3.5f;

        /// <summary>
        /// Display name for this preset. Shows in editor, debug logs, and runtime detection.
        /// </summary>
        [Tooltip("Name of the surface preset.")]
        public new string name;

        /// <summary>
        /// Particle color matching the surface material. Examples: dark gray for asphalt smoke,
        /// brown for dirt dust, yellow/tan for sand, white for snow.
        /// </summary>
        [FormerlySerializedAs("dustColor")]
        [Tooltip("Color of generated particles on this surface type.")]
        public Color particleColor = new(0.9f, 0.9f, 0.9f, 0.9f);

        /// <summary>
        /// Sets particle lifetime as this distance over the slip speed (default: 10). Bounds actual travel
        /// distance only below the speed where the 2 s lifetime floor takes over.
        /// </summary>
        [Tooltip("Distance a particle travels before expiring, below the speed where the 2 s lifetime floor takes over.")]
        public float particleLifeDistance = 10f;

        /// <summary>
        /// Particle opacity at spawn. 0.3-0.5: translucent, 0.5-0.8: moderate (default: 0.8), 0.8-1: opaque.
        /// </summary>
        [Range(0f, 1f)]
        [Tooltip("Maximum alpha value start color of an emitted particle can achieve.")]
        public float particleMaxAlpha = 0.8f;

        /// <summary>
        /// Particle size multiplier. 0.5-1: fine, 1-2: standard (default: 1), 2-5: large.
        /// Scale based on vehicle size and camera distance.
        /// </summary>
        [Tooltip("Initial size of the emitted particles.")]
        public float particleSize = 1f;

        /// <summary>
        /// Smoke: emits on wheel slip only (hard surfaces like asphalt, concrete).
        /// Dust: emits based on speed (loose surfaces like dirt, sand, gravel, snow).
        /// </summary>
        [Tooltip(
            "Type of particles generated.\r\n- Smoke - depends on wheel slip. Use for hard surfaces. Will not emit when there is no wheel slip.\r\n- Dust - depends on speed only. Use for dusty surfaces, e.g. gravel or sand.")]
        public ParticleType particleType = ParticleType.Smoke;

        /// <summary>
        /// Play skid sounds when wheels slip. Disable for soft surfaces like grass/sand.
        /// Volume scales with slip intensity.
        /// </summary>
        [Tooltip("Should tire skid sounds be played for this surface type?")]
        public bool playSkidSounds = true;

        /// <summary>
        /// Play rolling sounds when moving on this surface. Use slipSensitiveSurfaceSound
        /// to control whether volume depends on slip or just speed.
        /// </summary>
        [Tooltip("Should a tire rolling over the surface sound be played for this surface type?")]
        public bool playSurfaceSounds = true;

        /// <summary>
        /// Flat multiplier on the wheel's rolling resistance torque. 1 = firm (asphalt), 2-5 = soft (grass/dirt),
        /// 10-20 = very soft (deep sand/mud), 20-50 = extremely soft (swamp). Higher values = more drag.
        /// </summary>
        [Range(1f, 50f)]
        [Tooltip(
            "Multiplies the rolling resistance torque of the WheelController by this value.\r\nUseful for surfaces such as sand where the wheel digs into the material.")]
        public float rollingResistanceMaxMultiplier = 1f;

        /// <summary>
        /// Skidmark visibility when not slipping - tire impressions from just rolling.
        /// 0 = only shows marks when skidding (asphalt). 0.1-0.3 = faint tracks (packed dirt).
        /// 0.4-0.7 = clear impressions (mud, wet sand). 0.8-1 = deep tracks (fresh snow).
        /// </summary>
        [FormerlySerializedAs("baseIntensity")]
        [Range(0, 1)]
        [Tooltip(
            "Intensity of the skidmarks when there is no wheel slip.\r\nSet to 0 for hard surfaces and >0 for soft surfaces where the tire leaves the mark by rolling over it.")]
        public float skidmarkBaseIntensity = 0.5f;

        /// <summary>
        /// Skidmark material matching the surface - black for asphalt, brown for dirt, etc.
        /// Should use transparency for natural blending with ground.
        /// </summary>
        [Tooltip("Material used for skid/thread marks on this type of surface.")]
        public Material skidmarkMaterial;

        /// <summary>
        /// Skid sound clip - tire squeal for asphalt, grinding for gravel, muffled for dirt, etc.
        /// Volume modulated by slip intensity.
        /// </summary>
        [Tooltip("AudioClip used for wheel skidding sound effect.")]
        public AudioClip skidSoundClip;

        /// <summary>
        /// Skid sound pitch. 0.7-0.9: deeper (soft surfaces), 0.9-1.1: normal, 1.1-1.3: higher (hard surfaces).
        /// </summary>
        [Tooltip("Sound pitch of wheel skidding over the surface.")]
        public float skidSoundPitch = 1f;

        /// <summary>
        /// Skid sound volume. 0.1-0.2: quiet (grass/sand), 0.2-0.4: moderate (default: 0.3), 0.4-1: loud (asphalt).
        /// </summary>
        [Tooltip("Sound volume of the wheel skidding over the surface.")]
        public float skidSoundVolume = 0.3f;

        /// <summary>
        /// How responsive skidmark intensity is to wheel slip. The only consumer in the package is SkidmarkManager.
        /// 0: skidmark intensity is skidmarkBaseIntensity alone, 0.3-0.6: moderate, 1: full slip response (default).
        /// </summary>
        [Range(0, 1)]
        [Tooltip("Scales skidmark intensity with wheel slip on this surface.")]
        public float slipFactor = 1f;

        /// <summary>
        /// When true, rolling sound volume increases with wheel slip (for hard surfaces like asphalt).
        /// When false, volume depends on speed only (for soft surfaces like dirt, gravel, grass).
        /// </summary>
        [FormerlySerializedAs("slipSensitiveSound")]
        [Tooltip("If set to true surface volume will be dependent on slip (asphalt, concrete, etc.)." +
                 " Set to false for dirt, grass and other soft surfaces.")]
        public bool slipSensitiveSurfaceSound;

        /// <summary>
        /// Rolling sound clip - tire hum for asphalt, crunching for gravel, rustling for grass, etc.
        /// </summary>
        [Tooltip("AudioClip used for wheel rolling sound effect.")]
        public AudioClip surfaceSoundClip;

        /// <summary>
        /// Rolling sound pitch. 0.7-0.9: rough surfaces, 0.9-1.1: normal (default: 1), 1.1-1.3: smooth surfaces.
        /// </summary>
        [Tooltip("Sound pitch of the wheel rolling over the surface.")]
        public float surfaceSoundPitch = 1f;

        /// <summary>
        /// Rolling sound volume. 0.1-0.2: quiet (smooth asphalt), 0.2-0.4: moderate (default: 0.3), 0.4-1: loud (gravel).
        /// </summary>
        [Tooltip("Sound volume of the wheel rolling over the surface.")]
        public float surfaceSoundVolume = 0.3f;
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.GroundDetection
{
    /// <summary>
    /// Editor for SurfacePreset.
    /// </summary>
    [CustomEditor(typeof(SurfacePreset))]
    [CanEditMultipleObjects]
    public partial class SurfacePresetEditor : VehiclePhysicsNUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            drawer.BeginSubsection("General");
            drawer.Field("name");
            drawer.EndSubsection();

            drawer.BeginSubsection("Friction Settings");
            drawer.Field("rollingResistanceMaxMultiplier", true, "x100%");
            drawer.Field("frictionPreset");
            drawer.EndSubsection();

            drawer.BeginSubsection("Skidmark Settings");
            if (drawer.Field("drawSkidmarks").boolValue)
            {
                drawer.Field("skidmarkMaterial");
                drawer.Field("slipFactor");
                drawer.Field("skidmarkBaseIntensity");
            }

            drawer.EndSubsection();

            drawer.BeginSubsection("Dust/Smoke Particle Settings");
            if (drawer.Field("emitParticles").boolValue)
            {
                drawer.Field("particleType");
                drawer.Field("particleSize");
                drawer.Field("particleColor");
                drawer.Field("particleMaxAlpha");
                drawer.Field("maxParticleEmissionRateOverDistance");
                drawer.Field("particleLifeDistance");
                drawer.Field("maxParticleLifetime");
            }

            drawer.EndSubsection();

            drawer.BeginSubsection("Chunk Particle Settings");
            if (drawer.Field("emitChunks").boolValue)
            {
                drawer.Field("maxChunkEmissionRateOverDistance");
                drawer.Field("chunkLifeDistance");
                drawer.Field("maxChunkLifetime");
            }

            drawer.EndSubsection();

            drawer.BeginSubsection("Sound Settings");
            drawer.BeginSubsection("Skid Sounds");
            if (drawer.Field("playSkidSounds").boolValue)
            {
                drawer.Field("skidSoundVolume");
                drawer.Field("skidSoundPitch");
                drawer.Field("skidSoundClip");
            }

            drawer.EndSubsection();
            drawer.BeginSubsection("Surface Sounds");
            if (drawer.Field("playSurfaceSounds").boolValue)
            {
                drawer.Field("slipSensitiveSurfaceSound");
                drawer.Field("surfaceSoundVolume");
                drawer.Field("surfaceSoundPitch");
                drawer.Field("surfaceSoundClip");
            }

            drawer.EndSubsection();
            drawer.EndSubsection();

            drawer.EndEditor(this);
            return true;
        }
    }
}

#endif
