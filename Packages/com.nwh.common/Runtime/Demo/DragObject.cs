// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;

#endif

#endregion

namespace NWH.Common.Demo
{
    /// <summary>
    /// Simple script that drags Rigidbody behind the mouse cursor when MMB is held down.
    /// </summary>
    public class DragObject : MonoBehaviour
    {
        // Viewport height the force coefficient below is tuned against.
        private const float ReferenceScreenHeight = 1080f;

        private Camera     _cam;
        private Vector3    _direction;
        private float      _distance;
        private bool       _dragging;
        private bool       _draggingButtonWasPressed;
        private bool       _draggingButtonWasReleased;
        private Vector3    _force;
        private float      _forceMagnitude;
        private Vector3    _globalHitPoint;
        private RaycastHit _hit;
        private Vector3    _localHitPoint;
        private Vector2    _mousePosition;
        private Ray        _mouseRay;
        private Rigidbody  _rb;
        private Vector3    _rbScreenPos;
        private Vector3    _resultantForce;


        private void Start()
        {
            _cam = GetComponent<Camera>();
        }


        private void Update()
        {
            if (_cam == null)
            {
                return;
            }

            #if ENABLE_INPUT_SYSTEM
            Mouse mouse = Mouse.current;
            if (mouse == null)
            {
                CancelDrag();
                return;
            }

            _mousePosition             = mouse.position.ReadValue();
            _mouseRay                  = _cam.ScreenPointToRay(_mousePosition);
            _draggingButtonWasPressed  = mouse.middleButton.wasPressedThisFrame;
            _draggingButtonWasReleased = mouse.middleButton.wasReleasedThisFrame;
            #elif ENABLE_LEGACY_INPUT_MANAGER
            _mousePosition             = UnityEngine.Input.mousePosition;
            _mouseRay                  = _cam.ScreenPointToRay(_mousePosition);
            _draggingButtonWasPressed  = UnityEngine.Input.GetKeyDown(KeyCode.Mouse2);
            _draggingButtonWasReleased = UnityEngine.Input.GetKeyUp(KeyCode.Mouse2);
            #endif

            _mouseRay = _cam.ScreenPointToRay(_mousePosition);

            if (_draggingButtonWasPressed && !_dragging)
            {
                if (Physics.Raycast(_mouseRay, out _hit, 600f, Physics.DefaultRaycastLayers,
                                    QueryTriggerInteraction.Ignore))
                {
                    _rb = _hit.transform.GetComponent<Rigidbody>();
                    if (_rb != null)
                    {
                        _dragging      = true;
                        _localHitPoint = _rb.transform.InverseTransformPoint(_hit.point);
                    }
                    else
                    {
                        _dragging = false;
                    }
                }
            }

            if (_draggingButtonWasReleased)
            {
                CancelDrag();
            }
        }


        private void FixedUpdate()
        {
            if (!_dragging)
            {
                return;
            }

            if (_rb == null || _cam == null)
            {
                CancelDrag();
                return;
            }

            _globalHitPoint = _rb.transform.TransformPoint(_localHitPoint);
            _rbScreenPos    = _cam.WorldToScreenPoint(_globalHitPoint);

            Vector2 screenOffset = _mousePosition - (Vector2)_rbScreenPos;
            // Offset taken as a fraction of viewport height, so the pull is the same at any resolution.
            _distance       = screenOffset.magnitude / Mathf.Max(_cam.pixelHeight, 1f) * ReferenceScreenHeight;
            _forceMagnitude = _distance * _rb.mass * 0.1f;

            _direction      = screenOffset.normalized;
            _force          = _forceMagnitude * _direction;
            _resultantForce = _force.x * _cam.transform.right + _force.y * _cam.transform.up;
            _resultantForce = Vector3.ClampMagnitude(_resultantForce, _rb.mass * 100f);
            _rb.AddForceAtPosition(_resultantForce, _globalHitPoint);
        }


        private void OnDisable()
        {
            CancelDrag();
        }


        private void CancelDrag()
        {
            _dragging                  = false;
            _draggingButtonWasPressed  = false;
            _draggingButtonWasReleased = false;
            _rb                        = null;
        }


        private void OnDrawGizmos()
        {
            if (_dragging)
            {
                Gizmos.color = Color.green;
                Gizmos.DrawSphere(_globalHitPoint, 0.01f);
            }
        }
    }
}
