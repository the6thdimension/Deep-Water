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
using UnityEngine;
using UnityEngine.Events;

#endregion

namespace NWH.Common.Vehicles
{
    /// <summary>
    /// Base class for all NWH vehicles including VehiclePhysics2.VehicleController and DWP2.AdvancedShipController.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody))]
    public abstract class Vehicle : MonoBehaviour
    {
        /// <summary>
        /// Any input below this value will register as no input.
        /// </summary>
        public const float INPUT_DEADZONE = 0.02f;

        /// <summary>
        /// Any speed below this value will register as no speed.
        /// </summary>
        public const float SPEED_DEADZONE = 0.2f;

        /// <summary>
        /// Anything below this can be considered 0.
        /// </summary>
        public const float SMALL_NUMBER = 1e-5f;

        /// <summary>
        /// Like SMALL_NUMBER but a bit bigger.
        /// </summary>
        public const float KINDA_SMALL_NUMBER = 0.01f;

        public static List<Vehicle> ActiveVehicles = new();

        /// <summary>
        /// Called when active vehicle is changed.
        /// First parameter is the previously active vehicle and the second parameter is the currently active vehicle
        /// (at the time of the callback). Params can be null.
        /// </summary>
        public static UnityEvent<Vehicle, Vehicle> onActiveVehicleChanged = new();

        private static bool    _hasExplicitPlayerInputVehicle;
        private static Vehicle _playerInputVehicle;
        private static uint    _playerInputSelectionGeneration = 1;

        private bool _isSelectedForAutomaticInput;
        private uint _playerInputManagementGeneration;

        /// <summary>
        /// True if the vehicle can be driven by the player. False if the
        /// vehicle is passive (such as a trailer). A vehicle that has isPlayerControllable
        /// can be the ActiveVehicle.
        /// </summary>
        public bool isPlayerControllable = true;

        /// <summary>
        /// Cached value of vehicle rigidbody.
        /// </summary>
        [Tooltip("    Cached value of vehicle rigidbody.")]
        [NonSerialized]
        public Rigidbody vehicleRigidbody;

        /// <summary>
        /// Cached value of vehicle transform.
        /// </summary>
        [Tooltip("    Cached value of vehicle transform.")]
        [NonSerialized]
        public Transform vehicleTransform;

        /// <summary>
        /// The vehicle selected for shared player input when a VehicleChanger owns selection, otherwise the last
        /// enabled player-controllable vehicle.
        /// </summary>
        public static Vehicle ActiveVehicle
        {
            get
            {
                if (_hasExplicitPlayerInputVehicle)
                {
                    return _playerInputVehicle != null && !_playerInputVehicle.MultiplayerIsRemote
                               ? _playerInputVehicle
                               : null;
                }

                int activeVehicleCount = ActiveVehicles.Count;
                if (activeVehicleCount == 0)
                {
                    return null;
                }

                return ActiveVehicles[activeVehicleCount - 1];
            }
        }


        /// <summary>
        /// True when this vehicle may poll the scene's shared input providers. This remains true in scenes without a
        /// VehicleChanger and for vehicles not managed by one. External input paths should use their own ownership flag.
        /// </summary>
        public bool CanUseAutomaticInput
        {
            get
            {
                bool isManaged = _playerInputManagementGeneration == _playerInputSelectionGeneration;
                return isPlayerControllable && !MultiplayerIsRemote && (!isManaged || _isSelectedForAutomaticInput);
            }
        }


        // Domain reload can be disabled in the Editor; reset shared static state at the start of each play session.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            ActiveVehicles.Clear();
            onActiveVehicleChanged = new UnityEvent<Vehicle, Vehicle>();
            _hasExplicitPlayerInputVehicle = false;
            _playerInputVehicle            = null;

            unchecked
            {
                _playerInputSelectionGeneration++;
                if (_playerInputSelectionGeneration == 0)
                {
                    _playerInputSelectionGeneration = 1;
                }
            }
        }


        /// <summary>
        /// Marks this vehicle as managed by the current player-selection owner and synchronously notifies derived
        /// controllers when their automatic-input permission changes.
        /// </summary>
        internal void SetAutomaticInputSelection(bool isManaged, bool isSelected)
        {
            bool wasAllowed = CanUseAutomaticInput;

            _playerInputManagementGeneration = isManaged ? _playerInputSelectionGeneration : 0;
            _isSelectedForAutomaticInput      = isManaged && isSelected;

            bool isAllowed = CanUseAutomaticInput;
            if (wasAllowed != isAllowed)
            {
                OnAutomaticInputAvailabilityChanged(isAllowed);
            }
        }


        /// <summary>
        /// Publishes an explicit shared-input selection. Passing null intentionally represents no selected vehicle,
        /// such as while the character is outside every vehicle.
        /// </summary>
        internal static void SetPlayerInputVehicle(Vehicle vehicle)
        {
            Vehicle previouslyActiveVehicle = ActiveVehicle;

            _hasExplicitPlayerInputVehicle = true;
            _playerInputVehicle            = vehicle;

            InvokeActiveVehicleChanged(previouslyActiveVehicle, ActiveVehicle);
        }


        /// <summary>
        /// Restores the legacy last-enabled ActiveVehicle behavior after a selection owner is disabled or destroyed.
        /// </summary>
        internal static void ClearPlayerInputVehicleSelection()
        {
            Vehicle previouslyActiveVehicle = ActiveVehicle;

            _hasExplicitPlayerInputVehicle = false;
            _playerInputVehicle            = null;

            InvokeActiveVehicleChanged(previouslyActiveVehicle, ActiveVehicle);
        }


        private static void InvokeActiveVehicleChanged(Vehicle previousVehicle, Vehicle currentVehicle)
        {
            if (previousVehicle != currentVehicle)
            {
                onActiveVehicleChanged.Invoke(previousVehicle, currentVehicle);
            }
        }


        /// <summary>
        /// Called immediately when VehicleChanger grants or revokes permission to poll shared automatic input.
        /// Derived controllers use this to clear cached controls before the next physics step.
        /// </summary>
        protected virtual void OnAutomaticInputAvailabilityChanged(bool isAvailable)
        {
        }


        public virtual void Awake()
        {
            vehicleTransform = transform;
            vehicleRigidbody = GetComponent<Rigidbody>();

            // Interpolation is needed for smooth rendering, but a deliberate Extrapolate is left alone -
            // networked vehicles pick it on purpose.
            if (vehicleRigidbody.interpolation == RigidbodyInterpolation.None)
            {
                vehicleRigidbody.interpolation = RigidbodyInterpolation.Interpolate;
            }

            ResetVelocityCache();
        }


        public virtual void FixedUpdate()
        {
            Velocity      = vehicleRigidbody.linearVelocity;
            localVelocity = transform.InverseTransformDirection(Velocity);

            // Differenced in the world frame and rotated once, which is R^T*a. Differencing localVelocity instead
            // drops the -omega x v transport term and reads ~0 lateral g in a steady corner.
            Vector3 worldAcceleration = (Velocity - _prevWorldVelocity) / Time.fixedDeltaTime;
            localAcceleration  = transform.InverseTransformDirection(worldAcceleration);
            _prevWorldVelocity = Velocity;

            localForwardVelocity     = localVelocity.z;
            localForwardAcceleration = localAcceleration.z;
            VelocityMagnitude        = Velocity.magnitude;
            AngularVelocity          = vehicleRigidbody.angularVelocity;
            AngularVelocityMagnitude = AngularVelocity.magnitude;
        }


        /// <summary>
        /// Re-seeds the cached velocity so the next FixedUpdate differences against the current state rather than a
        /// stale one. Call after teleporting or relocating the vehicle from outside the physics step.
        /// </summary>
        public void ResetVelocityCache()
        {
            if (vehicleRigidbody == null)
            {
                return;
            }

            Velocity                 = vehicleRigidbody.linearVelocity;
            localVelocity            = transform.InverseTransformDirection(Velocity);
            _prevWorldVelocity       = Velocity;
            localAcceleration        = Vector3.zero;
            localForwardVelocity     = localVelocity.z;
            localForwardAcceleration = 0f;
            VelocityMagnitude        = Velocity.magnitude;
        }


        public virtual void OnEnable()
        {
            // PhysX keeps integrating while this component is disabled, so the cache is stale on re-enable.
            ResetVelocityCache();

            onEnable.Invoke();

            if (isPlayerControllable)
            {
                if (!ActiveVehicles.Contains(this))
                {
                    Vehicle previouslyActiveVehicle = ActiveVehicle;
                    ActiveVehicles.Add(this);
                    Vehicle currentlyActiveVehicle = ActiveVehicle;
                    InvokeActiveVehicleChanged(previouslyActiveVehicle, currentlyActiveVehicle);
                }
            }
        }


        public virtual void OnDisable()
        {
            onDisable.Invoke();

            Vehicle previouslyActiveVehicle = ActiveVehicle;
            ActiveVehicles.RemoveAll(vehicle => vehicle == this);

            Vehicle currentlyActiveVehicle = ActiveVehicle;
            InvokeActiveVehicleChanged(previouslyActiveVehicle, currentlyActiveVehicle);
        }


        #region CAMERA

        /// <summary>
        /// True when camera is inside vehicle (cockpit, cabin, etc.).
        /// Set by the 'CameraInsideVehicle' component.
        /// Used for audio effects.
        /// </summary>
        public bool CameraInsideVehicle
        {
            get { return _cameraInsideVehicle; }
            set
            {
                if (_cameraInsideVehicle && !value)
                {
                    onCameraExitVehicle.Invoke();
                }
                else if (!CameraInsideVehicle && value)
                {
                    onCameraEnterVehicle.Invoke();
                }

                _cameraInsideVehicle = value;
            }
        }

        private bool _cameraInsideVehicle;

        /// <summary>
        /// Called when the camera enters the vehicle.
        /// </summary>
        public UnityEvent onCameraEnterVehicle = new();

        /// <summary>
        /// Called when the camera exits the vehicle.
        /// </summary>
        public UnityEvent onCameraExitVehicle = new();

        #endregion

        #region EVENTS

        /// <summary>
        /// Called when vehicle is put to sleep.
        /// </summary>
        [Tooltip("    Called when vehicle is put to sleep.")]
        [NonSerialized]
        public UnityEvent onDisable = new();

        /// <summary>
        /// Called when vehicle is woken up.
        /// </summary>
        [Tooltip("    Called when vehicle is woken up.")]
        [NonSerialized]
        public UnityEvent onEnable = new();

        #endregion

        #region MULTIPLAYER

        /// <summary>
        /// Determines if vehicle is running locally is synchronized over active multiplayer framework.
        /// </summary>
        [Tooltip("    Determines if vehicle is running locally is synchronized over active multiplayer framework.")]
        private bool _multiplayerIsRemote;

        /// <summary>
        /// True if the vehicle is a client (remote) and not simulated.
        /// If true the input is expected to be synced through the network.
        /// </summary>
        public bool MultiplayerIsRemote
        {
            get { return _multiplayerIsRemote; }
            set
            {
                if (_multiplayerIsRemote == value)
                {
                    return;
                }

                Vehicle previouslyActiveVehicle = ActiveVehicle;
                bool wasAutomaticInputAvailable = CanUseAutomaticInput;

                _multiplayerIsRemote = value;

                onMultiplayerStatusChanged.Invoke(value);
                InvokeActiveVehicleChanged(previouslyActiveVehicle, ActiveVehicle);

                bool isAutomaticInputAvailable = CanUseAutomaticInput;
                if (wasAutomaticInputAvailable != isAutomaticInputAvailable)
                {
                    OnAutomaticInputAvailabilityChanged(isAutomaticInputAvailable);
                }
            }
        }

        /// <summary>
        /// Invoked when MultiplayerIsRemote value gets changed.
        /// Is true if remote.
        /// </summary>
        public UnityEvent<bool> onMultiplayerStatusChanged = new();

        #endregion

        #region PHYSICAL_PROPERTIES

        /// <summary>
        /// Cached acceleration in local coordinates (z-forward)
        /// </summary>
        [NonSerialized] public Vector3 localAcceleration;

        /// <summary>
        /// Cached acceleration in forward direction in local coordinates (z-forward).
        /// </summary>
        [NonSerialized] public float localForwardAcceleration;

        /// <summary>
        /// Cached velocity in forward direction in local coordinates (z-forward).
        /// </summary>
        [NonSerialized] public float localForwardVelocity;

        /// <summary>
        /// Cached velocity in m/s in local coordinates.
        /// </summary>
        [NonSerialized, ShowInTelemetry] public Vector3 localVelocity;

        /// <summary>
        /// Pre-14.0 name of <see cref="localAcceleration" />. The value is measured differently since
        /// 14.0 - world delta rotated into the body frame - so it does not match the old numbers.
        /// </summary>
        [Obsolete("Renamed to localAcceleration. Computed in a different frame since 14.0.")]
        public Vector3 LocalAcceleration => localAcceleration;

        /// <summary>Pre-14.0 name of <see cref="localForwardAcceleration" />.</summary>
        [Obsolete("Renamed to localForwardAcceleration.")]
        public float LocalForwardAcceleration => localForwardAcceleration;

        /// <summary>Pre-14.0 name of <see cref="localForwardVelocity" />.</summary>
        [Obsolete("Renamed to localForwardVelocity.")]
        public float LocalForwardVelocity => localForwardVelocity;

        /// <summary>Pre-14.0 name of <see cref="localVelocity" />.</summary>
        [Obsolete("Renamed to localVelocity.")]
        public Vector3 LocalVelocity => localVelocity;

        /// <summary>
        /// Cached speed of the vehicle in the forward direction. ALWAYS POSITIVE.
        /// For positive/negative version use SpeedSigned.
        /// </summary>
        /// <remarks>
        /// This is the body-frame forward projection, not the speed of the vehicle. It collapses to 0 at 90 degrees
        /// of slip angle, so it must not be used as an arm/disarm speed threshold. Use VelocityMagnitude for that.
        /// </remarks>
        [ShowInTelemetry(format: "0.0", unit: "m/s")]
        public float Speed
        {
            get { return localForwardVelocity < 0 ? -localForwardVelocity : localForwardVelocity; }
        }

        /// <summary>
        /// Cached speed of the vehicle in the forward direction. Can be positive (forward) or negative (reverse).
        /// Equal to LocalForwardVelocity.
        /// </summary>
        [ShowInTelemetry(format: "0.0", unit: "m/s")]
        public float SpeedSigned
        {
            get { return localForwardVelocity; }
        }

        /// <summary>
        /// Cached velocity of the vehicle in world coordinates.
        /// </summary>
        public Vector3 Velocity { get; protected set; }

        /// <summary>
        /// Cached velocity magnitude of the vehicle in world coordinates.
        /// </summary>
        public float VelocityMagnitude { get; protected set; }

        /// <summary>
        /// Cached angular velocity of the vehicle.
        /// </summary>
        public Vector3 AngularVelocity { get; protected set; }

        /// <summary>
        /// Cached angular velocity maginitude of the vehicle.
        /// </summary>
        public float AngularVelocityMagnitude { get; protected set; }

        private Vector3 _prevWorldVelocity;

        #endregion
    }
}
