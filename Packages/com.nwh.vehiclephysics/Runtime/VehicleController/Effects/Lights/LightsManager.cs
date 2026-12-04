// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using UnityEngine;
using UnityEngine.Serialization;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Effects
{
    /// <summary>
    /// Manages all vehicle lights including headlights, brake lights, turn signals, and auxiliary lighting.
    /// </summary>
    /// <remarks>
    /// Tail lights follow the low beams, and high beam turns the low beams on with it. Brake lights
    /// take priority over tail lights, which usually share the housing. Left and right blinkers are
    /// mutually exclusive; hazards override both and flash them together.
    /// GetIntState and SetStateFromInt pack the 8 light types one per bit for network sync.
    /// </remarks>
    [Serializable]
    public partial class LightsManager : Effect
    {
        /// <summary>
        /// Rear brake lights, on while braking. Red, and brighter than the tail lights they usually
        /// share a housing with.
        /// </summary>
        [FormerlySerializedAs("stopLights")]
        [Tooltip("Rear lights that will light up when the brake is pressed. Always red.")]
        public VehicleLight brakeLights = new();

        /// <summary>
        /// Extra lights for special purposes such as fog lights, beacons, light bars, or decorative lighting.
        /// Toggled via input and does not interact with other light systems.
        /// </summary>
        [Tooltip("Can be used for any type of special lights, e.g., beacons.")]
        public VehicleLight extraLights = new();

        /// <summary>
        /// High beam headlights. Turning them on also turns on the low beams and the tail lights.
        /// </summary>
        [FormerlySerializedAs("fullBeams")]
        [Tooltip("High (full) beam lights.")]
        public VehicleLight highBeamLights = new();

        /// <summary>
        /// Left turn signals. Flash once per second (0.5 s on, 0.5 s off). Turning them on turns the
        /// right blinkers off; hazards override both.
        /// </summary>
        [Tooltip("Blinkers on the left side of the vehicle.")]
        public VehicleLight leftBlinkers = new();

        /// <summary>
        /// Low beam headlights. Turning them on also turns on the tail lights.
        /// </summary>
        [FormerlySerializedAs("headLights")]
        [Tooltip("Low-beam lights.")]
        public VehicleLight lowBeamLights = new();

        /// <summary>
        /// Rear reverse lights, driven straight off a negative transmission gear. Usually white.
        /// </summary>
        [Tooltip("Rear Lights that will light up when the vehicle is in reverse gear(s). Usually white.")]
        public VehicleLight reverseLights = new();

        /// <summary>
        /// Right turn signals. Flash once per second (0.5 s on, 0.5 s off). Turning them on turns the
        /// left blinkers off; hazards override both.
        /// </summary>
        [Tooltip("Blinkers on the right side of the vehicle.")]
        public VehicleLight rightBlinkers = new();

        /// <summary>
        /// Rear tail lights, on whenever a beam light is. Red, dimmer than the brake lights.
        /// </summary>
        [FormerlySerializedAs("rearLights")]
        [Tooltip("Rear Lights that will light up when headlights are on. Always red.")]
        public VehicleLight tailLights = new();

        private bool  _hazardLightsOn;
        private bool  _externalStatePending;
        private bool  _hasSavedState;
        private bool  _leftBlinkersOn;
        private float _leftBlinkerTurnOnTime;
        private bool  _rightBlinkersOn;
        private float _rightBlinkerTurnOnTime;
        private int   _savedState;

        /// <summary>
        /// Free-running blink phase: true for 0.5 s, then false for 0.5 s (one blink per second).
        /// Does not include whether the left indicator is enabled - AND it with the blinker input, as VC_Update does.
        /// </summary>
        public bool LeftBlinkerState
        {
            get { return (int)((vehicleController.realtimeSinceStartup - _leftBlinkerTurnOnTime) * 2) % 2 == 0; }
        }

        /// <summary>
        /// Free-running blink phase: true for 0.5 s, then false for 0.5 s (one blink per second).
        /// Does not include whether the right indicator is enabled - AND it with the blinker input, as VC_Update does.
        /// </summary>
        public bool RightBlinkerState
        {
            get { return (int)((vehicleController.realtimeSinceStartup - _rightBlinkerTurnOnTime) * 2) % 2 == 0; }
        }


        public override void VC_Update(float DeltaTime)
        {
            base.VC_Update(DeltaTime);
            bool externalStatePending = _externalStatePending;
            _externalStatePending = false;
            if (!vehicleController.MultiplayerIsRemote && !externalStatePending)
            {
                // Brake lights
                if (brakeLights != null)
                {
                    if (vehicleController.brakes.IsBraking)
                    {
                        brakeLights.TurnOn();
                    }
                    else
                    {
                        // Brake and tail often share emissive lens materials. Dropping the brake
                        // request hands the shared slot back to the still-requesting tail lights by
                        // itself, so no forced reapply is needed here.
                        brakeLights.TurnOff();
                    }
                }

                // Reversing lights
                if (reverseLights != null)
                {
                    if (vehicleController.powertrain.transmission.Gear < 0)
                    {
                        reverseLights.TurnOn();
                    }
                    else
                    {
                        reverseLights.TurnOff();
                    }
                }

                // Low-beam lights
                if (lowBeamLights != null)
                {
                    if (vehicleController.input.states.lowBeamLights)
                    {
                        lowBeamLights.Toggle();
                        if (lowBeamLights.On)
                        {
                            TurnOnTailLightsPreservingBrakePriority();
                        }
                        else
                        {
                            // Dropping the tail request leaves the brake emission intact on any lens
                            // the two groups share, so the brake lights no longer need a reapply here.
                            if (tailLights != null)
                            {
                                tailLights.TurnOff();
                            }

                            if (highBeamLights != null)
                            {
                                highBeamLights.TurnOff();
                            }
                        }

                        vehicleController.input.states.lowBeamLights = false;
                    }
                }

                // High-beam lights
                if (highBeamLights != null && lowBeamLights != null)
                {
                    if (vehicleController.input.states.highBeamLights)
                    {
                        bool prevState = highBeamLights.On;
                        highBeamLights.Toggle();
                        if (highBeamLights.On && !prevState)
                        {
                            lowBeamLights.TurnOn();
                            TurnOnTailLightsPreservingBrakePriority();
                        }
                        else if (!highBeamLights.On && !lowBeamLights.On)
                        {
                            if (tailLights != null)
                            {
                                tailLights.TurnOff();
                            }
                        }

                        vehicleController.input.states.highBeamLights = false;
                    }
                }

                // Blinkers and hazards
                if (leftBlinkers != null && rightBlinkers != null)
                {
                    if (vehicleController.input.states.hazardLights)
                    {
                        _hazardLightsOn = !_hazardLightsOn;
                        _leftBlinkersOn = _rightBlinkersOn = _hazardLightsOn;
                        if (_hazardLightsOn)
                        {
                            _leftBlinkerTurnOnTime = _rightBlinkerTurnOnTime = vehicleController.realtimeSinceStartup;
                        }
                        else
                        {
                            _leftBlinkersOn  = false;
                            _rightBlinkersOn = false;
                        }

                        vehicleController.input.states.hazardLights = false;
                    }

                    if (!_hazardLightsOn)
                    {
                        if (vehicleController.input.states.leftBlinker)
                        {
                            _leftBlinkersOn = !_leftBlinkersOn;
                            if (_leftBlinkersOn)
                            {
                                _leftBlinkerTurnOnTime = vehicleController.realtimeSinceStartup;
                                _rightBlinkersOn       = false;
                            }

                            vehicleController.input.states.leftBlinker = false;
                        }

                        if (vehicleController.input.states.rightBlinker)
                        {
                            _rightBlinkersOn = !_rightBlinkersOn;
                            if (_rightBlinkersOn)
                            {
                                _rightBlinkerTurnOnTime = vehicleController.realtimeSinceStartup;
                                _leftBlinkersOn         = false;
                            }

                            vehicleController.input.states.rightBlinker = false;
                        }
                    }
                    else
                    {
                        vehicleController.input.states.leftBlinker  = false;
                        vehicleController.input.states.rightBlinker = false;
                    }

                    leftBlinkers.SetState(_leftBlinkersOn && LeftBlinkerState);
                    rightBlinkers.SetState(_rightBlinkersOn && RightBlinkerState);
                }

                // Extra lights
                if (extraLights != null)
                {
                    if (vehicleController.input.states.extraLights)
                    {
                        extraLights.Toggle();
                        vehicleController.input.states.extraLights = false;
                    }
                }
            }
        }


        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                ReconcileStateFromInt(_hasSavedState ? _savedState : 0);
                return true;
            }

            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            int stateBeforeDisable = GetIntState();
            if (base.VC_Disable(calledByParent))
            {
                _savedState    = stateBeforeDisable;
                _hasSavedState = true;
                ReconcileStateFromInt(0);
                ReleaseMaterialInstances();
                return true;
            }

            return false;
        }


        /// <summary>
        /// Serializes all light states into a single integer with each bit representing one light type.
        /// The 8 light types are packed into bits 0-7 (brake, tail, reverse, low beam, high beam, left blinker, right blinker, extra).
        /// </summary>
        /// <returns>Integer with bit flags representing the on/off state of each light type.</returns>
        public int GetIntState()
        {
            int intState = 0;

            SetBit(ref intState, brakeLights.On,    0);
            SetBit(ref intState, tailLights.On,     1);
            SetBit(ref intState, reverseLights.On,  2);
            SetBit(ref intState, lowBeamLights.On,  3);
            SetBit(ref intState, highBeamLights.On, 4);
            SetBit(ref intState, leftBlinkers.On,   5);
            SetBit(ref intState, rightBlinkers.On,  6);
            SetBit(ref intState, extraLights.On,    7);

            return intState;
        }


        /// <summary>
        /// Deserializes light states from a single integer where each bit represents one light type.
        /// Should be called with values obtained from GetIntState() on another instance.
        /// </summary>
        /// <param name="intState">Integer with bit flags representing the desired on/off state of each light type.</param>
        public void SetStateFromInt(int intState)
        {
            ApplyStateFromInt(intState, false);
            // The trailer/network owner has already supplied a resolved visual state. Suppress this manager's next
            // local derivation regardless of script order, so the two writers cannot fight within a frame.
            _externalStatePending = true;
        }


        private void ReconcileStateFromInt(int intState)
        {
            ApplyStateFromInt(intState, true);
        }


        private void ApplyStateFromInt(int intState, bool reconcile)
        {
            ApplyVehicleLightState(brakeLights,    GetBit(intState, 0), reconcile);
            ApplyVehicleLightState(tailLights,     GetBit(intState, 1), reconcile);
            ApplyVehicleLightState(reverseLights,  GetBit(intState, 2), reconcile);
            ApplyVehicleLightState(lowBeamLights,  GetBit(intState, 3), reconcile);
            ApplyVehicleLightState(highBeamLights, GetBit(intState, 4), reconcile);
            ApplyVehicleLightState(leftBlinkers,   GetBit(intState, 5), reconcile);
            ApplyVehicleLightState(rightBlinkers,  GetBit(intState, 6), reconcile);
            ApplyVehicleLightState(extraLights,    GetBit(intState, 7), reconcile);
        }


        private static void ApplyVehicleLightState(VehicleLight vehicleLight, bool turnOn, bool reconcile)
        {
            if (vehicleLight == null)
            {
                return;
            }

            if (!reconcile)
            {
                vehicleLight.SetState(turnOn);
                return;
            }

            for (int i = 0; i < vehicleLight.lightSources.Count; i++)
            {
                vehicleLight.lightSources[i]?.Reconcile(turnOn);
            }
            vehicleLight.On = turnOn;
        }


        private void SetBit(ref int target, bool value, int position)
        {
            if (value)
            {
                target |= 1 << position;
            }
            else
            {
                target &= ~(1 << position);
            }
        }


        private bool GetBit(int source, int position)
        {
            return ((source >> position) & 1) == 1;
        }


        private void TurnOnTailLightsPreservingBrakePriority()
        {
            if (tailLights == null)
            {
                return;
            }

            // The tail request joins the request set of every lens its sources share. While the brake
            // lights also request a shared lens, that slot resolves to the brighter brake color, so
            // no choreography between the two groups is required.
            tailLights.TurnOn();
        }


        private void ReleaseMaterialInstances()
        {
            ReleaseMaterialInstances(brakeLights);
            ReleaseMaterialInstances(tailLights);
            ReleaseMaterialInstances(reverseLights);
            ReleaseMaterialInstances(lowBeamLights);
            ReleaseMaterialInstances(highBeamLights);
            ReleaseMaterialInstances(leftBlinkers);
            ReleaseMaterialInstances(rightBlinkers);
            ReleaseMaterialInstances(extraLights);
        }


        private static void ReleaseMaterialInstances(VehicleLight vehicleLight)
        {
            if (vehicleLight == null)
            {
                return;
            }

            for (int i = 0; i < vehicleLight.lightSources.Count; i++)
            {
                vehicleLight.lightSources[i]?.ReleaseMaterialInstance();
            }
        }


        /// <summary>
        /// Turns off all lights and emission on all meshes.
        /// </summary>
        public void TurnOffAllLights()
        {
            brakeLights.TurnOff();
            lowBeamLights.TurnOff();
            tailLights.TurnOff();
            reverseLights.TurnOff();
            highBeamLights.TurnOff();
            leftBlinkers.TurnOff();
            rightBlinkers.TurnOff();
            extraLights.TurnOff();
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Effects
{
    [CustomPropertyDrawer(typeof(LightsManager))]
    public partial class LightsManagerDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            int menuIndex =
                drawer.HorizontalToolbar("LightsMenu", new[] { "Front", "Rear", "Blinkers", "Misc", }, true, true);

            if (menuIndex == 0)
            {
                drawer.Field("lowBeamLights");
                drawer.Field("highBeamLights");
            }
            else if (menuIndex == 1)
            {
                drawer.Field("tailLights");
                drawer.Field("brakeLights");
                drawer.Field("reverseLights");
            }
            else if (menuIndex == 2)
            {
                drawer.Field("leftBlinkers");
                drawer.Field("rightBlinkers");
            }
            else
            {
                drawer.Field("extraLights");
            }

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
