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
using NWH.Common.Input;
using NWH.Common.Vehicles;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Serialization;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Input
{
    /// <summary>
    /// Single point every vehicle system reads input from, whatever the source: Input Manager,
    /// Input System, mobile touch or a custom provider. Handles smoothing, the modification
    /// callbacks, and the manual override path used by AI and network code.
    /// </summary>
    /// <remarks>
    /// Providers are found in the scene and every active, enabled one is polled, so keyboard,
    /// gamepad and touch can be used interchangeably during a session.
    /// </remarks>
    /// <seealso cref="VehicleInputProviderBase"/>
    /// <seealso cref="VehicleInputStates"/>
    /// <seealso cref="VehicleController"/>
    /// <seealso cref="VehicleComponent"/>
    [Serializable]
    public partial class VehicleInputHandler : VehicleComponent
    {
        /// <summary>
        /// When enabled, retrieves input from the InputProviders in the scene.
        /// Disable to set input through external scripts, such as an AI controller.
        /// </summary>
        [FormerlySerializedAs("autoSettable")]
        [Tooltip(
            "    When enabled input will be auto-retrieved from the InputProviders present in the scene.\r\n    Disable to manually set the input through external scripts, i.e. AI controller.")]
        public bool autoSetInput = true;

        /// <summary>
        /// Callback for modifying input values after they are retrieved from the InputProviders.
        /// </summary>
        [Tooltip(
            "Used to modify the input values.\r\nCalled after the input values are retrieved from the InputProviders.")]
        public UnityEvent inputModifyCallback = new();

        /// <summary>
        /// Processed input for this frame, after smoothing and the modification callbacks. Every
        /// vehicle system reads from here rather than from the providers.
        /// </summary>
        /// <remarks>
        /// With autoSetInput off, write these fields directly to drive the vehicle from an AI
        /// controller, a trailer sync or a replay.
        /// </remarks>
        [Tooltip(
            "All the input states of the vehicle. Can be used to set input through scripting or copy the inputs\r\nover from other vehicle, such as truck to trailer.")]
        [NonSerialized]
        public VehicleInputStates states;

        /// <summary>
        /// Swaps the throttle and brake axes while in reverse, so the throttle moves the vehicle
        /// backwards and the brake slows it down. Turn it off for a sim where the pedals stay
        /// mapped to throttle and brake regardless of gear.
        /// </summary>
        [ShowInSettings("Swap Input In R")]
        [Tooltip("Swaps throttle and brake axes when vehicle is in reverse.")]
        public bool swapInputInReverse = true;

        /// <summary>
        /// Time in seconds to reach full steering input. Smooths binary keyboard input. Set to 0 to disable.
        /// </summary>
        [Range(0f, 0.5f)]
        [Tooltip("Time to reach full steering from zero. 0 = disabled. Recommended: 0.15-0.25s for keyboard.")]
        public float steeringSmoothingTime = 0.2f;

        /// <summary>
        /// Time in seconds for steering to return to center when released.
        /// </summary>
        [Range(0f, 0.5f)]
        [Tooltip("Time for steering to return to center.")]
        public float steeringReturnTime = 0.15f;

        /// <summary>
        /// Multiplier for return speed when changing steering direction. Higher = faster direction changes.
        /// </summary>
        [Range(1f, 5f)]
        [Tooltip("Speed multiplier when changing direction (left to right). Higher = snappier direction changes.")]
        public float steeringDirectionChangeMultiplier = 3f;

        /// <summary>
        /// Fraction of throttle travel ignored before input registers. Remaining range is rescaled.
        /// </summary>
        [Range(0f, 0.5f)]
        [Tooltip("Fraction of throttle travel ignored before input registers. Remaining range is rescaled. 0 = disabled.")]
        public float throttleDeadzone = 0.02f;

        /// <summary>
        /// Fraction of brake travel ignored before input registers. Remaining range is rescaled.
        /// </summary>
        [Range(0f, 0.5f)]
        [Tooltip("Fraction of brake travel ignored before input registers. Remaining range is rescaled. 0 = disabled.")]
        public float brakeDeadzone = 0.02f;

        private float _smoothedSteering;
        private float _lastSteeringInputSign;

        /// <summary>
        /// List of scene input providers.
        /// </summary>
        private List<InputProvider> _inputProviders = new();

        /// <summary>
        /// Throttle and brakes on one axis: positive sets throttle, negative sets brakes. Use the
        /// Throttle and Brakes axes to drive them separately.
        /// </summary>
        public float Vertical
        {
            get { return states.throttle - states.brakes; }
            set
            {
                float clampedValue = value < -1 ? -1 : value > 1 ? 1 : value;

                if (clampedValue > 0)
                {
                    states.throttle = clampedValue;
                    states.brakes   = 0;
                }
                else
                {
                    states.throttle = 0;
                    states.brakes   = -clampedValue;
                }
            }
        }

        /// <summary>
        /// Throttle axis.
        /// For combined throttle/brake input, use 'Vertical' instead.
        /// </summary>
        public float Throttle
        {
            get { return states.throttle; }
            set
            {
                value           = value < 0f ? 0f : value > 1f ? 1f : value;
                states.throttle = value;
            }
        }

        /// <summary>
        /// Brake axis.
        /// For combined throttle/brake input use 'Vertical' instead.
        /// </summary>
        public float Brakes
        {
            get { return states.brakes; }
            set
            {
                value         = value < 0f ? 0f : value > 1f ? 1f : value;
                states.brakes = value;
            }
        }

        /// <summary>
        /// Returns throttle or brake input based on 'swapInputInReverse' setting and current gear.
        /// If swapInputInReverse is true, brake will act as throttle and vice versa while driving in reverse.
        /// </summary>
        public float InputSwappedThrottle
        {
            get { return states.inputSwappedThrottle; }
        }

        /// <summary>
        /// Returns throttle or brake input based on 'swapInputInReverse' setting and current gear.
        /// If swapInputInReverse is true, throttle will act as brake and vice versa while driving in reverse.
        /// </summary>
        public float InputSwappedBrakes
        {
            get { return states.inputSwappedBrakes; }
        }

        /// <summary>
        /// Steering axis.
        /// </summary>
        public float Steering
        {
            get { return states.steering; }
            set
            {
                value           = value < -1f ? -1f : value > 1f ? 1f : value;
                states.steering = value;
            }
        }

        /// <summary>
        /// Clutch axis.
        /// </summary>
        public float Clutch
        {
            get { return states.clutch; }
            set
            {
                value         = value < 0f ? 0f : value > 1f ? 1f : value;
                states.clutch = value;
            }
        }

        /// <summary>
        /// Engine start/stop toggle state. True when the button was pressed this frame.
        /// </summary>
        public bool EngineStartStop
        {
            get { return states.engineStartStop; }
            set { states.engineStartStop = value; }
        }

        /// <summary>
        /// Extra lights (fog lights, work lights) toggle state. True when the button was pressed this frame.
        /// </summary>
        public bool ExtraLights
        {
            get { return states.extraLights; }
            set { states.extraLights = value; }
        }

        /// <summary>
        /// High beam headlights toggle state. True when the button was pressed this frame.
        /// </summary>
        public bool HighBeamLights
        {
            get { return states.highBeamLights; }
            set { states.highBeamLights = value; }
        }

        /// <summary>
        /// Handbrake axis. Value is automatically clamped to [0, 1] range.
        /// </summary>
        public float Handbrake
        {
            get { return states.handbrake; }
            set
            {
                value            = value < 0f ? 0f : value > 1f ? 1f : value;
                states.handbrake = value;
            }
        }

        /// <summary>
        /// Hazard lights toggle state. True when the button was pressed this frame.
        /// </summary>
        public bool HazardLights
        {
            get { return states.hazardLights; }
            set { states.hazardLights = value; }
        }

        /// <summary>
        /// Horn button state. True while the horn button is held down.
        /// </summary>
        public bool Horn
        {
            get { return states.horn; }
            set { states.horn = value; }
        }

        /// <summary>
        /// Left turn signal toggle state. True when the button was pressed this frame.
        /// </summary>
        public bool LeftBlinker
        {
            get { return states.leftBlinker; }
            set { states.leftBlinker = value; }
        }

        /// <summary>
        /// Low beam headlights toggle state. True when the button was pressed this frame.
        /// </summary>
        public bool LowBeamLights
        {
            get { return states.lowBeamLights; }
            set { states.lowBeamLights = value; }
        }

        /// <summary>
        /// Right turn signal toggle state. True when the button was pressed this frame.
        /// </summary>
        public bool RightBlinker
        {
            get { return states.rightBlinker; }
            set { states.rightBlinker = value; }
        }

        /// <summary>
        /// Sequential shift down flag. True when the button was pressed this frame.
        /// </summary>
        public bool ShiftDown
        {
            get { return states.shiftDown; }
            set { states.shiftDown = value; }
        }

        /// <summary>
        /// Direct gear selection for H-pattern shifters. <see cref="VehicleInputStates.NO_SHIFT"/> indicates no gear selected.
        /// </summary>
        public int ShiftInto
        {
            get { return states.shiftInto; }
            set { states.shiftInto = value; }
        }

        /// <summary>
        /// Sequential shift up flag. True when the button was pressed this frame.
        /// </summary>
        public bool ShiftUp
        {
            get { return states.shiftUp; }
            set { states.shiftUp = value; }
        }

        /// <summary>
        /// Trailer attach/detach toggle state. True when the button was pressed this frame.
        /// </summary>
        public bool TrailerAttachDetach
        {
            get { return states.trailerAttachDetach; }
            set { states.trailerAttachDetach = value; }
        }

        /// <summary>
        /// Cruise control toggle state. True when the button was pressed this frame.
        /// </summary>
        public bool CruiseControl
        {
            get { return states.cruiseControl; }
            set { states.cruiseControl = value; }
        }

        /// <summary>
        /// Boost button state. True while the boost button is held down.
        /// </summary>
        public bool Boost
        {
            get { return states.boost; }
            set { states.boost = value; }
        }

        /// <summary>
        /// Flip-over request flag. True when the button was pressed this frame.
        /// </summary>
        public bool FlipOver
        {
            get { return states.flipOver; }
            set { states.flipOver = value; }
        }

        /// <summary>
        /// True when throttle and brake axis are swapped.
        /// </summary>
        public bool IsInputSwapped
        {
            get { return swapInputInReverse && vehicleController.powertrain.transmission.Gear < 0; }
        }


        protected override void VC_Initialize()
        {
            _inputProviders = InputProvider.Instances;

            if (autoSetInput && (_inputProviders == null || _inputProviders.Count == 0))
            {
                Debug.LogWarning(
                    "No InputProviders are present in the scene. " +
                    "Make sure that one or more InputProviders are present (DesktopInputProvider, MobileInputProvider, etc.).");
            }

            // Update the input swapped throttle and brake immediately after gear shift happens.
            vehicleController.powertrain.transmission.onShift.AddListener(CalculateInputSwappedValues);

            states.Reset(); // a copied behaviour would otherwise start with the source's input values

            base.VC_Initialize();
        }


        public override void VC_Update(float DeltaTime)
        {
            base.VC_Update(DeltaTime);

            if (!autoSetInput)
            {
                // states set externally (AI/network/trailer); the callback is cruise control's only write
                // path, so it has to run here too, and the swap has to follow it in both branches.
                inputModifyCallback.Invoke();

                // Towed side mirrors the tractor's resolved swap (TrailerModule.OnAttach seeds it,
                // TrailerHitchModule.PropagateInputStates re-mirrors it), so both agree which pedal brakes.
                CalculateInputSwappedValues();
                return;
            }

            if (!vehicleController.CanUseAutomaticInput)
            {
                // Keep simulation and autonomous input modifiers alive, but do not let an unselected vehicle poll
                // the scene-wide player providers. Reset first so no cached driver command reaches physics.
                ResetAutomaticInput();
                inputModifyCallback.Invoke();
                CalculateInputSwappedValues();
                return;
            }

            float rawThrottle  = InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.Throttle());
            states.throttleRaw = rawThrottle;
            Throttle           = InputUtils.ApplyDeadzone(rawThrottle, throttleDeadzone);

            float rawBrakes  = InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.Brakes());
            states.brakesRaw = rawBrakes;
            Brakes           = InputUtils.ApplyDeadzone(rawBrakes, brakeDeadzone);

            float rawSteering = InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.Steering());
            states.steeringRaw = rawSteering;
            Steering = ApplySteeringSmoothing(rawSteering, DeltaTime);

            Clutch              = InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.Clutch());
            states.clutchRaw    = Clutch;
            Handbrake           = InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.Handbrake());
            states.handbrakeRaw = Handbrake;

            ShiftInto =  CombinedInputGear<VehicleInputProviderBase>(i => i.ShiftInto());
            ShiftUp   |= InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.ShiftUp());
            ShiftDown |= InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.ShiftDown());

            LeftBlinker     |= InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.LeftBlinker());
            RightBlinker    |= InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.RightBlinker());
            LowBeamLights   |= InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.LowBeamLights());
            HighBeamLights  |= InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.HighBeamLights());
            HazardLights    |= InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.HazardLights());
            ExtraLights     |= InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.ExtraLights());
            Horn            =  InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.Horn());
            EngineStartStop |= InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.EngineStartStop());

            Boost = InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.Boost());
            TrailerAttachDetach = TrailerAttachDetach ||
                                  InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.TrailerAttachDetach());
            CruiseControl |= InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.CruiseControl());
            FlipOver      =  FlipOver || InputProvider.CombinedInput<VehicleInputProviderBase>(i => i.FlipOver());

            inputModifyCallback.Invoke();

            CalculateInputSwappedValues();
        }


        private void CalculateInputSwappedValues()
        {
            bool isInputSwapped = IsInputSwapped;

            states.inputSwappedThrottle    = isInputSwapped ? states.brakes : states.throttle;
            states.inputSwappedThrottleRaw = isInputSwapped ? states.brakesRaw : states.throttleRaw;

            states.inputSwappedBrakes    = isInputSwapped ? states.throttle : states.brakes;
            states.inputSwappedBrakesRaw = isInputSwapped ? states.throttleRaw : states.brakesRaw;
        }


        /// <summary>
        /// Resets only states retrieved from scene-wide automatic input. Manual input paths are unaffected because the
        /// caller gates this method on autoSetInput.
        /// </summary>
        public void HandleAutomaticInputAvailabilityChanged(bool isAvailable)
        {
            if (!isAvailable && autoSetInput)
            {
                ResetAutomaticInput();
            }
        }


        /// <summary>
        /// Clears controls sourced from shared automatic input, including the steering filter's retained state.
        /// Manual/network/trailer input paths are not expected to call this method.
        /// </summary>
        public void ResetAutomaticInput()
        {
            states.Reset();
            _smoothedSteering      = 0f;
            _lastSteeringInputSign = 0f;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                ResetAutomaticInput();
                return true;
            }

            return false;
        }


        /// <summary>
        /// Highest gear selected across all active providers of the given type.
        /// </summary>
        /// <typeparam name="T">Type of input provider to query.</typeparam>
        /// <param name="selector">Function to extract gear value from the input provider.</param>
        /// <returns>Highest gear index from all providers, or VehicleInputStates.NO_SHIFT if no gear is selected.</returns>
        public static int CombinedInputGear<T>(Func<T, int> selector) where T : InputProvider
        {
            int gear = VehicleInputStates.NO_SHIFT;
            for (int i = 0; i < InputProvider.Instances.Count; i++)
            {
                InputProvider ip = InputProvider.Instances[i];
                if (ip != null && ip.isActiveAndEnabled && ip is T provider)
                {
                    int tmp = selector(provider);
                    if (tmp > gear)
                    {
                        gear = tmp;
                    }
                }
            }

            return gear;
        }


        /// <summary>
        /// Clears the shift flags once a shift has been processed, so one press cannot shift twice.
        /// </summary>
        public void ResetShiftFlags()
        {
            states.shiftUp   = false;
            states.shiftDown = false;
            states.shiftInto = VehicleInputStates.NO_SHIFT;
        }


        /// <summary>
        /// Time-based steering smoothing, so a binary keyboard axis behaves like an analog one.
        /// </summary>
        private float ApplySteeringSmoothing(float rawInput, float deltaTime)
        {
            if (steeringSmoothingTime <= 0f && steeringReturnTime <= 0f)
            {
                _smoothedSteering = rawInput;
                return rawInput;
            }

            float inputSign = rawInput > 0.01f ? 1f : (rawInput < -0.01f ? -1f : 0f);
            float targetValue = rawInput;
            float smoothingTime;

            if (Mathf.Abs(rawInput) < 0.01f)
            {
                // returning to center
                smoothingTime = steeringReturnTime;
            }
            else if (_lastSteeringInputSign != 0f && inputSign != _lastSteeringInputSign)
            {
                // direction flip ramps faster
                smoothingTime = steeringReturnTime / steeringDirectionChangeMultiplier;
            }
            else
            {
                smoothingTime = steeringSmoothingTime;
            }

            if (smoothingTime > 0.001f)
            {
                float rate = 1f / smoothingTime;
                _smoothedSteering = Mathf.MoveTowards(_smoothedSteering, targetValue, rate * deltaTime);
            }
            else
            {
                _smoothedSteering = targetValue;
            }

            // Commit the sign once the smoothed value has crossed to the new side, so the flip branch
            // holds the boosted rate for the whole transit through centre
            if (inputSign != 0f && _smoothedSteering * inputSign > 0f)
            {
                _lastSteeringInputSign = inputSign;
            }

            return _smoothedSteering;
        }
    }
}

#if UNITY_EDITOR

namespace NWH.VehiclePhysics2.Input
{
    /// <summary>
    /// Property drawer for Input.
    /// </summary>
    [CustomPropertyDrawer(typeof(VehicleInputHandler))]
    public partial class VehicleInputHandlerDrawer : ComponentNUIPropertyDrawer
    {
        private float infoHeight;


        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Field("autoSetInput");
            drawer.Info(
                "While autoSetInput is set to 'true' vehicle will automatically get input from all available InputProviders in this " +
                "scene. To disable this behaviour untick the option. While this option is active any input set from external scripts will get" +
                " overridden.");
            drawer.Field("swapInputInReverse");

            drawer.BeginSubsection("Steering Smoothing");
            drawer.Field("steeringSmoothingTime", true, "s", "Smoothing Time");
            drawer.Field("steeringReturnTime", true, "s", "Return Time");
            drawer.Field("steeringDirectionChangeMultiplier", true, "x", "Direction Change Speed");
            drawer.Info("Smooths keyboard input. Set times to 0 to disable.");
            drawer.EndSubsection();

            drawer.BeginSubsection("Pedal Deadzone");
            drawer.Field("throttleDeadzone", true, null, "Throttle Deadzone");
            drawer.Field("brakeDeadzone", true, null, "Brake Deadzone");
            drawer.Info("Fraction of pedal/trigger travel ignored. Remaining range is rescaled. Set to 0 to disable.");
            drawer.EndSubsection();

            drawer.BeginSubsection("Events");
            drawer.Field("inputModifyCallback");
            drawer.EndSubsection();

            drawer.BeginSubsection("Input States");
            VehicleController vc = property.serializedObject.targetObject as VehicleController;
            if (Application.isPlaying && vc && vc.input != null)
            {
                VehicleInputStates vis = vc.input.states;

                drawer.Label($"Steering: {vis.steering}");
                drawer.Label($"Throttle: {vis.throttle}");
                drawer.Label($"Brakes: {vis.brakes}");

                drawer.Label($"Input Swapped Throttle: {vc.input.InputSwappedThrottle}");
                drawer.Label($"Input Swapped Brakes: {vc.input.InputSwappedBrakes}");

                drawer.Label($"Clutch: {vis.clutch}");
                drawer.Label($"Handbrake: {vis.handbrake}");
                drawer.Label($"ShiftUp: {vis.shiftUp}");
                drawer.Label($"ShiftDown: {vis.shiftDown}");
                drawer.Label($"ShiftInto: {vis.shiftInto}");
                drawer.Label($"LeftBlinker: {vis.leftBlinker}");
                drawer.Label($"RightBlinker: {vis.rightBlinker}");
                drawer.Label($"LowBeamLights: {vis.lowBeamLights}");
                drawer.Label($"HighBeamLights: {vis.highBeamLights}");
                drawer.Label($"HazardLights: {vis.hazardLights}");
                drawer.Label($"ExtraLights: {vis.extraLights}");
                drawer.Label($"TrailerAttachDetach: {vis.trailerAttachDetach}");
                drawer.Label($"Horn: {vis.horn}");
                drawer.Label($"EngineStartStop: {vis.engineStartStop}");
                drawer.Label($"CruiseControl: {vis.cruiseControl}");
                drawer.Label($"Boost: {vis.boost}");
                drawer.Label($"FlipOver: {vis.flipOver}");
            }
            else
            {
                drawer.Info("States are visible in play mode only.");
            }

            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
