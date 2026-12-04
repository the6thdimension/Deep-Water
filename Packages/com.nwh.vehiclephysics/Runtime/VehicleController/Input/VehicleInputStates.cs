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

#endregion

namespace NWH.VehiclePhysics2.Input
{
    /// <summary>
    /// One frame of vehicle input as processed by VehicleInputHandler. Analog axes are normalized
    /// to [0, 1] or [-1, 1], digital inputs are bool flags, and each analog axis also keeps its
    /// pre-smoothing raw value. Copyable between vehicles, e.g. truck to trailer, and writable
    /// directly by AI and replay code.
    /// </summary>
    /// <remarks>
    /// With swapInputInReverse enabled on VehicleInputHandler, inputSwappedThrottle and
    /// inputSwappedBrakes carry the throttle and brake axes swapped while in reverse. In forward
    /// gears they match throttle and brakes.
    /// </remarks>
    [Serializable]
    public struct VehicleInputStates
    {
        /// <summary>
        /// Value of <see cref="shiftInto"/> meaning "no gear requested".
        /// Sits outside the valid gear range, so it must never be range-clamped.
        /// </summary>
        public const int NO_SHIFT = -999;

        /// <summary>
        /// Anything above this is a live gear request; anything at or below it is the no-shift sentinel.
        /// </summary>
        public const int NO_SHIFT_THRESHOLD = -100;

        /// <summary>
        /// Steering input normalized to [-1, 1] range, where -1 is full left and 1 is full right.
        /// This value may be modified by input smoothing or modification callbacks.
        /// </summary>
        [Range(-1f, 1f)]
        [NonSerialized]
        [ShowInTelemetry(min: -1f, max: 1f, format: "0.00")]
        [Tooltip("Steering input. Range is -1 to 1.")]
        public float steering;

        /// <summary>
        /// Raw steering input directly from the input provider without any modifications or smoothing.
        /// </summary>
        [HideInInspector]
        [Tooltip("Same as steering but without any modifications. Raw user input.")]
        public float steeringRaw;

        /// <summary>
        /// Throttle input normalized to [0, 1] range, where 0 is no throttle and 1 is full throttle.
        /// This value may be modified by input smoothing or modification callbacks.
        /// </summary>
        [Range(0, 1f)]
        [NonSerialized]
        [ShowInTelemetry(min: 0f, max: 1f, format: "0.00")]
        [Tooltip("Throttle input. The range is 0 to 1.")]
        public float throttle;

        /// <summary>
        /// Raw throttle input directly from the input provider without any modifications or smoothing.
        /// </summary>
        [HideInInspector]
        [Tooltip("Same as throttle but without any modifications. Raw user input.")]
        public float throttleRaw;

        /// <summary>
        /// Throttle value adjusted for reverse gear when swapInputInReverse is enabled.
        /// In reverse gear, this contains the brake input value to make reversing more intuitive.
        /// In forward gears, this equals the throttle input.
        /// </summary>
        [HideInInspector]
        [Tooltip("Can represent throttle or brake input, depending on the travel direction of the vehicle.")]
        public float inputSwappedThrottle;

        /// <summary>
        /// Raw version of inputSwappedThrottle without modifications or smoothing.
        /// </summary>
        [HideInInspector]
        [Tooltip("Same as inputSwappedThrottle but without any modifications. Raw user input.")]
        public float inputSwappedThrottleRaw;

        /// <summary>
        /// Brake input normalized to [0, 1] range, where 0 is no braking and 1 is full braking force.
        /// This value may be modified by input smoothing or modification callbacks.
        /// </summary>
        [Range(0, 1f)]
        [NonSerialized]
        [ShowInTelemetry(min: 0f, max: 1f, format: "0.00")]
        [Tooltip("Brake input. The range is 0 to 1.")]
        public float brakes;

        /// <summary>
        /// Raw brake input directly from the input provider without any modifications or smoothing.
        /// </summary>
        [HideInInspector]
        [Tooltip("Same as brakes but without any modifications. Raw user input.")]
        public float brakesRaw;

        /// <summary>
        /// Brake value adjusted for reverse gear when swapInputInReverse is enabled.
        /// In reverse gear, this contains the throttle input value to make reversing more intuitive.
        /// In forward gears, this equals the brake input.
        /// </summary>
        [HideInInspector]
        [Tooltip("Can represent throttle or brake input, depending on the travel direction of the vehicle.")]
        public float inputSwappedBrakes;

        /// <summary>
        /// Raw version of inputSwappedBrakes without modifications or smoothing.
        /// </summary>
        [HideInInspector]
        [Tooltip("Same as inputSwappedBrakes but without any modifications. Raw user input.")]
        public float inputSwappedBrakesRaw;

        /// <summary>
        /// Clutch input normalized to [0, 1] range, where 0 is clutch fully engaged and 1 is clutch fully disengaged.
        /// Used with manual transmission for gear changes and preventing engine stalls.
        /// </summary>
        [Range(0f, 1f)]
        [NonSerialized]
        [ShowInTelemetry(min: 0f, max: 1f, format: "0.00")]
        [Tooltip("Clutch input. The range is 0 to 1.")]
        public float clutch;

        /// <summary>
        /// Raw clutch input directly from the input provider without any modifications or smoothing.
        /// </summary>
        [HideInInspector]
        [Tooltip("Same as clutch but without any modifications. Raw user input.")]
        public float clutchRaw;

        /// <summary>
        /// Handbrake input normalized to [0, 1] range, where 0 is released and 1 is fully engaged.
        /// Typically locks rear wheels for drifting or parking on slopes.
        /// </summary>
        [Range(0f, 1f)]
        [NonSerialized]
        [ShowInTelemetry(min: 0f, max: 1f, format: "0.00")]
        [Tooltip("Handbrake input. Range is 0 to 1.")]
        public float handbrake;

        /// <summary>
        /// Raw handbrake input directly from the input provider without any modifications or smoothing.
        /// </summary>
        [HideInInspector]
        [Tooltip("Same as handbrake but without any modifications. Raw user input.")]
        public float handbrakeRaw;

        /// <summary>
        /// Toggle flag for starting or stopping the engine. True when the button is pressed this frame.
        /// </summary>
        [NonSerialized]
        [Tooltip("Engine start/stop flag.")]
        public bool engineStartStop;

        /// <summary>
        /// Toggle flag for extra lights (fog lights, work lights, etc.). True when the button is pressed this frame.
        /// </summary>
        [NonSerialized]
        [Tooltip("Extra lights flag.")]
        public bool extraLights;

        /// <summary>
        /// Toggle flag for high beam headlights. True when the button is pressed this frame.
        /// </summary>
        [NonSerialized]
        [Tooltip("High beams flag.")]
        public bool highBeamLights;

        /// <summary>
        /// Toggle flag for hazard lights (all turn signals flashing). True when the button is pressed this frame.
        /// </summary>
        [NonSerialized]
        [Tooltip("Hazards flag.")]
        public bool hazardLights;

        /// <summary>
        /// Horn button state. True while the horn button is held down, false when released.
        /// </summary>
        [NonSerialized]
        [Tooltip("Horn flag.")]
        public bool horn;

        /// <summary>
        /// Toggle flag for left turn signal. True when the button is pressed this frame.
        /// </summary>
        [NonSerialized]
        [Tooltip("Left blinker flag.")]
        public bool leftBlinker;

        /// <summary>
        /// Toggle flag for low beam headlights. True when the button is pressed this frame.
        /// </summary>
        [NonSerialized]
        [Tooltip("Low-beam light flag.")]
        public bool lowBeamLights;

        /// <summary>
        /// Toggle flag for right turn signal. True when the button is pressed this frame.
        /// </summary>
        [NonSerialized]
        [Tooltip("Right blinker flag.")]
        public bool rightBlinker;

        /// <summary>
        /// Sequential gear shift down flag. True when the shift down button is pressed this frame.
        /// Shifts to the next lower gear in sequential transmissions.
        /// </summary>
        [NonSerialized]
        [Tooltip("Shift-down flag.")]
        public bool shiftDown;

        /// <summary>
        /// Direct gear selection for H-pattern shifters. <see cref="NO_SHIFT"/> indicates no gear selected.
        /// Values range from -1 (reverse) through 0 (neutral) to positive integers for forward gears.
        /// </summary>
        [NonSerialized]
        [Tooltip("Shift into gear. -999 means no shift.")]
        public int shiftInto;

        /// <summary>
        /// Sequential gear shift up flag. True when the shift up button is pressed this frame.
        /// Shifts to the next higher gear in sequential transmissions.
        /// </summary>
        [NonSerialized]
        [Tooltip("Shift up flag.")]
        public bool shiftUp;

        /// <summary>
        /// Toggle flag for attaching or detaching trailers. True when the button is pressed this frame.
        /// Only functional when TrailerHitchModule is present and enabled.
        /// </summary>
        [NonSerialized]
        [Tooltip("Trailer attach/detach flag. Only active if there is a trailer module present.")]
        public bool trailerAttachDetach;

        /// <summary>
        /// Toggle flag for cruise control. True when the button is pressed this frame.
        /// Only functional when CruiseControlModule is present and enabled.
        /// </summary>
        [NonSerialized]
        [Tooltip("Cruise control flag. Only active if there is a cruise control module present.")]
        public bool cruiseControl;

        /// <summary>
        /// Boost activation state. True while the boost button is held down.
        /// Only functional when NOSModule or similar boost module is present and enabled.
        /// </summary>
        [NonSerialized]
        [Tooltip("Boost flag. Only active if there is a boost module present.")]
        public bool boost;

        /// <summary>
        /// Flip-over request flag. True when the button is pressed this frame.
        /// Only functional when FlipOverModule is present and enabled, used to right overturned vehicles.
        /// </summary>
        [NonSerialized]
        [Tooltip("Flip-over flag. Only active if there is a flip over module present.")]
        public bool flipOver;


        /// <summary>
        /// Returns every input to neutral. Run on initialization and on vehicle disable so a
        /// re-enabled vehicle does not inherit held inputs.
        /// </summary>
        public void Reset()
        {
            steering                = 0;
            steeringRaw             = 0;
            throttle                = 0;
            throttleRaw             = 0;
            inputSwappedThrottle    = 0;
            inputSwappedThrottleRaw = 0;
            clutch                  = 0;
            clutchRaw               = 0;
            brakes                  = 0;
            brakesRaw               = 0;
            inputSwappedBrakes      = 0;
            inputSwappedBrakesRaw   = 0;
            handbrake               = 0;
            handbrakeRaw            = 0;
            shiftInto               = NO_SHIFT;
            shiftUp                 = false;
            shiftDown               = false;
            leftBlinker             = false;
            rightBlinker            = false;
            lowBeamLights           = false;
            highBeamLights          = false;
            hazardLights            = false;
            extraLights             = false;
            trailerAttachDetach     = false;
            horn                    = false;
            engineStartStop         = false;
            cruiseControl           = false;
            boost                   = false;
            flipOver                = false;
        }
    }
}