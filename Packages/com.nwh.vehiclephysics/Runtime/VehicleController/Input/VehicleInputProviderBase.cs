// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using NWH.Common.Input;

#endregion

namespace NWH.VehiclePhysics2.Input
{
    /// <summary>
    /// Base class defining vehicle input controls: throttle, steering, braking,
    /// and auxiliary functions.
    /// </summary>
    /// <remarks>
    /// Derive for keyboard, gamepad, touch or a custom input source. Analog bindings return
    /// normalized floats, digital ones bools; VehicleInputHandler does the smoothing and shaping
    /// before the values reach the vehicle.
    /// Camera and GUI input is not on this type. Derive from NWH.Common.Input.SceneInputProviderBase
    /// for that.
    /// </remarks>
    public partial class VehicleInputProviderBase : InputProvider
    {
        // Vehicle bindings
        /// <summary>
        /// Returns the current throttle input value normalized to [0, 1] range.
        /// 0 means no throttle, 1 means full throttle.
        /// </summary>
        /// <returns>Throttle input value between 0 and 1.</returns>
        public virtual float Throttle()
        {
            return 0;
        }


        /// <summary>
        /// Returns the current brake input value normalized to [0, 1] range.
        /// 0 means no braking, 1 means full braking force.
        /// </summary>
        /// <returns>Brake input value between 0 and 1.</returns>
        public virtual float Brakes()
        {
            return 0;
        }


        /// <summary>
        /// Returns the current steering input value normalized to [-1, 1] range.
        /// -1 means full left, 0 means centered, 1 means full right.
        /// </summary>
        /// <returns>Steering input value between -1 and 1.</returns>
        public virtual float Steering()
        {
            return 0;
        }


        /// <summary>
        /// Returns the current handbrake input value normalized to [0, 1] range.
        /// 0 means released, 1 means fully engaged. Typically used for drifting or parking.
        /// </summary>
        /// <returns>Handbrake input value between 0 and 1.</returns>
        public virtual float Handbrake()
        {
            return 0;
        }


        /// <summary>
        /// Returns the current clutch input value normalized to [0, 1] range.
        /// 0 means clutch fully engaged (pedal released), 1 means clutch fully disengaged (pedal pressed).
        /// Used with manual transmissions for gear changes and preventing engine stalls.
        /// </summary>
        /// <returns>Clutch input value between 0 and 1.</returns>
        public virtual float Clutch()
        {
            return 0;
        }


        /// <summary>
        /// Returns true when the engine start/stop button is pressed this frame.
        /// Toggles the engine on/off state.
        /// </summary>
        /// <returns>True if button was pressed this frame.</returns>
        public virtual bool EngineStartStop()
        {
            return false;
        }


        /// <summary>
        /// Returns true when the extra lights toggle button is pressed this frame.
        /// Controls auxiliary lights such as fog lights, work lights, or off-road lights.
        /// </summary>
        /// <returns>True if button was pressed this frame.</returns>
        public virtual bool ExtraLights()
        {
            return false;
        }


        /// <summary>
        /// Returns true when the high beam headlights toggle button is pressed this frame.
        /// Switches headlights between low beam and high beam mode.
        /// </summary>
        /// <returns>True if button was pressed this frame.</returns>
        public virtual bool HighBeamLights()
        {
            return false;
        }


        /// <summary>
        /// Returns true when the hazard lights toggle button is pressed this frame.
        /// Activates all turn signals simultaneously for emergency warning.
        /// </summary>
        /// <returns>True if button was pressed this frame.</returns>
        public virtual bool HazardLights()
        {
            return false;
        }


        /// <summary>
        /// Returns true while the horn button is held down.
        /// Unlike toggle buttons, this is typically held for continuous horn sound.
        /// </summary>
        /// <returns>True while button is pressed.</returns>
        public virtual bool Horn()
        {
            return false;
        }


        /// <summary>
        /// Returns true when the left turn signal button is pressed this frame.
        /// Toggles the left turn indicator on/off.
        /// </summary>
        /// <returns>True if button was pressed this frame.</returns>
        public virtual bool LeftBlinker()
        {
            return false;
        }


        /// <summary>
        /// Returns true when the low beam headlights toggle button is pressed this frame.
        /// Turns the main headlights on or off.
        /// </summary>
        /// <returns>True if button was pressed this frame.</returns>
        public virtual bool LowBeamLights()
        {
            return false;
        }


        /// <summary>
        /// Returns true when the right turn signal button is pressed this frame.
        /// Toggles the right turn indicator on/off.
        /// </summary>
        /// <returns>True if button was pressed this frame.</returns>
        public virtual bool RightBlinker()
        {
            return false;
        }


        /// <summary>
        /// Returns true when the sequential shift down button is pressed this frame.
        /// Shifts transmission to the next lower gear in sequential mode.
        /// </summary>
        /// <returns>True if button was pressed this frame.</returns>
        public virtual bool ShiftDown()
        {
            return false;
        }


        /// <summary>
        /// Returns the directly selected gear index for H-pattern shifters and non-sequential transmissions.
        /// Used for manual gear selection where each gear has a dedicated input binding.
        /// </summary>
        /// <returns>Gear index (-1 for reverse, 0 for neutral, positive integers for forward gears), or VehicleInputStates.NO_SHIFT if no gear is selected.</returns>
        public virtual int ShiftInto()
        {
            return VehicleInputStates.NO_SHIFT;
        }


        /// <summary>
        /// Returns true when the sequential shift up button is pressed this frame.
        /// Shifts transmission to the next higher gear in sequential mode.
        /// </summary>
        /// <returns>True if button was pressed this frame.</returns>
        public virtual bool ShiftUp()
        {
            return false;
        }


        // Optional module bindings
        /// <summary>
        /// Returns true when the trailer attach/detach button is pressed this frame.
        /// Only functional when TrailerHitchModule is present and enabled on the vehicle.
        /// </summary>
        /// <returns>True if button was pressed this frame.</returns>
        public virtual bool TrailerAttachDetach()
        {
            return false;
        }


        /// <summary>
        /// Returns true when the flip-over button is pressed this frame.
        /// Only functional when FlipOverModule is present and enabled, used to right overturned vehicles.
        /// </summary>
        /// <returns>True if button was pressed this frame.</returns>
        public virtual bool FlipOver()
        {
            return false;
        }


        /// <summary>
        /// Returns true while the boost button is held down.
        /// Only functional when NOSModule or similar boost module is present and enabled.
        /// Provides temporary power increase when active.
        /// </summary>
        /// <returns>True while button is pressed.</returns>
        public virtual bool Boost()
        {
            return false;
        }


        /// <summary>
        /// Returns true when the cruise control toggle button is pressed this frame.
        /// Only functional when CruiseControlModule is present and enabled.
        /// Maintains constant vehicle speed without throttle input.
        /// </summary>
        /// <returns>True if button was pressed this frame.</returns>
        public virtual bool CruiseControl()
        {
            return false;
        }
    }
}