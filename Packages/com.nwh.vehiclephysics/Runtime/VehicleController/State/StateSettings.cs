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
using System.Linq;
using System.Reflection;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// Asset holding the per-component enabled state and the LOD distance bands for a vehicle.
    /// One asset is usually shared by several vehicles, so it doubles as a performance profile.
    /// </summary>
    /// <remarks>
    /// LOD 0 is the highest detail and the shortest distance; higher indices drop non-essential
    /// effects and sounds. Definitions are read on Awake(), so edits only reach vehicles enabled
    /// after the change.
    /// </remarks>
    /// <seealso cref="StateDefinition"/>
    /// <seealso cref="LOD"/>
    /// <seealso cref="VehicleComponent"/>
    /// <seealso cref="VehicleController"/>
    [Serializable]
    [CreateAssetMenu(fileName = "NWH Vehicle Physics 2", menuName = "NWH/Vehicle Physics 2/State Settings", order = 1)]
    public partial class StateSettings : ScriptableObject
    {
        /// <summary>
        /// State definition per VehicleComponent: enabled flag and LOD level. Populated from the
        /// VehicleComponent types found in the project.
        /// </summary>
        public List<StateDefinition> definitions = new();

        /// <summary>
        /// LOD entries, ordered ascending by distance from 0 (closest, highest detail). Each holds
        /// the distance at which the vehicle switches to that detail level.
        /// </summary>
        public List<LOD>             LODs        = new();

        /// <summary>
        /// Number of LOD levels.
        /// </summary>
        public int LODCount
        {
            get { return LODs?.Count ?? 0; }
        }


        /// <summary>
        /// Retrieves the StateDefinition for a specific VehicleComponent type.
        /// </summary>
        /// <param name="fullComponentTypeName">The fully qualified type name of the component (e.g., "NWH.VehiclePhysics2.Sound.SoundManager").</param>
        /// <returns>The StateDefinition for the specified component, or null if not found.</returns>
        public StateDefinition GetDefinition(string fullComponentTypeName)
        {
            return definitions.Find(d => d.fullName == fullComponentTypeName);
        }


        /// <summary>
        /// Rescans all assemblies for VehicleComponent types, adding definitions for new ones and
        /// dropping definitions whose type is gone. Also reachable from the editor Refresh button.
        /// </summary>
        public void Reload()
        {
            List<string> fullNames = new();
            bool         typeScanComplete = true;

#if UNITY_6000_6_OR_NEWER
            foreach (Assembly assembly in UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies())
#else
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
#endif
            {
                Type[] types;

                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException e)
                {
                    // Assembly with missing dependencies, the types that did load are still usable.
                    types            = e.Types ?? Array.Empty<Type>();
                    typeScanComplete = false;
                    Debug.LogWarning($"StateSettings: assembly '{assembly.FullName}' could not be fully inspected, " +
                                     "some vehicle components might be missing from the list. Existing definitions " +
                                     "will be preserved.");
                }
                catch (Exception e)
                {
                    typeScanComplete = false;
                    Debug.LogWarning($"StateSettings: skipping assembly '{assembly.FullName}'. {e.Message}");
                    continue;
                }

                foreach (Type t in types)
                {
                    if (t == null || t.IsAbstract || !t.IsSubclassOf(typeof(VehicleComponent)))
                    {
                        continue;
                    }

                    fullNames.Add(t.FullName);
                }
            }

            foreach (string fullName in fullNames)
            {
                if (GetDefinition(fullName) == null)
                {
                    definitions.Add(new StateDefinition(fullName, true, -1));
                }
            }

            // A partial scan is sufficient for adding newly discovered component types, but not for proving that a
            // saved definition is obsolete. Prune only after every loaded assembly was inspected successfully.
            if (typeScanComplete)
            {
                definitions.RemoveAll(d => fullNames.All(n => n != d.fullName));
            }

            definitions = definitions.OrderBy(d => d.fullName).ToList();
        }


        /// <summary>
        /// Validates that LOD distances are in ascending order (lowest to highest).
        /// Logs a warning if the order is incorrect.
        /// </summary>
        /// <returns>True if LOD distances are correctly ordered, false otherwise.</returns>
        public bool ValidateLODOrder()
        {
            return ValidateLODOrder(true);
        }


        /// <summary>
        /// Validates that all LOD references are assigned and their distances are in ascending order.
        /// </summary>
        /// <param name="logWarnings">Whether to log a warning when validation fails.</param>
        /// <returns>True if all references are assigned and distances are correctly ordered, false otherwise.</returns>
        public bool ValidateLODOrder(bool logWarnings)
        {
            if (LODs == null || LODs.Count == 0)
            {
                return true;
            }

            for (int i = 0; i < LODs.Count; i++)
            {
                if (LODs[i] == null)
                {
                    if (logWarnings)
                    {
                        Debug.LogWarning($"StateSettings '{name}': LOD[{i}] is not assigned.", this);
                    }

                    return false;
                }

                if (i > 0 && LODs[i].distance <= LODs[i - 1].distance)
                {
                    if (logWarnings)
                    {
                        Debug.LogWarning(
                            $"StateSettings '{name}': LOD distances are not in ascending order. " +
                            $"LOD[{i - 1}] ({LODs[i - 1].distance}m) should be less than LOD[{i}] ({LODs[i].distance}m). " +
                            "LODs must be ordered from lowest to highest distance for correct behavior.", this);
                    }

                    return false;
                }
            }

            return true;
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// Editor for StateSettings.
    /// </summary>
    [CustomEditor(typeof(StateSettings))]
    [CanEditMultipleObjects]
    public partial class StateSettingsEditor : VehiclePhysicsNUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            drawer.BeginSubsection("LODs");
            drawer.Info("LODs must be ordered from lowest to highest distance.");
            drawer.ReorderableList("LODs", "LODs");
            if (!AllTargetsHaveValidLODOrder())
            {
                drawer.Info("All LOD references must be assigned and distances must be in ascending order.",
                            MessageType.Error);
            }
            drawer.EndSubsection();

            drawer.BeginSubsection("Component State Definitions");
            drawer.Info(
                "VehicleComponent state definitions are fetched on Awake() and any changes made to them will only " +
                "affect vehicles enabled after the change was made.", MessageType.Warning);
            DrawDefinitionsList();
            drawer.EndSubsection();

            drawer.EndEditor();
            return true;
        }


        public override bool UseDefaultMargins()
        {
            return false;
        }


        private bool AllTargetsHaveValidLODOrder()
        {
            foreach (UnityEngine.Object targetObject in targets)
            {
                StateSettings stateSettings = targetObject as StateSettings;
                if (stateSettings != null && !stateSettings.ValidateLODOrder(false))
                {
                    return false;
                }
            }

            return true;
        }


        private void DrawDefinitionsList()
        {
            if (drawer.Button("Refresh"))
            {
                // Commit any serialized edits drawn earlier in this pass before mutating the assets directly.
                serializedObject.ApplyModifiedProperties();
                Undo.RecordObjects(targets, "Refresh State Settings");

                foreach (UnityEngine.Object targetObject in targets)
                {
                    StateSettings stateSettings = targetObject as StateSettings;
                    if (stateSettings == null)
                    {
                        continue;
                    }

                    stateSettings.Reload();
                    EditorUtility.SetDirty(stateSettings);
                }

                serializedObject.Update();
            }

            drawer.Label("Vehicle Components:");

            SerializedProperty listProperty = drawer.FindProperty("definitions");
            int                n            = listProperty.arraySize;
            for (int i = 0; i < n; i++)
            {
                SerializedProperty element = listProperty.GetArrayElementAtIndex(i);
                if (element == null)
                {
                    break;
                }

                drawer.Property(element);
            }

            drawer.Space(10);
        }
    }
}

#endif
