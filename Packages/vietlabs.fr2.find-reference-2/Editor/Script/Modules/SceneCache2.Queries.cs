using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    internal partial class SceneCache2
    {

        private void BuildInvertedIndex()
        {
            _usedByMap.Clear();

            int totalComps = 0;
            int totalSceneRefs = 0;

            foreach (var goEntry in _goIDs)
            {
                foreach (var compEntry in goEntry.Value.compsWithRefs)
                {
                    totalComps++;
                    ulong compID = compEntry.Key;
                    CompRefs refs = compEntry.Value;

                    if (refs.sceneRefs == null) continue;

                    for (int i = 0; i < refs.sceneRefs.Count; i++)
                    {
                        totalSceneRefs++;
                        ulong targetID = refs.sceneRefs[i].targetId;
                        if (!_usedByMap.TryGetValue(targetID, out List<UsedBySourceRef> sources))
                        {
                            sources = new List<UsedBySourceRef>(4);
                            _usedByMap[targetID] = sources;
                        }
                        sources.Add(new UsedBySourceRef
                        {
                            sourceCompId = compID,
                            propertyPath = refs.sceneRefs[i].propertyPath ?? ""
                        });
                    }
                }
            }

            FR2_LOG.Log($"BuildInvertedIndex: goIDs={_goIDs.Count}, compsWithRefs={totalComps}, sceneRefs={totalSceneRefs}, usedByMap={_usedByMap.Count}");
        }

        private void BuildUsageCountMap()
        {
            _goUsedByCount.Clear();

            foreach (var kvp in _usedByMap)
            {
                ulong targetID = kvp.Key;
                int count = kvp.Value.Count;

                UnityObject targetObj = GetObject(targetID);
                if (targetObj == null) continue;

                GameObject targetGO = targetObj.GetGameObjectFromTarget();
                if (targetGO == null) continue;

                ulong goID = GetID(targetGO);
                if (goID == 0) continue;

                if (_goUsedByCount.TryGetValue(goID, out int existing))
                    _goUsedByCount[goID] = existing + count;
                else
                    _goUsedByCount[goID] = count;
            }
        }

        public List<SceneRefInfo> GetReferencesFrom(GameObject go)
        {
            var result = new List<SceneRefInfo>();

            if (!go) return result;

            ulong goID = GetID(go);
            if (goID == 0) return result;

            var view = GetInstanceView(go);
            if (view != null) AddInternalReferencesFrom(go, view, result);

            if (!_goIDs.TryGetValue(goID, out GOCacheEntry entry)) {
                AddInheritedAssetReferencesFrom(go, result);
                return result;
            }

            foreach (var compEntry in entry.compsWithRefs)
            {
                ulong compID = compEntry.Key;
                CompRefs refs = compEntry.Value;

                UnityObject compObj = GetObject(compID);
                Component sourceComp = compObj as Component;

                if (refs.sceneRefs != null)
                {
                    for (int i = 0; i < refs.sceneRefs.Count; i++)
                    {
                        UnityObject targetObj = GetObject(refs.sceneRefs[i].targetId);
                        if (targetObj == null) continue;

                        result.Add(new SceneRefInfo { sourceComponent = sourceComp, target = targetObj, propertyPath = refs.sceneRefs[i].propertyPath ?? "", isSceneObject = true });
                    }
                }

                if (refs.assets != null)
                {
                    for (int i = 0; i < refs.assets.Count; i++)
                    {
                        string assetPath = FR2_Cache.GUIDToAssetPath(refs.assets[i].guid);
                        if (string.IsNullOrEmpty(assetPath)) continue;

                        UnityObject asset = AssetDatabase.LoadAssetAtPath<UnityObject>(assetPath);
                        if (asset == null) continue;

                        result.Add(new SceneRefInfo { sourceComponent = sourceComp, target = asset, isSceneObject = false });
                    }
                }
            }

            AddInheritedAssetReferencesFrom(go, result);
            return result;
        }

        // The cache keeps only what a prefab instance overrides; the asset references it inherits from its prefab are read here.
        private void AddInheritedAssetReferencesFrom(GameObject go, List<SceneRefInfo> result)
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(go)) return;

            go.GetComponents(_reusableComponentList);
            for (int i = 0; i < _reusableComponentList.Count; i++)
            {
                var comp = _reusableComponentList[i];
                if (!comp || comp is Transform || comp is ParticleSystem) continue;
                if (!PrefabUtility.GetCorrespondingObjectFromSource(comp)) continue;

                using (var serialized = new SerializedObject(comp))
                {
                    SerializedProperty it = serialized.GetIterator();
                    bool enterChildren = true;
                    while (it.Next(enterChildren))
                    {
                        enterChildren = it.propertyType == SerializedPropertyType.Generic;
                        if (it.propertyType != SerializedPropertyType.ObjectReference || it.prefabOverride) continue;

                        var value = it.objectReferenceValue;
                        if (!value || value.IsSceneObject()) continue;

                        string path = it.propertyPath;
                        if (path == "m_CorrespondingSourceObject" || path == "m_PrefabInstance" || path == "m_PrefabAsset") continue;

                        result.Add(new SceneRefInfo { sourceComponent = comp, target = value, propertyPath = path, isSceneObject = false });
                    }
                }
            }
        }

        public Dictionary<GameObject, List<SceneRefInfo>> GetUsedByReferences(GameObject[] targets)
        {
            var result = new Dictionary<GameObject, List<SceneRefInfo>>();

            if (targets == null || targets.Length == 0) return result;

            _usedByQueryTargets.Clear();

            for (int t = 0; t < targets.Length; t++)
            {
                GameObject target = targets[t];
                if (!target) continue;

                result[target] = new List<SceneRefInfo>();

                ulong targetGoID = GetID(target);
                if (targetGoID != 0) _usedByQueryTargets[targetGoID] = target;

                var components = target.GetComponents<Component>();
                for (int c = 0; c < components.Length; c++)
                {
                    Component comp = components[c];
                    if (!comp) continue;
                    ulong compID = GetID(comp);
                    if (compID != 0) _usedByQueryTargets[compID] = target;
                }
            }

            if (_usedByQueryTargets.Count == 0) return result;

            foreach (var kvp in _usedByQueryTargets)
            {
                ulong targetId = kvp.Key;
                GameObject owner = kvp.Value;

                if (!_usedByMap.TryGetValue(targetId, out List<UsedBySourceRef> entries)) continue;

                UnityObject targetObj = GetObject(targetId);
                if (targetObj == null) continue;

                var refs = result[owner];
                for (int i = 0; i < entries.Count; i++)
                {
                    UsedBySourceRef entry = entries[i];
                    Component sourceComp = GetObject(entry.sourceCompId) as Component;
                    if (sourceComp == null) continue;

                    refs.Add(new SceneRefInfo
                    {
                        sourceComponent = sourceComp,
                        target = targetObj,
                        propertyPath = entry.propertyPath,
                        isSceneObject = true
                    });
                }
            }

            foreach (var kvp in result)
            {
                var view = GetInstanceView(kvp.Key);
                if (view == null) continue;

                AddInternalUsedBy(kvp.Key, view, kvp.Value);
                foreach (var comp in kvp.Key.GetComponents<Component>())
                    if (comp) AddInternalUsedBy(comp, view, kvp.Value);
            }

            return result;
        }

        public List<GameObject> FindGameObjectsReferencingAsset(string assetPath)
        {
            var detailed = FindDetailedReferencesToAsset(assetPath);
            var result = new List<GameObject>(detailed.Count);
            foreach (var kvp in detailed)
            {
                result.Add(kvp.Key);
            }
            return result;
        }

        public Dictionary<GameObject, List<SceneRefInfo>> FindDetailedReferencesToAsset(string assetPath)
        {
            string assetGUID = string.IsNullOrEmpty(assetPath) ? null : FR2_Cache.AssetPathToGUID(assetPath);
            if (string.IsNullOrEmpty(assetGUID)) return new Dictionary<GameObject, List<SceneRefInfo>>();

            var byAsset = FindDetailedReferencesToAssets(new[] { assetGUID });
            return byAsset.TryGetValue(assetGUID, out var detailed) ? detailed : new Dictionary<GameObject, List<SceneRefInfo>>();
        }

        // One pass for a set of assets: searching them one by one walks every cached GameObject once per asset
        // (a texture's indirect search covers hundreds of materials and prefabs).
        public Dictionary<string, Dictionary<GameObject, List<SceneRefInfo>>> FindDetailedReferencesToAssets(ICollection<string> assetGUIDs)
        {
            var result = new Dictionary<string, Dictionary<GameObject, List<SceneRefInfo>>>();
            if (assetGUIDs.Count == 0) return result;

            var guids = new HashSet<string>(assetGUIDs);
            var prefabGUIDs = new HashSet<string>();
            foreach (string guid in guids)
            {
                string path = FR2_Cache.GUIDToAssetPath(guid);
                if (path != null && path.EndsWith(".prefab")) prefabGUIDs.Add(guid);
            }

            foreach (var goEntry in _goIDs)
            {
                GOCacheEntry entry = goEntry.Value;
                GameObject go = null;
                AddPrefabInstanceMatch(result, prefabGUIDs, entry.sourcePrefabGUID, goEntry.Key, ref go);
                AddPrefabInstanceMatch(result, prefabGUIDs, entry.variantPrefabGUID, goEntry.Key, ref go);

                foreach (var compEntry in entry.compsWithRefs)
                    AddComponentAssetRefs(result, guids, prefabGUIDs, entry, goEntry.Key, compEntry, ref go);
            }

            return result;
        }

        // A prefab instance is listed once, at its outermost object; its components' own references to that prefab are skipped.
        private void AddPrefabInstanceMatch(Dictionary<string, Dictionary<GameObject, List<SceneRefInfo>>> result, HashSet<string> prefabGUIDs, string guid, ulong goID, ref GameObject go)
        {
            if (string.IsNullOrEmpty(guid) || !prefabGUIDs.Contains(guid)) return;
            if (go == null) go = GetObject(goID) as GameObject;
            if (go == null) return;

            Transform parent = go.transform.parent;
            if (parent != null)
            {
                ulong parentID = GetID(parent.gameObject);
                if (parentID != 0 && _goIDs.TryGetValue(parentID, out GOCacheEntry parentEntry) && parentEntry.MatchesPrefabGUID(guid)) return;
            }

            DetailedFor(result, guid)[go] = new List<SceneRefInfo>();
        }

        private void AddComponentAssetRefs(Dictionary<string, Dictionary<GameObject, List<SceneRefInfo>>> result, HashSet<string> guids, HashSet<string> prefabGUIDs,
            GOCacheEntry entry, ulong goID, KeyValuePair<ulong, CompRefs> compEntry, ref GameObject go)
        {
            List<AssetRef> assets = compEntry.Value.assets;
            if (assets == null) return;

            for (int i = 0; i < assets.Count; i++)
            {
                string guid = assets[i].guid;
                if (!guids.Contains(guid)) continue;
                if (prefabGUIDs.Contains(guid) && entry.MatchesPrefabGUID(guid)) continue;

                string prop = assets[i].propertyPath;
                if (prop == "m_CorrespondingSourceObject" || prop == "m_PrefabInstance" || prop == "m_PrefabAsset") continue;

                if (go == null) go = GetObject(goID) as GameObject;
                if (go == null) return;

                var detailed = DetailedFor(result, guid);
                if (!detailed.TryGetValue(go, out var refInfos))
                {
                    refInfos = new List<SceneRefInfo>();
                    detailed[go] = refInfos;
                }

                refInfos.Add(new SceneRefInfo
                {
                    sourceComponent = GetObject(compEntry.Key) as Component,
                    target = go,
                    propertyPath = prop ?? "",
                    isSceneObject = false
                });
            }
        }

        private static Dictionary<GameObject, List<SceneRefInfo>> DetailedFor(Dictionary<string, Dictionary<GameObject, List<SceneRefInfo>>> result, string guid)
        {
            if (result.TryGetValue(guid, out var detailed)) return detailed;
            detailed = new Dictionary<GameObject, List<SceneRefInfo>>();
            result[guid] = detailed;
            return detailed;
        }

        // GameObjects referencing the asset, counted from the saved data so the scene does not have to be loaded
        public int CountObjectsReferencingAsset(string assetGUID)
        {
            if (string.IsNullOrEmpty(assetGUID) || _goIDs == null) return 0;

            var count = 0;
            foreach (var entry in _goIDs.Values)
            {
                if (entry.MatchesPrefabGUID(assetGUID)) { count++; continue; }

                foreach (var compRefs in entry.compsWithRefs.Values)
                {
                    if (!HoldsAsset(compRefs, assetGUID)) continue;
                    count++;
                    break;
                }
            }

            return count;
        }

        private static bool HoldsAsset(CompRefs compRefs, string assetGUID)
        {
            if (compRefs.assets == null) return false;
            foreach (var asset in compRefs.assets)
            {
                if (asset.guid != assetGUID) continue;
                var prop = asset.propertyPath;
                if (prop != "m_CorrespondingSourceObject" && prop != "m_PrefabInstance" && prop != "m_PrefabAsset") return true;
            }

            return false;
        }

        public int GetGameObjectUsageCount(GameObject go)
        {
            if (!go) return 0;

            ulong goID = GetID(go);
            if (goID == 0) return 0;

            int count = _goUsedByCount.TryGetValue(goID, out int scanned) ? scanned : 0;
            return count + GetInternalUsageCount(go);
        }
    }
}
