// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

#endregion

namespace NWH.VehiclePhysics2.VehicleGUI
{
    /// <summary>
    /// Draggable on-screen steering wheel for touch input. Returns steering in [-1, 1] and
    /// self-centers on release. Based on code by yasirkula from Unity Forums.
    /// </summary>
    public partial class SteeringWheel : MonoBehaviour
    {
        /// <summary>
        /// Wheel travel in degrees to either side. Small values steer more sensitively.
        /// </summary>
        [Tooltip("Maximum angle that the steering wheel can be turned to towards either side in degrees.")]
        public float maximumSteeringAngle = 200f;

        /// <summary>
        /// Self-centering speed in degrees per second, applied while the wheel is not held.
        /// </summary>
        [Tooltip("Speed at which the wheel is returned to center in degrees per second.")]
        public float returnToCenterSpeed = 400f;

        /// <summary>
        /// The UI Graphic (typically an Image) representing the steering wheel that will rotate based on input.
        /// Must have a RectTransform component.
        /// </summary>
        public Graphic steeringWheelGraphic;

        private const int NO_POINTER = int.MinValue;

        private RectTransform _rectT;
        private int           _activePointerId = NO_POINTER;
        private float         _wheelAngle;
        private bool          _wheelBeingHeld;
        private float         _wheelPrevAngle;


        private void Start()
        {
            if (steeringWheelGraphic == null)
            {
                Debug.LogError("SteeringWheel: steeringWheelGraphic is not assigned. Disabling component.", this);
                enabled = false;
                return;
            }

            _rectT = steeringWheelGraphic.rectTransform;

            InitEventsSystem();
        }


        private void Update()
        {
            // Self-center while not held.
            if (!_wheelBeingHeld && !Mathf.Approximately(0f, _wheelAngle))
            {
                float deltaAngle = returnToCenterSpeed * Time.deltaTime;
                if (Mathf.Abs(deltaAngle) > Mathf.Abs(_wheelAngle))
                {
                    _wheelAngle = 0f;
                }
                else if (_wheelAngle > 0f)
                {
                    _wheelAngle -= deltaAngle;
                }
                else
                {
                    _wheelAngle += deltaAngle;
                }
            }

            if (_rectT)
            {
                _rectT.localEulerAngles = Vector3.back * _wheelAngle;
            }
        }


        private void OnDisable()
        {
            _activePointerId = NO_POINTER;
            _wheelBeingHeld = false;
            _wheelAngle = 0f;
            if (_rectT)
            {
                _rectT.localEulerAngles = Vector3.zero;
            }
        }


        private bool TryGetPointerOffset(PointerEventData eventData, out Vector2 offset)
        {
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    _rectT, eventData.position, eventData.pressEventCamera, out Vector2 localPoint))
            {
                offset = localPoint - _rectT.rect.center;
                return true;
            }

            offset = default;
            return false;
        }


        /// <summary>
        /// Drag handler. Turns the wheel by the pointer's angular travel about the wheel center.
        /// </summary>
        /// <param name="eventData">Pointer event data containing touch/mouse position.</param>
        public void DragEvent(BaseEventData eventData)
        {
            PointerEventData pointerEventData = (PointerEventData)eventData;
            if (pointerEventData.pointerId != _activePointerId ||
                !TryGetPointerOffset(pointerEventData, out Vector2 pointerOffset))
            {
                return;
            }

            float wheelNewAngle = Vector2.Angle(Vector2.up, pointerOffset);
            // Ignore pointers within 20 px of center, the angle there is noise.
            if (pointerOffset.sqrMagnitude > 400f)
            {
                if (pointerOffset.x > 0f)
                {
                    _wheelAngle += wheelNewAngle - _wheelPrevAngle;
                }
                else
                {
                    _wheelAngle -= wheelNewAngle - _wheelPrevAngle;
                }
            }

            _wheelAngle     = Mathf.Clamp(_wheelAngle, -maximumSteeringAngle, maximumSteeringAngle);
            _wheelPrevAngle = wheelNewAngle;
        }


        /// <summary>
        /// Steering normalized to [-1, 1]: -1 full left, 0 center, 1 full right.
        /// </summary>
        /// <returns>Normalized steering value in range [-1, 1].</returns>
        public float GetClampedValue()
        {
            return maximumSteeringAngle > 0f ? _wheelAngle / maximumSteeringAngle : 0f;
        }


        /// <summary>
        /// Press handler. Claims the pointer and seeds the reference angle.
        /// </summary>
        /// <param name="eventData">Pointer event data containing initial touch/mouse position.</param>
        public void PressEvent(BaseEventData eventData)
        {
            PointerEventData pointerEventData = (PointerEventData)eventData;
            if (_activePointerId != NO_POINTER ||
                !TryGetPointerOffset(pointerEventData, out Vector2 pointerOffset))
            {
                return;
            }

            _activePointerId = pointerEventData.pointerId;
            _wheelBeingHeld = true;
            _wheelPrevAngle = Vector2.Angle(Vector2.up, pointerOffset);
        }


        /// <summary>
        /// Release handler. Frees the pointer and hands the wheel back to self-centering.
        /// </summary>
        /// <param name="eventData">Pointer event data for the release event.</param>
        public void ReleaseEvent(BaseEventData eventData)
        {
            PointerEventData pointerEventData = (PointerEventData)eventData;
            if (pointerEventData.pointerId != _activePointerId)
            {
                return;
            }

            // One last drag so the final pointer position is not dropped.
            DragEvent(eventData);

            _wheelBeingHeld = false;
            _activePointerId = NO_POINTER;
        }


        private void InitEventsSystem()
        {
            EventTrigger events = steeringWheelGraphic.gameObject.GetComponent<EventTrigger>();

            if (!events)
            {
                events = steeringWheelGraphic.gameObject.AddComponent<EventTrigger>();
            }

            events.triggers ??= new List<EventTrigger.Entry>();

            EventTrigger.Entry         entry        = new();
            EventTrigger.TriggerEvent  callback     = new();
            UnityAction<BaseEventData> functionCall = PressEvent;
            callback.AddListener(functionCall);
            entry.eventID  = EventTriggerType.PointerDown;
            entry.callback = callback;

            events.triggers.Add(entry);

            entry        = new EventTrigger.Entry();
            callback     = new EventTrigger.TriggerEvent();
            functionCall = DragEvent;
            callback.AddListener(functionCall);
            entry.eventID  = EventTriggerType.Drag;
            entry.callback = callback;

            events.triggers.Add(entry);

            entry        = new EventTrigger.Entry();
            callback     = new EventTrigger.TriggerEvent();
            functionCall = ReleaseEvent; //
            callback.AddListener(functionCall);
            entry.eventID  = EventTriggerType.PointerUp;
            entry.callback = callback;

            events.triggers.Add(entry);
        }
    }
}
