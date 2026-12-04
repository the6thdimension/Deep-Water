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
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.Powertrain.Wheel
{
    /// <summary>
    /// Picks which WheelGroup a WheelComponent belongs to. Groups are the axles that differential
    /// connections and brake distribution work against, so the selection is what makes a vehicle
    /// FWD, RWD, AWD or a multi-axle 6WD.
    /// </summary>
    [Serializable]
    public partial class WheelGroupSelector
    {
        /// <summary>
        /// Index of the WheelGroup in the vehicle's powertrain.wheelGroups list.
        /// -1 indicates no group assignment.
        /// </summary>
        public int index;
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Powertrain.Wheel
{
    [CustomPropertyDrawer(typeof(WheelGroupSelector))]
    public partial class WheelGroupSelectorDrawer : NUIPropertyDrawer
    {
        public SerializedProperty groupIndexProperty;
        public int                selectedIndex;
        public VehicleController  vc;


        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return NUISettings.fieldHeight;
        }


        public override bool OnNUI(Rect rect, SerializedProperty property, GUIContent label)
        {
            List<string> options = new() { "[no axle]", };

            // Each selected vehicle can have different wheel groups and ordering. Editing from the
            // first target's option list would silently copy that index to every selected vehicle.
            if (property.serializedObject.targetObjects.Length != 1)
            {
                using (new EditorGUI.DisabledScope(true))
                {
                    EditorGUI.Popup(rect, "Belongs to", 0, new[] { "Multiple vehicles" });
                }

                return true;
            }

            vc = property.serializedObject.targetObject as VehicleController;

            if (!vc)
            {
                selectedIndex = EditorGUI.Popup(rect, "Belongs to", 0, options.ToArray());
                return false;
            }

            groupIndexProperty = property.FindPropertyRelative("index");

            if (groupIndexProperty == null)
            {
                Debug.LogWarning("Property axleIndex not found.");
                return false;
            }

            int axleIndex     = groupIndexProperty.intValue;
            int selectorIndex = axleIndex + 1;

            for (int i = 0; i < vc.powertrain.wheelGroups.Count; i++)
            {
                options.Add($"{vc.powertrain.wheelGroups[i].name} [Group {i.ToString()}]");
            }

            selectedIndex = EditorGUI.Popup(new Rect(rect.x, rect.y, rect.width, NUISettings.fieldHeight),
                                            "Belongs to", selectorIndex, options.ToArray());

            if (selectedIndex == selectorIndex)
            {
                return true;
            }

            Undo.RecordObject(property.serializedObject.targetObject, "Wheel group change");
            groupIndexProperty.intValue = selectedIndex - 1;

            WheelComponent wheelComponent =
                SerializedPropertyHelper.GetTargetObjectWithProperty(property) as WheelComponent;

            if (selectedIndex > 0 && selectedIndex <= vc.powertrain.wheelGroups.Count)
            {
                if (wheelComponent != null)
                {
                    wheelComponent.wheelGroup = vc.powertrain.wheelGroups[selectedIndex - 1];
                }
                else
                {
                    Debug.LogWarning("WheelComponent property not found. Wheel group will not be set.");
                }
            }
            else if (selectedIndex == 0 && wheelComponent != null)
            {
                // [no axle]: drop the live group so brake coefficients stop being applied.
                wheelComponent.wheelGroup = null;
            }

            if (Application.isPlaying)
            {
                // Membership is derived from the serialized selector, so land the change before the old
                // and new groups rebuild the wheel lists steering and solid axle read.
                property.serializedObject.ApplyModifiedProperties();
                RebuildGroup(axleIndex);
                RebuildGroup(selectedIndex - 1);
            }

            EditorUtility.SetDirty(property.serializedObject.targetObject);

            return true;
        }


        private void RebuildGroup(int groupIndex)
        {
            if (groupIndex >= 0 && groupIndex < vc.powertrain.wheelGroups.Count)
            {
                vc.powertrain.wheelGroups[groupIndex].Initialize();
            }
        }
    }
}

#endif
