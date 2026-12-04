using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace vietlabs.fr2
{
    // Double-click on a Used By / Uses row: open the prefab or scene and select the exact object that holds the reference
    internal static class FR2_OpenAtReference
    {
        internal static void Open(FR2_Ref row)
        {
            var asset = row.asset;
            var other = row.addBy;
            if (other == null) { asset.Open(); return; }

            // Used By rows: the row's own file holds the reference to addBy. Uses rows: addBy's file holds it.
            var host = asset.UseGUIDs.ContainsKey(other.guid) ? asset : other.UseGUIDs.ContainsKey(asset.guid) ? other : null;
            if (host == null) { asset.Open(); return; }

            var target = host == asset ? other : asset;
            if (host.extension != ".prefab" && host.extension != ".unity") { host.Open(); return; }

            // Switching scenes or stages while IMGUI is mid-event breaks the layout pass
            EditorApplication.delayCall += () => SelectHolder(host.assetPath, target);
        }

        internal static void SelectHolder(string hostPath, FR2_Asset target)
        {
            var roots = OpenAndGetRoots(hostPath);
            if (roots == null) return;

            var found = FindHolder(roots, target.guid);
            if (found == null) { FR2_LOG.LogWarning($"[Open] No object in {hostPath} directly references {target.assetPath}"); return; }

            Selection.activeObject = found;
            EditorGUIUtility.PingObject(found);
        }

        private static GameObject[] OpenAndGetRoots(string path)
        {
            if (path.EndsWith(".prefab"))
            {
                var stage = PrefabStageUtility.OpenPrefab(path);
                return stage == null ? null : new[] { stage.prefabContentsRoot };
            }

            var scene = SceneManager.GetSceneByPath(path);
            if (!scene.isLoaded)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return null;
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            }

            return scene.GetRootGameObjects();
        }

        private static Object FindHolder(GameObject[] roots, string targetGuid)
        {
            var components = new List<Component>();
            foreach (var root in roots)
            {
                components.Clear();
                root.GetComponentsInChildren(true, components);
                foreach (var component in components)
                {
                    if (component == null) continue;
                    if (HoldsReference(component, targetGuid)) return component;
                }

                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (!PrefabUtility.IsOutermostPrefabInstanceRoot(t.gameObject)) continue;
                    var sourcePath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject);
                    if (AssetDatabase.AssetPathToGUID(sourcePath) == targetGuid) return t.gameObject;
                }
            }

            return null;
        }

        private static bool HoldsReference(Component component, string targetGuid)
        {
            var so = new SerializedObject(component);
            var it = so.GetIterator();
            while (it.NextVisible(true))
            {
                if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                var value = it.objectReferenceValue;
                if (value == null) continue;
                if (AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(value)) == targetGuid) return true;
            }

            return false;
        }
    }
}
