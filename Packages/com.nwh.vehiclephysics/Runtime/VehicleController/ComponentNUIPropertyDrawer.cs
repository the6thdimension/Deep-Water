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
using NWH.VehiclePhysics2.Modules;
using UnityEditor;
using UnityEngine;

#endregion

namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// Draws VehicleComponent properties and adds a state header to NUIPropertyDrawer.
    /// </summary>
    public partial class ComponentNUIPropertyDrawer : NUIPropertyDrawer
    {
        public override string GetDocumentationBaseURL()
        {
            return "https://nwhcoding.com/VehiclePhysics/";
        }
        public static bool DrawStateSettingsBar(VehicleComponent component, Rect    position, int   lodCount,
            ref bool                                             isEnabled, ref int lodIndex, float topOffset = 4f)
        {
            return DrawStateSettingsBar(component, position, lodCount, ref isEnabled, ref lodIndex, topOffset, true);
        }


        private static bool DrawStateSettingsBar(VehicleComponent component, Rect    position, int   lodCount,
            ref bool                                              isEnabled, ref int lodIndex, float topOffset,
            bool                                                  useRuntimeState)
        {
            Color initialColor = GUI.backgroundColor;

            // Button style
            GUIStyle buttonStyle = new(EditorStyles.miniButton);
            buttonStyle.fixedHeight = 15;
            buttonStyle.fontSize    = 8;
            buttonStyle.padding     = new RectOffset(0, 0, buttonStyle.padding.top, buttonStyle.padding.bottom);
            buttonStyle.alignment   = TextAnchor.MiddleCenter;

            // Held while the LOD and Enabled buttons below toggle GUI.enabled, restored on the way out.
            bool guiWasEnabled = GUI.enabled;

            // DRAW LOD BUTTONS
            {
                // Draw LOD menu
                if (lodCount > 0)
                {
                    bool  lodActive      = lodIndex >= 0;
                    float rightOffset    = -53;
                    float lodButtonWidth = 18f;
                    float lodLabelWidth  = 35f;
                    float lodWidth       = lodCount * lodButtonWidth;

                    // Draw label
                    Rect lodLabelRect = new(
                        position.x + position.width - lodWidth - lodLabelWidth + rightOffset,
                        position.y + topOffset, lodLabelWidth, 15f);
                    bool wasEnabled = GUI.enabled;
                    GUI.enabled = false;

                    GUIStyle lodLabelStyle = new(EditorStyles.miniButtonLeft);
                    lodLabelStyle.fixedHeight = 15;
                    lodLabelStyle.fontSize    = 10;

                    GUI.Button(lodLabelRect, "LOD", lodLabelStyle);

                    GUI.enabled = wasEnabled;

                    // Draw lod buttons
                    if (lodIndex >= 0)
                    {
                        GUI.backgroundColor = NUISettings.enabledColor;
                    }

                    GUIStyle lodButtonStyle;
                    GUIStyle middleLODButtonStyle = new(EditorStyles.miniButtonMid);
                    GUIStyle lastLODButtonStyle   = new(EditorStyles.miniButtonRight);

                    middleLODButtonStyle.fixedHeight = lastLODButtonStyle.fixedHeight = 15;
                    middleLODButtonStyle.fontSize    = lastLODButtonStyle.fontSize    = 8;
                    middleLODButtonStyle.alignment   = lastLODButtonStyle.alignment   = TextAnchor.MiddleCenter;

                    for (int i = 0; i < lodCount; i++)
                    {
                        Rect lodButtonRect = new(
                            position.x + position.width - lodWidth + i * lodButtonWidth +
                            rightOffset,
                            position.y + topOffset, lodButtonWidth, 15f);

                        string buttonText = i.ToString();
                        lodButtonStyle = i == lodCount - 1 ? lastLODButtonStyle : middleLODButtonStyle;

                        if (GUI.Button(lodButtonRect, buttonText, lodButtonStyle))
                        {
                            if (i == lodIndex)
                            {
                                lodIndex = -1;
                            }
                            else
                            {
                                lodIndex = i;
                            }

                            if (component != null && Application.isPlaying && useRuntimeState)
                            {
                                component.UpdateLOD();
                            }
                        }

                        if (i == lodIndex)
                        {
                            GUI.backgroundColor = NUISettings.disabledColor;
                        }
                    }

                    GUI.backgroundColor = initialColor;
                }
            }

            // Draw Enabled button
            {
                // With no LODs there is no control that can clear lodIndex, so the toggle stays usable.
                if (lodIndex < 0 || lodCount == 0)
                {
                    GUI.enabled = guiWasEnabled;
                }
                else
                {
                    GUI.enabled = false;
                }

                GUI.backgroundColor = isEnabled ? NUISettings.enabledColor : NUISettings.disabledColor;
                string text       = isEnabled ? "ENABLED" : "DISABLED";
                Rect   buttonRect = new(position.x + position.width - 50f, position.y + topOffset, 45f, 17f);
                if (GUI.Button(buttonRect, text, buttonStyle))
                {
                    if (Application.isPlaying && component != null && useRuntimeState)
                    {
                        component.ToggleState();
                    }
                    else
                    {
                        isEnabled = !isEnabled;
                    }
                }

                GUI.backgroundColor = initialColor;
            }

            GUI.enabled = guiWasEnabled;

            return true;
        }


        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            bool isExpanded = base.OnNUI(position, property, label);

            if (property == null)
            {
                return isExpanded;
            }

            VehicleComponent component =
                SerializedPropertyHelper.GetTargetObjectOfProperty(drawer.serializedProperty) as VehicleComponent;
            Object            targetObject      = property.serializedObject.targetObject;
            VehicleController vehicleController = null;
            if (targetObject.GetType() == typeof(VehicleController))
            {
                vehicleController = property.serializedObject.targetObject as VehicleController;
            }
            else
            {
                ModuleWrapper moduleWrapper = property.serializedObject.targetObject as ModuleWrapper;
                if (moduleWrapper != null)
                {
                    vehicleController = moduleWrapper.GetComponent<VehicleController>();
                }
            }

            if (vehicleController == null || vehicleController.stateSettings == null)
            {
                return isExpanded;
            }

            if (property.serializedObject.targetObjects.Length > 1)
            {
                return isExpanded;
            }

            bool isEnabled = false;

            // Draw state settings
            if (Application.isPlaying && vehicleController.IsInitialized)
            {
                bool guiWasEnabled = GUI.enabled;
                GUI.enabled = vehicleController.enabled;
                DrawStateSettingsBar(
                    component,
                    drawer.blockRect,
                    vehicleController.stateSettings.LODs.Count,
                    ref component.state.isEnabled,
                    ref component.state.lodIndex);
                GUI.enabled = guiWasEnabled;

                isEnabled = component.state.isEnabled;
            }
            else
            {
                string fullName = SerializedPropertyHelper.GetTargetObjectOfProperty(property)?.GetType()?.FullName;
                if (fullName == null)
                {
                    return isExpanded;
                }

                int definitionIndex =
                    vehicleController.stateSettings.definitions.FindIndex(d => d.fullName == fullName);
                if (definitionIndex < 0)
                {
                    return isExpanded;
                }

                StateDefinition definition = vehicleController.stateSettings.definitions[definitionIndex];

                // definition is a class ref, so edit copies and write the asset only after the undo record
                bool definitionEnabled = definition.isEnabled;
                int  definitionLOD     = definition.lodIndex;

                DrawStateSettingsBar(
                    component,
                    drawer.blockRect,
                    vehicleController.stateSettings.LODs.Count,
                    ref definitionEnabled,
                    ref definitionLOD,
                    topOffset: 4f,
                    useRuntimeState: false);

                if (definitionEnabled != definition.isEnabled || definitionLOD != definition.lodIndex)
                {
                    Undo.RecordObject(vehicleController.stateSettings, "Vehicle Component State");
                    definition.isEnabled = definitionEnabled;
                    definition.lodIndex  = definitionLOD;
                    EditorUtility.SetDirty(vehicleController.stateSettings);
                }

                isEnabled = definitionEnabled;
            }

            // collapse content when component disabled
            if (isExpanded && !isEnabled)
            {
                drawer.EndProperty();
                return false;
            }

            return isExpanded;
        }
    }
}

#endif
