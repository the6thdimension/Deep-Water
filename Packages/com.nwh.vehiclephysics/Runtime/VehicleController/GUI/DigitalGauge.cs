// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System.Text;
using UnityEngine;
using UnityEngine.UI;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.VehicleGUI
{
    /// <summary>
    /// Text-based digital gauge for numbers or strings, with an optional progress bar, numeric smoothing and flexible formatting.
    /// Requires a child GameObject named "Readout" (Text), plus an optional "Line" (Image) for the progress bar.
    /// </summary>
    public partial class DigitalGauge : MonoBehaviour
    {
        /// <summary>
        /// Determines whether the gauge displays numerical or textual data.
        /// </summary>
        public enum GaugeType
        {
            /// <summary>
            /// Displays numerical values with formatting and optional smoothing. Use for speed, RPM, temperature, etc.
            /// </summary>
            Numerical,
            /// <summary>
            /// Displays string values directly. Use for gear indicators (R, N, 1, 2, 3) or other text-based displays.
            /// </summary>
            Textual,
        }

        /// <summary>
        /// Format string for numerical values using C# standard numeric format strings.
        /// Examples: "0" = no decimals, "0.0" = one decimal, "0.00" = two decimals, "000" = zero-padded to 3 digits.
        /// </summary>
        [Tooltip("Numerical value formatting.")]
        public string format = "0.0";

        /// <summary>
        /// Numerical reads numericalValue with formatting and smoothing, Textual reads stringValue
        /// as-is (gear indicators and the like).
        /// </summary>
        [Tooltip(
            "Should the stringValue or numericalValue be used. String value is useful for e.g. gear (R, N, 1, 2, 3) and numerical\r\nfor\r\nspeed, RPM or similar.")]
        public GaugeType gaugeType = GaugeType.Numerical;

        /// <summary>
        /// Maximum value for calculating progress bar percentage. Only relevant when showProgressBar is enabled.
        /// For example, set to 8000 for an RPM gauge that goes to 8000 RPM.
        /// </summary>
        [Tooltip("Maximum value that the gauge can display. Only used if showProgressBar enabled.")]
        public float maxValue;

        /// <summary>
        /// Smoothing on numerical transitions, 0 for instant and 1 for the heaviest damping.
        /// 0.3-0.7 keeps a speed or RPM readout from jumping.
        /// </summary>
        [Range(0, 1)]
        [Tooltip("Time over which the numerical value will be smoothed.")]
        public float numericalSmoothing = 0.5f;

        /// <summary>
        /// Value shown in Numerical mode, run through format and numericalSmoothing.
        /// </summary>
        [Tooltip("Numerical value that will be displayed on the gauge.")]
        public float numericalValue;

        /// <summary>
        /// Fills a horizontal line with numericalValue over maxValue. Needs a child named "Line"
        /// carrying an Image, and Numerical mode; Start forces it off in Textual mode.
        /// </summary>
        [Tooltip("Should the progress line/bar be displayed for better visualization?")]
        public bool showProgressBar;

        /// <summary>
        /// Value shown in Textual mode, with no formatting or smoothing.
        /// </summary>
        [Tooltip("String value that will be displayed on the gauge.")]
        public string stringValue;

        /// <summary>
        /// Unit appended after the value ("km/h", "RPM", "°C"), separated by a space.
        /// </summary>
        [Tooltip("Unit displayed after the value, e.g., km/h.")]
        public string unit;

        private float         _fullLineWidth;
        private Image         _line;
        private float         _displayedNumericalValue;
        private float         _prevNumericalValue;
        private Text          _readout;
        private StringBuilder _stringBuilder;
        private string        _cachedFormat;
        private string        _cachedFormatString;
        private string        _cachedText;


        private void Start()
        {
            Transform readoutTransform = transform.Find("Readout");
            if (readoutTransform)
            {
                _readout = readoutTransform.gameObject.GetComponent<Text>();
            }

            Transform lineTransform = transform.Find("Line");
            if (lineTransform)
            {
                _line = lineTransform.gameObject.GetComponent<Image>();
            }

            // No numeric value to fill against in Textual mode.
            if (gaugeType == GaugeType.Textual)
            {
                showProgressBar = false;
            }

            // Authored width is the 100% reference for the bar.
            if (_line)
            {
                _fullLineWidth = _line.rectTransform.sizeDelta.x;
            }

            _stringBuilder = new StringBuilder();
            _cachedFormat = format;
            _cachedFormatString = "{0:" + format + "}";
        }


        private void Update()
        {
            if (gaugeType == GaugeType.Numerical)
            {
                if (_cachedFormat != format)
                {
                    _cachedFormat       = format;
                    _cachedFormatString = "{0:" + format + "}";
                }

                // Preserve the authored response at 60 FPS, then convert that per-frame blend to an elapsed-time
                // blend. The exact maximum is clamped so it remains heavily damped without becoming stationary.
                float smoothing = Mathf.Min(Mathf.Clamp01(numericalSmoothing), 0.99f);
                float perFrameBlend = Mathf.SmoothStep(0f, 1f, 1.01f - smoothing);
                float blend = 1f - Mathf.Pow(1f - perFrameBlend, Mathf.Max(Time.deltaTime, 0f) * 60f);
                _displayedNumericalValue = Mathf.Lerp(_prevNumericalValue, numericalValue, blend);
                _prevNumericalValue = _displayedNumericalValue;
            }

            if (_readout)
            {
                _stringBuilder.Clear();
                if (gaugeType == GaugeType.Numerical)
                {
                    _stringBuilder.AppendFormat(_cachedFormatString, _displayedNumericalValue);
                }
                else
                {
                    _stringBuilder.Append(stringValue);
                }

                if (!string.IsNullOrEmpty(unit))
                {
                    _stringBuilder.Append(' ');
                    _stringBuilder.Append(unit);
                }

                string newText = _stringBuilder.ToString();
                if (newText != _cachedText)
                {
                    _readout.text = newText;
                    _cachedText = newText;
                }
            }

            if (_line && showProgressBar)
            {
                float percentage = maxValue > Mathf.Epsilon ? Mathf.Clamp01(_displayedNumericalValue / maxValue) : 0f;
                _line.rectTransform.sizeDelta =
                    new Vector2(percentage * _fullLineWidth, _line.rectTransform.sizeDelta.y);
            }
        }
    }
}

#if UNITY_EDITOR

namespace NWH.VehiclePhysics2.VehicleGUI
{
    [CustomEditor(typeof(DigitalGauge))]
    [CanEditMultipleObjects]
    public partial class DigitalGaugeEditor : VehiclePhysicsNUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            if (drawer.Field("gaugeType").enumValueIndex == 0)
            {
                drawer.Field("numericalValue");
                drawer.Field("format");
                drawer.Field("numericalSmoothing");
                if (drawer.Field("showProgressBar").boolValue)
                {
                    drawer.Field("maxValue");
                }
            }
            else
            {
                drawer.Field("stringValue");
            }

            drawer.Field("unit");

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
