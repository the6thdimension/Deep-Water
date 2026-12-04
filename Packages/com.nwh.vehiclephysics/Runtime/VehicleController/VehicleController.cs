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
using NWH.VehiclePhysics2.Effects;
using NWH.VehiclePhysics2.Input;
using NWH.VehiclePhysics2.Modules;
using NWH.VehiclePhysics2.Sound;
using NWH.WheelController3D;
using UnityEngine;
using UnityEngine.Events;
using Matrix4x4 = UnityEngine.Matrix4x4;
using Vector3 = UnityEngine.Vector3;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// Root vehicle coordinator. Owns the powertrain, steering, brakes, input, effects, sound and
    /// modules, each a VehicleComponent whose enabled state and LOD level come from StateSettings.
    /// </summary>
    /// <remarks>
    /// Goes on the vehicle root GameObject alongside a Rigidbody; VehicleSetupWizard can do the setup.
    /// All physics is in SI units. Fixed Timestep should be 0.01667 (60Hz) or lower on desktop and
    /// 0.02 to 0.03 on mobile.
    /// </remarks>
    /// <seealso cref="VehicleComponent"/>
    /// <seealso cref="Powertrain.Powertrain"/>
    /// <seealso cref="Steering"/>
    /// <seealso cref="Brakes"/>
    /// <seealso cref="EffectManager"/>
    /// <seealso cref="SoundManager"/>
    /// <seealso cref="ModuleManager"/>
    /// <seealso cref="StateSettings"/>
    /// <seealso cref="VehicleInputHandler"/>
    [RequireComponent(typeof(Rigidbody))]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(90)]
    public partial class VehicleController : Vehicle, ISubstepCallback
    {
        /// <summary>
        /// Default path in Resources folder where NWH Vehicle Physics 2 default assets are located.
        /// Used for loading default configurations during vehicle setup.
        /// </summary>
        public const string DEFAULT_RESOURCES_PATH = "NWH Vehicle Physics 2/Defaults/";

        /// <summary>
        /// Brake system component managing brake torque application and handbrake functionality.
        /// </summary>
        public Brakes brakes = new();

        /// <summary>
        /// Cached value of Time.deltaTime for performance optimization.
        /// Updated each frame in Update().
        /// </summary>
        [NonSerialized]
        [Tooltip("Cached Time.deltaTime;")]
        public float deltaTime = 0.02f;

        /// <summary>
        /// Vehicle dimensions in meters (Width x Height x Length).
        /// Used for physics calculations, LOD checks, and gizmo visualization.
        /// </summary>
        /// <remarks>
        /// Feeds the aerodynamic frontal and side areas, the inertia tensor and the CoM approximation.
        /// </remarks>
        [Tooltip("Vehicle dimensions. Width x Height x Length")]
        public Vector3 dimensions = new(2f, 1.5f, 4.5f);

        /// <summary>
        /// Local-space offset for the dimensions gizmo, for models whose origin is not centered.
        /// Gizmo only, no effect on physics.
        /// </summary>
        [Tooltip("Offset used to display dimensions gizmo in case the model origin is not properly positioned.")]
        public Vector3 dimensionsGizmoOffset = Vector3.zero;

        /// <summary>
        /// Effects system managing visual and auditory effects like skidmarks, particles, and lights.
        /// </summary>
        public EffectManager effectsManager = new();

        /// <summary>
        /// Ground detection system for identifying surface types and properties under wheels.
        /// Integrates with SurfaceMaps to determine friction, effects, and sounds per surface.
        /// </summary>
        public GroundDetection.GroundDetection groundDetection = new();

        /// <summary>
        /// Input handling component that processes player input and converts it to vehicle states.
        /// Supports multiple input providers including InputManager, InputSystem, and mobile touch.
        /// </summary>
        public VehicleInputHandler             input           = new();

        /// <summary>
        /// True when this VehicleController is currently attached as a trailer to a towing vehicle.
        /// Set by <see cref="Modules.Trailer.TrailerModule"/> on attach/detach.
        /// </summary>
        /// <remarks>
        /// Brakes.cs reads this to suppress the trailer's off-throttle / reverse / idle auto-brake
        /// heuristics so it doesn't brake out of phase with the tractor. The input swap is handled
        /// separately: TrailerModule.OnAttach seeds input.swapInputInReverse from the tractor's
        /// resolved swap and TrailerHitchModule re-mirrors it each tick.
        /// </remarks>
        [NonSerialized]
        public bool isAttachedAsTrailer;

        /// <summary>
        /// Threshold for detecting lateral wheel slip (sideways sliding).
        /// When a wheel's lateral slip is below this value, skid effects and sounds are not triggered.
        /// </summary>
        /// <remarks>
        /// Effects and sound only, no effect on handling.
        /// </remarks>
        [Tooltip(
            "Used as a threshold value for lateral slip. When absolute lateral slip of a wheel is\r\nlower than this value wheel is considered to have no lateral slip (wheel skid). Used mostly for effects and sound.")]
        public float lateralSlipThreshold = 0.15f;

        /// <summary>
        /// Threshold for detecting longitudinal wheel slip (wheelspin/lockup).
        /// When a wheel's longitudinal slip is below this value, wheelspin effects and sounds are not triggered.
        /// </summary>
        /// <remarks>
        /// Effects and sound only, no effect on handling.
        /// </remarks>
        [Tooltip(
            "Used as a threshold value for longitudinal slip. When absolute longitudinal slip of a wheel is\r\nlower than this value wheel is considered to have no longitudinal slip (wheel spin). Used mostly for effects and sound.")]
        public float longitudinalSlipThreshold = 0.3f;

        /// <summary>
        /// Module management system for optional vehicle features like ABS, TCS, cruise control, etc.
        /// Modules can be added or removed at runtime to extend vehicle functionality.
        /// </summary>
        public ModuleManager moduleManager = new();

        /// <summary>
        /// Invoked after component ownership and states are loaded, before components are enabled.
        /// </summary>
        [NonSerialized]
        [Tooltip("Called before vehicle components are enabled.")]
        public UnityEvent onVehicleInitializing = new();

        /// <summary>
        /// Invoked at the end of Start(), once every VehicleComponent is initialized and the state
        /// settings are loaded. Every vehicle system is safe to touch from here on.
        /// </summary>
        [NonSerialized]
        [Tooltip("Called after the vehicle has finished initializing.")]
        public UnityEvent onVehicleInitialized = new();

        /// <summary>
        /// Powertrain system managing engine, transmission, clutch, differentials, and wheels.
        /// The core component responsible for converting throttle input into wheel torque.
        /// </summary>
        public Powertrain.Powertrain powertrain = new();

        /// <summary>
        /// Cached value of Time.realtimeSinceStartup for performance optimization.
        /// Updated each frame in Update().
        /// </summary>
        [NonSerialized]
        [Tooltip("Cached version of the Time.realtimeSinceStartup")]
        public float realtimeSinceStartup;

        /// <summary>
        /// Enables automatic validation of vehicle setup in the Unity Editor.
        /// When true, validates the vehicle configuration whenever Inspector values change.
        /// </summary>
        /// <remarks>
        /// Flags missing components, non-unit root scale, bad physics settings and similar. Editor
        /// only. Turn it off if the messages get noisy mid-setup.
        /// </remarks>
        [Tooltip("Should the VC_Validate() be run on each Unity Validate()?")]
        public bool runAutomaticValidation = true;

        /// <summary>
        /// Sound system managing engine audio, transmission sounds, and other vehicle sound effects.
        /// </summary>
        public SoundManager soundManager = new();

        /// <summary>
        /// ScriptableObject containing state and LOD configuration for all vehicle components.
        /// Controls which components are active at different LOD levels for performance optimization.
        /// </summary>
        /// <remarks>
        /// Shared between vehicles of the same type, so edits hit every vehicle referencing the asset.
        /// Create via Project &gt; Create &gt; NWH Vehicle Physics &gt; State Settings.
        /// </remarks>
        [Tooltip(
            "State settings for the current vehicle.\r\n" +
            "State settings determine which components are enabled or disabled, as well as which LOD they belong to.")]
        public StateSettings stateSettings;

        /// <summary>
        /// Steering system managing wheel angle calculations and steering responses.
        /// Includes support for Ackermann geometry and speed-sensitive steering.
        /// </summary>
        public Steering steering = new();

        /// <summary>
        /// Longitudinal distance between the front-most and rear-most wheels, in meters.
        /// Set by Steering on initialization from wheel local z; -1 until then, and -1 when fewer than two wheels have a WheelController.
        /// </summary>
        /// <remarks>
        /// Valid at any axle count. Test with &gt; SMALL_NUMBER rather than != 0, the unset value is -1.
        /// Used for Ackermann steering geometry and the motorcycle lean cap.
        /// </remarks>
        [Tooltip(
            "    Longitudinal distance between the front-most and rear-most wheels, in meters.\r\n    Set by Steering on initialization; -1 until then, and -1 when fewer than two wheels have a WheelController.")]
        public float wheelbase = -1f;

        /// <summary>
        /// Internal flag tracking whether the vehicle has completed initialization.
        /// Set to true after all components are initialized and onVehicleInitialized event is invoked.
        /// </summary>
        protected bool _isInitialized;

        /// <summary>
        /// Floor applied to Rigidbody.maxAngularVelocity at Awake, in rad/s.
        /// </summary>
        private const float MIN_MAX_ANGULAR_VELOCITY = 50f;

        /// <summary>
        /// Running LOD check coroutine and its run flag, guards against duplicate starts.
        /// </summary>
        private Coroutine _lodCoroutine;
        private bool _lodCoroutineRunning;

        /// <summary>
        /// Cached value of Time.fixedDeltaTime for performance optimization.
        /// Updated each FixedUpdate().
        /// </summary>
        [NonSerialized]
        [Tooltip("    Cached Time.fixedDeltaTime.")]
        public float fixedDeltaTime = 0.02f;

        /// <summary>
        /// Cached camera transform for LOD distance calculations.
        /// Updated when the LOD camera reference changes.
        /// </summary>
        private Transform _cameraTransform;

        /// <summary>
        /// Reference to the rigidbody group for substep callback registration.
        /// </summary>
        private WheelControllerGroup _rigidbodyGroup;

        /// <summary>
        /// Cached count of vehicle components for iteration performance.
        /// </summary>
        private int _componentCount;

        /// <summary>
        /// List of all VehicleComponents attached to this vehicle.
        /// Populated once on first access and cached thereafter.
        /// </summary>
        [NonSerialized]
        private List<VehicleComponent> _components;

        /// <summary>
        /// Gets the engine position in world space.
        /// Used for 3D positional audio and particle effect placement.
        /// </summary>
        /// <returns>World space position of the engine</returns>
        public Vector3 WorldEnginePosition
        {
            get
            {
                if (powertrain?.engine != null)
                {
                    return transform.TransformPoint(powertrain.engine.position);
                }
                return transform.position;
            }
        }

        /// <summary>
        /// Gets the exhaust position in world space.
        /// Used for exhaust particle effects and sound source positioning.
        /// </summary>
        /// <returns>World space position of the exhaust</returns>
        public Vector3 WorldExhaustPosition
        {
            get
            {
                if (powertrain?.engine != null)
                {
                    return transform.TransformPoint(powertrain.engine.exhaustPosition);
                }
                return transform.position;
            }
        }

        /// <summary>
        /// Gets the transmission position in world space.
        /// Used for transmission whine and gear shift sound positioning.
        /// </summary>
        /// <returns>World space position of the transmission</returns>
        public Vector3 WorldTransmissionPosition
        {
            get
            {
                if (powertrain?.transmission != null)
                {
                    return transform.TransformPoint(powertrain.transmission.position);
                }
                return transform.position;
            }
        }

        /// <summary>
        /// Indicates whether the vehicle and all its components have been fully initialized.
        /// Always check this before accessing vehicle components from external scripts.
        /// </summary>
        /// <remarks>
        /// False through Awake() and early Start(), true once onVehicleInitialized has fired.
        /// Touching components before then can throw NullReferenceException.
        /// </remarks>
        /// <returns>True if initialization is complete, false otherwise</returns>
        public bool IsInitialized
        {
            get { return _isInitialized; }
        }

        /// <summary>
        /// Gets a list of all VehicleComponents attached to this vehicle.
        /// Includes core components like Input, Sound, Modules, Steering, Powertrain, Effects, Brakes, and GroundDetection.
        /// </summary>
        /// <remarks>
        /// Built once and cached. Do not modify it directly; add and remove modules through
        /// ModuleManager.
        /// </remarks>
        /// <returns>List of all vehicle components</returns>
        public List<VehicleComponent> Components
        {
            get
            {
                // Order is load-bearing. steering runs before moduleManager so ESC reads this tick's
                // steer angle; moduleManager still runs before brakes so ESC's external brake torque
                // is buffered before Brakes drains it.
                return _components ??= new List<VehicleComponent>
                {
                    input,
                    soundManager,
                    steering,
                    moduleManager,
                    powertrain,
                    effectsManager,
                    brakes,
                    groundDetection,
                };
            }
        }


        public override void Awake()
        {
            base.Awake();

            // Rollovers, kerb trips and landings exceed the 7 rad/s Unity project default, and the
            // excess is deleted on every angular velocity write. Raise-only, so a higher user value stands.
            if (vehicleRigidbody.maxAngularVelocity < MIN_MAX_ANGULAR_VELOCITY)
            {
                vehicleRigidbody.maxAngularVelocity = MIN_MAX_ANGULAR_VELOCITY;
            }
        }


        protected override void OnAutomaticInputAvailabilityChanged(bool isAvailable)
        {
            base.OnAutomaticInputAvailabilityChanged(isAvailable);

            if (input != null)
            {
                input.HandleAutomaticInputAvailabilityChanged(isAvailable);
            }
        }


        private void Start()
        {
            #if NVP2_DEBUG
            Debug.Log($"Start called on {name}.");
            #endif

            // Checks for important settings and values
            Debug.Assert(transform.localScale == Vector3.one,
                         "Vehicle scale is not 1. Vehicle scale should be [1,1,1]. " +
                         "To scale the vehicle use the Unity model import settings or 3D software.");
            Debug.Assert(stateSettings != null,
                         "StateSettings are null. StateSettings are required for vehicle to function properly.");
            Debug.Assert(vehicleRigidbody.mass > 1.1f, "Vehicle mass to low, expect physics instabilities!");
            Debug.Assert(vehicleRigidbody.mass < 20000.0f, "Vehicle mass to high, expect physics instabilities! Recommended max is 20,000kg.");

            // Set vehicle controller reference on the components
            _componentCount = Components.Count;
            for (int i = 0; i < _componentCount; i++)
            {
                VehicleComponent component = _components[i];
                if (component != null)
                {
                    component.VC_Initialize(this);
                }
            }

            // Load states
            foreach (VehicleComponent component in _components)
            {
                if (component != null)
                {
                    component.VC_LoadStateFromStateSettings();
                }
            }

            onVehicleInitializing.Invoke();

            // Start the LOD check coroutine
            if (!_lodCoroutineRunning)
            {
                _lodCoroutine = StartCoroutine(LODCheckCoroutine());
            }

            // Register substep callback with the rigidbody group
            _rigidbodyGroup = WheelControllerManager.Instance?.GetGroup(vehicleRigidbody);
            if (_rigidbodyGroup != null)
            {
                _rigidbodyGroup.substepCallback = this;
            }

            // Enable after the fact since OnEnable would otherwise run before Reset() which sets the defaults
            // if the vehicle has been added at runtime.
            for (int i = 0; i < _componentCount; i++)
            {
                VehicleComponent component = _components[i];
                if (component != null)
                {
                    component.VC_Enable(true);
                }
            }

            // All configured components have now completed their protected initialization and enable pass.
            // Publish readiness before the normal vehicle enable event so both hooks observe a complete vehicle.
            _isInitialized = true;
            onVehicleInitialized.Invoke();

            // OnEnable skipped this before initialization, so run it now. Vehicle is the only publisher
            // of onEnable and ActiveVehicles, and subscribers see a fully initialized vehicle.
            base.OnEnable();
        }


        public virtual void Update()
        {
            deltaTime            = Time.deltaTime;
            realtimeSinceStartup = Time.realtimeSinceStartup;

            for (int i = 0; i < _componentCount; i++)
            {
                VehicleComponent component = _components[i];
                if (component != null && component.IsActive)
                {
                    component.VC_Update(deltaTime);
                }
            }
        }


        public override void FixedUpdate()
        {
            base.FixedUpdate();

            fixedDeltaTime = Time.fixedDeltaTime;

            // Runs before any component can consume them, so every one-tick input pulse is seen once.
            LatchMultiplayerEdgeInput();

            // The wheel group is destroyed when all wheels deregister (full GameObject disable)
            // and OnEnable runs before the wheels re-register, so re-attach to the fresh group here.
            if (_rigidbodyGroup == null || _rigidbodyGroup.WheelCount == 0
                || !ReferenceEquals(_rigidbodyGroup.substepCallback, this))
            {
                _rigidbodyGroup = WheelControllerManager.Instance?.GetGroup(vehicleRigidbody);
                if (_rigidbodyGroup != null)
                {
                    _rigidbodyGroup.substepCallback = this;
                }
            }

            // WheelControllerGroup can wake from brake release or torque left from a previous frame. These requests
            // are consumed inside this controller's substep callback, so wake first or the callback never sees them.
            bool hasPendingShift = input.ShiftUp || input.ShiftDown ||
                                   input.ShiftInto > VehicleInputStates.NO_SHIFT_THRESHOLD;
            bool hasPendingPowertrainInput = input.InputSwappedThrottle > INPUT_DEADZONE ||
                                             input.EngineStartStop || hasPendingShift;
            if (hasPendingPowertrainInput && vehicleRigidbody.IsSleeping())
            {
                vehicleRigidbody.WakeUp();
            }

            // Release anchors only when genuinely moving. 0.75 m/s clears the static entry
            // window (0.4) and hysteresis exit (0.6) so stops don't enter/break-cycle.
            if (vehicleRigidbody.linearVelocity.sqrMagnitude > 0.5625f)
            {
                BreakStaticFriction(false);
            }

            for (int i = 0; i < _componentCount; i++)
            {
                VehicleComponent component = _components[i];
                if (component != null && component.IsActive)
                {
                    component.VC_FixedUpdate(fixedDeltaTime);
                }
            }
        }


        private void OnDrawGizmosSelected()
        {
            #if UNITY_EDITOR
            if (vehicleRigidbody == null)
            {
                vehicleRigidbody = GetComponent<Rigidbody>();
            }

            foreach (VehicleComponent component in Components)
            {
                if (component.state.isEnabled)
                {
                    if (!component.state.initialized)
                    {
                        component.VC_Initialize(this);
                    }
                    component.VC_DrawGizmos();
                }
            }

            // Draw dimensions
            Matrix4x4 initMatrix = Gizmos.matrix;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color  = Color.yellow;
            Gizmos.DrawWireCube(dimensionsGizmoOffset + Vector3.up * dimensions.y * 0.5f, dimensions);
            Gizmos.matrix = initMatrix;

            // Draw Center of Mass
            Vector3 worldCoM = vehicleRigidbody.worldCenterOfMass;
            Gizmos.color = Color.yellow;
            Gizmos.DrawSphere(worldCoM, 0.06f);
            Handles.Label(worldCoM, "CoM");

            // Draw Inertia Tensor as 3 axis lines at CoM
            Vector3 inertia = vehicleRigidbody.inertiaTensor;
            float maxInertia = Mathf.Max(inertia.x, inertia.y, inertia.z);
            if (maxInertia > 0.001f)
            {
                float scale = 1.5f; // Base scale for visualization
                Vector3 normalizedInertia = inertia / maxInertia * scale;

                // X axis (red) - pitch inertia
                Gizmos.color = Color.red;
                Vector3 xAxis = transform.right * normalizedInertia.x;
                Gizmos.DrawLine(worldCoM - xAxis, worldCoM + xAxis);

                // Y axis (green) - yaw inertia
                Gizmos.color = Color.green;
                Vector3 yAxis = transform.up * normalizedInertia.y;
                Gizmos.DrawLine(worldCoM - yAxis, worldCoM + yAxis);

                // Z axis (blue) - roll inertia
                Gizmos.color = Color.blue;
                Vector3 zAxis = transform.forward * normalizedInertia.z;
                Gizmos.DrawLine(worldCoM - zAxis, worldCoM + zAxis);

                Handles.Label(worldCoM + transform.up * 0.15f, $"I: {inertia.x:F0}, {inertia.y:F0}, {inertia.z:F0}");
            }
            #endif
        }


        public override void OnEnable()
        {
            #if NVP2_DEBUG
            Debug.Log($"OnEnable called on {name}.");
            #endif

            // Before Start the components are not initialized yet, so the whole first enable is
            // deferred to the end of Start rather than publishing a half-built vehicle.
            if (!_isInitialized)
            {
                return;
            }

            base.OnEnable();

            // Re-register substep callback (in case it was cleared during disable)
            _rigidbodyGroup = WheelControllerManager.Instance?.GetGroup(vehicleRigidbody);
            if (_rigidbodyGroup != null)
            {
                _rigidbodyGroup.substepCallback = this;
            }

            // Re-start the LOD check coroutine if it was stopped by disabling
            if (!_lodCoroutineRunning)
            {
                _lodCoroutine = StartCoroutine(LODCheckCoroutine());
            }

            if (_components != null)
            {
                for (int i = 0; i < _componentCount; i++)
                {
                    VehicleComponent component = _components[i];
                    if (component != null)
                    {
                        component.VC_Enable(true);
                    }
                }
            }
        }


        public override void OnDisable()
        {
            #if NVP2_DEBUG
            Debug.Log($"OnDisable called on {name}.");
            #endif

            // Mirrors OnEnable: nothing was published before initialization, so there is nothing to retract.
            if (_isInitialized)
            {
                base.OnDisable();
            }

            // Unregister substep callback
            if (_rigidbodyGroup != null && _rigidbodyGroup.substepCallback == (ISubstepCallback)this)
            {
                _rigidbodyGroup.substepCallback = null;
            }

            if (_components != null)
            {
                for (int i = 0; i < _componentCount; i++)
                {
                    VehicleComponent component = _components[i];
                    if (component != null)
                    {
                        component.VC_Disable(true);
                    }
                }
            }

            if (_lodCoroutine != null)
            {
                StopCoroutine(_lodCoroutine);
                _lodCoroutine = null;
            }
            _lodCoroutineRunning = false;

            StopAllCoroutines();
        }


        private void OnDestroy()
        {
            #if NVP2_DEBUG
            Debug.Log($"OnDestroy called on {name}.");
            #endif

            StopAllCoroutines();
        }


        public virtual void Reset()
        {
            #if NVP2_DEBUG
            Debug.Log($"Reset called on {name}.");
            #endif

            SetDefaults();
        }


        private void OnValidate()
        {
#if UNITY_EDITOR
            if (!Application.isPlaying && soundManager?.engineRunningComponent != null &&
                soundManager.engineRunningComponent.MigrateFromClipsIfNeeded(powertrain?.engine))
            {
                EditorUtility.SetDirty(this);
                if (PrefabUtility.IsPartOfPrefabInstance(this))
                {
                    PrefabUtility.RecordPrefabInstancePropertyModifications(this);
                }
            }
#endif

            if (runAutomaticValidation && !Application.isPlaying)
            {
                if (stateSettings == null)
                {
                    Debug.LogError($"[{name}] StateSettings are null. Make sure to assign StateSettings " +
                                   "to VehicleController (Settings tab) for the vehicle to work properly.");
                    return;
                }

                if (stateSettings.LODs.Count == 0)
                {
                    Debug.LogError($"[{name}] StateSettings.LODs.Count is 0. Number of LODs must be >0.");
                    return;
                }

                Validate();
            }
        }


        /// <summary>
        /// Resets the vehicle and all its components to default values.
        /// Loads default assets from Resources folder and configures standard vehicle setup.
        /// </summary>
        /// <remarks>
        /// Runs when the component is first added or on Inspector Reset. Defaults come from
        /// 'NWH Vehicle Physics 2/Defaults/' in Resources. Override for custom defaults.
        /// </remarks>
        public virtual void SetDefaults()
        {
            #if NVP2_DEBUG
            Debug.Log($"SetDefaults called on {name}.");
            #endif

            foreach (VehicleComponent component in Components)
            {
                component.VC_Initialize(this);
                component.VC_SetDefaults();
            }
        }


        /// <summary>
        /// Checks if all vehicle wheels are currently in contact with the ground.
        /// Useful for determining if the vehicle is stable for certain operations.
        /// </summary>
        /// <returns>True if all wheels are grounded, false if any wheel is airborne</returns>
        public bool IsFullyGrounded()
        {
            int wheelCount = powertrain.wheelCount;
            for (int i = 0; i < wheelCount; i++)
            {
                Powertrain.WheelComponent wheel = powertrain.wheels[i];
                if (wheel == null || !wheel.wheelController) continue;

                if (!wheel.wheelController.isGrounded)
                {
                    return false;
                }
            }

            return true;
        }


        /// <summary>
        /// Checks if at least one wheel is in contact with the ground.
        /// Use this to detect if the vehicle is airborne.
        /// </summary>
        /// <returns>True if any wheel is grounded, false if completely airborne</returns>
        public bool IsGrounded()
        {
            int wheelCount = powertrain.wheelCount;
            for (int i = 0; i < wheelCount; i++)
            {
                Powertrain.WheelComponent wheel = powertrain.wheels[i];
                if (wheel == null || !wheel.wheelController) continue;

                if (wheel.wheelController.isGrounded)
                {
                    return true;
                }
            }

            return false;
        }


        /// <summary>
        /// Forces all grounded wheels to exit static friction mode.
        /// Useful for synchronizing friction state with attached trailers.
        /// </summary>
        public void BreakStaticFriction(bool clearFilterHistory = true)
        {
            // Instance returns null once the application is quitting.
            WheelControllerManager.Instance?.BreakAllStaticFriction(vehicleRigidbody, clearFilterHistory);
        }


        /// <summary>
        /// Runs the powertrain integration before each wheel substep, using the substep dt.
        /// </summary>
        /// <param name="substepDt">Delta time for this substep.</param>
        /// <param name="group">Rigidbody group holding state and wheel list.</param>
        public void OnBeforeSubstep(float substepDt, WheelControllerGroup group)
        {
            if (!_isInitialized || !powertrain.IsActive)
            {
                return;
            }

            // Solid-axle camber reads this substep's spring lengths. ARB and the per-wheel camber
            // curve already run per substep; at order 90 this was a full tick stale and then frozen.
            int wheelGroupCount = powertrain.wheelGroupCount;
            for (int i = 0; i < wheelGroupCount; i++)
            {
                powertrain.wheelGroups[i].Update();
            }

            // Slew the replicated engine speed in rather than teleporting it. The clutch reads
            // outputAngularVelocity as its input shaft speed, so a hard write is a torque impulse.
            ApplyMultiplayerEngineSync(substepDt);

            // Each of the three is individually state-gatable, and the manager's own flag says nothing
            // about them. A StateSettings-disabled component never resolves its links.
            if (powertrain.transmission.IsActive)
            {
                // Update gear ratio before integrating so all of the engine's passes use the same ratio.
                powertrain.transmission.RecalculateGearRatio(substepDt);
            }

            if (powertrain.clutch.IsActive)
            {
                // Finalize clutch engagement before integrating; engine passes read one value per substep.
                powertrain.clutch.UpdateClutchInput(substepDt);
            }

            if (powertrain.engine.IsActive)
            {
                powertrain.engine.IntegrateDownwards(substepDt, group);
            }
        }


        /// <summary>
        /// Validates vehicle setup: scale, components, physics settings, wheel config, etc.
        /// Outputs warnings to Console. Editor-only, runs automatically when runAutomaticValidation is true.
        /// </summary>
        public void Validate()
        {
            if (Application.isPlaying)
            {
                return;
            }

            if (transform.localScale != Vector3.one)
            {
                VC_LogWarning(
                    "VehicleController Transform scale is other than [1,1,1]. It is recommended to avoid " +
                    " scaling the vehicle parent object" +
                    " and use Scale Factor from Unity model import settings instead.");
            }

            foreach (VehicleComponent component in Components)
            {
                if (!component.state.initialized)
                {
                    component.VC_Initialize(this);
                    component.VC_LoadStateFromStateSettings();
                }

                component.VC_Validate(this);
            }
        }


        /// <summary>
        /// Logs a validation warning with vehicle name prefix and prefab handling note.
        /// </summary>
        public void VC_LogWarning(string message)
        {
            Debug.LogWarning($"{name} > {message}\r\n This message will show up for prefabs, too, " +
                             "so make sure to apply the changes to " +
                             "the prefab after fixing the issue, or disable the validation through Settings tab of VehicleController.");
        }
    }


    #if UNITY_EDITOR
    /// <summary>
    /// Inspector for VehicleController.
    /// </summary>
    [CustomEditor(typeof(VehicleController))]
    [CanEditMultipleObjects]
    public partial class VehicleControllerEditor : VehiclePhysicsNUIEditor
    {
        private VehicleController _vc;


        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            _vc = (VehicleController)target;

            Rect awakeButtonRect = new(drawer.positionRect.x + drawer.positionRect.width - 58f,
                                       drawer.positionRect.y - 20f,
                                       56f, 15f);

            // Draw logo texture
            Rect logoRect = drawer.positionRect;
            logoRect.height = 60f;
            drawer.DrawEditorTexture(logoRect, "NWH Vehicle Physics 2/Editor/logo_bg", ScaleMode.ScaleAndCrop);
            drawer.DrawEditorTexture(
                new Rect(logoRect.x + 8f, logoRect.y + 11f, logoRect.width - 8f, logoRect.height - 22f),
                "NWH Vehicle Physics 2/Editor/logo_light", ScaleMode.ScaleToFit);
            drawer.AdvancePosition(logoRect.height);

            if (Application.isPlaying)
            {
                // Draw lod text
                Rect lodRect = awakeButtonRect;
                GUI.Label(lodRect, "LOD " + _vc.activeLODIndex, EditorStyles.whiteMiniLabel);
            }

            Rect stateSettingsRect = awakeButtonRect;
            stateSettingsRect.x     -= 140f;
            stateSettingsRect.width =  200f;

            if (_vc.stateSettings != null)
            {
                if (GUI.Button(stateSettingsRect, _vc.stateSettings.name + " [Edit]", EditorStyles.whiteMiniLabel))
                {
                    Selection.activeObject = _vc.stateSettings;
                }
            }

            drawer.Space(2);

            float tipValue = Time.realtimeSinceStartup * 0.05f % 1f;
            if (tipValue < 0.33f)
            {
                drawer.Info("Tip: Performance will be reduced while inspector is open.");
            }
            else if (tipValue is >= 0.33f and < 0.66f)
            {
                drawer.Info("Tip: Hover the cursor over the fields to see their explanations.");
            }
            else
            {
                drawer.Info("Tip: Click the '?' next to the component name to open the documentation.");
            }

            // Desktop wants 60 Hz and mobile 30 Hz, so the ceiling follows the active build target.
            // A flat 0.02 threshold warns on 0.0333, which is the value the mobile advice asks for.
            BuildTarget buildTarget = EditorUserBuildSettings.activeBuildTarget;
            bool mobileTarget = buildTarget == BuildTarget.Android || buildTarget == BuildTarget.iOS;

            if (mobileTarget ? Time.fixedDeltaTime > 0.0334f : Time.fixedDeltaTime >= 0.02f)
            {
                drawer.Info(mobileTarget
                                ? "Project Settings > Time > Fixed Timestep is above 0.0333.\n" +
                                  "Use 0.0333 (30 Hz) or lower on mobile."
                                : "Project Settings > Time > Fixed Timestep is 0.02 or higher.\n" +
                                  "Use 0.01667 (60 Hz) or lower on desktop.",
                            MessageType.Warning);
            }

            // Draw toolbar
            int categoryTab = drawer.HorizontalToolbar("categoryTab",
                                                       new[]
                                                       {
                                                           "Sound", "FX", "PWR", "Control", "Settings",
                                                       }, true, true);
            drawer.Space(2);

            if (categoryTab == 0) // Sound
            {
                #if NVP2_FMOD
                drawer.Info("When NVP2_FMOD is defined sound settings are set through Modules > Sound > FMOD Module.", MessageType.Warning);
                #else
                drawer.Property("soundManager");
                #endif
            }
            else if (categoryTab == 1)
            {
                int fxTab = drawer.HorizontalToolbar("fxTab",
                                                     new[] { "Effects", "Grnd. Det.", }, true, true);
                drawer.Space(2);

                if (fxTab == 0) // Effects
                {
                    drawer.Property("effectsManager");
                }
                else if (fxTab == 1)
                {
                    drawer.Property("groundDetection");
                }
            }
            else if (categoryTab == 2) // Powertrain
            {
                drawer.Info("Enable Gizmos in the Scene view to see a 3D visualization of the drivetrain components.");
                drawer.Property("powertrain");
            }
            else if (categoryTab == 3) // Control
            {
                int controlTab =
                    drawer.HorizontalToolbar("controlTab", new[] { "Input", "Steering", "Brakes", }, true, true);
                switch (controlTab)
                {
                    case 0:
                        DrawInputTab();
                        break;
                    case 1:
                        drawer.Property("steering");
                        break;
                    case 2:
                        drawer.Property("brakes");
                        break;
                }
            }
            else if (categoryTab == 4) // Settings
            {
                DrawSettingsTab();
            }

            if (drawer.totalHeight < 820)
            {
                drawer.totalHeight = 820;
            }

            drawer.EndEditor(this);
            return true;
        }


        public override bool UseDefaultMargins()
        {
            return false;
        }


        private void DrawInputTab()
        {
            drawer.Property("input");
        }


        private void DrawSettingsTab()
        {
            drawer.Header("Settings");

            drawer.BeginSubsection("General");
            drawer.Field("isPlayerControllable");
            drawer.Field("dimensions",            true, "m", "Dimensions WxHxL");
            drawer.Field("dimensionsGizmoOffset", true, "m");
            drawer.EndSubsection();

            drawer.BeginSubsection("Events");
            drawer.Field("onCollision");
            drawer.EndSubsection();

            drawer.BeginSubsection("Actions");
            if (drawer.Button("Validate Setup"))
            {
                Debug.Log($"----- Starting {_vc.name} validation. -----");
                _vc.Validate();
                Debug.Log(
                    "  => Finished vehicle validation. If no other messages or warnings popped up, the vehicle is good to go.");
            }
            
            if (drawer.Button("Set Approximate Center of Mass"))
            {
                Rigidbody rigidbody = _vc.GetComponent<Rigidbody>();
                if (rigidbody != null)
                {
                    Undo.RecordObject(rigidbody, "Set Approximate Center of Mass");
                    rigidbody.automaticCenterOfMass = false;
                    rigidbody.centerOfMass = VehicleUtility.CalculateCenterOfMass(_vc, -_vc.dimensions.y * 0.2f);
                    EditorUtility.SetDirty(rigidbody);
                    if (PrefabUtility.IsPartOfPrefabInstance(rigidbody))
                    {
                        PrefabUtility.RecordPrefabInstancePropertyModifications(rigidbody);
                    }
                    Debug.Log($"Updated vehicle Rigidbody Center of Mass, new value {rigidbody.centerOfMass}");
                }
            }
            
            if (drawer.Button("Set Approximate Inertia"))
            {
                Rigidbody rigidbody = _vc.GetComponent<Rigidbody>();
                if (rigidbody != null)
                {
                    Undo.RecordObject(rigidbody, "Set Approximate Inertia");
                    rigidbody.automaticInertiaTensor = false;
                    rigidbody.inertiaTensor = VehicleUtility.CalculateInertiaTensor(rigidbody.mass, _vc.dimensions);
                    EditorUtility.SetDirty(rigidbody);
                    if (PrefabUtility.IsPartOfPrefabInstance(rigidbody))
                    {
                        PrefabUtility.RecordPrefabInstancePropertyModifications(rigidbody);
                    }
                    Debug.Log($"Updated vehicle Rigidbody InertiaTensor, new value {rigidbody.inertiaTensor}");
                }
            }

            drawer.Field("runAutomaticValidation");
            drawer.EndSubsection();

            DrawRollTuning();

            drawer.BeginSubsection("State and LOD Settings");

            drawer.Field("stateSettings");
            if (_vc.stateSettings == null)
            {
                drawer.Info("StateSettings not assigned. To use component states and LODs assign StateSettings.",
                            MessageType.Warning);
            }

            drawer.Info("Individual LOD settings can be changed through StateSettings above.");
            drawer.Field("lodCamera");
            drawer.Info("If LOD Camera is left empty, Camera.main will be used.");

            if (Application.isPlaying)
            {
                drawer.Label($"Distance To Camera: {_vc.vehicleToCamDistance}m");
                string lodName = _vc.activeLOD != null ? _vc.activeLOD.name : "[not set]";
                drawer.Label($"Active LOD: {_vc.activeLODIndex} ({lodName})");
            }
            else
            {
                drawer.Info("Enter play mode to view LOD debug data.");
            }

            drawer.EndSubsection();

            drawer.BeginSubsection("Friction");
            drawer.Info("Slip threshold values are used only for effects and sound and do not affect handling.");
            drawer.Field("longitudinalSlipThreshold");
            drawer.Field("lateralSlipThreshold");
            drawer.EndSubsection();

            drawer.BeginSubsection("Debug");
            drawer.Label(Application.isPlaying
                             ? $"Current LOD: {_vc.activeLOD}"
                             : "Debug data is visible only in play mode.");
            drawer.EndSubsection();

            drawer.Space(50f);
        }
    }
    #endif
}
