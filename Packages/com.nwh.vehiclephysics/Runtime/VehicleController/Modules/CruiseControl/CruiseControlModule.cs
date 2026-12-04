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
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules.CruiseControl
{
    /// <summary>
    /// Holds a target speed with a PID controller on throttle, and on the brakes when
    /// applyBrakesWhenSpeeding is set. Forward motion only: it disengages when the vehicle stops
    /// or reverses, when the brake is pressed with deactivateOnBrake set, or on the cruise input.
    /// </summary>
    /// <seealso cref="ModuleManager"/>
    /// <seealso cref="VehicleController"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.EngineComponent"/>
    /// <seealso cref="NWH.VehiclePhysics2.Brakes"/>
    [Serializable]
    public partial class CruiseControlModule : VehicleComponent
    {
        /// <summary>
        /// Lets cruise control brake when over the target speed. Off, it can only lift the
        /// throttle, so speed still builds on a descent.
        /// </summary>
        [Tooltip("If true brakes will be applied when speeding.")]
        public bool applyBrakesWhenSpeeding = true;

        /// <summary>
        /// True while cruise control is holding speed. Engagement normally runs off the cruise
        /// input; writing this field directly skips the target speed capture and the PID error
        /// seed, so set targetSpeed yourself on that path.
        /// </summary>
        [Tooltip("Is the cruise control currently active and trying to hold the vehicle speed?")]
        public bool cruiseControlActive;

        /// <summary>
        /// Disengages cruise control as soon as the brakes are applied.
        /// </summary>
        [Tooltip("If true cruise control will be disabled if brakes are activated.")]
        public bool deactivateOnBrake = true;

        /// <summary>
        /// Derivative gain. Damps rapid error changes and so limits overshoot. Usable range
        /// 0.05 to 0.3; higher is more stable but slower to respond.
        /// </summary>
        [Tooltip("Derivative gain of PID controller.")]
        public float Kd = 0.1f;

        /// <summary>
        /// Integral gain. Removes the steady-state offset, so raise it if speed settles off the
        /// target. Usable range 0.1 to 0.5; too high oscillates.
        /// </summary>
        [Tooltip("Integral gain of PID controller.")]
        public float Ki = 0.25f;

        /// <summary>
        /// Proportional gain, the main response to speed error. Usable range 0.3 to 1.0; higher
        /// matches the target faster but starts hunting.
        /// </summary>
        [Tooltip("Proportional gain of PID controller.")]
        public float Kp = 0.5f;

        /// <summary>
        /// Captures the current speed as the target when cruise control engages through the cruise input.
        /// Leave off to hold a previously set target speed; a non-positive target is captured either way.
        /// </summary>
        [Tooltip("Should the speed be captured automatically when cruise control is engaged?")]
        public bool setTargetSpeedOnEnable;

        /// <summary>
        /// Speed to hold, in m/s. Captured on engage or set manually. Roughly 10 to 20 m/s in
        /// town, 25 to 35 m/s on a highway.
        /// </summary>
        [Tooltip("The speed the vehicle will try to hold.")]
        public float targetSpeed;

        private float _e;
        private float _ed;
        private float _ei;
        private float _eprev;
        private float _output;
        private float _lastAppliedOutput;
        private bool  _hasAppliedOutput;


        /// <summary>
        /// Runs the PID step and handles engage and disengage.
        /// </summary>
        /// <param name="DeltaTime">Fixed time step in seconds.</param>
        public override void VC_FixedUpdate(float DeltaTime)
        {
            base.VC_FixedUpdate(DeltaTime);

            float speed = vehicleController.SpeedSigned;

            // Check if cruise control should be enabled / disabled based on input and speed
            if (vehicleController.input.states.cruiseControl)
            {
                vehicleController.input.states.cruiseControl = false;

                cruiseControlActive = !cruiseControlActive;
                if (cruiseControlActive && speed > 0f)
                {
                    // A non-positive target cannot be held by this controller (it disengages at zero speed),
                    // so treat the serialized default as an unset target and capture the current speed.
                    if (setTargetSpeedOnEnable || targetSpeed <= 0f)
                    {
                        if (Math.Abs(speed - targetSpeed) > 0.05f)
                        {
                            _ei = 0;
                        }

                        targetSpeed = speed;
                    }

                    // Seed the error so the first derivative step does not differentiate the activation step.
                    _e = targetSpeed - speed;
                }
                else
                {
                    ResetCruiseControl();
                }
            }

            // Cruise control not active, exit
            if (!cruiseControlActive)
            {
                _hasAppliedOutput = false;
                return;
            }

            var input = vehicleController.input;
            float brakeDemand = input.autoSetInput
                                    ? input.states.inputSwappedBrakesRaw
                                    : input.IsInputSwapped
                                        ? input.states.throttle
                                        : input.states.brakes;
            bool externalBrake = brakeDemand > Vehicle.INPUT_DEADZONE
                                 && (input.autoSetInput || !IsLastAppliedOutput());

            // Check if an actual brake command is pressed or speed is 0. On the external-input path,
            // do not mistake cruise's own negative Vertical output for the controller's brake command.
            if ((deactivateOnBrake && externalBrake) || speed <= 0f)
            {
                ResetCruiseControl();
                return;
            }

            // Update PID
            _eprev = _e;
            _e     = targetSpeed - speed;

            // Integrate with anti-windup clamp so Ki*_ei stays within [-1,1] (holds grade bias, no dead-zone reset).
            _ei += _e * DeltaTime;
            float eiLimit = Ki > 0.0001f ? 1f / Ki : 0f;
            _ei = _ei < -eiLimit ? -eiLimit : _ei > eiLimit ? eiLimit : _ei;

            _ed =  (_e - _eprev) / DeltaTime;
            float newOutput = _e * Kp + _ei * Ki + _ed * Kd;
            newOutput = newOutput < -1f ? -1f : newOutput > 1f ? 1f : newOutput;
            _output   = Mathf.Lerp(_output, newOutput, DeltaTime * 5f);

            if (!applyBrakesWhenSpeeding)
            {
                _output = _output < 0 ? 0 : _output;
            }
        }


        /// <summary>
        /// Enables the cruise control module and registers input callbacks.
        /// </summary>
        /// <param name="calledByParent">Whether this was called by the parent component.</param>
        /// <returns>True if successfully enabled.</returns>
        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                vehicleController.input.inputModifyCallback.AddListener(SetOutput);
                return true;
            }

            return false;
        }


        /// <summary>
        /// Disables the cruise control module and unregisters input callbacks.
        /// </summary>
        /// <param name="calledByParent">Whether this was called by the parent component.</param>
        /// <returns>True if successfully disabled.</returns>
        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                vehicleController.input.inputModifyCallback.RemoveListener(SetOutput);
                ResetCruiseControl();

                return true;
            }

            return false;
        }


        /// <summary>
        /// Applies the PID controller output to the vehicle's vertical input.
        /// Called via input callback system. Yields to the driver's pedals.
        /// </summary>
        private void SetOutput()
        {
            if (!cruiseControlActive)
            {
                return;
            }

            // The Vertical setter is exclusive - a positive value zeroes states.brakes - so writing it
            // while the driver is on a pedal would take their authority away. Automatic input has raw
            // provider axes that survive this callback. Externally controlled vehicles do not, so use
            // the processed values that their AI/network controller supplied before the callback.
            var input = vehicleController.input;
            bool pedalOverride;
            if (input.autoSetInput)
            {
                pedalOverride = input.states.brakesRaw > Vehicle.INPUT_DEADZONE
                                || input.states.throttleRaw > Vehicle.INPUT_DEADZONE;
            }
            else
            {
                // Processed external states can also contain the value this callback wrote last frame.
                // Remember that exact write so cruise can keep updating its output until the controller
                // supplies a genuinely different pedal command.
                pedalOverride = !IsLastAppliedOutput()
                                && (input.states.brakes > Vehicle.INPUT_DEADZONE
                                    || input.states.throttle > Vehicle.INPUT_DEADZONE);
            }

            if (pedalOverride)
            {
                _hasAppliedOutput = false;
                return;
            }

            input.Vertical = _output;
            _lastAppliedOutput = _output;
            _hasAppliedOutput  = true;
        }


        private bool IsLastAppliedOutput()
        {
            if (!_hasAppliedOutput)
            {
                return false;
            }

            float currentVertical = vehicleController.input.states.throttle
                                    - vehicleController.input.states.brakes;
            return Mathf.Abs(currentVertical - _lastAppliedOutput) <= Vehicle.SMALL_NUMBER;
        }


        /// <summary>
        /// Disengages cruise control and clears the PID state. The target speed is kept so that
        /// setTargetSpeedOnEnable = false can resume a previously set target.
        /// </summary>
        private void ResetCruiseControl()
        {
            cruiseControlActive = false;
            _e                  = 0;
            _ei                 = 0;
            _ed                 = 0;
            _eprev              = 0;
            _output             = 0;
            _lastAppliedOutput  = 0f;
            _hasAppliedOutput   = false;
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Modules.CruiseControl
{
    [CustomPropertyDrawer(typeof(CruiseControlModule))]
    public partial class CruiseControlModuleDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Field("cruiseControlActive", false);

            drawer.BeginSubsection("Speed");
            drawer.Field("targetSpeed");
            drawer.Field("setTargetSpeedOnEnable");
            drawer.Field("applyBrakesWhenSpeeding");
            drawer.Field("deactivateOnBrake");
            drawer.EndSubsection();

            drawer.BeginSubsection("PID Controller Settings");
            drawer.Field("Kp");
            drawer.Field("Ki");
            drawer.Field("Kd");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
