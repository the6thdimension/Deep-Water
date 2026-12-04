// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.Common.Vehicles
{
    /// <summary>
    /// Manages vehicle reflection probe settings, switching between baked and realtime modes
    /// based on vehicle activity to optimize performance.
    /// </summary>
    [RequireComponent(typeof(ReflectionProbe))]
    [DefaultExecutionOrder(19)]
    public partial class VehicleReflectionProbe : MonoBehaviour
    {
        /// <summary>
        /// Type of reflection probe to use.
        /// </summary>
        public enum ProbeType
        {
            /// <summary>
            /// Pre-rendered cubemap, low cost but static.
            /// </summary>
            Baked,

            /// <summary>
            /// Updates every frame, high cost but accurate.
            /// </summary>
            Realtime,
        }

        /// <summary>
        /// Probe type to use when vehicle is inactive/sleeping. Default is Baked for performance.
        /// </summary>
        public ProbeType asleepProbeType = ProbeType.Baked;

        /// <summary>
        /// Probe type to use when vehicle is active. Default is Realtime for accurate reflections.
        /// </summary>
        public ProbeType awakeProbeType = ProbeType.Realtime;

        /// <summary>
        /// Automatically bake the probe when vehicle becomes inactive to capture environment state.
        /// </summary>
        public bool      bakeOnSleep    = true;

        /// <summary>
        /// Bake the probe once on start for initial environment capture.
        /// </summary>
        public bool      bakeOnStart    = true;

        private ReflectionProbe _reflectionProbe;
        private Vehicle         _vc;
        private bool            _hasAppliedState;
        private bool            _lastVehicleAwake;


        private void OnEnable()
        {
            _reflectionProbe = GetComponent<ReflectionProbe>();

            _vc = GetComponentInParent<Vehicle>();
            if (_vc == null)
            {
                Debug.LogError("VehicleReflectionProbe found no parent Vehicle component.");
                return;
            }

            _vc.onEnable.AddListener(OnVehicleEnable);
            _vc.onDisable.AddListener(OnVehicleDisable);
            _hasAppliedState = false;
            ApplyVehicleState(_vc.enabled, true);
        }


        private void OnDisable()
        {
            if (_vc != null)
            {
                _vc.onEnable.RemoveListener(OnVehicleEnable);
                _vc.onDisable.RemoveListener(OnVehicleDisable);
            }

            _hasAppliedState = false;
        }


        private void OnVehicleEnable()
        {
            ApplyVehicleState(true, false);
        }


        private void OnVehicleDisable()
        {
            ApplyVehicleState(false, false);
        }


        private void ApplyVehicleState(bool vehicleAwake, bool initialState)
        {
            // VehicleController can publish its first onEnable after this component's OnEnable. Avoid applying the same
            // state twice, which would immediately replace a requested initial frozen capture with the authored bake.
            if (_hasAppliedState && _lastVehicleAwake == vehicleAwake)
            {
                return;
            }

            _hasAppliedState  = true;
            _lastVehicleAwake = vehicleAwake;

            ProbeType probeType = vehicleAwake ? awakeProbeType : asleepProbeType;
            bool captureAndFreeze = probeType == ProbeType.Baked
                                 && ((vehicleAwake && initialState && bakeOnStart)
                                  || (!vehicleAwake && bakeOnSleep));

            if (captureAndFreeze && _reflectionProbe.isActiveAndEnabled)
            {
                // Runtime rendering cannot write a Baked probe. A realtime probe rendered ViaScripting retains the
                // captured cubemap without paying the EveryFrame cost while the vehicle sleeps.
                _reflectionProbe.mode        = ReflectionProbeMode.Realtime;
                _reflectionProbe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
                _reflectionProbe.RenderProbe();
                return;
            }

            _reflectionProbe.mode = probeType == ProbeType.Baked
                                        ? ReflectionProbeMode.Baked
                                        : ReflectionProbeMode.Realtime;
            if (probeType == ProbeType.Realtime)
            {
                _reflectionProbe.refreshMode = ReflectionProbeRefreshMode.EveryFrame;
            }
        }
    }
}

#if UNITY_EDITOR
namespace NWH.Common.Vehicles
{
    [CustomEditor(typeof(VehicleReflectionProbe))]
    [CanEditMultipleObjects]
    public partial class VehicleReflectionProbeEditor : NUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            drawer.Field("awakeProbeType");
            drawer.Field("asleepProbeType");
            drawer.Field("bakeOnStart");
            drawer.Field("bakeOnSleep");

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
