// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#if UNITY_EDITOR

#region

using NWH.NUI;
using UnityEditor;
using UnityEngine;

#endregion

namespace NWH.VehiclePhysics2.Modules.ModuleTemplate
{
    /// <summary>
    /// Property drawer for ModuleTemplate.
    /// Renders template example fields and subsections for module development reference.
    /// </summary>
    [CustomPropertyDrawer(typeof(ModuleTemplate))]
    public partial class ModuleTemplateDrawer : ComponentNUIPropertyDrawer
    {
        /// <summary>
        /// Draws custom NUI property drawer for ModuleTemplate.
        /// </summary>
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            ModuleTemplate moduleTemplate =
                SerializedPropertyHelper.GetTargetObjectOfProperty(property) as ModuleTemplate;
            if (moduleTemplate == null)
            {
                drawer.EndProperty();
                return false;
            }

            drawer.Field("floatExample");

            drawer.BeginSubsection("Subsection Example");
            drawer.ReorderableList("listExample");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif