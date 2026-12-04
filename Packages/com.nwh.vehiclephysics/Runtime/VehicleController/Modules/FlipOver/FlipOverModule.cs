// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using System.Collections;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules.FlipOver
{
    /// <summary>
    /// Detects and corrects vehicle rollovers via automatic or manual recovery.
    /// Instant mode teleports upright immediately; Gradual mode uses physics-based rotation.
    /// Only activates when angle exceeds threshold, velocity is low, and the check interval comes around.
    /// </summary>
    [Serializable]
    public partial class FlipOverModule : VehicleComponent
    {
        /// <summary>
        /// Defines when the flip-over recovery is activated.
        /// </summary>
        public enum FlipOverActivation
        {
            /// <summary>
            /// Requires player input to initiate recovery.
            /// </summary>
            Manual,

            /// <summary>
            /// Automatically initiates recovery when flip-over is detected.
            /// </summary>
            Automatic,
        }

        /// <summary>
        /// Defines how the vehicle is recovered from a flipped state.
        /// </summary>
        public enum FlipOverType
        {
            /// <summary>
            /// Smoothly rotates the vehicle using physics over time.
            /// </summary>
            Gradual,

            /// <summary>
            /// Immediately teleports the vehicle to upright orientation.
            /// </summary>
            Instant,
        }

        /// <summary>
        /// Minimum angle from upright position (in degrees) required to trigger flip detection.
        /// </summary>
        /// <remarks>
        /// Angle between the vehicle up vector and the opposite of gravity. Low values catch a
        /// rollover early but also fire on steep banking, hillclimbs and two-wheel driving.
        /// 45-60° is aggressive, 70-80° balanced, 90-120° only fires when clearly inverted; use
        /// 80-90° off-road and 100-120° for stunt vehicles.
        /// </remarks>
        [Tooltip("Minimum angle that the vehicle needs to be at for it to be detected as flipped over.")]
        public float allowedAngle = 70f;

        /// <summary>
        /// Determines when flip-over recovery is activated.
        /// </summary>
        /// <remarks>
        /// - <b>Manual</b>: Player must press the flip-over input ('M' with the shipped keyboard providers) to recover
        /// - <b>Automatic</b>: Recovery begins automatically after timeout when flipped
        /// </remarks>
        public FlipOverActivation flipOverActivation = FlipOverActivation.Manual;

        /// <summary>
        /// Gradual flip animation duration in seconds. Only for Gradual mode.
        /// 2-3s: quick (arcade), 4-6s: balanced (default: 5), 7-10s: realistic (sim).
        /// </summary>
        [Tooltip("How long the flip over process will take if using gradual flip over.")]
        public float flipOverDuration = 5f;

        /// <summary>
        /// Instant: teleport upright immediately (arcade). Gradual: smooth physics rotation (sim).
        /// </summary>
        [Tooltip("Determines how the vehicle will be flipped over.")]
        public FlipOverType flipOverType = FlipOverType.Instant;

        /// <summary>
        /// True when angle > allowedAngle and both speeds are below their detection thresholds.
        /// Can be used to display UI prompts or trigger other systems.
        /// </summary>
        [Tooltip("Is the vehicle flipped over?")]
        public bool flippedOver;

        /// <summary>
        /// Vertical offset (m) added during Instant flip to prevent ground clipping.
        /// Small vehicles: 0.5-1m. Standard cars: 1-2m (default: 1). Large vehicles: 2-3m.
        /// Set to ~half vehicle height. Not used for Gradual mode.
        /// </summary>
        [Tooltip(
            "If using instant (not gradual) flip over this value will be applied to the transform.y position to prevent rotating\r\nthe object to a position that is underground.")]
        public float instantFlipOverVerticalOffset = 1f;

        /// <summary>
        /// Linear speed threshold (m/s) for flip detection. Tested against the full velocity magnitude,
        /// so a vehicle sliding sideways or falling does not pass.
        /// 0.2-0.5: strict (sim), 0.6-1.0: balanced (default: 0.6), 1.5-3.0: lenient (arcade).
        /// </summary>
        [Tooltip("Flip over detection will be disabled if speed is above this value [m/s].")]
        public float maxDetectionSpeed = 0.6f;

        /// <summary>
        /// Angular speed threshold (rad/s) for flip detection. The vehicle must be rotating slower
        /// than this to be considered settled. 0.6 rad/s is about 34 deg/s.
        /// </summary>
        [Tooltip("Flip over detection will be disabled if angular velocity is above this value [rad/s].")]
        public float maxDetectionAngularSpeed = 0.6f;

        /// <summary>
        /// Interval between flip over checks, in seconds.
        /// </summary>
        /// <remarks>
        /// Detection lags the vehicle settling by up to one interval, which leaves the player room to
        /// self-recover, and it doubles as the cooldown on manual activation so the flip input cannot
        /// be spammed. <see cref="flippedOver"/> only refreshes once per interval, so a UI prompt
        /// reacts no faster. 0.5-1 s is arcade-quick, 1.5-3 s balanced, 3-5 s sim.
        /// </remarks>
        [Tooltip("Interval between flip over checks and the minimum spacing between recovery attempts [s].")]
        public float timeout = 1f;

        private bool _flipOverInProgress;
        private Coroutine _flipOverCheckCoroutine;
        private Coroutine _flipOverGradualCoroutine;
        private RigidbodyConstraints _initConstraints;
        private float _initialDrag;
        private float _initialAngularDrag;
        private bool _rigidbodyStateStored;


        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                _flipOverCheckCoroutine = vehicleController.StartCoroutine(FlipOverCheckCoroutine());
                return true;
            }

            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                if (_flipOverCheckCoroutine != null)
                {
                    vehicleController.StopCoroutine(_flipOverCheckCoroutine);
                    _flipOverCheckCoroutine = null;
                }

                if (_flipOverGradualCoroutine != null)
                {
                    vehicleController.StopCoroutine(_flipOverGradualCoroutine);
                    _flipOverGradualCoroutine = null;
                }

                RestoreRigidbodyState();
                return true;
            }

            return false;
        }


        // Puts the rigidbody back to the constraints and damping it had before the gradual flip. Safe to call repeatedly.
        private void RestoreRigidbodyState()
        {
            if (!_rigidbodyStateStored)
            {
                return;
            }

            _rigidbodyStateStored = false;
            _flipOverInProgress   = false;

            if (vehicleController == null || vehicleController.vehicleRigidbody == null)
            {
                return;
            }

            vehicleController.vehicleRigidbody.constraints    = _initConstraints;
            vehicleController.vehicleRigidbody.linearDamping  = _initialDrag;
            vehicleController.vehicleRigidbody.angularDamping = _initialAngularDrag;
        }


        /// <summary>
        /// Coroutine that checks vehicle orientation and starts recovery when needed.
        /// </summary>
        /// <returns>Coroutine enumerator for Unity's coroutine system.</returns>
        /// <remarks>
        /// One pass every <see cref="timeout"/> seconds: angle against gravity, linear speed under
        /// <see cref="maxDetectionSpeed"/>, angular speed under <see cref="maxDetectionAngularSpeed"/>,
        /// plus the flip input in Manual mode. Instant recovery waits a second afterwards, gradual
        /// hands off to <see cref="FlipOverGraduallyCoroutine"/>. The input state is cleared after each
        /// check so a held button does not buffer into the next one.
        /// </remarks>
        private IEnumerator FlipOverCheckCoroutine()
        {
            while (true)
            {
                float vehicleAngle = Vector3.Angle(vehicleController.transform.up, -Physics.gravity.normalized);
                flippedOver = vehicleController.VelocityMagnitude < maxDetectionSpeed
                              && vehicleController.AngularVelocityMagnitude < maxDetectionAngularSpeed
                              && vehicleAngle > allowedAngle;

                if (!_flipOverInProgress && flippedOver
                                         && ((vehicleController.input.FlipOver &&
                                              flipOverActivation == FlipOverActivation.Manual) ||
                                             flipOverActivation == FlipOverActivation.Automatic))
                {
                    if (flipOverType == FlipOverType.Gradual)
                    {
                        #if NVP2_DEBUG
                        Debug.Log("Flipping over gradually.");
                        #endif
                        if (_flipOverGradualCoroutine != null)
                        {
                            vehicleController.StopCoroutine(_flipOverGradualCoroutine);
                        }

                        _flipOverGradualCoroutine = vehicleController.StartCoroutine(FlipOverGraduallyCoroutine());
                    }
                    else
                    {
                        #if NVP2_DEBUG
                        Debug.Log("Flipping over instantly.");
                        #endif
                        FlipOverInstantly();
                        yield return new WaitForSeconds(1);
                    }
                }

                vehicleController.input.FlipOver = false;

                yield return new WaitForSeconds(timeout);
            }
        }


        /// <summary>
        /// Coroutine that performs smooth, physics-based vehicle recovery over time.
        /// </summary>
        /// <returns>Coroutine enumerator for Unity's coroutine system.</returns>
        /// <remarks>
        /// Slerps to upright over <see cref="flipOverDuration"/> with X/Z position frozen and both
        /// damping values raised to 30, then restores constraints and damping over one second.
        /// Target picking: nose-down or nose-up (forward dot up &gt;= 0.7) rolls the old up vector in as
        /// the new forward, otherwise the current forward is kept and the body rotates about it.
        /// The 20-second loop timeout is a safety net; normal recovery ends at flipOverDuration.
        /// </remarks>
        private IEnumerator FlipOverGraduallyCoroutine()
        {
            float      timer        = 0;
            Quaternion initRotation = vehicleController.transform.rotation;
            Quaternion targetRotation = Mathf.Abs(Vector3.Dot(vehicleController.transform.forward, Vector3.up)) < 0.7f
                                            ? Quaternion.LookRotation(vehicleController.transform.forward, Vector3.up)
                                            : Quaternion.LookRotation(vehicleController.transform.up,      Vector3.up);

            // Kept inside the loop timeout so the rotation always completes and the constraints always come back.
            // Floored at one physics step so a shorter duration still gets an interpolation pass.
            float duration = flipOverDuration > 0f ? Mathf.Min(flipOverDuration, 19f) : 0.1f;
            duration = Mathf.Max(duration, Time.fixedDeltaTime);

            if (!_rigidbodyStateStored)
            {
                _initConstraints      = vehicleController.vehicleRigidbody.constraints;
                _initialDrag          = vehicleController.vehicleRigidbody.linearDamping;
                _initialAngularDrag   = vehicleController.vehicleRigidbody.angularDamping;
                _rigidbodyStateStored = true;
            }

            vehicleController.vehicleRigidbody.linearDamping  = 30f;
            vehicleController.vehicleRigidbody.angularDamping = 30f;

            while (timer < 20f)
            {
                float progress = timer / duration;
                if (progress > 1f)
                {
                    break;
                }

                vehicleController.vehicleRigidbody.constraints =
                    _initConstraints | RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ;
                vehicleController.vehicleRigidbody.MoveRotation(
                    Quaternion.Slerp(initRotation, targetRotation, progress));
                _flipOverInProgress = true;

                timer += Time.fixedDeltaTime;
                yield return new WaitForFixedUpdate();
            }

            // The loop leaves before writing progress 1, so land the endpoint on every exit path.
            vehicleController.vehicleRigidbody.MoveRotation(targetRotation);

            vehicleController.vehicleRigidbody.constraints = _initConstraints;
            _flipOverInProgress                            = false;

            timer = 0f;
            while (timer < 1f)
            {
                vehicleController.vehicleRigidbody.linearDamping  = Mathf.Lerp(30f, _initialDrag,        timer);
                vehicleController.vehicleRigidbody.angularDamping = Mathf.Lerp(30f, _initialAngularDrag, timer);

                timer += Time.fixedDeltaTime;
                yield return new WaitForFixedUpdate();
            }

            RestoreRigidbodyState();
            _flipOverGradualCoroutine = null;

            yield return null;
        }


        /// <summary>
        /// Immediately reorients the vehicle to an upright position.
        /// </summary>
        /// <remarks>
        /// Same target picking as the gradual path: nose-down or nose-up (forward dot up &gt;= 0.7)
        /// rolls the old up vector in as the new forward, otherwise the current forward is kept.
        /// Applied through Rigidbody.MoveRotation and MovePosition, in one frame, with
        /// <see cref="instantFlipOverVerticalOffset"/> added on Y so the body does not land in the
        /// terrain.
        /// </remarks>
        private void FlipOverInstantly()
        {
            Quaternion targetRotation = Mathf.Abs(Vector3.Dot(vehicleController.transform.forward, Vector3.up)) < 0.7f
                                            ? Quaternion.LookRotation(vehicleController.transform.forward, Vector3.up)
                                            : Quaternion.LookRotation(vehicleController.transform.up,      Vector3.up);
            vehicleController.vehicleRigidbody.MoveRotation(targetRotation);
            vehicleController.vehicleRigidbody.MovePosition(vehicleController.transform.position +
                                                            Vector3.up * instantFlipOverVerticalOffset);
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Modules.FlipOver
{
    [CustomPropertyDrawer(typeof(FlipOverModule))]
    public partial class FlipOverModuleDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Field("flipOverActivation");
            drawer.Field("flipOverType");
            drawer.Field("flipOverDuration", true, "s");
            drawer.Field("instantFlipOverVerticalOffset");
            drawer.Field("timeout");
            drawer.Field("allowedAngle");
            drawer.Field("maxDetectionSpeed",        true, "m/s");
            drawer.Field("maxDetectionAngularSpeed", true, "rad/s");
            drawer.Field("flippedOver", false);

            drawer.EndProperty();
            return true;
        }
    }
}
#endif
