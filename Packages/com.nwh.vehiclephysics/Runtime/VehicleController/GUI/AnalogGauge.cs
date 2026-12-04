// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.VehicleGUI
{
    /// <summary>
    /// Analog gauge that displays a value by rotating a needle GameObject, like a speedometer or tachometer.
    /// Requires a child GameObject named "Needle".
    /// </summary>
    public partial class AnalogGauge : MonoBehaviour
    {
        /// <summary>
        /// Angle of the needle (in degrees, Z-axis rotation) at the maximum value.
        /// Use lockAtEnd in play mode to visually position and determine the correct angle.
        /// </summary>
        [Tooltip(
            "angle of the needle at the highest value. You can use lock at end option to adjust this value while in play mode.")]
        public float endAngle = 330;

        /// <summary>
        /// Pins the needle at endAngle for calibration. Play mode only.
        /// </summary>
        [Tooltip("Locks the needle position at the end angle (play mode only).")]
        public bool lockAtEnd;

        /// <summary>
        /// Pins the needle at startAngle for calibration. Play mode only.
        /// </summary>
        [Tooltip("Locks the needle position at the start angle (play mode only).")]
        public bool lockAtStart;

        /// <summary>
        /// Value at the end of needle travel. Value is clamped to it.
        /// </summary>
        [Tooltip("Value at the end of needle travel, at the end angle.")]
        public float maxValue;

        /// <summary>
        /// Needle smoothing. 0 is instant, 1 is the slowest the needle can move.
        /// </summary>
        [Range(0, 1)]
        [Tooltip(
            "    Smooths the travel of the needle making it more inert, as if actually had some mass and resistance.")]
        public float needleSmoothing;

        /// <summary>
        /// Angle of the needle (in degrees, Z-axis rotation) at the minimum value (typically zero).
        /// Use lockAtStart in play mode to visually position and determine the correct angle.
        /// </summary>
        [Tooltip(
            "angle of the needle at the lowest value. You can use lock at start option to adjust this value while in play mode.")]
        public float startAngle = 574;

        private float      _angle;
        private float      _currentValue;
        private GameObject _needle;
        private float      _percent;
        private float      _prevAngle;

        /// <summary>
        /// Displayed value, clamped to 0..maxValue.
        /// </summary>
        public float Value
        {
            get { return _currentValue; }
            set { _currentValue = Mathf.Clamp(value, 0, maxValue); }
        }


        private void Awake()
        {
            Transform needleTransform = transform.Find("Needle");
            if (needleTransform)
            {
                _needle = needleTransform.gameObject;
            }
            else
            {
                Debug.LogWarning("AnalogGauge requires a child GameObject named 'Needle'. Disabling.", this);
                enabled = false;
            }
        }


        private void Start()
        {
            _angle = startAngle;
        }


        private void Update()
        {
            if (!_needle)
            {
                return;
            }

            _percent   = maxValue > Mathf.Epsilon ? Mathf.Clamp01(_currentValue / maxValue) : 0f;
            _prevAngle = _angle;
            float targetAngle = startAngle + (endAngle - startAngle) * _percent;
            // Retention is authored per frame at 60 FPS and re-exponentiated to the real dt, so smoothing
            // is frame-rate independent. Capped below 1 so needleSmoothing=1 stays slow instead of freezing.
            float perFrameRetention = Mathf.Min(Mathf.Clamp01(needleSmoothing), 0.99f);
            float retention = Mathf.Pow(perFrameRetention, Mathf.Max(Time.deltaTime, 0f) * 60f);
            _angle = Mathf.Lerp(targetAngle, _prevAngle, retention);

            if (lockAtEnd)
            {
                _angle = endAngle;
            }

            if (lockAtStart)
            {
                _angle = startAngle;
            }

            Transform t            = _needle.transform;
            Vector3   currentAngle = t.localEulerAngles;
            t.localEulerAngles = new Vector3(currentAngle.x, currentAngle.y, _angle);
        }
    }
}

#if UNITY_EDITOR

namespace NWH.VehiclePhysics2.VehicleGUI
{
    [CustomEditor(typeof(AnalogGauge))]
    [CanEditMultipleObjects]
    public partial class AnalogGaugeEditor : VehiclePhysicsNUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            drawer.Field("maxValue");
            drawer.Field("startAngle");
            drawer.Field("endAngle");
            drawer.Field("needleSmoothing");
            drawer.Field("lockAtStart");
            drawer.Field("lockAtEnd");
            drawer.Info("LockAtStart and LockAtEnd only work in play mode.");

            drawer.EndEditor(this);
            return true;
        }


        public override bool UseDefaultMargins()
        {
            return false;
        }
    }
}

#endif
