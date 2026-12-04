// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using UnityEngine;
using UnityEngine.InputSystem;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.Input
{
    /// <summary>
    /// Vehicle input provider backed by Unity's Input System package (com.unity.inputsystem), which
    /// must be installed. Covers keyboard, gamepad and optional mouse steering, plus H-pattern gear
    /// selection on the numeric keys 0-8 with minus for reverse.
    /// </summary>
    /// <remarks>
    /// Actions live in the VehicleInputActions.inputactions asset. For project-specific controls use
    /// runtime rebinding or a project-owned action asset and provider: the shipped
    /// VehicleInputActions.cs wrapper is generated from that asset but deliberately frozen, so
    /// package import does not rewrite source in the package cache.
    /// </remarks>
    public partial class InputSystemVehicleInputProvider : VehicleInputProviderBase
    {
        /// <summary>
        /// Number of supported H-shifter gears including reverse and neutral.
        /// If modifying this value, also update the SetupGearShiftInput calls in Awake() to match.
        /// </summary>
        private const int H_SHIFTER_GEAR_COUNT = 10;

        /// <summary>
        /// Action set shared by every provider instance, generated from
        /// VehicleInputActions.inputactions.
        /// </summary>
        public static VehicleInputActions vehicleInputActions;

        private static int _refCount;

        /// <summary>
        /// Number of currently enabled providers sharing the action asset.
        /// </summary>
        private static int _enabledCount;

        private bool _actionsEnabled;

        // Lifecycle methods balance these statics even when domain reload is disabled. Do not clear them
        // from SubsystemRegistration: with scene reload disabled the live providers do not run Awake again.

        /// <summary>
        /// Steer and drive from the mouse instead of keyboard or gamepad. Horizontal position is
        /// steering, upper half of the screen is throttle and lower half is brakes.
        /// </summary>
        [Tooltip("Should mouse be used for input?")]
        public bool mouseInput;

        /// <summary>
        /// Tracks which H-shifter gear keys are currently held down for direct gear selection.
        /// </summary>
        private readonly bool[] _shiftIntoHeld = new bool[H_SHIFTER_GEAR_COUNT];

        /// <summary>
        /// Gear actions this instance is subscribed to, and the callbacks it registered on them.
        /// Kept so the subscriptions can be removed from the shared actions on destroy.
        /// </summary>
        private readonly InputAction[] _shiftActions = new InputAction[H_SHIFTER_GEAR_COUNT];

        private readonly System.Action<InputAction.CallbackContext>[] _shiftStartedCallbacks =
            new System.Action<InputAction.CallbackContext>[H_SHIFTER_GEAR_COUNT];

        private readonly System.Action<InputAction.CallbackContext>[] _shiftCanceledCallbacks =
            new System.Action<InputAction.CallbackContext>[H_SHIFTER_GEAR_COUNT];

        private System.Action<InputAction.CallbackContext> _hornStarted;
        private System.Action<InputAction.CallbackContext> _hornCanceled;
        private System.Action<InputAction.CallbackContext> _boostStarted;
        private System.Action<InputAction.CallbackContext> _boostCanceled;

        /// <summary>
        /// Cached boost button state.
        /// </summary>
        private bool _boost;

        /// <summary>
        /// Cached brake input value.
        /// </summary>
        private float _brakes;

        /// <summary>
        /// Cached clutch input value.
        /// </summary>
        private float _clutch;

        /// <summary>
        /// Cached handbrake input value.
        /// </summary>
        private float _handbrake;

        /// <summary>
        /// Cached horn button state.
        /// </summary>
        private bool _horn;

        /// <summary>
        /// Cached steering input value.
        /// </summary>
        private float _steering;

        /// <summary>
        /// Cached throttle input value.
        /// </summary>
        private float _throttle;


        /// <summary>
        /// Creates the shared VehicleInputActions if needed and hooks the H-shifter, horn and boost
        /// callbacks. Enabling the actions is left to OnEnable, so a provider that starts disabled
        /// has no input side effects.
        /// </summary>
        public override void Awake()
        {
            base.Awake();

            if (vehicleInputActions == null)
            {
                vehicleInputActions = new VehicleInputActions();
            }
            _refCount++;

            // Gear shift inputs.
            SetupGearShiftInput(vehicleInputActions.VehicleControls.ShiftIntoR1, 0);
            SetupGearShiftInput(vehicleInputActions.VehicleControls.ShiftInto0,  1);
            SetupGearShiftInput(vehicleInputActions.VehicleControls.ShiftInto1,  2);
            SetupGearShiftInput(vehicleInputActions.VehicleControls.ShiftInto2,  3);
            SetupGearShiftInput(vehicleInputActions.VehicleControls.ShiftInto3,  4);
            SetupGearShiftInput(vehicleInputActions.VehicleControls.ShiftInto4,  5);
            SetupGearShiftInput(vehicleInputActions.VehicleControls.ShiftInto5,  6);
            SetupGearShiftInput(vehicleInputActions.VehicleControls.ShiftInto6,  7);
            SetupGearShiftInput(vehicleInputActions.VehicleControls.ShiftInto7,  8);
            SetupGearShiftInput(vehicleInputActions.VehicleControls.ShiftInto8,  9);

            _hornStarted   = ctx => _horn = true;
            _hornCanceled  = ctx => _horn = false;
            _boostStarted  = ctx => _boost = true;
            _boostCanceled = ctx => _boost = false;

            vehicleInputActions.VehicleControls.Horn.started  += _hornStarted;
            vehicleInputActions.VehicleControls.Horn.canceled += _hornCanceled;

            vehicleInputActions.VehicleControls.Boost.started  += _boostStarted;
            vehicleInputActions.VehicleControls.Boost.canceled += _boostCanceled;
        }


        /// <summary>
        /// Caches throttle, brakes, steering, clutch and handbrake once per frame. Throttle, brakes
        /// and steering come from mouse position instead while mouseInput is on.
        /// </summary>
        public void Update()
        {
            _throttle = mouseInput
                            ? Mathf.Clamp(GetMouseVertical(), 0f, 1f)
                            : vehicleInputActions.VehicleControls.Throttle.ReadValue<float>();
            _brakes = mouseInput
                          ? -Mathf.Clamp(GetMouseVertical(), -1f, 0f)
                          : vehicleInputActions.VehicleControls.Brakes.ReadValue<float>();
            _steering = mouseInput
                            ? Mathf.Clamp(GetMouseHorizontal(), -1f, 1f)
                            : vehicleInputActions.VehicleControls.Steering.ReadValue<float>();
            _clutch    = vehicleInputActions.VehicleControls.Clutch.ReadValue<float>();
            _handbrake = vehicleInputActions.VehicleControls.Handbrake.ReadValue<float>();
        }


        /// <summary>
        /// Hooks one H-shifter gear action and records the callbacks so they can be removed again.
        /// </summary>
        /// <param name="gearShiftAction">Input action for the specific gear.</param>
        /// <param name="index">Index in the shift tracking array.</param>
        private void SetupGearShiftInput(InputAction gearShiftAction, int index)
        {
            System.Action<InputAction.CallbackContext> started  = ctx => _shiftIntoHeld[index] = true;
            System.Action<InputAction.CallbackContext> canceled = ctx => _shiftIntoHeld[index] = false;

            gearShiftAction.started  += started;
            gearShiftAction.canceled += canceled;

            _shiftActions[index]           = gearShiftAction;
            _shiftStartedCallbacks[index]  = started;
            _shiftCanceledCallbacks[index] = canceled;
        }


        /// <summary>
        /// Enables the Input System actions when the component is enabled.
        /// </summary>
        public void OnEnable()
        {
            if (_actionsEnabled)
            {
                return;
            }

            _actionsEnabled = true;
            _enabledCount++;
            vehicleInputActions?.Enable();
        }


        /// <summary>
        /// Disables the Input System actions once the last enabled provider is disabled.
        /// The action asset is shared, so it stays enabled while any other provider is using it.
        /// </summary>
        public void OnDisable()
        {
            DisableSharedActionsForThisInstance();
            ResetCachedInput();
        }


        public override float Throttle()
        {
            return _throttle;
        }


        public override float Brakes()
        {
            return _brakes;
        }


        public override float Steering()
        {
            return _steering;
        }


        public override float Clutch()
        {
            return _clutch;
        }


        public override float Handbrake()
        {
            return _handbrake;
        }


        public override bool EngineStartStop()
        {
            return vehicleInputActions.VehicleControls.EngineStartStop.triggered;
        }


        public override bool ExtraLights()
        {
            return vehicleInputActions.VehicleControls.ExtraLights.triggered;
        }


        public override bool HighBeamLights()
        {
            return vehicleInputActions.VehicleControls.HighBeamLights.triggered;
        }


        public override bool HazardLights()
        {
            return vehicleInputActions.VehicleControls.HazardLights.triggered;
        }


        public override bool Horn()
        {
            return _horn;
        }


        public override bool LeftBlinker()
        {
            return vehicleInputActions.VehicleControls.LeftBlinker.triggered;
        }


        public override bool LowBeamLights()
        {
            return vehicleInputActions.VehicleControls.LowBeamLights.triggered;
        }


        public override bool RightBlinker()
        {
            return vehicleInputActions.VehicleControls.RightBlinker.triggered;
        }


        public override bool ShiftDown()
        {
            return vehicleInputActions.VehicleControls.ShiftDown.triggered;
        }


        public override bool ShiftUp()
        {
            return vehicleInputActions.VehicleControls.ShiftUp.triggered;
        }


        public override void OnDestroy()
        {
            // Unity normally invokes OnDisable first, but the instance latch keeps direct destruction
            // and unusual editor lifecycle sequences balanced as well.
            DisableSharedActionsForThisInstance();
            base.OnDestroy();

            DetachInputCallbacks();

            _refCount--;
            if (_refCount <= 0)
            {
                vehicleInputActions?.Dispose();
                vehicleInputActions = null;
                _refCount = 0;
            }

            ResetCachedInput();
        }


        private void DisableSharedActionsForThisInstance()
        {
            if (!_actionsEnabled)
            {
                return;
            }

            _actionsEnabled = false;
            if (_enabledCount > 0)
            {
                _enabledCount--;
            }

            if (_enabledCount == 0)
            {
                vehicleInputActions?.Disable();
            }
        }


        private void ResetCachedInput()
        {
            _throttle  = 0f;
            _brakes    = 0f;
            _steering  = 0f;
            _clutch    = 0f;
            _handbrake = 0f;
            _horn      = false;
            _boost     = false;
            System.Array.Clear(_shiftIntoHeld, 0, _shiftIntoHeld.Length);
        }


        /// <summary>
        /// Removes this instance's callbacks from the shared actions so they are not kept alive by surviving providers.
        /// </summary>
        private void DetachInputCallbacks()
        {
            if (vehicleInputActions == null)
            {
                return;
            }

            for (int i = 0; i < H_SHIFTER_GEAR_COUNT; i++)
            {
                if (_shiftActions[i] == null)
                {
                    continue;
                }

                _shiftActions[i].started  -= _shiftStartedCallbacks[i];
                _shiftActions[i].canceled -= _shiftCanceledCallbacks[i];

                _shiftActions[i]           = null;
                _shiftStartedCallbacks[i]  = null;
                _shiftCanceledCallbacks[i] = null;
            }

            vehicleInputActions.VehicleControls.Horn.started  -= _hornStarted;
            vehicleInputActions.VehicleControls.Horn.canceled -= _hornCanceled;

            vehicleInputActions.VehicleControls.Boost.started  -= _boostStarted;
            vehicleInputActions.VehicleControls.Boost.canceled -= _boostCanceled;

            _hornStarted   = null;
            _hornCanceled  = null;
            _boostStarted  = null;
            _boostCanceled = null;
        }


        /// <summary>
        /// Returns the directly selected gear index for H-pattern shifters.
        /// Supports numeric keys 0-8 for forward gears, minus key for reverse (-1), and 0 for neutral.
        /// Returns -999 if no gear key is currently held.
        /// </summary>
        /// <returns>Gear index (-1 for reverse, 0 for neutral, 1-8 for forward gears), or -999 if no gear is selected.</returns>
        public override int ShiftInto()
        {
            for (int i = 0; i < H_SHIFTER_GEAR_COUNT; i++)
            {
                if (_shiftIntoHeld[i])
                {
                    return i - 1;
                }
            }

            return VehicleInputStates.NO_SHIFT;
        }


        public override bool TrailerAttachDetach()
        {
            return vehicleInputActions.VehicleControls.TrailerAttachDetach.triggered;
        }


        public override bool FlipOver()
        {
            return vehicleInputActions.VehicleControls.FlipOver.triggered;
        }


        public override bool Boost()
        {
            return _boost;
        }


        public override bool CruiseControl()
        {
            return vehicleInputActions.VehicleControls.CruiseControl.triggered;
        }


        private float GetMouseHorizontal()
        {
            if (Mouse.current == null) return 0f;
            Vector2 mousePos = Mouse.current.position.ReadValue();
            float   percent  = Mathf.Clamp(mousePos.x / Screen.width, -1f, 1f);
            if (percent < 0.5f)
            {
                return -(0.5f - percent) * 2.0f;
            }

            return (percent - 0.5f) * 2.0f;
        }


        private float GetMouseVertical()
        {
            if (Mouse.current == null) return 0f;
            Vector2 mousePos = Mouse.current.position.ReadValue();
            float   percent  = Mathf.Clamp(mousePos.y / Screen.height, -1f, 1f);
            if (percent < 0.5f)
            {
                return -(0.5f - percent) * 2.0f;
            }

            return (percent - 0.5f) * 2.0f;
        }
    }
}

#if UNITY_EDITOR

namespace NWH.VehiclePhysics2.Input
{
    [CustomEditor(typeof(InputSystemVehicleInputProvider))]
    public partial class InputSystemVehicleInputProviderEditor : VehiclePhysicsNUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            drawer.Info(
                "Input settings for Unity's new input system can be changed by modifying 'VehicleInputActions' " +
                "file (double click on it to open).");
            drawer.Field("mouseInput");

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
