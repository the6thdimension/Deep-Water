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
using UnityEngine.Events;
using UnityEngine.Serialization;

#endregion

namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// VehicleController LOD: enables and disables vehicle components by camera distance.
    /// </summary>
    /// <remarks>
    /// The levels themselves live in the StateSettings ScriptableObject.
    /// </remarks>
    public partial class VehicleController
    {
        /// <summary>
        /// Active LOD instance, picked from the StateSettings list by camera distance.
        /// </summary>
        [NonSerialized]
        [Tooltip("Currently active LOD.")]
        public LOD activeLOD;

        /// <summary>
        /// Index of the active LOD level. 0 is the closest and highest detail, higher indices are
        /// further out. -2 means initialization failed and -1 means no LOD is assigned.
        /// </summary>
        [NonSerialized]
        [Tooltip("Currently active LOD index.")]
        public int activeLODIndex = -2;

        /// <summary>
        /// Camera the LOD distance is measured from. Falls back to Camera.main when null, and is
        /// re-resolved on each check so a swap takes effect immediately.
        /// </summary>
        [FormerlySerializedAs("LODCamera")]
        [Tooltip(
            "Camera from which the LOD distance will be measured.\r\n" +
            "To use Camera.main instead, leave empty/null.")]
        public Camera lodCamera;

        /// <summary>
        /// Fired whenever the vehicle crosses an LOD distance threshold and activeLODIndex changes.
        /// </summary>
        [NonSerialized]
        [Tooltip("Called when active LOD is changed.")]
        public UnityEvent onLODChanged = new();

        /// <summary>
        /// Distance in meters between the vehicle and the LOD camera, refreshed every 0.2 seconds.
        /// </summary>
        [NonSerialized]
        [Tooltip("Distance between camera and vehicle used for determining LOD.")]
        public float vehicleToCamDistance;

        private const float LOD_SQR_HYSTERESIS = 1.1025f; // 5% distance dead band

        private Camera  _cachedCamera;
        private bool    _lodDistancesCached;
        private bool    _missingLODReferenceWarned;
        private float[] _lodSqrDistances;


        /// <summary>
        /// Re-checks camera distance and updates the active LOD every 0.2 seconds.
        /// </summary>
        /// <returns>Coroutine enumerator</returns>
        private IEnumerator LODCheckCoroutine()
        {
            _lodCoroutineRunning = true;
            try
            {
                WaitForSeconds wait = new WaitForSeconds(0.2f);
                while (true)
                {
                    // A camera can appear later (additive scene load, network spawn), so keep polling
                    // instead of ending the check.
                    if (ResolveLODCamera() == null)
                    {
                        yield return wait;
                        continue;
                    }

                    if (!LODCheck())
                    {
                        if (stateSettings?.LODs == null || stateSettings.LODs.Count == 0)
                        {
                            break;
                        }

                        yield return wait;
                        continue;
                    }

                    if (activeLODIndex == -2)
                    {
                        Debug.LogWarning($"LOD is -2 meaning that the vehicle {name} initialization failed!");
                        break;
                    }

                    UpdateComponentLODs();

                    yield return wait;
                }
            }
            finally
            {
                _lodCoroutineRunning = false;
            }
        }


        /// <summary>
        /// Re-evaluates every component against the current LOD level. A component with LOD index
        /// -1 ignores the LOD system.
        /// </summary>
        protected virtual void UpdateComponentLODs()
        {
            int componentCount = Components.Count;
            for (int i = 0; i < componentCount; i++)
            {
                VehicleComponent component = Components[i];
                component.UpdateLOD();
            }
        }


        private bool LODCheck()
        {
            if (stateSettings?.LODs == null)
            {
                Debug.LogWarning("StateSettings are null. Exiting LOD check!");
                return false;
            }

            if (stateSettings.LODs.Count == 0)
            {
                Debug.LogWarning("LOD count is 0. Exiting LOD check!");
                return false;
            }

            Camera currentCamera = ResolveLODCamera();
            if (currentCamera == null)
            {
                return false;
            }

            // Cache the transform only when the camera itself changes.
            if (_cachedCamera != currentCamera)
            {
                _cachedCamera    = currentCamera;
                _cameraTransform = currentCamera.transform;
            }

            // Pre-compute squared distances for LODs. Distances are tunable at runtime so the
            // values are refreshed on each check, only the buffer is cached.
            List<LOD> lods = stateSettings.LODs;
            if (!_lodDistancesCached || _lodSqrDistances?.Length != lods.Count)
            {
                _lodSqrDistances    = new float[lods.Count];
                _lodDistancesCached = true;
            }

            bool hasMissingLODReference = false;
            int  furthestValidLODIndex  = -1;
            for (int i = 0; i < lods.Count; i++)
            {
                LOD lod = lods[i];
                if (lod == null)
                {
                    hasMissingLODReference = true;
                    continue;
                }

                _lodSqrDistances[i]   = lod.distance * lod.distance;
                furthestValidLODIndex = i;
            }

            float vehicleSqrDistance = (vehicleTransform.position - _cameraTransform.position).sqrMagnitude;

            if (hasMissingLODReference && !_missingLODReferenceWarned)
            {
                Debug.LogWarning(
                    $"StateSettings '{stateSettings.name}' contains an unassigned LOD reference. " +
                    "The missing entry will be skipped until it is assigned.", stateSettings);
            }

            _missingLODReferenceWarned = hasMissingLODReference;

            // Keep polling an all-empty list so assigning an LOD at runtime recovers without toggling the vehicle.
            if (furthestValidLODIndex < 0)
            {
                if (activeLODIndex != -1)
                {
                    activeLODIndex = -1;
                    activeLOD      = null;
                    onLODChanged.Invoke();
                }

                vehicleToCamDistance = Mathf.Sqrt(vehicleSqrDistance);
                return true;
            }

            int newLODIndex = furthestValidLODIndex; // Default to the furthest assigned LOD
            for (int i = 0; i < lods.Count; i++)
            {
                if (lods[i] == null)
                {
                    continue;
                }

                // Active level holds a 5% wider exit threshold so a distance sitting on the boundary
                // does not flip every check.
                float sqrThreshold = i == activeLODIndex
                                         ? _lodSqrDistances[i] * LOD_SQR_HYSTERESIS
                                         : _lodSqrDistances[i];

                if (sqrThreshold > vehicleSqrDistance)
                {
                    newLODIndex = i;
                    break;
                }
            }

            if (newLODIndex != activeLODIndex)
            {
                activeLODIndex = newLODIndex;
                activeLOD      = lods[activeLODIndex];
                onLODChanged.Invoke();
            }

            vehicleToCamDistance = Mathf.Sqrt(vehicleSqrDistance);

            return true;
        }


        private Camera ResolveLODCamera()
        {
            // Unity's overloaded null comparison recognizes a destroyed camera; ?? does not.
            return lodCamera != null ? lodCamera : Camera.main;
        }
    }
}
