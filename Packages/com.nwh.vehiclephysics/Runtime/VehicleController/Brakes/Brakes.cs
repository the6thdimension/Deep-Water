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
using NWH.Common.Vehicles;
using NWH.VehiclePhysics2.Powertrain;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Serialization;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// Distributes brake torque to the wheels and controls the handbrake and automatic
    /// braking, including off-throttle braking and idle braking.
    /// </summary>
    /// <remarks>
    /// This component only computes and distributes torque; the force itself is applied inside each
    /// WheelController. Distribution runs through the WheelGroups, so front/rear bias comes from
    /// their brake coefficients rather than from anything here.
    /// </remarks>
    /// <seealso cref="VehicleController"/>
    /// <seealso cref="VehicleComponent"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.WheelComponent"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.Wheel.WheelGroup"/>
    /// <seealso cref="NWH.VehiclePhysics2.Modules.ABS.ABSModule"/>
    /// <seealso cref="NWH.VehiclePhysics2.Modules.ESC.ESCModule"/>
    [Serializable]
    public partial class Brakes : VehicleComponent
    {
        /// <summary>
        /// Returns a multiplier applied to brake torque. 1 is neutral, 0 disables braking.
        /// </summary>
        public delegate float BrakeTorqueModifier();

        /// <summary>
        /// Defines how the handbrake responds to input and maintains its state.
        /// </summary>
        /// <remarks>
        /// Latching holds the maximum analog input value reached while engaged, so a partial pull
        /// latches at partial strength.
        /// </remarks>
        public enum HandbrakeType
        {
            /// <summary>Handbrake is active only while input is held</summary>
            Standard,
            /// <summary>Handbrake toggles on/off with each input press, latching in position</summary>
            Latching,
        }

        /// <summary>
        /// Time in seconds for brakes and handbrake to reach full actuation from zero input.
        /// Controls brake response smoothing to simulate hydraulic brake system lag.
        /// </summary>
        /// <remarks>
        /// Stands in for hydraulic lag and pad engagement. 0.05-0.1 s is arcade-quick, 0.1-0.2 s
        /// car-like, 0.3-0.5 s simulates a heavy vehicle or worn brakes.
        ///
        /// Floored at <see cref="MIN_ACTUATION_TIME"/> so the ramp always spans several FixedUpdates.
        /// The auto-clutch decision and the transmission run once per FixedUpdate, so brake torque
        /// arriving in a single frame locks the wheels and drags the engine below the clutch stall
        /// floor before either can open the clutch, and the engine dies on a hard stop.
        /// </remarks>
        [Range(MIN_ACTUATION_TIME, 1f)]
        [Tooltip("Higher smoothing will result in brakes being applied more gradually. Floored so the " +
                 "clutch and powertrain get several FixedUpdates to react instead of being locked in one frame.")]
        public float actuationTime = 0.1f;

        /// <summary>
        /// Braking force applied when throttle is released, as a percentage of maximum brake torque.
        /// Simulates engine compression braking or electric vehicle regenerative braking.
        /// </summary>
        /// <remarks>
        /// 0 coasts freely. 0.1-0.3 is petrol compression braking or mild regen, 0.4-0.7 diesel
        /// compression or strong regen, 0.8-1.0 a low gear or maximum regen setting.
        /// </remarks>
        [Range(0, 1)]
        [Tooltip(
            "    Strength of off-throttle braking in percentage [0 to 1] of max braking torque.\r\n    Set to 0 to disable braking off-throttle.")]
        public float brakeOffThrottleIntensity;

        /// <summary>
        /// Enables automatic braking when the vehicle is moving in the opposite direction to the throttle input.
        /// Prevents unintended acceleration when trying to stop or change direction.
        /// </summary>
        /// <remarks>
        /// Rolling backwards under forward throttle brakes the rollback out before drive is
        /// applied. Turn off for pure arcade handling or custom direction-change logic.
        /// </remarks>
        [Tooltip("Should the vehicle apply brakes when the movement direction is opposite of the input direction?")]
        public bool brakeOnReverseDirection;

        /// <summary>
        /// List of delegate functions that modify brake torque before application to wheels.
        /// Used by modules like ABS, stability control, and traction management systems.
        /// </summary>
        /// <remarks>
        /// Each modifier returns a multiplier: 1 neutral, 0 no braking at all, above 1 for brake
        /// assist. All of them are multiplied together into one coefficient.
        /// The list starts empty. The shipped ABS and ESC modules do not use it: ABS acts through
        /// WheelController stability control, ESC through <see cref="AddExternalBrakeTorque"/>.
        /// </remarks>
        [Tooltip(
            "Collection of functions that modify the braking performance of the vehicle. Used by custom modules, such as a user-written ABS, where brakes need to be overridden or their effect reduced/increased. Return 1 for neutral modifier while returning 0 will disable the brakes completely. All brake torque modifiers will be multiplied in order to get the final brake torque coefficient.")]
        public List<BrakeTorqueModifier> brakeTorqueModifiers = new();

        /// <summary>
        /// Should brakes be applied when the vehicle is disabled?
        /// </summary>
        [FormerlySerializedAs("brakeWhileAsleep")]
        [ShowInSettings("Brake While Disabled")]
        [Tooltip("Should brakes be applied when the vehicle is disabled?")]
        public bool brakeWhileDisabled = true;

        /// <summary>
        /// If true, the vehicle will brake when in neutral and no throttle is applied.
        /// </summary>
        [ShowInSettings("Brake While Idle")]
        [Tooltip("If true, the vehicle will brake when in neutral and no throttle is applied.")]
        public bool brakeWhileIdle = true;

        /// <summary>
        /// How the handbrake responds to input. Standard holds while pressed, Latching toggles on/off.
        /// </summary>
        [ShowInSettings("Handbrake Type")]
        [Tooltip("How the handbrake responds to input. Standard holds while pressed, Latching toggles on/off.")]
        public HandbrakeType handbrakeType = HandbrakeType.Standard;

        /// <summary>
        /// Current value of the handbrake. 0 = inactive, 1 = maximum strength.
        /// Handbrake strength will also be affected by per wheel group handbrake settings.
        /// </summary>
        [Tooltip(
            "    Current value of the handbrake. 0 = inactive, 1 = maximum strength.\r\n    Handbrake strength will also be affected by per wheel group handbrake settings.")]
        public float handbrakeValue;

        /// <summary>
        /// Max brake torque that can be applied to each wheel. To adjust braking on a per-axle basis, change brake
        /// coefficients under Wheel Group settings.
        /// </summary>
        [Tooltip("Max brake torque that can be applied to each wheel. " +
                 "To adjust braking on per-axle basis change brake coefficients under Wheel Group settings.")]
        [ShowInSettings("Max. Torque", 0f, 100000f, 500f)]
        public float maxTorque = 7000f;

        /// <summary>
        /// Current damage level of the braking system (0-1). At full damage, brakes lose effectiveness.
        /// </summary>
        [NonSerialized]
        [Tooltip("Current brake system damage (0-1).")]
        public float damage;

        /// <summary>
        /// Maximum brake torque reduction at full damage (0-1). 0.6 = 60% brake torque loss when damage=1.
        /// </summary>
        /// <remarks>
        /// Inert as shipped. Brakes.damage is only ever reset to 0 - DamageHandler raises damage on the
        /// engine, the transmission and the wheels only - so this multiplies a permanent zero.
        /// </remarks>
        [Range(0f, 0.8f)]
        [Tooltip("Inert as shipped - brake damage is never raised. Maximum brake torque reduction at full damage (0-1).")]
        public float damageBrakeTorqueReduction = 0.6f;

        /// <summary>
        /// Called each time brakes are activated.
        /// </summary>
        [Tooltip("Called each time brakes are activated.")]
        public UnityEvent onBrakesActivate = new();

        /// <summary>
        /// Called each time brakes are released.
        /// </summary>
        [Tooltip("Called each time brakes are released.")]
        public UnityEvent onBrakesDeactivate = new();

        // Release speeds (m/s) for the two latching auto-brakes. Both engage at Vehicle.SPEED_DEADZONE;
        // releasing at the same value lets a single crossing relay-cycle the brake to maxTorque and back.
        private const float REVERSE_BRAKE_RELEASE_SPEED = 0.05f;
        private const float IDLE_BRAKE_RELEASE_SPEED    = 0.5f;

        /// <summary>
        /// Lower bound on <see cref="actuationTime"/>. Three FixedUpdates at 60 Hz - enough for the
        /// once-per-FixedUpdate clutch and transmission logic to see the brake torque coming.
        /// </summary>
        private const float MIN_ACTUATION_TIME = 0.05f;

        private float _brakeInput;
        private bool  _handbrakeActive;
        private float _handbrakeInput;
        private float _handbrakeTarget;
        private bool  _handbrakeWasReset;

        /// <summary>
        /// Off-throttle, wrong-direction and idle demand, ramped on the same actuationTime as the pedal.
        /// </summary>
        private float _autoBrakeInput;

        private bool _reverseBrakeLatched;
        private bool _idleBrakeLatched;

        /// <summary>
        /// Is the vehicle currently braking?
        /// </summary>
        private bool _isBraking;

        private float _throttleInput;

        /// <summary>
        /// Was the vehicle braking the previous frame?
        /// </summary>
        private bool _wasBraking;

        /// <summary>
        /// Signed per-wheel brake torque (Nm) from external systems (e.g. ESC), indexed to
        /// powertrain.wheels. Applied after the service brake in VC_FixedUpdate, then cleared.
        /// </summary>
        private float[] _externalBrakeTorque;

        /// <summary>
        /// True while service brake torque is applied - pedal, auto-brake (off-throttle, wrong direction,
        /// idle), brake-while-disabled, or external module torque such as ESC. Handbrake alone does not set
        /// it, so this tracks a brake light switch rather than total wheel brake torque.
        /// </summary>
        public bool IsBraking
        {
            get { return _isBraking; }
            set { _isBraking = value; }
        }


        protected override void VC_Initialize()
        {
            base.VC_Initialize();
            _externalBrakeTorque = new float[vehicleController.powertrain.wheelCount];

            _brakeInput          = 0f;
            _autoBrakeInput      = 0f;
            _reverseBrakeLatched = false;
            _idleBrakeLatched    = false;
        }


        public override void VC_Validate(VehicleController vc)
        {
            base.VC_Validate(vc);

            if (maxTorque <= 0f)
            {
                Debug.LogWarning($"{vc.name}: Brakes maxTorque is {maxTorque}. Should be > 0.");
            }

            if (actuationTime < MIN_ACTUATION_TIME)
            {
                Debug.LogWarning($"{vc.name}: Brakes actuationTime is {actuationTime}. Should be >= " +
                                 $"{MIN_ACTUATION_TIME}, below that the brakes lock inside one FixedUpdate " +
                                 "and the clutch cannot open before the engine stalls.");
            }
        }


        public override void VC_FixedUpdate(float DeltaTime)
        {
            base.VC_FixedUpdate(DeltaTime);
            _isBraking = false;

            // Reset brakes for this frame
            for (int i = 0; i < vehicleController.powertrain.wheelCount; i++)
            {
                WheelComponent wc = vehicleController.powertrain.wheels[i];
                if (wc == null || !wc.wheelController) continue;
                wc.wheelController.brakeTorque = 0;
            }

            float brakeTorqueModifier = SumBrakeTorqueModifiers();
            // Also clamped here, not just by the Range attribute: scripts and pre-14.3 serialized
            // values can sit below the floor.
            if (actuationTime < MIN_ACTUATION_TIME)
            {
                actuationTime = MIN_ACTUATION_TIME;
            }

            float actuationRate = 1f / actuationTime * DeltaTime;

            _brakeInput    = Mathf.MoveTowards(_brakeInput, vehicleController.input.InputSwappedBrakes, actuationRate);
            _throttleInput = vehicleController.input.InputSwappedThrottle;

            // Handbrake, outside the pedal gate below so it works with zero brake pedal.
            _handbrakeInput = vehicleController.input.Handbrake;
            if (handbrakeType == HandbrakeType.Standard)
            {
                _handbrakeTarget = _handbrakeInput;
                _handbrakeActive = _handbrakeInput > Vehicle.INPUT_DEADZONE;
            }
            else
            {
                if (_handbrakeInput < Vehicle.INPUT_DEADZONE)
                {
                    _handbrakeWasReset = true;
                }

                if (_handbrakeInput > Vehicle.INPUT_DEADZONE && !_handbrakeActive && _handbrakeWasReset)
                {
                    _handbrakeActive   = true;
                    _handbrakeWasReset = false;
                }

                if (_handbrakeInput > Vehicle.INPUT_DEADZONE && _handbrakeActive && _handbrakeWasReset)
                {
                    _handbrakeActive   = false;
                    _handbrakeWasReset = false;
                }

                if (_handbrakeActive)
                {
                    _handbrakeTarget = _handbrakeInput > _handbrakeTarget ? _handbrakeInput : _handbrakeTarget;
                }
                else
                {
                    _handbrakeTarget = 0f;
                }
            }

            // Ramp the handbrake on over actuationTime like the pedal instead of stepping to full
            // torque in one FixedUpdate. A single-frame lock drags the engine past the clutch stall
            // floor before the once-per-FixedUpdate auto-clutch decision can open the clutch, so the
            // engine dies on a handbrake stop. Release stays instant; a rate limited drop would lag
            // the flick-and-catch the handbrake is used for.
            if (_handbrakeTarget > handbrakeValue)
            {
                handbrakeValue = Mathf.MoveTowards(handbrakeValue, _handbrakeTarget, actuationRate);
            }
            else
            {
                handbrakeValue = _handbrakeTarget;
            }

            if (handbrakeValue > Vehicle.INPUT_DEADZONE)
            {
                AddBrakeTorqueAllWheels(handbrakeValue * brakeTorqueModifier * maxTorque, true);
            }

            if (brakeTorqueModifier > Vehicle.INPUT_DEADZONE || _brakeInput > Vehicle.INPUT_DEADZONE)
            {
                int currentGear = vehicleController.powertrain.transmission.Gear;

                // While attached the tractor owns the auto-brake decisions; trailer's own
                // off-throttle/reverse/idle heuristics misfire (no compression, transient SpeedSigned,
                // clutch always open). Manual brake and handbrake still propagate.
                bool skipAutoBrakes = vehicleController.isAttachedAsTrailer;

                // Auto-brake demand, 0 to 1. Wrong-direction and idle each ask for full torque, so
                // taking the strongest source matches the previous summed-then-clamped result.
                float autoBrakeTarget = 0f;

                // Brake off throttle
                if (!skipAutoBrakes && brakeOffThrottleIntensity != 0 && _throttleInput < Vehicle.INPUT_DEADZONE)
                {
                    autoBrakeTarget = brakeOffThrottleIntensity;
                }

                // Brake when moving in the wrong direction. Neutral has no drive direction, so it is skipped.
                if (!skipAutoBrakes && brakeOnReverseDirection && currentGear != 0)
                {
                    float demand        = _throttleInput * (currentGear > 0 ? 1f : -1f);
                    float wrongWaySpeed = demand > 0.2f ? -vehicleController.SpeedSigned :
                                          demand < -0.2f ? vehicleController.SpeedSigned : 0f;

                    if (wrongWaySpeed > Vehicle.SPEED_DEADZONE)
                    {
                        _reverseBrakeLatched = true;
                    }
                    else if (wrongWaySpeed < REVERSE_BRAKE_RELEASE_SPEED)
                    {
                        _reverseBrakeLatched = false;
                    }
                }
                else
                {
                    _reverseBrakeLatched = false;
                }

                // No drive at wheels: Neutral or clutch open. Idle-brake also keys off this so wheels
                // stay held through the startup/engagement transient instead of free-rolling.
                bool noDriveToWheels = currentGear == 0
                                       || vehicleController.powertrain.clutch.Engagement < 0.05f;

                if (!skipAutoBrakes && brakeWhileIdle && _throttleInput < Vehicle.INPUT_DEADZONE && noDriveToWheels)
                {
                    if (vehicleController.VelocityMagnitude < Vehicle.SPEED_DEADZONE)
                    {
                        _idleBrakeLatched = true;
                    }
                    else if (vehicleController.VelocityMagnitude > IDLE_BRAKE_RELEASE_SPEED)
                    {
                        _idleBrakeLatched = false;
                    }
                }
                else
                {
                    _idleBrakeLatched = false;
                }

                if (_reverseBrakeLatched || _idleBrakeLatched)
                {
                    autoBrakeTarget = 1f;
                }

                // Auto-brakes share the pedal ramp, otherwise they step from 0 to maxTorque in one tick
                _autoBrakeInput = Mathf.MoveTowards(_autoBrakeInput, autoBrakeTarget, actuationRate);

                float brakeTorqueSum = 0;

                if (_autoBrakeInput > Vehicle.SMALL_NUMBER)
                {
                    brakeTorqueSum += _autoBrakeInput * brakeTorqueModifier * maxTorque;
                    _isBraking     =  true;
                }

                if (_brakeInput > Vehicle.SMALL_NUMBER)
                {
                    brakeTorqueSum += _brakeInput * brakeTorqueModifier * maxTorque;
                    _isBraking     =  true;
                }

                AddBrakeTorqueAllWheels(brakeTorqueSum);
            }
            else
            {
                _autoBrakeInput      = 0f;
                _reverseBrakeLatched = false;
                _idleBrakeLatched    = false;
            }

            // External per-wheel torque (e.g. ESC) last, so a negative command trims the service
            // brake instead of being swallowed by the per-wheel clamp when it is applied first.
            ApplyExternalBrakeTorque(brakeTorqueModifier);

            if (_isBraking && !_wasBraking)
            {
                onBrakesActivate.Invoke();
            }
            else if (!_isBraking && _wasBraking)
            {
                onBrakesDeactivate.Invoke();
            }

            _wasBraking = _isBraking;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                if (brakeWhileDisabled)
                {
                    float brakeTorqueModifier = SumBrakeTorqueModifiers();
                    _isBraking = true;
                    AddBrakeTorqueAllWheels(brakeTorqueModifier * maxTorque);
                }
                else
                {
                    // The per-frame reset lives in VC_FixedUpdate and nothing else clears brakeTorque,
                    // so without this the last serviced tick's torque stays on the wheels.
                    for (int i = 0; i < vehicleController.powertrain.wheelCount; i++)
                    {
                        WheelComponent wheel = vehicleController.powertrain.wheels[i];
                        if (wheel == null || !wheel.wheelController) continue;
                        wheel.wheelController.brakeTorque = 0f;
                    }

                    _brakeInput          = 0f;
                    _autoBrakeInput      = 0f;
                    _reverseBrakeLatched = false;
                    _idleBrakeLatched    = false;
                    _isBraking           = false;

                    if (_wasBraking)
                    {
                        _wasBraking = false;
                        onBrakesDeactivate.Invoke();
                    }
                }

                // Nothing drains the buffer while disabled, and modules keep their own LOD budget.
                if (_externalBrakeTorque != null)
                {
                    Array.Clear(_externalBrakeTorque, 0, _externalBrakeTorque.Length);
                }

                return true;
            }

            return false;
        }


        /// <summary>
        /// Applies brake torque to every wheel, clamped to maxTorque and scaled by current damage.
        /// </summary>
        /// <param name="brakeTorque">Brake torque in Nm. Clamped to [0, maxTorque].</param>
        /// <param name="isHandbrake">True if the torque comes from the handbrake.</param>
        public void AddBrakeTorqueAllWheels(float brakeTorque, bool isHandbrake = false)
        {
            brakeTorque = brakeTorque < 0f ? 0f : brakeTorque > maxTorque ? maxTorque : brakeTorque;

            float damageMultiplier = 1f - (damage * damageBrakeTorqueReduction);
            brakeTorque *= damageMultiplier;

            for (int i = 0; i < vehicleController.powertrain.wheelCount; i++)
            {
                WheelComponent wheelComponent = vehicleController.powertrain.wheels[i];
                if (wheelComponent == null || !wheelComponent.wheelController) continue;
                wheelComponent.AddBrakeTorque(brakeTorque, isHandbrake);
            }

            if (brakeTorque > 1f && !isHandbrake)
            {
                _isBraking = true;
            }
        }


        /// <summary>
        /// Accumulates signed per-wheel brake torque (Nm) from an external system such as ESC.
        /// Applied after the service brake in VC_FixedUpdate, so it survives regardless of caller
        /// order and a negative value can still trim a wheel that is already at maxTorque.
        /// </summary>
        /// <param name="wheelIndex">Index into powertrain.wheels.</param>
        /// <param name="brakeTorque">
        /// Brake torque in Nm. Positive adds, negative releases down to zero. The accumulated
        /// magnitude is capped at maxTorque.
        /// </param>
        public void AddExternalBrakeTorque(int wheelIndex, float brakeTorque)
        {
            if (_externalBrakeTorque == null || wheelIndex < 0 || wheelIndex >= _externalBrakeTorque.Length)
            {
                return;
            }

            // Only VC_FixedUpdate drains the buffer, so an inactive Brakes would accumulate forever
            if (!IsActive)
            {
                return;
            }

            _externalBrakeTorque[wheelIndex] =
                Mathf.Clamp(_externalBrakeTorque[wheelIndex] + brakeTorque, -maxTorque, maxTorque);
        }


        /// <summary>
        /// Applies the buffered external per-wheel torque on top of the service brake, then clears it.
        /// </summary>
        private void ApplyExternalBrakeTorque(float brakeTorqueModifier)
        {
            if (_externalBrakeTorque == null)
            {
                return;
            }

            float damageMultiplier = 1f - (damage * damageBrakeTorqueReduction);
            int   count            = Mathf.Min(vehicleController.powertrain.wheelCount, _externalBrakeTorque.Length);

            for (int i = 0; i < count; i++)
            {
                float torque = _externalBrakeTorque[i] * brakeTorqueModifier * damageMultiplier;
                _externalBrakeTorque[i] = 0f;

                if (torque > -1f && torque < 1f)
                {
                    continue;
                }

                WheelComponent wheel = vehicleController.powertrain.wheels[i];
                if (wheel == null || !wheel.wheelController) continue;

                if (torque > 0f)
                {
                    wheel.AddBrakeTorque(torque);
                    // ABS arms off IsBraking, so a pure module intervention has to set it too
                    _isBraking = true;
                }
                else if (wheel.wheelGroup != null)
                {
                    // WheelComponent.AddBrakeTorque discards negatives, so the release is applied here
                    float released = wheel.wheelController.brakeTorque + (torque * wheel.wheelGroup.brakeCoefficient);
                    wheel.wheelController.brakeTorque = released < 0f ? 0f : released;
                }
            }
        }


        private float SumBrakeTorqueModifiers()
        {
            if (brakeTorqueModifiers.Count == 0)
            {
                return 1f;
            }

            float coefficient = 1;
            int   n           = brakeTorqueModifiers.Count;
            for (int i = 0; i < n; i++)
            {
                coefficient *= brakeTorqueModifiers[i].Invoke();
            }

            return Mathf.Clamp(coefficient, 0f, Mathf.Infinity);
        }
    }
}

#if UNITY_EDITOR

namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// Property drawer for Brakes.
    /// </summary>
    [CustomPropertyDrawer(typeof(Brakes))]
    public partial class BrakesDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.BeginSubsection("Braking");
            drawer.Field("maxTorque", true, "Nm");
            drawer.Field("actuationTime");
            drawer.Field("brakeWhileIdle");
            drawer.Field("brakeWhileDisabled");
            drawer.Field("brakeOnReverseDirection");
            drawer.EndSubsection();

            drawer.BeginSubsection("Handbrake");
            drawer.Field("handbrakeType");
            drawer.Field("handbrakeValue", false);
            drawer.EndSubsection();

            drawer.BeginSubsection("Off-Throttle Braking");
            drawer.Field("brakeOffThrottleIntensity");
            drawer.EndSubsection();

            drawer.BeginSubsection("Damage Settings");
            drawer.Field("damageBrakeTorqueReduction");
            drawer.EndSubsection();

            drawer.BeginSubsection("Events");
            drawer.Field("onBrakesActivate");
            drawer.Field("onBrakesDeactivate");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}
#endif
