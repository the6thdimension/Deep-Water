// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using NWH.Common.Input;
using NWH.VehiclePhysics2.VehicleGUI;
using UnityEngine;
using UnityEngine.Serialization;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.Input
{
    /// <summary>
    /// Mobile vehicle input provider for touch controls,
    /// on-screen buttons, steering wheels, and device accelerometer/gyroscope input.
    /// </summary>
    /// <remarks>
    /// Setup: MobileSceneInputProvider in the scene for camera and pause, this provider on the
    /// vehicle, then a UI canvas of MobileInputButton components assigned to the fields below.
    /// The steering and vertical axes pick their source independently, so accelerometer steering
    /// with button throttle is a valid combination. Every button field is optional.
    /// </remarks>
    [RequireComponent(typeof(MobileSceneInputProvider))]
    public partial class MobileVehicleInputProvider : VehicleInputProviderBase
    {
        /// <summary>
        /// Defines the input method used for horizontal steering control.
        /// </summary>
        public enum HorizontalAxisType
        {
            /// <summary>No steering input.</summary>
            None,
            /// <summary>Device tilt/rotation controls steering direction.</summary>
            Accelerometer,
            /// <summary>Draggable on-screen steering wheel graphic.</summary>
            SteeringWheel,
            /// <summary>On-screen left/right buttons.</summary>
            Button,
            /// <summary>Touch screen areas mapped to steering.</summary>
            Screen,
        }

        /// <summary>
        /// Defines the input method used for throttle and brake control.
        /// </summary>
        public enum VerticalAxisType
        {
            /// <summary>No throttle/brake input.</summary>
            None,
            /// <summary>Device tilt forward/backward controls throttle and brake.</summary>
            Accelerometer,
            /// <summary>Separate on-screen buttons for throttle and brake.</summary>
            Button,
            /// <summary>Touch screen areas mapped to throttle and brake.</summary>
            Screen,
        }

        /// <summary>
        /// Reference to the on-screen boost button. Optional, leave null if not needed.
        /// </summary>
        public MobileInputButton boostButton;

        /// <summary>
        /// Reference to the on-screen brake button. Required when verticalInputType is set to Button.
        /// </summary>
        public MobileInputButton brakeButton;

        /// <summary>
        /// Reference to the on-screen cruise control toggle button. Optional, leave null if not needed.
        /// </summary>
        public MobileInputButton cruiseControlButton;

        /// <summary>
        /// Reference to the on-screen engine start/stop toggle button. Optional, leave null if not needed.
        /// </summary>
        public MobileInputButton engineStartStopButton;

        /// <summary>
        /// Reference to the on-screen extra lights toggle button. Optional, leave null if not needed.
        /// </summary>
        public MobileInputButton extraLightsButton;

        /// <summary>
        /// Reference to the on-screen flip-over button. Optional, leave null if not needed.
        /// </summary>
        public MobileInputButton flipOverButton;

        /// <summary>
        /// Reference to the on-screen handbrake button. Optional, leave null if not needed.
        /// </summary>
        public MobileInputButton handbrakeButton;

        /// <summary>
        /// Reference to the on-screen hazard lights toggle button. Optional, leave null if not needed.
        /// </summary>
        public MobileInputButton hazardLightsButton;

        /// <summary>
        /// Reference to the on-screen high beam lights toggle button. Optional, leave null if not needed.
        /// </summary>
        public MobileInputButton highBeamLightsButton;

        /// <summary>
        /// Reference to the on-screen horn button. Optional, leave null if not needed.
        /// </summary>
        public MobileInputButton hornButton;

        /// <summary>
        /// Reference to the on-screen left turn signal toggle button. Optional, leave null if not needed.
        /// </summary>
        public MobileInputButton leftBlinkerButton;

        /// <summary>
        /// Reference to the on-screen low beam lights toggle button. Optional, leave null if not needed.
        /// </summary>
        public MobileInputButton lowBeamLightsButton;

        /// <summary>
        /// Reference to the on-screen right turn signal toggle button. Optional, leave null if not needed.
        /// </summary>
        public MobileInputButton rightBlinkerButton;

        /// <summary>
        /// Reference to the on-screen shift down button for sequential shifting. Optional, leave null if not needed.
        /// </summary>
        public MobileInputButton shiftDownButton;

        /// <summary>
        /// Reference to the on-screen shift up button for sequential shifting. Optional, leave null if not needed.
        /// </summary>
        public MobileInputButton shiftUpButton;

        /// <summary>
        /// Source the steering axis reads from.
        /// </summary>
        [FormerlySerializedAs("horizontalInputType")]
        [Tooltip("Active steer devices.")]
        public HorizontalAxisType steeringInputType = HorizontalAxisType.SteeringWheel;

        /// <summary>
        /// Reference to the SteeringWheel component when using HorizontalAxisType.SteeringWheel.
        /// Required only if steeringInputType is set to SteeringWheel.
        /// </summary>
        [Tooltip("Steering wheel script. Optional and not needed if SteeringWheel option is not used.")]
        public SteeringWheel steeringWheel;

        /// <summary>
        /// On-screen button for steering left. Required only when steeringInputType is set to Button.
        /// </summary>
        public MobileInputButton steerLeftButton;

        /// <summary>
        /// On-screen button for steering right. Required only when steeringInputType is set to Button.
        /// </summary>
        public MobileInputButton steerRightButton;

        /// <summary>
        /// On-screen button for throttle input. Required only when verticalInputType is set to Button.
        /// </summary>
        public MobileInputButton throttleButton;

        /// <summary>
        /// Multiplier for accelerometer sensitivity. Higher values increase steering/throttle response to device tilt.
        /// Only applies when using Accelerometer input type. Typical range: 1.0 to 2.5.
        /// </summary>
        [Tooltip("Higher value will result in higher steer angle for same tilt.")]
        public float tiltSensitivity = 1.5f;

        /// <summary>
        /// On-screen button for attaching/detaching trailers. Optional.
        /// </summary>
        public MobileInputButton trailerAttachDetachButton;

        /// <summary>
        /// Currently active throttle/brake input method.
        /// Configure this to match your mobile UI setup (buttons, accelerometer, screen areas, etc.).
        /// </summary>
        [Tooltip("Active vertical input type.")]
        public VerticalAxisType verticalInputType = VerticalAxisType.Button;


        public override void Awake()
        {
            base.Awake();

            if (steeringInputType == HorizontalAxisType.SteeringWheel && steeringWheel == null)
            {
                Debug.LogWarning("HorizontalAxisType is set to SteeringWheel but no Steering Wheel has been assigned.");
            }

            if ((steeringInputType == HorizontalAxisType.Button || steeringInputType == HorizontalAxisType.Screen) &&
                (steerLeftButton == null || steerRightButton == null))
            {
                Debug.LogWarning($"HorizontalAxisType is set to {steeringInputType} but its left/right screen areas have not been assigned.");
            }

            if ((verticalInputType == VerticalAxisType.Button || verticalInputType == VerticalAxisType.Screen) &&
                (throttleButton == null || brakeButton == null))
            {
                Debug.LogWarning($"VerticalAxisType is set to {verticalInputType} but its throttle/brake screen areas have not been assigned.");
            }
        }


        public override bool EngineStartStop()
        {
            return engineStartStopButton != null && engineStartStopButton.hasBeenClicked;
        }


        public override float Clutch()
        {
            // Not implemented
            return 0f;
        }


        public override bool ExtraLights()
        {
            return extraLightsButton != null && extraLightsButton.hasBeenClicked;
        }


        public override bool HighBeamLights()
        {
            return highBeamLightsButton != null && highBeamLightsButton.hasBeenClicked;
        }


        public override float Handbrake()
        {
            return handbrakeButton == null ? 0 : handbrakeButton.isPressed ? 1 : 0;
        }


        public override bool HazardLights()
        {
            return hazardLightsButton != null && hazardLightsButton.hasBeenClicked;
        }


        public override float Steering()
        {
            switch (steeringInputType)
            {
                case HorizontalAxisType.SteeringWheel:
                    return steeringWheel != null ? steeringWheel.GetClampedValue() : 0f;
                case HorizontalAxisType.Accelerometer:
                    return Mathf.Clamp(ReadAcceleration().x * tiltSensitivity, -1f, 1f);
                case HorizontalAxisType.Button:
                case HorizontalAxisType.Screen:
                    if (steerLeftButton != null && steerRightButton != null)
                    {
                        return steerLeftButton.isPressed ? -1f : steerRightButton.isPressed ? 1f : 0f;
                    }

                    return 0f;
                default:
                    return 0f;
            }
        }


        public override bool Horn()
        {
            return hornButton != null && hornButton.isPressed;
        }


        public override bool LeftBlinker()
        {
            return leftBlinkerButton != null && leftBlinkerButton.hasBeenClicked;
        }


        public override bool LowBeamLights()
        {
            return lowBeamLightsButton != null && lowBeamLightsButton.hasBeenClicked;
        }


        public override bool RightBlinker()
        {
            return rightBlinkerButton != null && rightBlinkerButton.hasBeenClicked;
        }


        public override bool ShiftDown()
        {
            return shiftDownButton != null && shiftDownButton.hasBeenClicked;
        }


        /// <summary>
        /// H-pattern shifter support is not implemented for mobile input.
        /// Mobile devices typically use sequential shifting (shift up/down buttons).
        /// </summary>
        /// <returns>Always returns -999 (no gear selected).</returns>
        public override int ShiftInto()
        {
            // Not implemented
            return VehicleInputStates.NO_SHIFT;
        }


        public override bool ShiftUp()
        {
            return shiftUpButton != null && shiftUpButton.hasBeenClicked;
        }


        public override bool TrailerAttachDetach()
        {
            return trailerAttachDetachButton != null && trailerAttachDetachButton.hasBeenClicked;
        }


        public override float Throttle()
        {
            // Accelerometer input
            if (verticalInputType == VerticalAxisType.Accelerometer)
            {
                return Mathf.Clamp01(ReadAcceleration().y * tiltSensitivity);
            }

            // Button input
            if (verticalInputType == VerticalAxisType.Button || verticalInputType == VerticalAxisType.Screen)
            {
                return throttleButton != null && throttleButton.isPressed ? 1f : 0f;
            }

            return 0;
        }


        public override float Brakes()
        {
            // Accelerometer input
            if (verticalInputType == VerticalAxisType.Accelerometer)
            {
                return Mathf.Clamp01(-ReadAcceleration().y * tiltSensitivity);
            }

            // Button input
            if (verticalInputType == VerticalAxisType.Button || verticalInputType == VerticalAxisType.Screen)
            {
                return brakeButton != null && brakeButton.isPressed ? 1f : 0f;
            }

            return 0;
        }


        public override bool FlipOver()
        {
            return flipOverButton != null && flipOverButton.hasBeenClicked;
        }


        public override bool Boost()
        {
            return boostButton != null && boostButton.isPressed;
        }


        public override bool CruiseControl()
        {
            return cruiseControlButton != null && cruiseControlButton.hasBeenClicked;
        }


        private static Vector3 ReadAcceleration()
        {
            #if ENABLE_INPUT_SYSTEM
            Accelerometer accelerometer = Accelerometer.current;
            if (accelerometer == null)
            {
                return Vector3.zero;
            }

            if (!accelerometer.enabled)
            {
                InputSystem.EnableDevice(accelerometer);
            }

            return accelerometer.acceleration.ReadValue();
            #elif ENABLE_LEGACY_INPUT_MANAGER
            return UnityEngine.Input.acceleration;
            #else
            return Vector3.zero;
            #endif
        }
    }
}

#if UNITY_EDITOR

namespace NWH.VehiclePhysics2.Input
{
    /// <summary>
    /// Editor for MobileInputProvider.
    /// </summary>
    [CustomEditor(typeof(MobileVehicleInputProvider))]
    public partial class MobileVehicleInputProviderEditor : VehiclePhysicsNUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            drawer.Info("None of the buttons are mandatory. If you do not wish to use an input leave the field empty.");

            MobileVehicleInputProvider mip = target as MobileVehicleInputProvider;
            if (mip == null)
            {
                drawer.EndEditor(this);
                return false;
            }

            drawer.BeginSubsection("Input Type");
            drawer.Field("steeringInputType");
            drawer.Field("verticalInputType");
            drawer.EndSubsection();

            drawer.BeginSubsection("Direction");
            if (mip.steeringInputType == MobileVehicleInputProvider.HorizontalAxisType.SteeringWheel)
            {
                drawer.Field("steeringWheel");
            }

            if (mip.steeringInputType == MobileVehicleInputProvider.HorizontalAxisType.Accelerometer ||
                mip.verticalInputType == MobileVehicleInputProvider.VerticalAxisType.Accelerometer)
            {
                drawer.Field("tiltSensitivity");
            }

            if (mip.steeringInputType == MobileVehicleInputProvider.HorizontalAxisType.Button ||
                mip.steeringInputType == MobileVehicleInputProvider.HorizontalAxisType.Screen)
            {
                drawer.Field("steerLeftButton");
                drawer.Field("steerRightButton");
            }

            if (mip.verticalInputType == MobileVehicleInputProvider.VerticalAxisType.Button ||
                mip.verticalInputType == MobileVehicleInputProvider.VerticalAxisType.Screen)
            {
                drawer.Field("throttleButton");
                drawer.Field("brakeButton");
            }

            drawer.EndSubsection();

            drawer.BeginSubsection("Scene Buttons");
            drawer.Info("Since v1.2 scene buttons are assigned through MobileSceneInputProvider component");
            drawer.EndSubsection();

            drawer.BeginSubsection("Vehicle Buttons");
            drawer.Field("engineStartStopButton");
            drawer.Field("handbrakeButton");
            drawer.Field("shiftUpButton");
            drawer.Field("shiftDownButton");
            drawer.Field("extraLightsButton");
            drawer.Field("highBeamLightsButton");
            drawer.Field("lowBeamLightsButton");
            drawer.Field("hazardLightsButton");
            drawer.Field("leftBlinkerButton");
            drawer.Field("rightBlinkerButton");
            drawer.Field("hornButton");
            drawer.Field("trailerAttachDetachButton");
            drawer.Field("boostButton");
            drawer.Field("cruiseControlButton");
            drawer.Field("flipOverButton");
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
