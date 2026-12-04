// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System.Collections.Generic;
using NWH.Common.Input;
using NWH.Common.Vehicles;
using UnityEngine;
using UnityEngine.Serialization;
#if UNITY_EDITOR
using NWH.NUI;
using UnityEditor;
#endif

#endregion

namespace NWH.Common.Cameras
{
    /// <summary>
    /// Switches between the Camera objects on this object or any of its children, in the order they
    /// appear in the hierarchy, or in the order they are added to the cameras list.
    /// </summary>
    [DefaultExecutionOrder(20)]
    public class CameraChanger : MonoBehaviour
    {
        /// <summary>
        /// If true the cameras list is filled with every Camera found on this object or any of its children.
        /// </summary>
        [Tooltip("    If true the cameras list is filled with every Camera found on this object or any of its children.")]
        public bool autoFindCameras = true;

        /// <summary>
        /// List of cameras that the changer will cycle through. Leave empty to auto-detect every Camera
        /// on this object or any of its children.
        /// </summary>
        [FormerlySerializedAs("vehicleCameras")]
        [Tooltip(
            "List of cameras that the changer will cycle through. Leave empty to auto-detect every Camera" +
            " on this object or any of its children.")]
        public List<GameObject> cameras = new();

        /// <summary>
        /// Index of the camera from the cameras list that will be active first.
        /// </summary>
        [Tooltip("    Index of the camera from the cameras list that will be active first.")]
        public int currentCameraIndex;

        private Vehicle _vehicle;
        private bool    _checkInsideOnNextUpdate;


        /// <summary>
        /// Has to be OnEnable as to run before the VehicleController initialization.
        /// </summary>
        private void Awake()
        {
            _vehicle = GetComponentInParent<Vehicle>();
            if (!_vehicle)
            {
                Debug.LogError("None of the parents of CameraChanger contain a Vehicle component. " +
                               "Make sure the CameraChanger is amongst the children of the Vehicle object.");
                return;
            }

            _vehicle.onEnable.AddListener(EnableCurrentDisableOthers);
            _vehicle.onDisable.AddListener(DisableAllCameras);
            _vehicle.onMultiplayerStatusChanged.AddListener(OnMultiplayerInstanceTypeChanged);

            if (autoFindCameras)
            {
                cameras = new List<GameObject>();
                foreach (Camera cam in GetComponentsInChildren<Camera>(true))
                {
                    cameras.Add(cam.gameObject);
                }
            }

            if (cameras.Count == 0)
            {
                Debug.LogWarning("No cameras could be found by CameraChanger. Either add cameras manually or " +
                                 "add them as children to the game object this script is attached to.");
            }
        }


        private void OnDestroy()
        {
            if (_vehicle != null)
            {
                _vehicle.onEnable.RemoveListener(EnableCurrentDisableOthers);
                _vehicle.onDisable.RemoveListener(DisableAllCameras);
                _vehicle.onMultiplayerStatusChanged.RemoveListener(OnMultiplayerInstanceTypeChanged);
            }
        }


        private void Update()
        {
            if (_vehicle == null)
            {
                return;
            }

            if (_checkInsideOnNextUpdate && _vehicle.enabled && !_vehicle.MultiplayerIsRemote)
            {
                _checkInsideOnNextUpdate = false;
                CheckIfInside();
            }

            if (_vehicle.enabled && !_vehicle.MultiplayerIsRemote && InputProvider.Instances.Count > 0)
            {
                bool changeCamera = InputProvider.CombinedInput<SceneInputProviderBase>(i => i.ChangeCamera());

                if (changeCamera)
                {
                    NextCamera();
                }
            }
        }


        private void OnMultiplayerInstanceTypeChanged(bool isRemote)
        {
            if (isRemote)
            {
                DisableAllCameras();
            }
            else if (_vehicle.isActiveAndEnabled)
            {
                // Vehicle.MultiplayerIsRemote publishes before updating its backing field, so use the
                // transition argument here instead of routing through the guarded enable callback.
                ActivateCurrentCamera();
            }
        }


        private void EnableCurrentDisableOthers()
        {
            if (_vehicle == null || _vehicle.MultiplayerIsRemote)
            {
                return;
            }

            ActivateCurrentCamera();
        }


        private void ActivateCurrentCamera()
        {
            // Authored index can outlive the list when cameras are auto-discovered; without this every
            // camera (and its AudioListener) gets disabled.
            if (cameras.Count > 0)
            {
                currentCameraIndex = Mathf.Clamp(currentCameraIndex, 0, cameras.Count - 1);

                // A null entry at the current index does the same, so step forward to the first live camera.
                int checkedCount = 0;
                while (cameras[currentCameraIndex] == null && checkedCount < cameras.Count)
                {
                    currentCameraIndex = (currentCameraIndex + 1) % cameras.Count;
                    checkedCount++;
                }
            }

            int cameraCount = cameras.Count;
            for (int i = 0; i < cameraCount; i++)
            {
                if (cameras[i] == null)
                {
                    continue;
                }

                if (i == currentCameraIndex)
                {
                    cameras[i].SetActive(true);
                    AudioListener al = cameras[i].GetComponent<AudioListener>();
                    if (al != null)
                    {
                        al.enabled = true;
                    }
                }
                else
                {
                    cameras[i].SetActive(false);
                    AudioListener al = cameras[i].GetComponent<AudioListener>();
                    if (al != null)
                    {
                        al.enabled = false;
                    }
                }
            }

            // Vehicle component listeners (including audio) finish re-enabling after onEnable is invoked.
            // Check on the next Update so the inside/outside edge reaches all of them.
            _checkInsideOnNextUpdate = true;
        }


        private void DisableAllCameras()
        {
            int cameraCount = cameras.Count;
            for (int i = 0; i < cameraCount; i++)
            {
                if (cameras[i] == null)
                {
                    continue;
                }

                cameras[i].SetActive(false);
                AudioListener al = cameras[i].GetComponent<AudioListener>();
                if (al != null)
                {
                    al.enabled = false;
                }
            }

            _checkInsideOnNextUpdate      = false;
            _vehicle.CameraInsideVehicle = false;
        }


        /// <summary>
        /// Activates the next camera in the list, cycling back to the first camera when reaching the end.
        /// Automatically disables all other cameras and their AudioListeners.
        /// </summary>
        public void NextCamera()
        {
            if (cameras.Count <= 0)
            {
                return;
            }

            currentCameraIndex++;
            if (currentCameraIndex >= cameras.Count)
            {
                currentCameraIndex = 0;
            }

            EnableCurrentDisableOthers();
        }


        /// <summary>
        /// Activates the previous camera in the list, cycling back to the last camera when reaching the beginning.
        /// Automatically disables all other cameras and their AudioListeners.
        /// </summary>
        public void PreviousCamera()
        {
            if (cameras.Count <= 0)
            {
                return;
            }

            currentCameraIndex--;
            if (currentCameraIndex < 0)
            {
                currentCameraIndex = cameras.Count - 1;
            }

            EnableCurrentDisableOthers();
        }


        private void CheckIfInside()
        {
            if (currentCameraIndex < 0 || currentCameraIndex >= cameras.Count || cameras[currentCameraIndex] == null)
            {
                _vehicle.CameraInsideVehicle = false;
                return;
            }

            CameraInsideVehicle civ = cameras[currentCameraIndex]?.GetComponent<CameraInsideVehicle>();
            if (civ != null)
            {
                _vehicle.CameraInsideVehicle = civ.isInsideVehicle;
            }
            else
            {
                _vehicle.CameraInsideVehicle = false;
            }
        }
    }
}

#if UNITY_EDITOR

namespace NWH.Common.Cameras
{
    [CustomEditor(typeof(CameraChanger))]
    [CanEditMultipleObjects]
    public class CameraChangerEditor : NUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            drawer.Field("currentCameraIndex");
            if (drawer.Field("autoFindCameras").boolValue)
            {
                drawer.Info(
                    "With autoFindCameras every Camera on this object or any of its children is used, in hierarchy order.");
            }
            else
            {
                drawer.ReorderableList("cameras");
            }

            drawer.EndEditor(this);
            return true;
        }


        public override bool UseDefaultMargins()
        {
            return false;
        }
    }
}

#endif
