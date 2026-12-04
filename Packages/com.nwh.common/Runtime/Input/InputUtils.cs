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

#endregion

namespace NWH.Common.Input
{
    /// <summary>
    /// Utility methods for safe input retrieval with automatic fallback to default keys.
    /// Prevents errors when Input Manager bindings are missing.
    /// </summary>
    public class InputUtils
    {
        private static readonly HashSet<string> _missingBindings = new();
        private static readonly HashSet<string> _warnedBindings = new();
        private static bool _legacyInputUnavailable;
        private static bool _legacyInputWarningShown;


        // Domain reload can be disabled in the Editor; reset the warning latch at the start of each play session.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _missingBindings.Clear();
            _warnedBindings.Clear();
            _legacyInputUnavailable = false;
            _legacyInputWarningShown = false;
        }


        /// <summary>
        /// Attempts to retrieve button state from Input Manager, falls back to KeyCode if binding is missing.
        /// </summary>
        /// <param name="buttonName">Input Manager button name to query.</param>
        /// <param name="altKey">Fallback KeyCode to use if binding is missing.</param>
        /// <param name="showWarning">Display warning message when falling back to default key.</param>
        /// <returns>True if button is currently held down.</returns>
        public static bool TryGetButton(string buttonName, KeyCode altKey, bool showWarning = true)
        {
            if (_legacyInputUnavailable)
            {
                WarnLegacyInputUnavailable(showWarning);
                return false;
            }

            if (_missingBindings.Contains(buttonName))
            {
                return TryGetFallbackKey(buttonName, altKey, false, showWarning);
            }

            try
            {
                return UnityEngine.Input.GetButton(buttonName);
            }
            catch (InvalidOperationException)
            {
                _legacyInputUnavailable = true;
                WarnLegacyInputUnavailable(showWarning);
                return false;
            }
            catch
            {
                _missingBindings.Add(buttonName);
                return TryGetFallbackKey(buttonName, altKey, false, showWarning);
            }
        }


        /// <summary>
        /// Attempts to retrieve button press from Input Manager, falls back to KeyCode if binding is missing.
        /// </summary>
        /// <param name="buttonName">Input Manager button name to query.</param>
        /// <param name="altKey">Fallback KeyCode to use if binding is missing.</param>
        /// <param name="showWarning">Display warning message when falling back to default key.</param>
        /// <returns>True on the frame the button was pressed.</returns>
        public static bool TryGetButtonDown(string buttonName, KeyCode altKey, bool showWarning = true)
        {
            if (_legacyInputUnavailable)
            {
                WarnLegacyInputUnavailable(showWarning);
                return false;
            }

            if (_missingBindings.Contains(buttonName))
            {
                return TryGetFallbackKey(buttonName, altKey, true, showWarning);
            }

            try
            {
                return UnityEngine.Input.GetButtonDown(buttonName);
            }
            catch (InvalidOperationException)
            {
                _legacyInputUnavailable = true;
                WarnLegacyInputUnavailable(showWarning);
                return false;
            }
            catch
            {
                _missingBindings.Add(buttonName);
                return TryGetFallbackKey(buttonName, altKey, true, showWarning);
            }
        }


        /// <summary>
        /// Attempts to retrieve axis value from Input Manager, returns 0 if binding is missing.
        /// </summary>
        /// <param name="axisName">Input Manager axis name to query.</param>
        /// <param name="showWarning">Display warning message when axis is missing.</param>
        /// <returns>Axis value between -1 and 1, or 0 if binding is missing.</returns>
        public static float TryGetAxis(string axisName, bool showWarning = true)
        {
            if (_legacyInputUnavailable)
            {
                WarnLegacyInputUnavailable(showWarning);
                return 0f;
            }

            if (_missingBindings.Contains(axisName))
            {
                WarnMissingBinding(axisName, false, showWarning);
                return 0f;
            }

            try
            {
                return UnityEngine.Input.GetAxis(axisName);
            }
            catch (InvalidOperationException)
            {
                _legacyInputUnavailable = true;
                WarnLegacyInputUnavailable(showWarning);
            }
            catch
            {
                _missingBindings.Add(axisName);
                WarnMissingBinding(axisName, false, showWarning);
            }

            return 0f;
        }


        /// <summary>
        /// Attempts to retrieve raw axis value from Input Manager, returns 0 if binding is missing.
        /// Raw axes return only -1, 0, or 1 without smoothing.
        /// </summary>
        /// <param name="axisName">Input Manager axis name to query.</param>
        /// <param name="showWarning">Display warning message when axis is missing.</param>
        /// <returns>Raw axis value (-1, 0, or 1), or 0 if binding is missing.</returns>
        public static float TryGetAxisRaw(string axisName, bool showWarning = true)
        {
            if (_legacyInputUnavailable)
            {
                WarnLegacyInputUnavailable(showWarning);
                return 0f;
            }

            if (_missingBindings.Contains(axisName))
            {
                WarnMissingBinding(axisName, false, showWarning);
                return 0f;
            }

            try
            {
                return UnityEngine.Input.GetAxisRaw(axisName);
            }
            catch (InvalidOperationException)
            {
                _legacyInputUnavailable = true;
                WarnLegacyInputUnavailable(showWarning);
            }
            catch
            {
                _missingBindings.Add(axisName);
                WarnMissingBinding(axisName, false, showWarning);
            }

            return 0f;
        }


        private static bool TryGetFallbackKey(string bindingName, KeyCode altKey, bool pressedThisFrame,
                                              bool showWarning)
        {
            if (altKey == KeyCode.None)
            {
                WarnMissingBinding(bindingName, false, showWarning);
                return false;
            }

            try
            {
                bool value = pressedThisFrame
                                 ? UnityEngine.Input.GetKeyDown(altKey)
                                 : UnityEngine.Input.GetKey(altKey);
                WarnMissingBinding(bindingName, true, showWarning);
                return value;
            }
            catch
            {
                _legacyInputUnavailable = true;
                WarnLegacyInputUnavailable(showWarning);
                return false;
            }
        }


        private static void WarnMissingBinding(string bindingName, bool hasFallback, bool showWarning)
        {
            if (!showWarning || !_warnedBindings.Add(bindingName))
            {
                return;
            }

            string fallbackText = hasFallback ? ", falling back to the configured key" : string.Empty;
            Debug.LogWarning($"{bindingName} input binding is missing{fallbackText}. " +
                             "Check the Input section in the manual for setup instructions.");
        }


        private static void WarnLegacyInputUnavailable(bool showWarning)
        {
            if (!showWarning || _legacyInputWarningShown)
            {
                return;
            }

            _legacyInputWarningShown = true;
            Debug.LogWarning("Legacy Input Manager calls are unavailable. Set Active Input Handling to Both, " +
                             "or disable legacy input providers.");
        }


        /// <summary>
        /// Applies a scaled deadzone: inputs below the deadzone return 0, the remaining
        /// range is rescaled to [0,1] so there is no jump at the threshold. Signed-safe.
        /// </summary>
        /// <param name="value">Input value, expected in [-1, 1].</param>
        /// <param name="deadzone">Deadzone fraction in [0, 1). 0 disables the deadzone.</param>
        /// <returns>Deadzoned and rescaled value.</returns>
        public static float ApplyDeadzone(float value, float deadzone)
        {
            if (deadzone <= 0f) return value;
            if (deadzone >= 1f) return 0f;
            float sign = value < 0f ? -1f : 1f;
            float mag  = value < 0f ? -value : value;
            if (mag <= deadzone) return 0f;
            return sign * (mag - deadzone) / (1f - deadzone);
        }
    }
}
