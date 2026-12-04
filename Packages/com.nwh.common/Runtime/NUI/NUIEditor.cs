// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#if UNITY_EDITOR

#region

using UnityEditor;

#endregion

namespace NWH.NUI
{
    /// <summary>
    /// Base custom editor for NWH NUI (NWH User Interface).
    /// Draws inspector sections with documentation links.
    /// </summary>
    [CanEditMultipleObjects]
    public class NUIEditor : Editor
    {
        /// <summary>
        /// NUIDrawer instance used to render inspector GUI.
        /// </summary>
        [System.NonSerialized]
        public NUIDrawer drawer = new();


        /// <summary>
        /// Unity callback to draw inspector GUI. Delegates to OnInspectorNUI.
        /// </summary>
        public override void OnInspectorGUI()
        {
            OnInspectorNUI();
        }


        /// <summary>
        /// Draws custom NUI inspector. Override this method in derived classes to add custom GUI.
        /// Initializes the drawer and renders the header.
        /// </summary>
        /// <returns>Always true. Derived editors gate their body on the result.</returns>
        public virtual bool OnInspectorNUI()
        {
            if (drawer == null)
            {
                drawer = new NUIDrawer();
            }

            drawer.documentationBaseURL = GetDocumentationBaseURL();

            drawer.BeginEditor(serializedObject);
            if (!drawer.Header(serializedObject.targetObject.GetType().Name))
            {
                drawer.EndEditor();
                return false;
            }

            return true;
        }


        /// <summary>
        /// Gets base URL for documentation links. Override in derived classes to specify package-specific docs.
        /// </summary>
        /// <returns>Base documentation URL</returns>
        public virtual string GetDocumentationBaseURL()
        {
            return "https://nwhcoding.com/VehiclePhysics/";
        }


        /// <summary>
        /// Disables default Unity inspector margins for custom NUI layout control.
        /// </summary>
        /// <returns>Always false to disable default margins</returns>
        public override bool UseDefaultMargins()
        {
            return false;
        }
    }
}

#endif