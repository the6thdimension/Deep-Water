// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using NWH.Common.Vehicles;
using UnityEngine;
#if UNITY_EDITOR
using NWH.NUI;
using UnityEditor;
#endif

#endregion

namespace NWH.Common.Cameras
{
    /// <summary>
    /// Writes isInsideVehicle into Vehicle.CameraInsideVehicle every frame while this camera object is active, which is
    /// what drives the interior sound change. Add it to every camera in the rig and clear the flag on the exterior ones.
    /// </summary>
    public class CameraInsideVehicle : MonoBehaviour
    {
        /// <summary>
        /// Value written into Vehicle.CameraInsideVehicle while this component is active.
        /// </summary>
        [Tooltip("Value written into Vehicle.CameraInsideVehicle while this component is active.")]
        public bool isInsideVehicle = true;

        private Vehicle _vehicle;


        private void Awake()
        {
            _vehicle = GetComponentInParent<Vehicle>();
            Debug.Assert(_vehicle != null,
                         "CameraInsideVehicle needs to be attached to an object containing a Vehicle script.");
        }


        private void Update()
        {
            if (_vehicle == null)
            {
                return;
            }

            _vehicle.CameraInsideVehicle = isInsideVehicle;
        }
    }
}

#if UNITY_EDITOR

namespace NWH.Common.Cameras
{
    [CustomEditor(typeof(CameraInsideVehicle))]
    [CanEditMultipleObjects]
    public class CameraInsideVehicleEditor : NUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            drawer.Field("isInsideVehicle");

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