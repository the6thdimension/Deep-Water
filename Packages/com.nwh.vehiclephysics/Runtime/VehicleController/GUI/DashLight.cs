// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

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
    /// Dashboard warning light driven off a UI Image. Hold time plus fade on the falling edge
    /// keeps intermittent signals from flickering.
    /// </summary>
    [RequireComponent(typeof(Image))]
    public partial class DashLight : MonoBehaviour
    {
        /// <summary>
        /// Fade-out duration in seconds once holdTime expires. 0 turns the light off instantly.
        /// </summary>
        [Tooltip(
            "Time it takes for the light to turn off, once Hold Time expires. Imitates dash lights that use conventional bulbs.")]
        public float fadeTime = 0.5f;

        /// <summary>
        /// Seconds to keep the light lit after Active goes false. Stops per-frame signals such as
        /// ABS or TCS from flickering.
        /// </summary>
        [Tooltip(
            "Time it takes for the light to start turning off after the state has changed. Useful to remove flicker from signals that are not persistent but rather change on frame-to-frame basis, e.g. ABS and TCS. ")]
        public float holdTime = 0.2f;

        /// <summary>
        /// Image color when the light is inactive. Typically black or a dark version of the icon color.
        /// </summary>
        [Tooltip("Color of the ''Image'' when the light is off. Black by default.")]
        public Color offColor = Color.black;

        /// <summary>
        /// Image color when the light is active. Typically white or the characteristic color of the indicator (red, yellow, green, etc.).
        /// </summary>
        [Tooltip("Color of the ''Image'' when the light is on. White by default.")]
        public Color onColor = Color.white;

        private bool  _active;
        private float _fadeOutTimer;
        private Image _icon;
        private bool  _wasActive;

        /// <summary>
        /// Active state. True lights up immediately, false starts the hold and fade-out sequence.
        /// </summary>
        public bool Active
        {
            get { return _active; }
            set
            {
                _wasActive = _active;
                _active    = value;

                if (!_active && _wasActive)
                {
                    if (_fadeOutTimer < 0)
                    {
                        _fadeOutTimer = 0;
                    }
                }
                else if (_active && !_wasActive && _icon != null)
                {
                    // Cancel any hold/fade left over from the previous falling edge.
                    _fadeOutTimer = -1f;
                    _icon.color   = onColor;
                }
            }
        }


        private void Start()
        {
            _active     = false;
            _icon       = GetComponent<Image>();
            _icon.color = offColor;

            _fadeOutTimer = -1f;
        }


        private void Update()
        {
            if (_fadeOutTimer >= 0f)
            {
                if (_fadeOutTimer < holdTime)
                {
                    _icon.color = onColor;
                }
                else if (fadeTime > 0f)
                {
                    _icon.color = Color.Lerp(onColor, offColor, (_fadeOutTimer - holdTime) / fadeTime);
                }
                else
                {
                    _icon.color = offColor;
                }

                _fadeOutTimer += Time.deltaTime;
                if (_fadeOutTimer > fadeTime + holdTime)
                {
                    _fadeOutTimer = -1f;
                    _icon.color   = offColor; // land exactly on off, the lerp above stops one frame short
                }
            }
        }
    }
}

#if UNITY_EDITOR

namespace NWH.VehiclePhysics2.VehicleGUI
{
    [CustomEditor(typeof(DashLight))]
    [CanEditMultipleObjects]
    public partial class DashLightEditor : VehiclePhysicsNUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            drawer.Field("onColor");
            drawer.Field("offColor");
            drawer.Field("fadeTime");
            drawer.Field("holdTime");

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