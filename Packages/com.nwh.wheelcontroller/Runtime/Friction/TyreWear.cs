// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System.Collections;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.WheelController3D
{
    /// <summary>
    /// Wears the tire down from longitudinal slip, lateral slip and load, and scales
    /// StandardFriction.grip by the result. Wear runs 0 (new) to 1 (worn out), where the tire has
    /// lost maxGripReduction of its original grip. Recalculated on a coroutine every updateRate.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(StandardFriction), typeof(WheelController))]
    public class TyreWear : MonoBehaviour
    {
        /// <summary>
        /// Weight factor for lateral (cornering) slip contribution to wear.
        /// Higher values make cornering and drifting wear tires faster.
        /// </summary>
        /// <remarks>
        /// 0.5-0.8 forgiving, 0.8-1.2 balanced (default 1.0), 1.2-1.8 drift/sim racing.
        /// </remarks>
        [Tooltip("Wear coefficient for lateral slip.")]
        public float lateralSlipWearContribution = 1f;

        /// <summary>
        /// Weight factor for tire load contribution to wear.
        /// Higher values make heavily loaded tires (during braking/cornering) wear faster.
        /// </summary>
        /// <remarks>
        /// Heavy or high-downforce vehicles wear faster as this rises.
        /// 0.6-0.9 low load sensitivity, 0.9-1.1 balanced (default 1.0), 1.1-1.5 high.
        /// </remarks>
        [Tooltip("The effect of the load on the tire wear.")]
        public float loadWearContribution = 1f;

        /// <summary>
        /// Weight factor for longitudinal (accel/brake) slip contribution to wear.
        /// Higher values make wheelspin and lock-ups wear tires faster.
        /// </summary>
        /// <remarks>
        /// Covers wheelspin and lock-ups. 0.5-0.8 forgiving, 0.8-1.2 balanced (default 1.0),
        /// 1.2-1.8 makes launch and brake management matter.
        /// </remarks>
        [Tooltip("Wear coefficient for longitudinal slip.")]
        public float longitudinalSlipWearContribution = 1f;

        /// <summary>
        /// Maximum grip reduction at 100% wear (0-1 range).
        /// At full wear, grip is reduced by this fraction of the original value.
        /// </summary>
        /// <remarks>
        /// 0.4 leaves a fully worn tire with 60% of its grip.
        /// 0.2-0.3 mild, 0.3-0.5 realistic (default 0.4), 0.5-0.7 severe.
        /// </remarks>
        [Tooltip("Fraction of grip lost at 100% wear. 0.4 = a fully worn tire retains 60% of its original grip.")]
        public float maxGripReduction = 0.4f;

        /// <summary>
        /// Seconds between wear recalculations. Lower is more responsive at a small CPU cost.
        /// Default 0.1s; 0.2-0.5s on low-end hardware, 0.05s for tighter feedback.
        /// </summary>
        [Range(0.01f, 0.5f)]
        [Tooltip("Coroutine update frequency in seconds.")]
        public float updateRate = 0.1f;

        /// <summary>
        /// Current tire wear: 0 = new, 1 = worn out. Read it for a wear readout or pit strategy,
        /// set it back to 0 to model a tire change.
        /// </summary>
        [Range(0f, 1f)]
        [Tooltip("Current tire wear. 0 = no wear, 1 = fully worn.")]
        public float wear;

        /// <summary>
        /// Unitless multiplier on all wear. Size it to race length: 0.001-0.005 for multi-hour,
        /// 0.005-0.02 for 30-60 min (default 0.01), 0.02-0.1 for short races.
        /// </summary>
        [Tooltip("Wear rate coefficient. Unitless.")]
        public float wearRate = 0.01f;

        private StandardFriction _friction;
        private Vector2          _initGrip;
        private Vector2          _lastWrittenGrip;
        private bool             _gripApplied;
        private Coroutine        _tyreWearCoroutine;
        private WheelController _wc;
        private float            _loadTimeIntegral;
        private float            _groundedTime;


        private void Awake()
        {
            _wc = GetComponent<WheelController>();
            _friction = GetComponent<StandardFriction>();

            if (_wc == null || _friction == null)
            {
                Debug.LogError($"{nameof(TyreWear)} requires WheelController and StandardFriction.", this);
                enabled = false;
                return;
            }

            _initGrip = _friction.grip;
        }


        private void OnEnable()
        {
            if (_wc == null || _friction == null)
            {
                return;
            }

            _tyreWearCoroutine = StartCoroutine(TyreWearCoroutine());
        }


        private void OnDisable()
        {
            if (_tyreWearCoroutine != null)
            {
                StopCoroutine(_tyreWearCoroutine);
                _tyreWearCoroutine = null;
            }

            RestoreGrip();
        }


        // Hands grip back so disabling the component is reversible instead of freezing the worn value.
        private void RestoreGrip()
        {
            if (!_gripApplied || _friction == null) return;
            _friction.grip = _initGrip;
            _gripApplied = false;
        }


        // Load is rewritten every substep while the wear coroutine resumes on a frame boundary, so the
        // window weight is a grounded-time mean rather than one sample.
        private void FixedUpdate()
        {
            if (_wc == null || !_wc.isGrounded) return;

            float dt = Time.fixedDeltaTime;
            _loadTimeIntegral += _wc.load * dt;
            _groundedTime     += dt;
        }


        private IEnumerator TyreWearCoroutine()
        {
            // Only paces the polling; the slip integral carries its own time so wear no longer
            // depends on updateRate or frame rate.
            float step = updateRate;
            WaitForSeconds wait = new WaitForSeconds(step);

            // StandardFriction keeps accumulating while this component is off, so discard the
            // backlog instead of banking it as one wear step.
            if (_friction != null)
            {
                _friction.slipTimeIntegral = Vector2.zero;
            }

            _loadTimeIntegral = 0f;
            _groundedTime     = 0f;

            while (true)
            {
                if (_friction == null || _wc == null || !_wc.initialized || _wc.targetRigidbody == null)
                {
                    if (_friction != null)
                    {
                        _friction.slipTimeIntegral = Vector2.zero;
                    }

                    _loadTimeIntegral = 0f;
                    _groundedTime     = 0f;

                    yield return wait;
                    continue;
                }

                // Slip integral covers only grounded substeps and is zero on a held wheel, so no
                // chassis-speed gate: a stationary burnout or a lock-up to a standstill wears the
                // tyre, which is what body velocity missed.
                Vector2 slipIntegral = _friction.slipTimeIntegral;
                _friction.slipTimeIntegral = Vector2.zero;

                float meanLoad    = _groundedTime > 0f ? _loadTimeIntegral / _groundedTime : 0f;
                _loadTimeIntegral = 0f;
                _groundedTime     = 0f;

                // loadRating divides here. Same floor StandardFriction applies - OnValidate only
                // clamps it in the editor, and only when the wheel has a target Rigidbody.
                float loadRating = _wc.loadRating > 0.1f ? _wc.loadRating : 0.1f;
                float loadFactor = WheelMathUtility.Clamp01(meanLoad / loadRating) * loadWearContribution;
                float lngWear    = slipIntegral.x * longitudinalSlipWearContribution;
                float latWear    = slipIntegral.y * lateralSlipWearContribution;
                float increment  = (lngWear + latWear) * loadFactor * wearRate;
                // Rejects NaN as well as zero: Clamp01 is branch-ordered and passes NaN straight
                // through, and there is no way back out of a NaN wear value.
                if (increment > 0f) wear = WheelMathUtility.Clamp01(wear + increment);

                // grip is a shared public field. While this component has not applied wear the
                // current value is the baseline, and an external write re-baselines rather than
                // being stamped over with the Awake snapshot.
                if (!_gripApplied || _friction.grip != _lastWrittenGrip)
                {
                    _initGrip = _friction.grip;
                    _gripApplied = false;
                }

                float currentWear = WheelMathUtility.Clamp01(wear);
                if (currentWear > 0f)
                {
                    // maxGripReduction is a fraction of the original grip, so a worn tire keeps
                    // (1 - wear * reduction) of it.
                    float retainedGrip = 1f - currentWear * WheelMathUtility.Clamp01(maxGripReduction);
                    _lastWrittenGrip.x = _initGrip.x * retainedGrip;
                    _lastWrittenGrip.y = _initGrip.y * retainedGrip;
                    _friction.grip = _lastWrittenGrip;
                    _gripApplied = true;
                }
                else
                {
                    RestoreGrip();
                }

                yield return wait;

                if (step != updateRate)
                {
                    step = updateRate;
                    wait = new WaitForSeconds(step);
                }
            }
        }
    }
}

#if UNITY_EDITOR
namespace NWH.WheelController3D
{
    /// <summary>
    /// Editor for TyreWear.
    /// </summary>
    [CustomEditor(typeof(TyreWear))]
    [CanEditMultipleObjects]
    public class TyreWearEditor : WheelController3DNUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            drawer.FloatSlider("wear", 0f, 1f, "New", "Worn");
            drawer.Field("wearRate");
            drawer.Field("maxGripReduction");
            drawer.Field("loadWearContribution");
            drawer.Field("lateralSlipWearContribution");
            drawer.Field("longitudinalSlipWearContribution");
            drawer.FloatSlider("updateRate", 0.01f, 0.5f, "Fast", "Slow");

            drawer.EndEditor(this);
            return true;
        }
    }
}
#endif
