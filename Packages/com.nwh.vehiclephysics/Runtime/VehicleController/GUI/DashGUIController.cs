// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using NWH.Common.Vehicles;
using NWH.VehiclePhysics2.Modules.ABS;
using NWH.VehiclePhysics2.Modules.TCS;
using UnityEngine;
using UnityEngine.Serialization;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.VehicleGUI
{
    /// <summary>
    /// Reads data from the VehicleController and updates the dashboard gauges and indicator lights.
    /// Enables/disables the canvas when the vehicle is enabled/disabled.
    /// </summary>
    [RequireComponent(typeof(Canvas))]
    public partial class DashGUIController : MonoBehaviour
    {
        /// <summary>
        /// Determines where the dashboard gets its vehicle data from.
        /// </summary>
        public enum DataSource
        {
            /// <summary>
            /// Uses the vehicleController field directly. Use this for single-vehicle setups or dedicated dashboards.
            /// </summary>
            VehicleController,
            /// <summary>
            /// Automatically tracks the active vehicle from VehicleChanger. Use this for multi-vehicle scenarios with vehicle switching.
            /// </summary>
            VehicleChanger,
        }

        /// <summary>
        /// ABS indicator light. Illuminates when the ABS system is actively preventing wheel lock-up.
        /// </summary>
        [FormerlySerializedAs("ABS")]
        public DashLight absDashLight;

        /// <summary>
        /// Analog RPM gauge (tachometer) displaying engine revolutions per minute with a rotating needle.
        /// </summary>
        public AnalogGauge analogRpmGauge;

        /// <summary>
        /// Analog speed gauge (speedometer) displaying vehicle speed with a rotating needle.
        /// </summary>
        public AnalogGauge analogSpeedGauge;

        /// <summary>
        /// Check engine light. Illuminates when engine damage exceeds 99.99%.
        /// </summary>
        [FormerlySerializedAs("checkEngine")]
        public DashLight checkEngineDashLight;

        /// <summary>
        /// Determines where the dashboard reads vehicle data from.
        /// </summary>
        public DataSource   dataSource;

        /// <summary>
        /// Digital gear indicator displaying the current gear (R, N, 1, 2, 3, etc.).
        /// </summary>
        public DigitalGauge digitalGearGauge;

        /// <summary>
        /// Digital RPM display showing engine revolutions per minute as a numeric value.
        /// </summary>
        public DigitalGauge digitalRpmGauge;

        /// <summary>
        /// Digital speed display showing vehicle speed as a numeric value (converted to km/h).
        /// </summary>
        public DigitalGauge digitalSpeedGauge;

        /// <summary>
        /// High beam indicator light. Illuminates when high beam headlights are active.
        /// </summary>
        [FormerlySerializedAs("highBeam")]
        public DashLight highBeamDashLight;

        /// <summary>
        /// Left turn signal indicator. Blinks when left turn signal is active.
        /// </summary>
        [FormerlySerializedAs("leftBlinker")]
        public DashLight leftBlinkerDashLight;

        /// <summary>
        /// Low beam indicator light. Illuminates when low beam headlights are active.
        /// </summary>
        [FormerlySerializedAs("lowBeam")]
        public DashLight lowBeamDashLight;

        /// <summary>
        /// Right turn signal indicator. Blinks when right turn signal is active.
        /// </summary>
        [FormerlySerializedAs("rightBlinker")]
        public DashLight rightBlinkerDashLight;

        /// <summary>
        /// TCS (Traction Control System) indicator light. Illuminates when TCS is actively limiting wheel spin.
        /// </summary>
        [FormerlySerializedAs("TCS")]
        public DashLight tcsDashLight;

        /// <summary>
        /// Enables the ABS dash light.
        /// </summary>
        public bool useAbsDashLight;

        /// <summary>
        /// Enables the analog RPM gauge.
        /// </summary>
        public bool              useAnalogRpmGauge;

        /// <summary>
        /// Enables the analog speed gauge.
        /// </summary>
        public bool              useAnalogSpeedGauge;

        /// <summary>
        /// Enables the check engine dash light.
        /// </summary>
        public bool              useCheckEngineDashLight;

        /// <summary>
        /// Enables the digital gear display.
        /// </summary>
        public bool              useDigitalGearGauge;

        /// <summary>
        /// Enables the digital RPM display.
        /// </summary>
        public bool              useDigitalRpmGauge;

        /// <summary>
        /// Enables the digital speed display.
        /// </summary>
        public bool              useDigitalSpeedGauge;

        /// <summary>
        /// Enables the high beam indicator light.
        /// </summary>
        public bool              useHighBeamDashLight;

        /// <summary>
        /// Enables the left blinker indicator light.
        /// </summary>
        public bool              useLeftBlinkerDashLight;

        /// <summary>
        /// Enables the low beam indicator light.
        /// </summary>
        public bool              useLowBeamDashLight;

        /// <summary>
        /// Enables the right blinker indicator light.
        /// </summary>
        public bool              useRightBlinkerDashLight;

        /// <summary>
        /// Enables the TCS dash light. If false, the TCS light will not be updated.
        /// </summary>
        public bool              useTcsDashLight;

        /// <summary>
        /// The VehicleController to read data from. Only used when dataSource is set to VehicleController.
        /// </summary>
        public VehicleController vehicleController;

        private ABSModule         _absModule;
        private Canvas            _canvas;
        private VehicleController _prevVc;
        private VehicleController _subscribedVc;
        private TCSModule         _tcsModule;
        private bool              _update = true;


        private void Awake()
        {
            _canvas = GetComponent<Canvas>();

            if (dataSource == DataSource.VehicleController && vehicleController)
            {
                // Keep the subscribed vehicle separate, the public field can be retargeted by VehicleChanger mode.
                _subscribedVc = vehicleController;
                _subscribedVc.onEnable.AddListener(OnVehicleEnable);
                _subscribedVc.onDisable.AddListener(OnVehicleDisable);

                // A vehicle that is already asleep here fires neither event, so seed from its current state.
                _update         = _subscribedVc.isActiveAndEnabled;
                _canvas.enabled = _update;
            }
        }


        private void Update()
        {
            if (dataSource == DataSource.VehicleChanger)
            {
                vehicleController = Vehicle.ActiveVehicle as VehicleController;
            }

            if (!vehicleController)
            {
                ClearDashboard();
                return;
            }

            if (_prevVc != vehicleController)
            {
                // Enable/disable listeners are wired once in Awake for an inspector-set vehicle.
                // A VehicleChanger-mode dash tracks the active vehicle and must not bind them here,
                // otherwise switching/sleeping a vehicle would disable this shared canvas.
                _tcsModule = vehicleController.GetComponent<TCSModuleWrapper>()?.module;
                _absModule = vehicleController.GetComponent<ABSModuleWrapper>()?.module;
            }

            if (useAnalogRpmGauge)
            {
                analogRpmGauge.Value = _update ? vehicleController.powertrain.engine.OutputRPM : 0f;
            }

            if (useDigitalRpmGauge)
            {
                digitalRpmGauge.numericalValue = _update ? vehicleController.powertrain.engine.OutputRPM : 0f;
            }

            if (useAnalogSpeedGauge)
            {
                analogSpeedGauge.Value = _update ? vehicleController.Speed * 3.6f : 0f;
            }

            if (useDigitalSpeedGauge)
            {
                digitalSpeedGauge.numericalValue = _update ? vehicleController.Speed * 3.6f : 0f;
            }

            if (useDigitalGearGauge)
            {
                digitalGearGauge.stringValue = _update ? vehicleController.powertrain.transmission.GearName : "";
            }

            if (useLeftBlinkerDashLight)
            {
                leftBlinkerDashLight.Active = _update && vehicleController.effectsManager.lightsManager.leftBlinkers.On;
            }

            if (useRightBlinkerDashLight)
            {
                rightBlinkerDashLight.Active = _update && vehicleController.effectsManager.lightsManager.rightBlinkers.On;
            }

            if (useLowBeamDashLight)
            {
                lowBeamDashLight.Active = _update && vehicleController.effectsManager.lightsManager.lowBeamLights.On;
            }

            if (useHighBeamDashLight)
            {
                highBeamDashLight.Active = _update && vehicleController.effectsManager.lightsManager.highBeamLights.On;
            }

            if (useTcsDashLight)
            {
                tcsDashLight.Active = _update && _tcsModule != null && _tcsModule.active;
            }

            if (useAbsDashLight)
            {
                absDashLight.Active = _update && _absModule != null && _absModule.active;
            }

            if (useCheckEngineDashLight)
            {
                checkEngineDashLight.Active = _update && vehicleController.powertrain.engine.Damage > 0.9999f;
            }

            _prevVc = vehicleController;
        }


        private void ClearDashboard()
        {
            if (useAnalogRpmGauge) analogRpmGauge.Value = 0f;
            if (useDigitalRpmGauge) digitalRpmGauge.numericalValue = 0f;
            if (useAnalogSpeedGauge) analogSpeedGauge.Value = 0f;
            if (useDigitalSpeedGauge) digitalSpeedGauge.numericalValue = 0f;
            if (useDigitalGearGauge) digitalGearGauge.stringValue = string.Empty;
            if (useLeftBlinkerDashLight) leftBlinkerDashLight.Active = false;
            if (useRightBlinkerDashLight) rightBlinkerDashLight.Active = false;
            if (useLowBeamDashLight) lowBeamDashLight.Active = false;
            if (useHighBeamDashLight) highBeamDashLight.Active = false;
            if (useTcsDashLight) tcsDashLight.Active = false;
            if (useAbsDashLight) absDashLight.Active = false;
            if (useCheckEngineDashLight) checkEngineDashLight.Active = false;

            _prevVc = null;
            _tcsModule = null;
            _absModule = null;
        }


        private void OnDestroy()
        {
            if (_subscribedVc)
            {
                _subscribedVc.onEnable.RemoveListener(OnVehicleEnable);
                _subscribedVc.onDisable.RemoveListener(OnVehicleDisable);
            }
        }


        private void OnVehicleEnable()
        {
            _canvas.enabled = true;
            _update         = true;
        }


        private void OnVehicleDisable()
        {
            _canvas.enabled = false;
            _update         = false;
        }
    }
}

#if UNITY_EDITOR

namespace NWH.VehiclePhysics2.VehicleGUI
{
    [CustomEditor(typeof(DashGUIController))]
    [CanEditMultipleObjects]
    public partial class DashGUIControllerEditor : VehiclePhysicsNUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            if (drawer.Field("dataSource").enumValueIndex == 0)
            {
                drawer.Field("vehicleController");
            }
            else
            {
                drawer.Info(
                    "VehicleChanger is being used to get the active vehicle. Make sure you have one VehicleChanger present in your scene.");
            }

            drawer.BeginSubsection("Gauges");
            if (drawer.Field("useAnalogRpmGauge").boolValue)
            {
                drawer.Field("analogRpmGauge");
            }

            if (drawer.Field("useDigitalRpmGauge").boolValue)
            {
                drawer.Field("digitalRpmGauge");
            }

            if (drawer.Field("useAnalogSpeedGauge").boolValue)
            {
                drawer.Field("analogSpeedGauge");
            }

            if (drawer.Field("useDigitalSpeedGauge").boolValue)
            {
                drawer.Field("digitalSpeedGauge");
            }

            if (drawer.Field("useDigitalGearGauge").boolValue)
            {
                drawer.Field("digitalGearGauge");
            }

            drawer.EndSubsection();

            drawer.BeginSubsection("Dash Lights");
            if (drawer.Field("useLeftBlinkerDashLight").boolValue)
            {
                drawer.Field("leftBlinkerDashLight");
            }

            if (drawer.Field("useRightBlinkerDashLight").boolValue)
            {
                drawer.Field("rightBlinkerDashLight");
            }

            if (drawer.Field("useLowBeamDashLight").boolValue)
            {
                drawer.Field("lowBeamDashLight");
            }

            if (drawer.Field("useHighBeamDashLight").boolValue)
            {
                drawer.Field("highBeamDashLight");
            }

            if (drawer.Field("useTcsDashLight").boolValue)
            {
                drawer.Field("tcsDashLight");
            }

            if (drawer.Field("useAbsDashLight").boolValue)
            {
                drawer.Field("absDashLight");
            }

            if (drawer.Field("useCheckEngineDashLight").boolValue)
            {
                drawer.Field("checkEngineDashLight");
            }

            drawer.EndSubsection();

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
