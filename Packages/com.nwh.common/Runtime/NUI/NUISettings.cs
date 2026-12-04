// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using UnityEngine;

#endregion

namespace NWH.NUI
{
    /// <summary>
    /// Global configuration settings for NWH NUI (NWH User Interface) editor system.
    /// Defines layout constants and color scheme used across all NWH custom editors.
    /// </summary>
    public static class NUISettings
    {
        /// <summary>
        /// Standard height for inspector fields in pixels. Mirrors the row height Unity's own
        /// inspector controls use, so NUI rows line up with native ones.
        /// </summary>
        public static float fieldHeight
        {
        #if UNITY_EDITOR
            get { return UnityEditor.EditorGUIUtility.singleLineHeight; }
        #else
            get { return 18f; }
        #endif
        }

        /// <summary>
        /// Vertical spacing between inspector fields in pixels. Mirrors the gap Unity's own inspector
        /// controls leave between rows.
        /// </summary>
        public static float fieldSpacing
        {
        #if UNITY_EDITOR
            get { return UnityEditor.EditorGUIUtility.standardVerticalSpacing; }
        #else
            get { return 2f; }
        #endif
        }

        /// <summary>
        /// Resources folder path for NUI assets.
        /// </summary>
        public const string resourcesPath = "NUI/";

        /// <summary>
        /// Margin around text elements in pixels.
        /// </summary>
        public const float  textMargin    = 2f;

        /// <summary>
        /// Header background color for ScriptableObject editors.
        /// </summary>
        public static Color scriptableObjectHeaderColor = new Color32(220, 122, 32,  255);

        /// <summary>
        /// Header background color for MonoBehaviour editors.
        /// </summary>
        public static Color editorHeaderColor           = new Color32(20,  125, 211, 255);

        /// <summary>
        /// Header background color for property drawers.
        /// </summary>
        public static Color propertyHeaderColor         = new Color32(78,  152, 213, 255);

        /// <summary>
        /// Width of the accent stripe on the left edge of a nested property header, in pixels.
        /// </summary>
        public const float headerStripeWidth = 3f;

        /// <summary>
        /// Horizontal inset of a nested property block from the block it is drawn in, in pixels.
        /// Every nesting level steps in by this much, so a child box sits inside its parent box.
        /// </summary>
        public const float nestedInset = 6f;

        /// <summary>
        /// Base fill of a nested property header on the dark editor skin, before the accent is mixed in.
        /// </summary>
        public static Color nestedHeaderBaseDark = new Color32(62, 62, 62, 255);

        /// <summary>
        /// Base fill of a nested property header on the light editor skin.
        /// </summary>
        public static Color nestedHeaderBaseLight = new Color32(199, 199, 199, 255);

        /// <summary>
        /// Share of the accent color mixed into the nested header fill on the dark editor skin.
        /// </summary>
        public static float nestedHeaderAccentMixDark = 0.30f;

        /// <summary>
        /// Share of the accent color mixed into the nested header fill on the light editor skin.
        /// </summary>
        public static float nestedHeaderAccentMixLight = 0.24f;

        /// <summary>
        /// UI tint color indicating disabled state.
        /// </summary>
        public static Color disabledColor  = new(1f, 0.5f, 0.5f);

        /// <summary>
        /// UI tint color indicating enabled state.
        /// </summary>
        public static Color enabledColor   = new(0.5f, 1f, 0.5f);

        /// <summary>
        /// Light blue accent color for UI elements.
        /// </summary>
        public static Color lightBlueColor = new Color32(70,  170, 220, 255);

        /// <summary>
        /// Light grey color for secondary UI elements.
        /// </summary>
        public static Color lightGreyColor = new Color32(192, 192, 192, 255);
    }
}