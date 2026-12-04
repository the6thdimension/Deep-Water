// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using NWH.VehiclePhysics2.Input;
using UnityEngine;

#endregion

namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// Serializes and deserializes VehicleController state for multiplayer network transmission.
    /// </summary>
    /// <remarks>
    /// Transport-agnostic: MultiplayerState carries everything a peer needs, so Mirror, Photon PUN2
    /// or a custom transport all just move the struct.
    /// </remarks>
    public partial class VehicleController
    {
        /// <summary>
        /// Cached multiplayer state used for network synchronization.
        /// Updated by GetMultiplayerState() and applied by SetMultiplayerState().
        /// </summary>
        [NonSerialized]
        protected MultiplayerState _multiplayerState;

        /// <summary>
        /// Time constant of the replicated engine speed correction, in seconds.
        /// </summary>
        private const float ENGINE_SYNC_TIME_CONSTANT = 0.1f;

        // Momentary input flags are true for a single physics tick, so a periodic sampler at any rate
        // below the physics rate aliases them away. Latched per tick and drained by GetMultiplayerState.
        private bool  _latchedShiftUp;
        private bool  _latchedShiftDown;
        private int   _latchedShiftInto = VehicleInputStates.NO_SHIFT;
        private bool  _latchedTrailerAttachDetach;
        private bool  _latchedEngineStartStop;
        private bool  _latchedCruiseControl;
        private bool  _latchedFlipOver;

        private bool  _hasEngineAngularVelocityTarget;
        private float _engineAngularVelocityTarget;


        /// <summary>
        /// Switches the vehicle between locally driven and network-proxy input modes.
        /// Call this whenever transport ownership changes, before sending or applying state.
        /// </summary>
        /// <param name="isRemote">True when this instance is controlled by a remote peer.</param>
        public void SetMultiplayerMode(bool isRemote)
        {
            // Never carry a proxy's last engine target or one-shot commands across an ownership handover.
            _hasEngineAngularVelocityTarget = false;
            _engineAngularVelocityTarget    = 0f;
            ResetMultiplayerEdgeLatch();

            input.states.Reset();
            input.autoSetInput = !isRemote;
            MultiplayerIsRemote = isRemote;
        }


        /// <summary>
        /// Captures the current vehicle state for network transmission.
        /// Call this on the authoritative client/server before sending data.
        /// </summary>
        /// <returns>Struct containing all synchronized vehicle state data</returns>
        /// <remarks>
        /// Consuming read: the momentary flags (shift, engine start/stop, trailer, cruise, flip over)
        /// report every pulse seen since the previous call and are cleared by it. Call it only from the
        /// network sampler, not from telemetry, or pulses will be sent to neither.
        /// </remarks>
        public MultiplayerState GetMultiplayerState()
        {
            _multiplayerState.lightState            = effectsManager.lightsManager.GetIntState();
            _multiplayerState.engineAngularVelocity = powertrain.engine.outputAngularVelocity;
            _multiplayerState.steering              = input.states.steering;
            _multiplayerState.throttle              = input.states.throttle;
            _multiplayerState.brakes                = input.states.brakes;
            _multiplayerState.clutch                = input.states.clutch;
            _multiplayerState.handbrake             = input.states.handbrake;
            _multiplayerState.horn                  = input.states.horn;
            _multiplayerState.boost                 = input.states.boost;

            _multiplayerState.shiftInto           = _latchedShiftInto;
            _multiplayerState.shiftUp             = _latchedShiftUp;
            _multiplayerState.shiftDown           = _latchedShiftDown;
            _multiplayerState.trailerAttachDetach = _latchedTrailerAttachDetach;
            _multiplayerState.engineStartStop     = _latchedEngineStartStop;
            _multiplayerState.cruiseControl       = _latchedCruiseControl;
            _multiplayerState.flipOver            = _latchedFlipOver;

            ResetMultiplayerEdgeLatch();

            return _multiplayerState;
        }


        /// <summary>
        /// Accumulates this tick's momentary input flags into the network latch.
        /// </summary>
        private void LatchMultiplayerEdgeInput()
        {
            if (MultiplayerIsRemote)
            {
                return;
            }

            _latchedShiftUp             |= input.states.shiftUp;
            _latchedShiftDown           |= input.states.shiftDown;
            _latchedTrailerAttachDetach |= input.states.trailerAttachDetach;
            _latchedEngineStartStop     |= input.states.engineStartStop;
            _latchedCruiseControl       |= input.states.cruiseControl;
            _latchedFlipOver            |= input.states.flipOver;

            if (input.states.shiftInto > VehicleInputStates.NO_SHIFT_THRESHOLD)
            {
                _latchedShiftInto = input.states.shiftInto;
            }
        }


        private void ResetMultiplayerEdgeLatch()
        {
            _latchedShiftInto           = VehicleInputStates.NO_SHIFT;
            _latchedShiftUp             = false;
            _latchedShiftDown           = false;
            _latchedTrailerAttachDetach = false;
            _latchedEngineStartStop     = false;
            _latchedCruiseControl       = false;
            _latchedFlipOver            = false;
        }


        /// <summary>
        /// Moves the engine towards the last replicated speed over ENGINE_SYNC_TIME_CONSTANT.
        /// </summary>
        private void ApplyMultiplayerEngineSync(float substepDt)
        {
            if (!_hasEngineAngularVelocityTarget)
            {
                return;
            }

            float t = 1f - Mathf.Exp(-substepDt / ENGINE_SYNC_TIME_CONSTANT);
            powertrain.engine.outputAngularVelocity =
                Mathf.Lerp(powertrain.engine.outputAngularVelocity, _engineAngularVelocityTarget, t);
        }


        /// <summary>
        /// Applies received network state to the vehicle.
        /// Call this on non-authoritative clients after receiving data.
        /// </summary>
        /// <param name="inboundState">State data received from the network</param>
        /// <returns>True if state was successfully applied</returns>
        /// <remarks>
        /// Clears autoSetInput so local input cannot overwrite the received state.
        /// </remarks>
        public bool SetMultiplayerState(MultiplayerState inboundState)
        {
            // Preserve compatibility with custom transports that only call this method. Shipped transports
            // enter proxy mode earlier so local input is disconnected before their first packet arrives.
            if (!MultiplayerIsRemote || input.autoSetInput)
            {
                SetMultiplayerMode(true);
            }

            effectsManager.lightsManager.SetStateFromInt(inboundState.lightState);

            // Held as a target for the per-substep slew in OnBeforeSubstep. Writing it here would
            // land at an arbitrary point in the frame and be re-integrated ten times before the next packet.
            _engineAngularVelocityTarget    = inboundState.engineAngularVelocity;
            _hasEngineAngularVelocityTarget = true;

            _multiplayerState = inboundState;

            input.autoSetInput               = false;
            input.states.steering            = inboundState.steering;
            input.states.throttle            = inboundState.throttle;
            input.states.brakes              = inboundState.brakes;
            input.states.clutch              = inboundState.clutch;
            input.states.handbrake           = inboundState.handbrake;
            input.states.shiftInto           = inboundState.shiftInto;
            input.states.shiftUp             = inboundState.shiftUp;
            input.states.shiftDown           = inboundState.shiftDown;
            input.states.trailerAttachDetach = inboundState.trailerAttachDetach;
            input.states.horn                = inboundState.horn;
            input.states.engineStartStop     = inboundState.engineStartStop;
            input.states.cruiseControl       = inboundState.cruiseControl;
            input.states.boost               = inboundState.boost;
            input.states.flipOver            = inboundState.flipOver;

            return true;
        }


        /// <summary>
        /// Data structure containing all vehicle state information needed for network synchronization.
        /// Optimized for minimal network bandwidth usage.
        /// </summary>
        public struct MultiplayerState
        {
            /// <summary>
            /// Bit-packed state of all vehicle lights (headlights, indicators, etc.)
            /// </summary>
            public int   lightState;
            
            /// <summary>
            /// Current engine RPM expressed as angular velocity (rad/s)
            /// </summary>
            public float engineAngularVelocity;
            
            /// <summary>
            /// Steering input value (-1 to 1, negative = left)
            /// </summary>
            public float steering;
            
            /// <summary>
            /// Throttle input value (0 to 1)
            /// </summary>
            public float throttle;
            
            /// <summary>
            /// Clutch input value (0 to 1, 1 = fully pressed)
            /// </summary>
            public float clutch;
            
            /// <summary>
            /// Handbrake input value (0 to 1)
            /// </summary>
            public float handbrake;
            
            /// <summary>
            /// Target gear index for direct gear selection (-1 = reverse, 0 = neutral).
            /// <see cref="VehicleInputStates.NO_SHIFT"/> means that no direct gear change is requested.
            /// </summary>
            public int   shiftInto;
            
            /// <summary>
            /// Shift up request flag
            /// </summary>
            public bool  shiftUp;
            
            /// <summary>
            /// Shift down request flag
            /// </summary>
            public bool  shiftDown;
            
            /// <summary>
            /// Trailer attach/detach toggle request
            /// </summary>
            public bool  trailerAttachDetach;
            
            /// <summary>
            /// Horn activation state
            /// </summary>
            public bool  horn;
            
            /// <summary>
            /// Engine start/stop toggle request
            /// </summary>
            public bool  engineStartStop;
            
            /// <summary>
            /// Cruise control toggle request
            /// </summary>
            public bool  cruiseControl;
            
            /// <summary>
            /// Boost activation state
            /// </summary>
            public bool  boost;
            
            /// <summary>
            /// Vehicle flip-over recovery request
            /// </summary>
            public bool  flipOver;

            /// <summary>
            /// Service brake input value (0 to 1). Appended to preserve prior field ordering for transports.
            /// </summary>
            public float brakes;
        }
    }
}
