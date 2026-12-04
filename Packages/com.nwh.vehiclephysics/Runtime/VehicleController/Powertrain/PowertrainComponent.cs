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
using NWH.Common.Utility;
using NWH.Common.Vehicles;
using NWH.VehiclePhysics2.Powertrain;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.Powertrain
{
    /// <summary>
    /// Base class for all powertrain components. Components form a chain from EngineComponent
    /// (power source) to WheelComponent (power sink), which always outputs to WheelController.
    /// Each component adds its inertia to the system total, so higher inertia means slower
    /// spin-up and spin-down.
    /// </summary>
    /// <remarks>
    /// Inertia must be greater than 0. Renaming a component resets the outputs of every other
    /// PowertrainComponent that points at it.
    /// </remarks>
    /// <seealso cref="EngineComponent"/>
    /// <seealso cref="ClutchComponent"/>
    /// <seealso cref="TransmissionComponent"/>
    /// <seealso cref="DifferentialComponent"/>
    /// <seealso cref="WheelComponent"/>
    /// <seealso cref="Powertrain"/>
    /// <seealso cref="VehicleComponent"/>
    [Serializable]
    public abstract class PowertrainComponent : VehicleComponent
    {
        /// <summary>
        /// Minimum allowed inertia value to prevent numerical instabilities in the powertrain solver.
        /// </summary>
        public const float MIN_INERTIA = 0.0001f;
        /// <summary>
        /// Angular inertia of the powertrain component in kg⋅m².
        /// </summary>
        /// <remarks>
        /// 0.001-0.01 is very responsive but easy to stall and can go unstable, 0.02-0.2 is balanced,
        /// 0.5+ is sluggish and hard to stall (heavy machinery). Typical: sports car 0.01-0.05,
        /// average car 0.02-0.1, truck 0.1-0.5. Must be greater than 0.0001.
        /// </remarks>
        [Range(0.0002f, 2f)]
        [Tooltip(
            "Angular inertia of the component. Higher inertia value will result in a powertrain that is slower to spin up, but\r\nalso slower to spin down. Too high values will result in (apparent) sluggish response while too low values will\r\nresult in vehicle being easy to stall.")]
        public float inertia = 0.05f;

        /// <summary>
        /// Position of the powertrain component in local space relative to the vehicle transform.
        /// </summary>
        /// <remarks>
        /// Drives sound positioning and the Scene view gizmo. Some components, differentials for
        /// one, derive the position from their outputs instead of using this value.
        /// </remarks>
        [Tooltip("Position of the component relative to the vehicle. Used for gizmos and sound positioning.")]
        public Vector3 position = Vector3.zero;

        /// <summary>
        /// Current input angular velocity in rad/s.
        /// </summary>
        /// <remarks>
        /// Written by the solver each substep from the input component's output.
        /// </remarks>
        [ShowInTelemetry(min: 0f, max: 1000f)]
        public float inputAngularVelocity;

        /// <summary>
        /// Combined inertia of all components upstream from this component in kg⋅m².
        /// </summary>
        /// <remarks>
        /// Accumulated during the forward torque pass.
        /// </remarks>
        [ShowInTelemetry]
        public float inputInertia;

        /// <summary>
        /// Hash code of the input component's name for fast lookup. Legacy fallback for link persistence.
        /// </summary>
        /// <remarks>
        /// Primary persistence is <see cref="inputName"/>; this hash only resolves older saved data.
        /// Managed by the powertrain, not set by hand.
        /// </remarks>
        public int inputNameHash;

        /// <summary>
        /// Name of the input component, persisted for stable link reconstruction across runtime sessions.
        /// </summary>
        /// <remarks>
        /// Name lookup is stable across Unity versions; the legacy <see cref="inputNameHash"/> is not.
        /// Managed by the powertrain, not set by hand.
        /// </remarks>
        [SerializeField]
        public string inputName = "";

        /// <summary>
        /// Current input torque in N⋅m.
        /// </summary>
        /// <remarks>
        /// Written by the solver each substep from the input component's output.
        /// </remarks>
        [ShowInTelemetry]
        public float inputTorque;

        /// <summary>
        /// Unique identifier for this powertrain component.
        /// </summary>
        /// <remarks>
        /// Must be unique within a vehicle; links between components are resolved by it.
        /// Changing it resets the output connection of every component that pointed here.
        /// </remarks>
        [SerializeField]
        [Tooltip("Name of the component. Only unique names should be used on the same vehicle.")]
        public string name = "";

        /// <summary>
        /// Current output angular velocity in rad/s.
        /// </summary>
        /// <remarks>
        /// Differs from inputAngularVelocity where the component applies a gear ratio.
        /// </remarks>
        [ShowInTelemetry(min: 0f, max: 1000f)]
        public float outputAngularVelocity;

        /// <summary>
        /// Inertia handed to the output component in kg⋅m²: the upstream accumulation plus this
        /// component's own inertia.
        /// </summary>
        /// <remarks>
        /// Written by <see cref="ForwardStep"/> while an output component is connected, reflected by
        /// the gear ratio squared in components that have one. The downstream total is what
        /// <see cref="QueryInertia"/> returns and is not stored.
        /// </remarks>
        [ShowInTelemetry]
        public float outputInertia;

        /// <summary>
        /// Hash code of the output component's name for fast lookup. Legacy fallback for link persistence.
        /// </summary>
        /// <remarks>
        /// Primary persistence is <see cref="outputName"/>; this hash only resolves older saved data.
        /// Managed by the powertrain, not set by hand.
        /// </remarks>
        public int outputNameHash;

        /// <summary>
        /// Name of the output component, persisted for stable link reconstruction across runtime sessions.
        /// </summary>
        /// <remarks>
        /// Name lookup is stable across Unity versions; the legacy <see cref="outputNameHash"/> is not.
        /// Managed by the powertrain, not set by hand.
        /// </remarks>
        [SerializeField]
        public string outputName = "";

        /// <summary>
        /// Current output torque in N⋅m.
        /// </summary>
        /// <remarks>
        /// Differs from inputTorque where the component applies a gear ratio or a loss.
        /// </remarks>
        [ShowInTelemetry]
        public float outputTorque;

        /// <summary>
        /// Damage level of the component ranging from 0 (no damage) to 1 (completely damaged).
        /// </summary>
        protected float _damage;

        /// <summary>
        /// Reference to the powertrain component that provides input to this component.
        /// </summary>
        [NonSerialized]
        protected PowertrainComponent _input;

        /// <summary>
        /// Reference to the powertrain component that receives output from this component.
        /// </summary>
        [NonSerialized]
        protected PowertrainComponent _output;

        /// <summary>
        /// Gets or sets the powertrain component that provides input to this component.
        /// </summary>
        /// <remarks>
        /// Assigning delegates to the source's Output setter, which owns the reciprocal link.
        /// </remarks>
        public PowertrainComponent Input
        {
            get { return _input; }
            set
            {
                if (value == this)
                {
                    Debug.LogWarning($"{name}: PowertrainComponent Input can not be self.");
                    value = null;
                }

                if (value == _input)
                {
                    SetInputLink(value);
                    return;
                }

                if (value == null)
                {
                    PowertrainComponent previousInput = _input;
                    previousInput?.RemoveOutputLink(this);

                    // Also clears legacy/inconsistent input-only links that have no reciprocal output.
                    if (_input == previousInput)
                    {
                        SetInputLink(null);
                    }

                    return;
                }

                // Input denotes the source's primary output. The source setter owns the reciprocal
                // update and detaches any producer that currently owns this component.
                value.Output = this;
            }
        }

        /// <summary>
        /// Gets or sets the powertrain component that receives output from this component.
        /// </summary>
        /// <remarks>
        /// Assigning clears the previous output link and points the new target's Input back here.
        /// Null, or this component itself, clears the connection. A target that would close a loop
        /// is rejected with a warning.
        /// </remarks>
        public PowertrainComponent Output
        {
            get { return _output; }
            set
            {
                if (value != this && WouldCreateOutputCycle(value))
                {
                    Debug.LogWarning($"{name}: Output '{value?.name}' would create a powertrain cycle.");
                    return;
                }


                if (value == this)
                {
                    Debug.LogWarning($"{name}: PowertrainComponent Output can not be self.");
                    value = null;
                }

                if (!CanUseAsPrimaryOutput(value))
                {
                    return;
                }

                if (_output != null)
                {
                    RemoveOutputLink(_output);
                }

                if (value != null)
                {
                    PowertrainComponent previousInput = value.Input;
                    if (previousInput != null && previousInput != this)
                    {
                        previousInput.RemoveOutputLink(value);
                    }

                    _output       = value;
                    outputNameHash = value.name.GetHashCode();
                    outputName     = value.name;
                    value.SetInputLink(this);
                }
                else
                {
                    outputNameHash = 0;
                    outputName     = "";
                }
            }
        }


        /// <summary>
        /// True when linking <paramref name="candidate"/> as an output would close a loop back onto
        /// this component. Walks both differential branches.
        /// </summary>
        protected bool WouldCreateOutputCycle(PowertrainComponent candidate)
        {
            if (candidate == null)
            {
                return false;
            }

            HashSet<PowertrainComponent> visited = new();
            HashSet<PowertrainComponent> onPath = new();
            Stack<(PowertrainComponent component, bool exiting)> pending = new();
            pending.Push((candidate, false));

            while (pending.Count > 0)
            {
                (PowertrainComponent current, bool exiting) = pending.Pop();
                if (exiting)
                {
                    onPath.Remove(current);
                    visited.Add(current);
                    continue;
                }

                if (current == this)
                {
                    return true;
                }

                if (onPath.Contains(current))
                {
                    return true;
                }

                if (visited.Contains(current))
                {
                    continue;
                }

                onPath.Add(current);
                pending.Push((current, true));

                if (current._output != null)
                {
                    pending.Push((current._output, false));
                }

                if (current is DifferentialComponent differential && differential.OutputB != null)
                {
                    pending.Push((differential.OutputB, false));
                }
            }

            return false;
        }


        /// <summary>
        /// Updates the local input reference and its persisted identity without recursing through the public setters.
        /// </summary>
        internal void SetInputLink(PowertrainComponent value)
        {
            _input = value;
            if (value == null)
            {
                inputNameHash = 0;
                inputName     = "";
            }
            else
            {
                inputNameHash = value.name.GetHashCode();
                inputName     = value.name;
            }
        }


        /// <summary>
        /// Removes every output branch owned by this component that points at <paramref name="target"/>.
        /// DifferentialComponent extends this for its second branch.
        /// </summary>
        internal virtual void RemoveOutputLink(PowertrainComponent target)
        {
            if (target == null || _output != target)
            {
                return;
            }

            _output       = null;
            outputNameHash = 0;
            outputName     = "";

            if (target.Input == this)
            {
                target.SetInputLink(null);
            }
        }


        /// <summary>
        /// Lets multi-output components reject a target already used by one of their other branches.
        /// </summary>
        internal virtual bool CanUseAsPrimaryOutput(PowertrainComponent target)
        {
            return true;
        }

        /// <summary>
        /// Gets or sets the damage level of the powertrain component.
        /// </summary>
        /// <remarks>
        /// Clamped to 0-1 on set.
        /// </remarks>
        public float Damage
        {
            get { return _damage; }
            // Mathf.Clamp01()
            set { _damage = value < 0f ? 0f : (value > 1f ? 1f : value); }
        }

        /// <summary>
        /// Gets the input shaft RPM (revolutions per minute) of the component.
        /// </summary>
        [ShowInTelemetry(min: 0f, max: 8000f, format: "0", unit: "RPM")]
        public float InputRPM
        {
            get { return UnitConverter.AngularVelocityToRPM(inputAngularVelocity); }
        }

        /// <summary>
        /// Gets the output shaft RPM (revolutions per minute) of the component.
        /// </summary>
        [ShowInTelemetry(min: 0f, max: 8000f, format: "0", unit: "RPM")]
        public float OutputRPM
        {
            get { return UnitConverter.AngularVelocityToRPM(outputAngularVelocity); }
        }

        /// <summary>
        /// Initializes the powertrain component and establishes connections with other components.
        /// </summary>
        /// <remarks>
        /// Floors inertia at MIN_INERTIA and resolves the input and output links from persisted names.
        /// </remarks>
        protected override void VC_Initialize()
        {
            if (inertia < MIN_INERTIA)
            {
                inertia = MIN_INERTIA;
            }

            LoadComponent(vehicleController, ref _output, ref outputName, ref outputNameHash);
            LoadComponent(vehicleController, ref _input,  ref inputName,  ref inputNameHash);

            base.VC_Initialize();
        }

        /// <summary>
        /// Sets the component's properties to their default values.
        /// </summary>
        /// <remarks>
        /// Sets inertia to 0.02 kg⋅m², suitable for most powertrain components.
        /// </remarks>
        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            inertia = 0.02f;
        }

        /// <summary>
        /// Disables the powertrain component and resets its operational values.
        /// </summary>
        /// <param name="calledByParent">True if this method was called by a parent component, false if called directly.</param>
        /// <returns>True if the component was successfully disabled, false otherwise.</returns>
        /// <remarks>
        /// Zeroes angular velocity and torque so the next enable starts clean.
        /// </remarks>
        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                inputAngularVelocity  = 0f;
                outputAngularVelocity = 0f;
                inputTorque           = 0f;
                outputTorque          = 0f;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Validates the powertrain component configuration and logs warnings for potential issues.
        /// </summary>
        /// <param name="vc">The vehicle controller that contains this component.</param>
        /// <remarks>
        /// Checks inertia minimum (0.0001) and output connections. Called during vehicle validation.
        /// </remarks>
        public override void VC_Validate(VehicleController vc)
        {
            base.VC_Validate(vc);

            if (inertia < MIN_INERTIA)
            {
                inertia = MIN_INERTIA;
                Debug.LogWarning($"{vc.name} {name}: Inertia must be larger than {MIN_INERTIA}. Setting to {MIN_INERTIA}.");
            }

            if (outputNameHash == 0 && string.IsNullOrEmpty(outputName))
            {
                PC_LogWarning(vc, "Output not set. Ensure the powertrain outputs are assigned.");
            }
            else if (_output == null
                     && vc.powertrain.Inspector_GetPowertrainComponentFromName(outputName) == null
                     && (outputNameHash == 0
                         || vc.powertrain.Inspector_GetPowertrainComponentFromNameHash(outputNameHash) == null))
            {
                // Persisted link points at a component that was renamed or deleted; initialization clears it.
                PC_LogWarning(vc, $"Output '{outputName}' does not match any powertrain component. " +
                                  "The link is cleared on initialization.");
            }
        }

        /// <summary>
        /// Queries and propagates angular velocity through the powertrain chain.
        /// </summary>
        /// <param name="angularVelocity">The input angular velocity in rad/s.</param>
        /// <param name="dt">The simulation delta time in seconds.</param>
        /// <returns>The final angular velocity after propagation through all connected components.</returns>
        /// <remarks>
        /// Part of solver pass 1: propagates angular velocity from wheels toward engine.
        /// Returns input velocity unchanged if no output is connected.
        /// </remarks>
        public virtual float QueryAngularVelocity(float angularVelocity, float dt)
        {
            inputAngularVelocity = angularVelocity;

            if (_output == null)
            {
                return angularVelocity;
            }

            outputAngularVelocity = angularVelocity;
            return _output.QueryAngularVelocity(outputAngularVelocity, dt);
        }

        /// <summary>
        /// Queries and accumulates inertia values through the powertrain chain.
        /// </summary>
        /// <param name="DeltaTime">The simulation delta time in seconds.</param>
        /// <returns>The total inertia of this component and all connected downstream components in kg⋅m².</returns>
        /// <remarks>
        /// Adds this component's inertia to downstream components' accumulated inertia.
        /// Higher total inertia = slower acceleration, lower = more responsive.
        /// </remarks>
        public virtual float QueryInertia(float DeltaTime)
        {
            if (_output == null)
            {
                return inertia;
            }

            float Ii = inertia;
            float Ia = _output.QueryInertia(DeltaTime);
            float I  = Ii + Ia;
            return I;
        }

        /// <summary>
        /// Queries the return torque (counterTorque) from downstream components after wheels have been stepped.
        /// Called after ForwardStep and wheel SubStep to get fresh counterTorque values.
        /// </summary>
        /// <returns>The accumulated return torque from all downstream components.</returns>
        public virtual float QueryReturnTorque()
        {
            return _output?.QueryReturnTorque() ?? 0f;
        }

        /// <summary>
        /// Maximum magnitude of torque this component can transmit to its input this substep.
        /// Infinite for rigid components; the clutch overrides it with its friction capacity so
        /// the engine cannot synchronize to the drivetrain faster than the clutch can transmit.
        /// </summary>
        public virtual float QueryTorqueCapacity()
        {
            return float.PositiveInfinity;
        }

        /// <summary>
        /// Performs the forward pass of torque transmission through the powertrain chain.
        /// </summary>
        /// <param name="torque">The input torque in N⋅m.</param>
        /// <param name="inertiaSum">The accumulated inertia of all upstream components in kg⋅m².</param>
        /// <param name="DeltaTime">The simulation delta time in seconds.</param>
        /// <returns>The final torque after processing through all connected components.</returns>
        /// <remarks>
        /// Part of solver pass 2: propagates torque from engine toward wheels.
        /// Components apply gear ratios, losses, etc. Returns input torque if no output connected.
        /// The engine discards this return value and reads <see cref="QueryReturnTorque"/> after the
        /// wheels have stepped, so <see cref="QueryReturnTorque"/> is the live reaction path; a new
        /// node must override that one to be felt upstream.
        /// </remarks>
        public virtual float ForwardStep(float torque, float inertiaSum, float DeltaTime)
        {
            inputTorque  = torque;
            inputInertia = inertiaSum;

            if (_output == null)
            {
                return torque;
            }

            outputTorque  = inputTorque;
            outputInertia = inertiaSum + inertia;
            return _output.ForwardStep(outputTorque, outputInertia, DeltaTime);
        }

        /// <summary>
        /// Logs a warning message specific to this powertrain component.
        /// </summary>
        /// <param name="vc">The vehicle controller that contains this component.</param>
        /// <param name="message">The warning message to log.</param>
        /// <remarks>
        /// Formats warning as: "name [TypeName] > message" for easier debugging.
        /// </remarks>
        public void PC_LogWarning(VehicleController vc, string message)
        {
            vc.VC_LogWarning($"{name} [{GetType().Name}] > {message}");
        }

        /// <summary>
        /// Converts torque and angular velocity to power output in kilowatts.
        /// </summary>
        /// <param name="angularVelocity">Angular velocity in rad/s.</param>
        /// <param name="torque">Torque in N⋅m.</param>
        /// <returns>Power output in kilowatts (kW).</returns>
        /// <remarks>
        /// Formula: Power = Torque × Angular Velocity, converted to kW.
        /// </remarks>
        public static float TorqueToPowerInKW(in float angularVelocity, in float torque)
        {
            // Power (W) = Torque (Nm) * Angular Velocity (rad/s)
            float powerInWatts = torque * angularVelocity;

            float powerInKW = powerInWatts / 1000f;

            return powerInKW;
        }

        /// <summary>
        /// Converts power in kilowatts and angular velocity to equivalent torque.
        /// </summary>
        /// <param name="angularVelocity">Angular velocity in rad/s.</param>
        /// <param name="powerInKW">Power in kilowatts (kW).</param>
        /// <returns>Equivalent torque in N⋅m.</returns>
        /// <remarks>
        /// Torque (N⋅m) = Power (W) / Angular Velocity (rad/s). The divisor is floored at 1 rad/s
        /// so a stationary shaft does not divide by zero; the sign of angularVelocity is preserved.
        /// </remarks>
        public static float PowerInKWToTorque(in float angularVelocity, in float powerInKW)
        {
            float powerInWatts = powerInKW * 1000f;

            // Torque (Nm) = Power (W) / Angular Velocity (rad/s)
            // Mathf.Abs()
            float absAngVel = angularVelocity < 0f ? -angularVelocity : angularVelocity;
            float clampedAngularVelocity = absAngVel < 1f ? 1f : absAngVel;
            float torque = powerInWatts / clampedAngularVelocity;

            // Sign follows the shaft direction, not the power.
            return angularVelocity < 0f ? -torque : torque;
        }

        /// <summary>
        /// Calculates the current power output of this component in kilowatts.
        /// </summary>
        /// <returns>Current power output in kilowatts (kW).</returns>
        /// <remarks>
        /// Uses output torque and angular velocity for instantaneous power calculation.
        /// </remarks>
        public float CalculateOutputPowerInKW()
        {
            return GetPowerInKW(outputTorque, outputAngularVelocity);
        }

        /// <summary>
        /// Calculates power in kilowatts from torque and angular velocity values.
        /// </summary>
        /// <param name="torque">Torque in N⋅m.</param>
        /// <param name="angularVelocity">Angular velocity in rad/s.</param>
        /// <returns>Power in kilowatts (kW).</returns>
        /// <remarks>
        /// Same as TorqueToPowerInKW, alternative naming for readability in different contexts.
        /// </remarks>
        public static float GetPowerInKW(in float torque, in float angularVelocity)
        {
            // Power (W) = Torque (Nm) * Angular Velocity (rad/s)
            float powerInWatts = torque * angularVelocity;

            float powerInKW = powerInWatts / 1000f;

            return powerInKW;
        }

        /// <summary>
        /// Loads a powertrain component reference from a stored name hash.
        /// </summary>
        /// <param name="vc">The vehicle controller containing the powertrain components.</param>
        /// <param name="component">Reference to the component variable to populate.</param>
        /// <param name="hashCode">The hash code of the component name to search for.</param>
        /// <remarks>
        /// Resolves only when the reference is null and the hash is non-zero. Clears the hash when
        /// no component matches it.
        /// </remarks>
        protected static void LoadComponentFromHash(in VehicleController vc, ref PowertrainComponent component,
                                                    ref int              hashCode)
        {
            if (component == null && hashCode != 0)
            {
                component = vc.powertrain.Inspector_GetPowertrainComponentFromNameHash(hashCode);
                if (component == null)
                {
                    hashCode = 0;
                }
            }
        }

        /// <summary>
        /// Resolves a powertrain component link from persisted name + hash data.
        /// Tries name lookup first (stable across Unity versions); falls back to hash for legacy saved data.
        /// If both lookups fail, clears both fields so hot-path guards catch the missing link.
        /// </summary>
        protected static void LoadComponent(in VehicleController vc, ref PowertrainComponent component,
                                            ref string           name, ref int              hashCode)
        {
            if (component != null)
            {
                return;
            }

            if (!string.IsNullOrEmpty(name))
            {
                component = vc.powertrain.Inspector_GetPowertrainComponentFromName(name);
            }

            if (component == null && hashCode != 0)
            {
                component = vc.powertrain.Inspector_GetPowertrainComponentFromNameHash(hashCode);
                if (component != null)
                {
                    // Migrate legacy hash-only data to name.
                    name = component.name;
                }
            }

            if (component == null)
            {
                hashCode = 0;
                name     = "";
            }
            else
            {
                // Keep hash in sync with name.
                hashCode = component.name.GetHashCode();
                name     = component.name;
            }
        }

        /// <summary>
        /// Gets the world position of this powertrain component for visualization purposes.
        /// Override in derived classes to provide component-specific positioning.
        /// </summary>
        /// <param name="vc">The vehicle controller.</param>
        /// <returns>World position of the component, or vehicle center if position cannot be determined.</returns>
        public virtual Vector3 GetWorldPosition(VehicleController vc)
        {
            if (vc == null)
            {
                return Vector3.zero;
            }

            Transform vTransform = vc.vehicleTransform ?? vc.transform;
            return vTransform.position;
        }


#if UNITY_EDITOR
        /// <summary>
        /// Draws a shaft gizmo connecting this component to an output component as a directional arrow.
        /// Shaft color varies based on torque being transmitted.
        /// </summary>
        /// <param name="vc">The vehicle controller.</param>
        /// <param name="fromPos">Starting position of the shaft.</param>
        /// <param name="toComponent">Output component to connect to.</param>
        /// <param name="torque">Torque being transmitted through this shaft.</param>
        protected void DrawShaftGizmo(VehicleController vc, Vector3 fromPos, PowertrainComponent toComponent, float torque)
        {
            if (toComponent == null || vc == null)
            {
                return;
            }

            Vector3 toPos = toComponent.GetWorldPosition(vc);
            Vector3 shaftDirection = toPos - fromPos;
            float distance = shaftDirection.magnitude;

            if (distance > 0.001f)
            {
                float peakBarTorque = 10000f;
                if (vc.powertrain?.engine != null)
                {
                    float enginePeakTorque = vc.powertrain.engine.EstimatedPeakTorque;
                    peakBarTorque = enginePeakTorque * 30f;
                }

                float torqueIntensity = Mathf.Clamp01(Mathf.Abs(torque) / peakBarTorque);

                Color cylinderColor;
                if (torque > 0f)
                {
                    cylinderColor = Color.Lerp(Color.white, Color.red, torqueIntensity);
                }
                else if (torque < 0f)
                {
                    cylinderColor = Color.Lerp(Color.white, Color.blue, torqueIntensity);
                }
                else
                {
                    cylinderColor = Color.white;
                }

                UnityEditor.Handles.color = cylinderColor;
                UnityEditor.Handles.DrawLine(fromPos, toPos, 8f);

                // Arrow cap at destination.
                Vector3 direction = shaftDirection.normalized;
                float arrowSize = Mathf.Max(vc.dimensions.x, vc.dimensions.y, vc.dimensions.z) * 0.025f;
                Quaternion arrowRotation = Quaternion.LookRotation(direction);
                UnityEditor.Handles.ConeHandleCap(0, toPos, arrowRotation, arrowSize, EventType.Repaint);
            }
        }
#endif
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2
{
    public partial class PowertrainComponentDrawer : NUIPropertyDrawer
    {
        protected List<string>              componentNames;
        protected List<PowertrainComponent> components;


        public void DrawCommonProperties(bool drawInertia = true)
        {
            PowertrainComponent pc =
                SerializedPropertyHelper.GetTargetObjectOfProperty(drawer.serializedProperty) as PowertrainComponent;
            if (pc == null)
            {
                Debug.LogError("Not a PowertrainComponent");
                return;
            }

            if (Application.isPlaying)
            {
                float inRPM  = UnitConverter.AngularVelocityToRPM(pc.inputAngularVelocity);
                float outRPM = UnitConverter.AngularVelocityToRPM(pc.outputAngularVelocity);

                float inPower  = PowertrainComponent.GetPowerInKW(pc.inputTorque, pc.inputAngularVelocity);
                float outPower = pc.CalculateOutputPowerInKW();

                drawer.Label($"IN:   {inRPM:0.0} RPM | {pc.inputTorque:0.0} Nm | " +
                             $"{inPower:0.0} kW | {pc.inputInertia:0.000} kg.m2");

                drawer.Label($"OUT:  {outRPM:0.0} RPM | {pc.outputTorque:0.0} Nm | " +
                             $"{outPower:0.0} kW | {pc.outputInertia:0.000} kg.m2");
            }

            VehicleController vc = drawer.serializedObject.targetObject as VehicleController;
            if (!vc)
            {
                Debug.LogError("Not a child of VehicleController");
                return;
            }

            drawer.BeginSubsection("Common Properties");
            drawer.Field("name");
            if (drawInertia)
            {
                drawer.Field("inertia");
            }

            components     = vc.powertrain.Inspector_GetPowertrainComponents();
            componentNames = vc.powertrain.Inspector_GetPowertrainComponentNames();

            DrawPowertrainOutputSection(ref drawer.positionRect, vc, pc);
            drawer.EndSubsection();
        }


        public virtual void DrawPowertrainOutputSection(ref Rect rect, VehicleController vc, PowertrainComponent pc)
        {
            string currentInput = pc.Input == null ? "none" : $"{pc.Input.name}";
            drawer.Label($"Input: {currentInput}");

            // Name is the primary persisted link; the hash is only a fallback for legacy data.
            int resolvedSelection = string.IsNullOrEmpty(pc.outputName)
                                        ? -1
                                        : componentNames.FindIndex(n => n == pc.outputName);
            if (resolvedSelection < 0)
            {
                resolvedSelection = componentNames.FindIndex(n => n.GetHashCode() == pc.outputNameHash);
            }

            // Index 0 is the fallback when the persisted output no longer resolves.
            int displayedSelection = resolvedSelection < 0 ? 0 : resolvedSelection;

            int selected =
                EditorGUI.Popup(drawer.positionRect, "Output", displayedSelection, componentNames.ToArray());

            drawer.Space(21);

            // Compared against the displayed index, so a repaint on its own cannot write the output
            if (selected != displayedSelection)
            {
                Undo.RecordObject(drawer.serializedObject.targetObject, "Output change");

                pc.Output = components[selected];
                EditorUtility.SetDirty(vc);
            }
        }
    }
}

#endif
