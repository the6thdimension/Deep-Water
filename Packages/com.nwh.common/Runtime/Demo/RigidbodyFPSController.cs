// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using NWH.Common.Input;
using UnityEngine;
using UnityEngine.EventSystems;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

#endregion

namespace NWH.Common.Demo
{
    /// <summary>
    /// Simple first-person controller using physics-based movement.
    /// Useful for testing and navigating demo scenes on foot.
    /// </summary>
    /// <remarks>
    /// Based on the Unity Community Wiki example.
    /// </remarks>
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(CapsuleCollider))]
    public class RigidbodyFPSController : MonoBehaviour
    {
        /// <summary>
        /// Downward acceleration force in m/s^2.
        /// </summary>
        public float gravity           = 10.0f;

        /// <summary>
        /// Jump apex height in meters. Unused - the controller has no jump input.
        /// </summary>
        public float jumpHeight        = 2.0f;

        /// <summary>
        /// Maximum upward look angle in degrees.
        /// </summary>
        public float maximumY          = 60f;

        /// <summary>
        /// Maximum velocity change per fixed update, controls acceleration responsiveness.
        /// </summary>
        public float maxVelocityChange = 10.0f;

        /// <summary>
        /// Maximum downward look angle in degrees.
        /// </summary>
        public float minimumY          = -60f;

        /// <summary>
        /// Horizontal mouse look sensitivity.
        /// </summary>
        public float sensitivityX      = 15f;

        /// <summary>
        /// Vertical mouse look sensitivity.
        /// </summary>
        public float sensitivityY      = 15f;

        /// <summary>
        /// Movement speed in meters per second.
        /// </summary>
        public float speed = 10.0f;

        private bool _grounded;

        private Quaternion _initialCameraRotation;
        private Transform  _cameraTransform;
        private Vector2    _cameraRotationDeltaInput;
        private Vector2    _cameraRotationRateInput;
        private Vector2    _movement;
        private Rigidbody  _rb;
        private float      _rotationY;

        private bool PointerOverUI
        {
            get { return EventSystem.current.IsPointerOverGameObject(); }
        }


        private void Awake()
        {
            _rb                = GetComponent<Rigidbody>();
            _rb.freezeRotation = true;
            _rb.useGravity     = false;

            Camera childCamera = GetComponentInChildren<Camera>(true);
            if (childCamera != null && childCamera.transform != transform)
            {
                _cameraTransform        = childCamera.transform;
                _initialCameraRotation = _cameraTransform.localRotation;
            }
        }


        private void LateUpdate()
        {
            _movement = InputProvider.CombinedInput<SceneInputProviderBase>(i => i.CharacterMovement());
            ReadCameraRotationInput();

            // CameraRotation is a per-frame delta for the shipped mouse bindings. Keep the original
            // controller's roughly 50 FPS mouse tuning, while stick input remains a rate over time.
            const float lookInputScale = 0.4f;
            Vector2 cameraRotation = _cameraRotationDeltaInput * lookInputScale +
                                     _cameraRotationRateInput * (Time.deltaTime * 20f);
            float rotationX = transform.localEulerAngles.y +
                              cameraRotation.x * sensitivityX;
            _rotationY += cameraRotation.y * sensitivityY;
            _rotationY = Mathf.Clamp(_rotationY, minimumY, maximumY);

            // With a child camera the rigidbody and capsule stay upright and only the camera pitches.
            // With the camera on this GameObject there is nothing else to pitch, so the transform takes it.
            if (_cameraTransform != null)
            {
                transform.localEulerAngles     = new Vector3(0, rotationX, 0);
                _cameraTransform.localRotation = _initialCameraRotation * Quaternion.Euler(-_rotationY, 0, 0);
            }
            else
            {
                transform.localEulerAngles = new Vector3(-_rotationY, rotationX, 0);
            }
        }


        private void ReadCameraRotationInput()
        {
            _cameraRotationDeltaInput = Vector2.zero;
            _cameraRotationRateInput  = Vector2.zero;

            int count = InputProvider.Instances.Count;
            for (int i = 0; i < count; i++)
            {
                if (i >= InputProvider.Instances.Count)
                {
                    break;
                }

                InputProvider inputProvider = InputProvider.Instances[i];
                if (inputProvider == null || !inputProvider.isActiveAndEnabled ||
                    inputProvider is not SceneInputProviderBase sceneInputProvider)
                {
                    continue;
                }

                Vector2 rotationInput = sceneInputProvider.CameraRotation();
#if ENABLE_INPUT_SYSTEM
                if (sceneInputProvider is InputSystemSceneInputProvider inputSystemProvider &&
                    inputSystemProvider.sceneInputActions != null &&
                    inputSystemProvider.sceneInputActions.CameraControls.CameraRotation.activeControl?.device is Gamepad)
                {
                    _cameraRotationRateInput += rotationInput;
                    continue;
                }
#endif
                _cameraRotationDeltaInput += rotationInput;
            }
        }


        private void FixedUpdate()
        {
            if (_grounded)
            {
                // Yaw only: without a child camera the transform carries the pitch too, and
                // TransformDirection would scale walk speed by cos(pitch) and steer the player into
                // the floor when looking down.
                Vector3 targetVelocity = new(_movement.x, 0, _movement.y);
                targetVelocity =  Quaternion.Euler(0f, transform.eulerAngles.y, 0f) * targetVelocity;
                targetVelocity *= speed;

                // Drives velocity toward the target, clamped per axis by maxVelocityChange.
                Vector3 velocity       = _rb.linearVelocity;
                Vector3 velocityChange = targetVelocity - velocity;
                velocityChange.x = Mathf.Clamp(velocityChange.x, -maxVelocityChange, maxVelocityChange);
                velocityChange.z = Mathf.Clamp(velocityChange.z, -maxVelocityChange, maxVelocityChange);
                velocityChange.y = 0;
                _rb.AddForce(velocityChange, ForceMode.VelocityChange);
            }

            _rb.AddForce(new Vector3(0, -gravity * _rb.mass, 0));

            _grounded = false;
        }


        private float CalculateJumpVerticalSpeed()
        {
            // Upward speed needed to reach jumpHeight under gravity.
            return Mathf.Sqrt(2 * jumpHeight * gravity);
        }


        private void OnCollisionStay()
        {
            _grounded = true;
        }
    }
}
