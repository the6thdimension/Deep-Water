// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using System.Linq;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// Stores the runtime state configuration for a single VehicleComponent.
    /// Determines whether a component is enabled and at which LOD level it should operate.
    /// </summary>
    /// <seealso cref="StateSettings"/>
    /// <seealso cref="VehicleComponent"/>
    /// <seealso cref="LOD"/>
    [Serializable]
    public partial class StateDefinition
    {
        /// <summary>
        /// Fully qualified type name of the VehicleComponent this state definition applies to.
        /// Used to match the definition with the actual component instance at runtime.
        /// Example: "NWH.VehiclePhysics2.Sound.SoundManager"
        /// </summary>
        [Tooltip("Full type name of the VehicleComponent.")]
        public string fullName;

        /// <summary>
        /// Indicates whether the component has been initialized.
        /// Set to true after the component's Initialize() method has been called successfully.
        /// </summary>
        [Tooltip("Has the component been initialized?")]
        public bool initialized;

        /// <summary>
        /// Determines if this component should be enabled when the VehicleController is enabled.
        /// </summary>
        [Tooltip("When VehicleController is enabled, should this component be enabled too?")]
        public bool isEnabled;

        /// <summary>
        /// The LOD (Level of Detail) level at which this component operates.
        /// Higher values indicate lower detail levels.
        /// A value of -1 means LOD is disabled for this component and it will always run at full detail when enabled.
        /// </summary>
        [Tooltip("Active LOD. -1 for disabled LODs.")]
        public int lodIndex = -1;


        /// <summary>
        /// Creates a new StateDefinition with default values.
        /// </summary>
        public StateDefinition()
        {
        }


        /// <summary>
        /// Creates a new StateDefinition with the specified configuration.
        /// </summary>
        /// <param name="fullName">The fully qualified type name of the VehicleComponent.</param>
        /// <param name="isEnabled">Whether the component should be enabled by default.</param>
        /// <param name="lod">The LOD level for this component. Use -1 to disable LOD for this component.</param>
        public StateDefinition(string fullName, bool isEnabled, int lod)
        {
            this.fullName  = fullName;
            this.isEnabled = isEnabled;
            lodIndex       = lod;
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// Custom property drawer for StateDefinition.
    /// </summary>
    [CustomPropertyDrawer(typeof(StateDefinition))]
    public partial class StateDefinitionDrawer : NUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            drawer.BeginProperty(position, property, label);

            // StateSettingsEditor supports multi-object selection, but this drawer resolves one concrete asset.
            // Avoid applying the first asset's state definition to every selected target.
            if (property.serializedObject.targetObjects.Length > 1)
            {
                drawer.EndProperty();
                return false;
            }

            // Draw label
            string fullName  = drawer.FindProperty("fullName").stringValue.Replace("NWH.VehiclePhysics2.", "");
            string shortName = fullName.Split('.').Last();

            // Copy, the EditorStyles instance is shared with the rest of the editor.
            GUIStyle miniStyle = new GUIStyle(EditorStyles.centeredGreyMiniLabel)
                                 { alignment = TextAnchor.MiddleLeft };

            Rect labelRect = drawer.positionRect;
            labelRect.x += 5f;

            Rect miniRect = drawer.positionRect;
            miniRect.x += 200f;

            EditorGUI.LabelField(labelRect, shortName, EditorStyles.boldLabel);
            EditorGUI.LabelField(miniRect,  fullName,  miniStyle);
            drawer.Space(NUISettings.fieldHeight);

            StateSettings stateSettings =
                SerializedPropertyHelper.GetTargetObjectWithProperty(property) as StateSettings;
            if (stateSettings == null)
            {
                drawer.EndProperty();
                return false;
            }

            bool isEnabled = property.FindPropertyRelative("isEnabled").boolValue;
            int  lodIndex  = property.FindPropertyRelative("lodIndex").intValue;

            bool wasEnabled   = isEnabled;
            int  prevLodIndex = lodIndex;

            ComponentNUIPropertyDrawer.DrawStateSettingsBar(
                null,
                drawer.blockRect,
                stateSettings.LODs.Count,
                ref isEnabled,
                ref lodIndex);

            property.FindPropertyRelative("isEnabled").boolValue = isEnabled;
            property.FindPropertyRelative("lodIndex").intValue   = lodIndex;

            if (wasEnabled != isEnabled || prevLodIndex != lodIndex)
            {
                property.serializedObject.ApplyModifiedProperties();
            }

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
