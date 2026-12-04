using System.IO;
using UnityEditor;
using UnityEngine;
using static vietlabs.fr2.FR2_Scope;
using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    internal static class FR2_ScopeDrawer
    {
        public static bool Draw()
        {
            bool changed = false;

            using (HzLayout())
            {
                GUILayout.Space(4f);

                UnityObject[] drops = GUI2.DropZone("Drag & Drop folders here to add scope", 100, 95);
                if (drops != null)
                {
                    for (int i = 0; i < drops.Length; i++)
                    {
                        string path = AssetDatabase.GetAssetPath(drops[i]);
                        if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) continue;
                        if (FR2_SettingExt.AddScopeFolder(path)) changed = true;
                    }
                }

                using (VtLayout())
                {
                    GUILayout.Label("Current Scope:", EditorStyles.boldLabel);

                    var scopes = FR2_SettingExt.scopeFolderPaths;
                    if (scopes.Count == 0)
                    {
                        GUILayout.Label("Whole Project (no folder scope)", EditorStyles.miniLabel);
                    }
                    else
                    {
                        string removed = null;
                        for (int i = 0; i < scopes.Count; i++)
                        {
                            using (HzLayout())
                            {
                                if (GUILayout.Button(scopes[i], EditorStyles.miniLabel))
                                {
                                    UnityObject obj = AssetDatabase.LoadAssetAtPath<UnityObject>(scopes[i]);
                                    if (obj != null)
                                    {
                                        Selection.activeObject = obj;
                                        EditorGUIUtility.PingObject(obj);
                                    }
                                }

                                if (GUILayout.Button("X", GUILayout.Width(20))) removed = scopes[i];
                            }
                        }

                        if (removed != null && FR2_SettingExt.RemoveScopeFolder(removed)) changed = true;
                    }
                }
            }

            EditorGUILayout.HelpBox(
                "When folder scopes are set, result lists only show assets inside those folders. " +
                "Scene references stay visible. Scan and graph traversal remain project-wide.",
                MessageType.Info);

            return changed;
        }
    }
}
