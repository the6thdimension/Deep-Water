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

#endregion

namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// Base class for every vehicle subsystem and module: Powertrain, Steering, Brakes, Effects,
    /// Sound and the rest. Defines the initialize/update/enable/disable interface and the LOD hooks.
    /// </summary>
    /// <remarks>
    /// The VC_ prefix marks the virtual methods so they do not read as Unity callbacks. Enabled
    /// state and LOD index come from StateSettings and can also be changed at runtime.
    /// </remarks>
    /// <seealso cref="VehicleController"/>
    /// <seealso cref="StateDefinition"/>
    /// <seealso cref="StateSettings"/>
    /// <seealso cref="ManagerVehicleComponent"/>
    [Serializable]
    public abstract partial class VehicleComponent
    {
        /// <summary>
        /// Runtime state of this component: enabled flag, initialized flag and LOD index.
        /// </summary>
        [NonSerialized]
        [Tooltip("Contains info about component's state.")]
        public StateDefinition state = new();

        /// <summary>
        /// Parent VehicleController. Set by VC_Initialize(VehicleController).
        /// </summary>
        [NonSerialized]
        public VehicleController vehicleController;

        private bool _wasDisabledByParent;

        /// <summary>
        /// True while this component is off because the LOD system turned it off. Only the LOD system
        /// may turn it back on; a script or user disable stays put.
        /// </summary>
        private bool _disabledByLOD;

        /// <summary>
        /// True when the component is both initialized and enabled. Only active components update.
        /// </summary>
        public bool IsActive
        {
            get { return state.isEnabled && state.initialized; }
        }


        /// <summary>
        /// Sets the VehicleController reference. Runs before VC_Initialize().
        /// </summary>
        /// <param name="vc">Parent VehicleController that owns this component</param>
        public virtual void VC_Initialize(VehicleController vc)
        {
            vehicleController = vc;

            #if NVP2_DEBUG
            Debug.Assert(vc != null, $"VehicleController is null for component {GetType().Name}");
            #endif
        }


        /// <summary>
        /// One-time setup, once per vehicle startup and after the VehicleController reference is
        /// set. Sets state.initialized on completion; an override that fails must leave it false.
        /// </summary>
        protected virtual void VC_Initialize()
        {
            #if NVP2_DEBUG
            Debug.Log("VC_Initialize() " + GetType().Name);
            Debug.Assert(vehicleController != null, $"VehicleController is null for component {GetType().Name}");
            #endif

            state.initialized = true;
        }


        /// <summary>
        /// Fixed-timestep update for forces, torques and other physics work. Called from
        /// VehicleController.FixedUpdate(), and only while the component is active.
        /// </summary>
        /// <param name="DeltaTime">Time elapsed since last FixedUpdate in seconds</param>
        public virtual void VC_FixedUpdate(float DeltaTime)
        {
            #if NVP2_DEBUG
            Debug.Assert(state.initialized, "VC_FixedUpdate() called before VC_Initialize()");
            Debug.Assert(state.isEnabled,   "VC_FixedUpdate called on a VehicleComponent that is disabled");
            #endif
        }


        /// <summary>
        /// Writes default values into every serialized field, and may pull default assets from
        /// Resources. Runs on vehicle reset and when the component is first added.
        /// </summary>
        public virtual void VC_SetDefaults()
        {
            #if NVP2_DEBUG
            Debug.Assert(vehicleController != null);
            #endif
        }


        /// <summary>
        /// Reads the enabled flag and LOD index for this component type out of StateSettings.
        /// Runs during vehicle initialization.
        /// </summary>
        public virtual void VC_LoadStateFromStateSettings()
        {
            #if NVP2_DEBUG
            Debug.Assert(vehicleController != null, $"VehicleController is null for component {GetType().Name}");
            #endif

            string fullName = GetType().FullName;
            LoadStateFromDefinitionsFile(fullName, ref state);
        }


        /// <summary>
        /// Per-frame update for input, visuals and UI. Only called while the component is active.
        /// Physics belongs in VC_FixedUpdate, not here.
        /// </summary>
        /// <param name="DeltaTime">Time elapsed since last Update in seconds</param>
        public virtual void VC_Update(float DeltaTime)
        {
            #if NVP2_DEBUG
            Debug.Assert(state.initialized, "VC_Update() called before VC_Initialize()");
            Debug.Assert(state.isEnabled,   "VC_Update called on a VehicleComponent that is disabled");
            #endif
        }


        /// <summary>
        /// Enables the component and starts its updates.
        /// </summary>
        /// <param name="calledByParent">True when called by a parent ManagerVehicleComponent fan-out or the
        /// VehicleController enable/disable loop. The LOD system passes false.</param>
        /// <returns>True if successfully enabled, false otherwise</returns>
        /// <remarks>
        /// Initializes the component first if it is not initialized yet. A parent bulk enable is
        /// refused unless the last disable also came from a parent, so it cannot resurrect a
        /// component turned off by LOD, by a script, or disabled in StateSettings.
        /// </remarks>
        public virtual bool VC_Enable(bool calledByParent)
        {
            #if NVP2_DEBUG
            Debug.Log($"Enable {GetType().Name}");
            Debug.Assert(vehicleController != null, "VehicleController is null!");
            #endif
            if (!state.isEnabled && calledByParent && !_wasDisabledByParent)
            {
                return false;
            }

            if (!state.initialized)
            {
                VC_Initialize();

                // Initialization failed, leave the component off.
                if (!state.initialized)
                {
                    state.isEnabled = false;
                    return false;
                }
            }

            state.isEnabled = true;
            return true;
        }


        /// <summary>
        /// Disables the component and stops its updates.
        /// </summary>
        /// <param name="calledByParent">True when called by a parent ManagerVehicleComponent fan-out or the
        /// VehicleController enable/disable loop. The LOD system passes false.</param>
        /// <returns>True if successfully disabled, false otherwise</returns>
        /// <remarks>
        /// Refused on a component that is not initialized. Records whether the call came from a
        /// parent, which is what VC_Enable checks before a bulk re-enable.
        /// </remarks>
        public virtual bool VC_Disable(bool calledByParent)
        {
            #if NVP2_DEBUG
            Debug.Log($"Disable {GetType().Name}");
            Debug.Assert(vehicleController != null, "VehicleController is null!");
            #endif
            if (!state.initialized)
            {
                return false;
            }

            if (!state.isEnabled)
            {
                return false;
            }

            _wasDisabledByParent = calledByParent;
            state.isEnabled      = false;
            return true;
        }


        /// <summary>
        /// Draws component gizmos in the Scene view while the vehicle is selected. Editor only,
        /// and only while the component is enabled.
        /// </summary>
        public virtual void VC_DrawGizmos()
        {
            #if NVP2_DEBUG
            Debug.Assert(state.isEnabled, "VC_DrawGizmos called on a VehicleComponent that is disabled");
            #endif
        }


        /// <summary>
        /// Editor-side configuration check: null references, out-of-range values, missing
        /// dependencies. Reports through Debug.LogWarning/LogError.
        /// </summary>
        /// <param name="vc">Parent VehicleController to validate against</param>
        public virtual void VC_Validate(VehicleController vc)
        {
            #if NVP2_DEBUG
            Debug.Assert(vc != null);
            #endif
        }


        /// <summary>
        /// Copies the StateSettings definition for the given component type into state. Reloads the
        /// definition list once if the type is missing, and leaves the component disabled if it
        /// is still missing afterwards.
        /// </summary>
        /// <param name="fullTypeName">Fully qualified type name of the component</param>
        /// <param name="state">StateDefinition reference to populate with loaded settings</param>
        private void LoadStateFromDefinitionsFile(string fullTypeName, ref StateDefinition state)
        {
            if (vehicleController.stateSettings == null)
            {
                return;
            }

            StateDefinition loadedState = vehicleController.stateSettings.GetDefinition(fullTypeName);
            if (loadedState == null)
            {
                Debug.Log(
                    $"State definition {fullTypeName} could not be loaded. Refreshing the list of available components.");
                vehicleController.stateSettings?.Reload();

                loadedState = vehicleController.stateSettings?.GetDefinition(fullTypeName);
                if (loadedState != null)
                {
                    state.isEnabled = loadedState.isEnabled;
                    state.lodIndex  = loadedState.lodIndex;
                    state.fullName  = fullTypeName;
                }
            }

            if (loadedState == null)
            {
                Debug.LogWarning(
                    $"State definition {fullTypeName} is still unavailable after refreshing StateSettings. " +
                    "The component will remain disabled.");
                return;
            }

            state.isEnabled = loadedState.isEnabled;
            state.lodIndex  = loadedState.lodIndex;
            state.fullName  = fullTypeName;
        }


        /// <summary>
        /// Enables or disables the component for the vehicle's current LOD level. Called by the
        /// LOD system as camera distance changes.
        /// </summary>
        /// <remarks>
        /// Only components with lodIndex >= 0 are LOD controlled. lodIndex = -1 opts out and keeps
        /// whatever state was set manually.
        /// </remarks>
        public virtual void UpdateLOD()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning($"Trying to run UpdateState out of play mode on {GetType().Name}.");
                return;
            }

            if (vehicleController == null)
            {
                Debug.LogWarning(
                    $"Trying to run UpdateState with no VehicleController reference set on {GetType().Name}.");
                return;
            }

            // LOD - skip while activeLODIndex < 0 (-2 = init failed)
            if (vehicleController.activeLODIndex < 0)
            {
                return;
            }

            bool useLOD = state.lodIndex >= 0;
            if (useLOD)
            {
                bool isInsideLOD = vehicleController.activeLODIndex <= state.lodIndex;
                if (isInsideLOD)
                {
                    // VC_Enable(false) skips the sticky-disable guard, so re-enable only what LOD itself
                    // turned off. Stays flagged if the enable fails, so the next check retries.
                    if (!state.isEnabled && _disabledByLOD)
                    {
                        _disabledByLOD = !VC_Enable(false);
                    }
                }
                else
                {
                    if (state.isEnabled)
                    {
                        _disabledByLOD = VC_Disable(false);
                    }
                }
            }
        }


        /// <summary>
        /// Flips the component between enabled and disabled, for UI and script use.
        /// </summary>
        /// <remarks>
        /// Manually toggles state regardless of LOD settings. There is no play-mode check; calling
        /// this outside play mode will run VC_Initialize(). The LOD system overrides manual state
        /// changes when lodIndex >= 0.
        /// </remarks>
        public virtual void ToggleState()
        {
            if (state.isEnabled)
            {
                VC_Disable(false);
            }
            else
            {
                VC_Enable(false);
            }
        }
    }
}
