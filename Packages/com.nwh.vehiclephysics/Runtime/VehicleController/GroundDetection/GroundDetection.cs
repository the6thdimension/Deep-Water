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
using NWH.VehiclePhysics2.Powertrain;
using NWH.WheelController3D;
using UnityEngine;
using Random = UnityEngine.Random;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.GroundDetection
{
    /// <summary>
    /// Detects surface type under each wheel using tags (priority), terrain splatmaps, or fallback.
    /// Applies per-surface friction presets, rolling resistance, and visual/audio effects.
    /// Runs via coroutine at groundDetectionInterval. Tracks dominantSurfacePreset across all wheels.
    /// While disabled every wheel sits on the fallback surface, so nothing latches the last detected one.
    /// </summary>
    [Serializable]
    public partial class GroundDetection : VehicleComponent
    {
        /// <summary>
        /// Seconds between detection updates. 0.05s: responsive (player), 0.1s: balanced (default), 0.2s: low CPU (AI).
        /// Randomized ±20% at init to prevent sync between vehicles.
        /// </summary>
        [Tooltip("Interval in seconds between ground detection updates. Lower values = more responsive, higher CPU usage.")]
        public float                 groundDetectionInterval = 0.1f;

        /// <summary>
        /// Preset containing SurfaceMaps (tags/textures to surfaces), fallback preset, and particle prefabs.
        /// Multiple vehicles can share one preset. Required for ground detection.
        /// </summary>
        [Tooltip("Ground detection preset containing surface maps and fallback settings.")]
        public GroundDetectionPreset groundDetectionPreset;

        private List<int> _dominanceWeights;
        private Coroutine _groundDetectionCoroutine;
        private float[]   _mix;
        private float     _runtimeDetectionInterval;
        private bool      _loggedMissingFallback;

        /// <summary>
        /// Surface preset with the most wheels in contact - for vehicle-wide effects.
        /// Null if no wheels grounded or no matches found.
        /// </summary>
        [NonSerialized] public SurfacePreset dominantSurfacePreset;

        /// <summary>Pre-14.0 name of <see cref="dominantSurfacePreset" />.</summary>
        [Obsolete("Renamed to dominantSurfacePreset.")]
        public SurfacePreset DominantSurfacePreset => dominantSurfacePreset;


        protected override void VC_Initialize()
        {
            if (!groundDetectionPreset)
            {
                Debug.LogWarning("Ground detection preset is null. Will not use GroundDetection.");
                return;
            }

            _runtimeDetectionInterval = Random.Range(groundDetectionInterval * 0.8f, groundDetectionInterval * 1.2f);
            _dominanceWeights         = new List<int>();

            base.VC_Initialize();
        }


        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            if (!groundDetectionPreset)
            {
                groundDetectionPreset =
                    Resources.Load(VehicleController.DEFAULT_RESOURCES_PATH + "DefaultGroundDetectionPreset")
                        as GroundDetectionPreset;
            }
        }


        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                // one pass right away so the wheels are not left on the fallback for a whole interval
                DetectSurfaces();
                _groundDetectionCoroutine = vehicleController.StartCoroutine(GroundDetectionCoroutine());
                return true;
            }

            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                if (_groundDetectionCoroutine != null)
                {
                    vehicleController.StopCoroutine(_groundDetectionCoroutine);
                    _groundDetectionCoroutine = null;
                }

                // Detection has stopped and the wheels keep running, so drop them to the fallback
                // instead of latching the last detected surface. LOD turns this component off at 20 m.
                ApplyFallbackSurface();
                return true;
            }

            return false;
        }


        private IEnumerator GroundDetectionCoroutine()
        {
            WaitForSeconds waitInterval =
                new(_runtimeDetectionInterval > 0f ? _runtimeDetectionInterval : groundDetectionInterval);

            while (true)
            {
                yield return waitInterval;
                DetectSurfaces();
            }
        }


        /// <summary>
        /// Resolves the surface under every wheel and applies its friction preset and rolling resistance.
        /// </summary>
        private void DetectSurfaces()
        {
            if (!groundDetectionPreset)
            {
                return;
            }

            int surfaceMapCount = groundDetectionPreset.surfaceMaps.Count;
            if (_dominanceWeights.Count != surfaceMapCount)
            {
                _dominanceWeights.Clear();
                for (int i = 0; i < surfaceMapCount; i++)
                {
                    _dominanceWeights.Add(0);
                }
            }
            else
            {
                for (int i = 0; i < surfaceMapCount; i++)
                {
                    _dominanceWeights[i] = 0;
                }
            }

            for (int i = 0; i < vehicleController.powertrain.wheelCount; i++)
            {
                WheelComponent wheelComponent = vehicleController.powertrain.wheels[i];
                if (wheelComponent == null || !wheelComponent.wheelController)
                {
                    continue;
                }

                // The surface under an airborne wheel is unknown. Keep its last resolved preset so a
                // jump does not replace ice/gravel/etc. with fallback grip until the next timed pass.
                if (!wheelComponent.wheelController.isGrounded)
                {
                    continue;
                }

                GetCurrentSurfaceMap(wheelComponent.wheelController, ref wheelComponent.surfaceMapIndex,
                                     ref wheelComponent.surfacePreset);

                if (wheelComponent.surfaceMapIndex >= 0)
                {
                    _dominanceWeights[wheelComponent.surfaceMapIndex]++;
                }

                // Matched surface, or fallback when the match has no usable friction preset.
                SurfacePreset applyPreset =
                    wheelComponent.surfacePreset && wheelComponent.surfacePreset.frictionPreset
                        ? wheelComponent.surfacePreset
                        : groundDetectionPreset.fallbackSurfacePreset;

                if (applyPreset && applyPreset.frictionPreset)
                {
                    wheelComponent.wheelController.activeFrictionPreset = applyPreset.frictionPreset;
                    wheelComponent.ApplyRollingResistanceMultiplier(applyPreset.rollingResistanceMaxMultiplier);
                }
            }

            int maxDominanceValue    = 0;
            int dominantSurfaceIndex = -1;
            for (int index = 0; index < _dominanceWeights.Count; index++)
            {
                int weight = _dominanceWeights[index];
                if (weight > maxDominanceValue)
                {
                    maxDominanceValue    = weight;
                    dominantSurfaceIndex = index;
                }
            }

            dominantSurfacePreset = maxDominanceValue == 0
                                        ? null
                                        : groundDetectionPreset.surfaceMaps[dominantSurfaceIndex].surfacePreset;
        }


        /// <summary>
        /// Puts every wheel on the fallback surface preset and its rolling resistance multiplier.
        /// GroundDetection is the only runtime writer of both, so without this they keep the values
        /// latched at the moment detection stopped.
        /// </summary>
        private void ApplyFallbackSurface()
        {
            SurfacePreset fallback = groundDetectionPreset ? groundDetectionPreset.fallbackSurfacePreset : null;

            for (int i = 0; i < vehicleController.powertrain.wheelCount; i++)
            {
                WheelComponent wheelComponent = vehicleController.powertrain.wheels[i];
                if (wheelComponent == null || !wheelComponent.wheelController)
                {
                    continue;
                }

                wheelComponent.surfacePreset   = fallback;
                wheelComponent.surfaceMapIndex = -1;
                wheelComponent.ApplyRollingResistanceMultiplier(
                    fallback ? fallback.rollingResistanceMaxMultiplier : 1f);

                if (fallback && fallback.frictionPreset)
                {
                    wheelComponent.wheelController.activeFrictionPreset = fallback.frictionPreset;
                }
            }

            // no surface map matched, same as the detection pass reports for an all-fallback vehicle
            dominantSurfacePreset = null;
        }


        public override void VC_Validate(VehicleController vc)
        {
            base.VC_Validate(vc);

            if (!groundDetectionPreset)
            {
                Debug.LogError($"{vc.name}: GroundDetectionPreset is required but is null. " +
                               "Go to VehicleController > FX > Grnd. Det. and " +
                               "assign a GroundDetectionPreset.");
                return;
            }

            if (!groundDetectionPreset.fallbackSurfacePreset)
            {
                Debug.LogError($"{vc.name}: Fallback Surface Preset is not assigned " +
                               $"for {groundDetectionPreset.name}. Fallback Surface Preset is the only required" +
                               " SurfacePreset. Go to VehicleController > FX > Grnd. Det. and " +
                               "assign a Fallback Surface Preset.");
            }
            else if (!groundDetectionPreset.fallbackSurfacePreset.frictionPreset)
            {
                Debug.LogError($"{vc.name}: Fallback Surface Preset " +
                               $"'{groundDetectionPreset.fallbackSurfacePreset.name}' has no Friction Preset " +
                               "assigned. Wheels on unmapped surfaces would lose friction. Assign a Friction " +
                               "Preset on the fallback Surface Preset.", vc);
            }
        }


        /// <summary>
        /// Gets surface for a wheel: checks tags first, then terrain splatmap, then fallback.
        /// Called by the detection coroutine for each wheel.
        /// </summary>
        /// <param name="wheelController">Wheel to check</param>
        /// <param name="surfaceIndex">Matched surface map index, or -1 for fallback</param>
        /// <param name="outSurfacePreset">Matched or fallback surface preset</param>
        public void GetCurrentSurfaceMap(WheelController wheelController, ref int surfaceIndex,
            ref SurfacePreset                            outSurfacePreset)
        {
            outSurfacePreset = null;
            surfaceIndex     = -1;

            if (!state.isEnabled)
            {
                outSurfacePreset = groundDetectionPreset?.fallbackSurfacePreset;
                return;
            }

            if (!groundDetectionPreset)
            {
                Debug.LogError(
                    "GroundDetectionPreset is required but is null. Go to VehicleController > FX > Grnd. Det. and " +
                    "assign a GroundDetectionPreset.");
                return;
            }

            if (!wheelController.wheelHit.collider)
            {
                return;
            }

            Transform hitTransform = wheelController.wheelHit.collider.transform;
            if (wheelController.isGrounded && hitTransform)
            {
                // Check for tags. Direct compare, CompareTag throws on empty or undefined tag entries.
                string hitTag   = hitTransform.tag;
                int    mapCount = groundDetectionPreset.surfaceMaps.Count;
                for (int e = 0; e < mapCount; e++)
                {
                    SurfaceMap map = groundDetectionPreset.surfaceMaps[e];
                    if (map?.tags == null)
                    {
                        continue;
                    }

                    int tagCount = map.tags.Count;
                    for (int i = 0; i < tagCount; i++)
                    {
                        if (map.surfacePreset && hitTag == map.tags[i])
                        {
                            outSurfacePreset = map.surfacePreset;
                            surfaceIndex     = e;
                            return;
                        }
                    }
                }

                // Find active terrain, skip GetComponent on non-terrain colliders
                Terrain activeTerrain = wheelController.wheelHit.collider is TerrainCollider
                                            ? hitTransform.GetComponent<Terrain>()
                                            : null;

                if (activeTerrain)
                {
                    // Check for terrain textures
                    int dominantTerrainIndex =
                        GetDominantTerrainTexture(wheelController.wheelHit.point, activeTerrain);
                    if (dominantTerrainIndex != -1)
                    {
                        int surfaceMapCount = groundDetectionPreset.surfaceMaps.Count;
                        for (int e = 0; e < surfaceMapCount; e++)
                        {
                            SurfaceMap map = groundDetectionPreset.surfaceMaps[e];
                            if (map?.terrainTextureIndices == null)
                            {
                                continue;
                            }

                            int n = map.terrainTextureIndices.Count;
                            for (int i = 0; i < n; i++)
                            {
                                if (map.terrainTextureIndices[i] == dominantTerrainIndex && map.surfacePreset)
                                {
                                    outSurfacePreset = map.surfacePreset;
                                    surfaceIndex     = e;
                                    return;
                                }
                            }
                        }
                    }
                }
            }

            if (groundDetectionPreset.fallbackSurfacePreset)
            {
                outSurfacePreset = groundDetectionPreset.fallbackSurfacePreset;
                surfaceIndex     = -1;
                return;
            }

            if (!_loggedMissingFallback)
            {
                _loggedMissingFallback = true;
                Debug.LogError(
                    $"Fallback surface map of ground detection preset {groundDetectionPreset.name} not assigned.",
                    vehicleController);
            }

            outSurfacePreset = null;
            surfaceIndex     = -1;
        }


        /// <summary>
        /// Returns the terrain layer index with highest weight at the given world position.
        /// Samples splatmap to find which painted texture is dominant at the wheel contact point.
        /// </summary>
        /// <param name="worldPos">World position to sample</param>
        /// <param name="terrain">Terrain to sample from</param>
        /// <returns>Dominant texture index, or -1 if sampling fails</returns>
        public int GetDominantTerrainTexture(Vector3 worldPos, Terrain terrain)
        {
            GetTerrainTextureComposition(worldPos, terrain, ref _mix);
            if (_mix != null)
            {
                float maxMix   = 0;
                int   maxIndex = -1;
                for (int n = 0; n < _mix.Length; ++n)
                {
                    if (_mix[n] > maxMix)
                    {
                        maxIndex = n;
                        maxMix   = _mix[n];
                    }
                }

                return maxIndex;
            }

            return -1;
        }


        /// <summary>
        /// Samples the terrain splatmap at a world position and writes the per-layer weights into cellMix.
        /// Indices follow terrain texture order and the values sum to 1.
        /// </summary>
        /// <param name="worldPos">World position to sample</param>
        /// <param name="terrain">Terrain to sample from</param>
        /// <param name="cellMix">Output array receiving texture alpha values for each terrain texture</param>
        public void GetTerrainTextureComposition(Vector3 worldPos, Terrain terrain, ref float[] cellMix)
        {
            TerrainData terrainData = terrain.terrainData;
            if (!terrainData)
            {
                cellMix = null;
                return;
            }

            Vector3 terrainPos = terrain.transform.position;

            int alphamapWidth  = terrainData.alphamapWidth;
            int alphamapHeight = terrainData.alphamapHeight;

            // Calculate which splat map cell the worldPos falls within (ignoring y)
            int mapX = (int)((worldPos.x - terrainPos.x) / terrainData.size.x * alphamapWidth);
            int mapZ = (int)((worldPos.z - terrainPos.z) / terrainData.size.z * alphamapHeight);

            mapX = Mathf.Clamp(mapX, 0, alphamapWidth - 1);
            mapZ = Mathf.Clamp(mapZ, 0, alphamapHeight - 1);

            // GetAlphamaps allocates a fresh 1x1xN array each call (no non-alloc overload)
            float[,,] splatmapData = terrainData.GetAlphamaps(mapX, mapZ, 1, 1);
            // Flatten to 1D, reusing cellMix when it is already the right size.
            int numTextures = splatmapData.GetUpperBound(2) + 1;
            if (cellMix == null || cellMix.Length != numTextures)
            {
                cellMix = new float[numTextures];
            }

            for (int n = 0; n < cellMix.Length; ++n)
            {
                cellMix[n] = splatmapData[0, 0, n];
            }
        }


        public override void VC_DrawGizmos()
        {
            base.VC_DrawGizmos();

            #if UNITY_EDITOR
            if (Application.isPlaying)
            {
                Handles.color = Color.yellow;

                for (int i = 0; i < vehicleController.powertrain.wheelCount; i++)
                {
                    WheelComponent wheelComponent = vehicleController.powertrain.wheels[i];
                    if (wheelComponent == null || !wheelComponent.wheelController)
                    {
                        continue;
                    }

                    Handles.Label(wheelComponent.wheelController.transform.position,
                                  $"  SP: {wheelComponent.surfacePreset?.name}");
                }
            }
            #endif
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.GroundDetection
{
    [CustomPropertyDrawer(typeof(GroundDetection))]
    public partial class GroundDetectionDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.BeginSubsection("Debug Info");

            if (SerializedPropertyHelper.GetTargetObjectOfProperty(drawer.serializedProperty) is GroundDetection
                    groundDetection && groundDetection.vehicleController)
            {
                drawer.Label($"Dominant surface: {groundDetection.dominantSurfacePreset?.name}");
                drawer.Space();

                int wheelCount = groundDetection.vehicleController.powertrain.wheels.Count;
                for (int i = 0; i < wheelCount; i++)
                {
                    WheelComponent wheelComponent = groundDetection.vehicleController.powertrain.wheels[i];
                    if (wheelComponent != null)
                    {
                        drawer.Label($"{wheelComponent.name}: {wheelComponent.surfacePreset?.name}");
                    }
                }
            }
            else
            {
                drawer.Info("Debug info is available only in play mode.");
            }

            drawer.EndSubsection();

            drawer.BeginSubsection("Settings");
            drawer.Field("groundDetectionInterval", true, "s");
            drawer.Field("groundDetectionPreset");

            GroundDetectionPreset gdPreset =
                ((GroundDetection)(SerializedPropertyHelper.GetTargetObjectOfProperty(property)
                                       as VehicleComponent))?.groundDetectionPreset;

            if (gdPreset)
            {
                drawer.EmbeddedObjectEditor<NUIEditor>(gdPreset, drawer.positionRect);
            }

            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
