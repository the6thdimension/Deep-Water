using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    internal partial class FR2_RefDrawer
    {
        public void SetRefs(Dictionary<string, FR2_Ref> dictRefs, bool hasSelection = true)
        {
            ValidateRefs(dictRefs);
            refs = dictRefs;
            SetupRefCallbacks();
            hasValidSelection = hasSelection;
            dirty = true;
        }
        
        private void SetupRefCallbacks() 
        {
            if (refs == null) return;
            foreach (var kvp in refs)
            {
                var rf = kvp.Value;
                rf.OnCtrlClick = HandleRefCtrlClick;
                rf.OnAltClick = HandleRefAltClick;
                rf.OnShiftClick = HandleRefShiftClick;
            }
        }

        void ValidateRefs(Dictionary<string, FR2_Ref> dictRefs)
        {
            if (dictRefs == null) return;
            bool hasScene = false, hasAsset = false;
            foreach (var kvp in dictRefs)
            {
                if (kvp.Value.isSceneRef) hasScene = true;
                else hasAsset = true;
                if (hasScene && hasAsset) { FR2_LOG.LogWarning("Mixed content???"); return; }
            }
        }

        private FR2_TimeSlice _resetUsageTimeSlice;
        private FR2_TimeSlice _resetSceneTimeSlice;

        public FR2_RefDrawer Reset(string[] assetGUIDs, bool isUsage)
        {
            gBookmarkCache.Clear();
            hasValidSelection = assetGUIDs != null && assetGUIDs.Length > 0;
            _resetUsageTimeSlice?.Stop();
            _resetUsageTimeSlice = null;
            _resetSceneTimeSlice?.Stop();
            _resetSceneTimeSlice = null;

            if (!hasValidSelection)
            {
                _loading = false;
                refs = new Dictionary<string, FR2_Ref>();
                SetupRefCallbacks();
                dirty = true;
                if (list != null) list.Clear();
                return this;
            }

            BeginLoading();
            _resetUsageTimeSlice = FR2_Ref.FindRefsAsync(assetGUIDs, isUsage, true, 0, result =>
            {
                _resetUsageTimeSlice = null;
                _loading = false;
                refs = result;
                SetupRefCallbacks();
                dirty = true;
                if (list != null) list.Clear();
                window?.Repaint();
            });
            return this;
        }

        public void Reset(Dictionary<string, FR2_Ref> newRefs)
        {
            if (refs == null) refs = new Dictionary<string, FR2_Ref>();
            refs.Clear();
            ValidateRefs(newRefs);
            
            foreach (KeyValuePair<string, FR2_Ref> kvp in newRefs)
                refs.Add(kvp.Key, kvp.Value);

            SetupRefCallbacks();
            hasValidSelection = true;
            dirty = true;
            if (list != null) list.Clear();
        }

        public FR2_RefDrawer Reset(GameObject[] objs, bool findDept, bool findPrefabInAsset)
        {
            _resetUsageTimeSlice?.Stop();
            _resetUsageTimeSlice = null;
            _resetSceneTimeSlice?.Stop();
            _resetSceneTimeSlice = null;

            hasValidSelection = objs != null && objs.Length > 0;
            if (!hasValidSelection)
            {
                _loading = false;
                refs = new Dictionary<string, FR2_Ref>();
                dirty = true;
                if (list != null) list.Clear();
                return this;
            }

            // The previous result stays up until this one is complete (or the loading message takes over).
            var found = new Dictionary<string, FR2_Ref>();
            BeginLoading();
            _resetSceneTimeSlice = FR2_Ref.FindUsageSceneWithDetailsAsync(objs, findDept, sceneRefs =>
            {
                foreach (KeyValuePair<string, FR2_Ref> kvp in sceneRefs)
                {
                    if (kvp.Value.isSceneRef) continue;
                    if (!found.ContainsKey(kvp.Key))
                        found.Add(kvp.Key, kvp.Value);
                }

                if (findPrefabInAsset)
                {
                    for (var i = 0; i < objs.Length; i++)
                    {
                        if (!PrefabUtility.IsAnyPrefabInstanceRoot(objs[i])) continue;
                        string guid = FR2_Unity.GetPrefabParent(objs[i]);
                        if (string.IsNullOrEmpty(guid)) continue;
                        if (found.ContainsKey(guid)) continue;
                        FR2_Asset asset = FR2_Cache.GetAsset(guid);
                        if (asset == null) continue;
                        found.Add(guid, new FR2_Ref(found.Count, 1, asset, null));
                    }
                }

                var refKeys = new string[found.Count];
                found.Keys.CopyTo(refKeys, 0);
                if (refKeys.Length == 0)
                {
                    _resetSceneTimeSlice = null;
                    _loading = false;
                    refs = found;
                    SetupRefCallbacks();
                    dirty = true;
                    if (list != null) list.Clear();
                    window?.Repaint();
                    return;
                }

                _resetSceneTimeSlice = FR2_Ref.FindUsageAsync(refKeys, 1, usageRefs =>
                {
                    _resetSceneTimeSlice = null;
                    _loading = false;
                    refs = found;
                    foreach (KeyValuePair<string, FR2_Ref> kvp in usageRefs)
                    {
                        if (found.ContainsKey(kvp.Key)) continue;
                        found.Add(kvp.Key, kvp.Value);
                    }

                    SetupRefCallbacks();
                    dirty = true;
                    if (list != null) list.Clear();
                    window?.Repaint();
                });
            });
            return this;
        }

        public FR2_RefDrawer Reset(string[] assetGUIDs)
        {
            hasValidSelection = assetGUIDs != null && assetGUIDs.Length > 0;
            refs = FR2_SceneRef.FindRefInScene(assetGUIDs, true, SetRefInScene);
            SetupRefCallbacks();
            dirty = true;
            if (list != null) list.Clear();
            return this;
        }

        private void SetRefInScene(Dictionary<string, FR2_Ref> data)
        {
            refs = data;
            SetupRefCallbacks();
            dirty = true;
            if (list != null) list.Clear();
        }

        public FR2_RefDrawer ResetSceneInScene(GameObject[] objs)
        {
            hasValidSelection = objs != null && objs.Length > 0;
            if (hasValidSelection) BeginLoading();
            else _loading = false;
            FR2_SceneCache.FindSceneInSceneAsync(objs, (results) => {
                _loading = false;
                refs = results;
                SetupRefCallbacks();
                dirty = true;
                if (list != null) list.Clear();
            });
            return this;
        }

        public FR2_RefDrawer ResetSceneUseSceneObjects(GameObject[] objs)
        {
            hasValidSelection = objs != null && objs.Length > 0;
            if (hasValidSelection) BeginLoading();
            else _loading = false;
            FR2_SceneCache.FindSceneUseSceneObjectsAsync(objs, (results) => {
                _loading = false;
                refs = results;
                SetupRefCallbacks();
                dirty = true;
                if (list != null) list.Clear();
            });
            return this;
        }

        internal string unusedSummary;
        internal readonly HashSet<string> directlyUnused = new HashSet<string>();
        private bool summarizeList; // the Unused view: summary covers the rows that pass the panel filters

        public FR2_RefDrawer ResetUnusedAsset(bool recursive = true)
        {
            directlyUnused.Clear();
            List<FR2_Asset> lst = FR2_Cache._inst.ScanUnused(recursive, directlyUnused);
            refs = lst.ToDictionary(x => x.guid, x => new FR2_Ref(0, 1, x, null));
            summarizeList = true;
            SetupRefCallbacks();
            hasValidSelection = true;
            dirty = true;
            if (list != null) list.Clear();
            return this;
        }

        public void RefreshSort()
        {
            if (list == null) return;
            list.RemoveAll(item => item == null ||
                 (item.isSceneRef 
                     ? (item.component == null)
                     : (item.asset == null)
                 ));
            
            if (summarizeList)
            {
                long bytes = 0;
                foreach (FR2_Ref item in list) bytes += item.asset?.fileSize ?? 0;
                unusedSummary = list.Count + " unused assets, " + EditorUtility.FormatBytes(bytes) + " of files";
            }

            var sortMode = getSortMode();
            if (customSort != null)
                list.Sort(customSort);
            else
                list.Sort((r1, r2) =>
                {
                    bool isMixed = r1.isSceneRef != r2.isSceneRef;
                    if (isMixed)
                    {
                        var v1 = r1.isSceneRef ? 1 : 0;
                        var v2 = r2.isSceneRef ? 1 : 0;
                        return v2.CompareTo(v1);
                    }

                    if (r1.isSceneRef && r2.isSceneRef)
                        return SortSceneRefs((FR2_SceneRef)r1, (FR2_SceneRef)r2, sortMode);

                    if (r1.asset == null) return -1;
                    if (r2.asset == null) return 1;
                    return SortAssetRefs(r1, r2, sortMode);
                });
            
            groupDrawer.hideGroupIfPossible = getGroupMode() == GroupMode.None;
            groupDrawer.Reset(list,
                rf =>
                {
                    if (rf == null) return null;
                    return rf.isSceneRef ? rf.GetSceneObjId() : rf.asset?.guid;
                }, GetGroup, SortGroup);
        }

        private void ApplyFilter()
        {
            dirty = false;
            _columnsDirty = true;

            _filteredOutMessage = null;
            scopeExcludeCount = 0;
            searchExcludeCount = 0;
            typeExcludeCount = 0;

            if (refs == null) return;

            if (list == null) list = new List<FR2_Ref>();
            else list.Clear();

            if (skipFilter)
            {
                foreach (KeyValuePair<string, FR2_Ref> item in refs)
                    list.Add(item.Value);
                RefreshSort();
                return;
            }

            if (!applyAssetPanelFilters)
            {
                foreach (KeyValuePair<string, FR2_Ref> item in refs)
                    list.Add(item.Value);
                RefreshSort();
                return;
            }

            int minScore = searchTerm.Length;
            string term1 = searchTerm;
            if (!caseSensitive) term1 = term1.ToLower();
            string term2 = term1.Replace(" ", string.Empty);
            bool filterBySearch = showSearch && !string.IsNullOrEmpty(searchTerm);

            excludeCount = 0;

            foreach (KeyValuePair<string, FR2_Ref> item in refs)
            {
                FR2_Ref r = item.Value;

                if (!r.isSceneRef && r.asset != null && FR2_Setting.IsAssetPathIgnored(r.asset.assetPath))
                {
                    excludeCount++;
                    continue;
                }

                if (!r.isSceneRef && r.asset != null && !FR2_SettingExt.IsAssetSourceVisible(r.asset))
                {
                    excludeCount++;
                    continue;
                }

                // Each filter counts what it alone hides, so one asset can count under several filters.
                bool outOfScope = !r.isSceneRef && r.asset != null && !r.asset.IsInScope();
                bool outBySearch = false;
                r.matchingScore = 0;

                if (filterBySearch)
                {
                    string name1 = r.isSceneRef ? (r as FR2_SceneRef)?.sceneFullPath : r.asset.assetName;
                    string name2 = name1?.Replace(" ", string.Empty);

                    int score1 = FR2_Helper.StringMatch(term1, name1);
                    int score2 = FR2_Helper.StringMatch(term2, name2);

                    r.matchingScore = Mathf.Max(score1, score2);
                    outBySearch = r.matchingScore <= minScore;
                }

                bool outByType = FR2_Setting.IsTypeExcluded(r.type);

                if (outOfScope) scopeExcludeCount++;
                if (outBySearch) searchExcludeCount++;
                if (outByType) typeExcludeCount++;

                if (outOfScope || outBySearch || outByType)
                {
                    excludeCount++;
                    continue;
                }

                list.Add(r);
            }

            if (excludeCount > 0 && list.Count == 0) _filteredOutMessage = BuildFilteredOutMessage();
            RefreshSort();
        }

        private string BuildFilteredOutMessage()
        {
            string reasons = string.Empty;
            if (scopeExcludeCount > 0) reasons += scopeExcludeCount + " by scope, ";
            if (searchExcludeCount > 0) reasons += searchExcludeCount + " by search, ";
            if (typeExcludeCount > 0) reasons += typeExcludeCount + " by type, ";

            if (reasons.Length == 0) return excludeCount + " assets found, all hidden by the Ignore list or the Packages / Built-in toggles";
            return excludeCount + " assets found, all hidden by the filters: " + reasons.Substring(0, reasons.Length - 2);
        }

        private string GetGroup(FR2_Ref rf)
        {
            if (customGetGroup != null) return customGetGroup(rf);
            if (rf.depth == 0) return level0Group;
            if (getGroupMode() == GroupMode.None) return string.Empty;

            FR2_SceneRef sr = null;
            if (rf.isSceneRef)
            {
                sr = rf as FR2_SceneRef;
                if (sr == null) return null;
            }

            if (!rf.isSceneRef && rf.asset.IsExcluded) return null;

            switch (getGroupMode())
            {
                case GroupMode.Extension:
                    return rf.isSceneRef ? sr.targetType
                        : string.IsNullOrEmpty(rf.asset.extension) ? "(no extension)" : rf.asset.extension;
                case GroupMode.Type:
                    return rf.isSceneRef ? sr.targetType : FR2_AssetGroupDrawer.FILTERS[rf.type].name;
                case GroupMode.Folder:
                    return rf.isSceneRef ? sr.scenePath : rf.asset.assetFolder;
                case GroupMode.Dependency:
                    return rf.depth == 1 ? "Direct Usage" : "Indirect Usage";
                case GroupMode.Depth:
                    return "Level " + rf.depth;
                case GroupMode.Atlas:
                    return rf.isSceneRef ? "(not in atlas)" : string.IsNullOrEmpty(rf.asset.AtlasName) ? "(not in atlas)" : rf.asset.AtlasName;
                case GroupMode.AssetBundle:
                    return rf.isSceneRef ? "(not in assetbundle)" : string.IsNullOrEmpty(rf.asset.AssetBundleName) ? "(not in assetbundle)" : rf.asset.AssetBundleName;
                case GroupMode.Bundle:
                    return string.IsNullOrEmpty(rf.group) ? "(no group)" : rf.group;
                case GroupMode.Component:
                    if (sr == null) return "(not scene ref)";
                    return GetFirstSourceComponentLabel(sr);
                case GroupMode.Property:
                    if (sr == null) return "(not scene ref)";
                    return GetFirstPropertyPath(sr);
                case GroupMode.GameObject:
                    if (sr == null) return "(not scene ref)";
                    return GetFirstSourceGameObjectName(sr);
                case GroupMode.Hierarchy:
                    if (!rf.isSceneRef) return rf.asset.assetFolder;
                    if (string.IsNullOrEmpty(sr.scenePath)) return "(root)";
                    CacheHierarchyGroup(sr);
                    return sr.scenePath;
            }

            return "(others)";
        }

        internal static readonly Dictionary<string, Component> _sourceComponentCache = new Dictionary<string, Component>();
        internal static readonly Dictionary<string, GameObject> _hierarchyGroupCache = new Dictionary<string, GameObject>();
        
        private static string GetFirstSourceComponentLabel(FR2_SceneRef sr)
        {
            var refs = sr.sourceRefs?.Count > 0 ? sr.sourceRefs : sr.backwardRefs;
            if (refs == null || refs.Count == 0) return "(no source)";
            var comp = refs[0].sourceComponent;
            if (comp == null) return "(missing)";
            string label = comp.gameObject.name + ":" + comp.GetType().Name;
            _sourceComponentCache[label] = comp;
            return label;
        }

        private static string GetFirstPropertyPath(FR2_SceneRef sr)
        {
            var refs = sr.sourceRefs?.Count > 0 ? sr.sourceRefs : sr.backwardRefs;
            if (refs == null || refs.Count == 0) return "(no property)";
            var pp = refs[0].propertyPath;
            if (string.IsNullOrEmpty(pp)) return "(no property)";
            int dot = pp.LastIndexOf('.');
            string name = dot >= 0 ? pp.Substring(dot + 1) : pp;
            return "." + name;
        }

        internal static readonly Dictionary<string, GameObject> _sourceGameObjectCache = new Dictionary<string, GameObject>();

        private static string GetFirstSourceGameObjectName(FR2_SceneRef sr)
        {
            var refs = sr.sourceRefs?.Count > 0 ? sr.sourceRefs : sr.backwardRefs;
            if (refs == null || refs.Count == 0) return "(no source)";
            var comp = refs[0].sourceComponent;
            if (comp == null) return "(missing)";
            string label = comp.gameObject.name;
            _sourceGameObjectCache[label] = comp.gameObject;
            return comp.gameObject.name;
        }

        private static void CacheHierarchyGroup(FR2_SceneRef sr)
        {
            if (_hierarchyGroupCache.ContainsKey(sr.scenePath)) return;
            
            GameObject target = sr.component is GameObject go ? go : (sr.component as Component)?.gameObject;
            if (target == null) return;
            
            Transform parent = target.transform.parent;
            if (parent != null) _hierarchyGroupCache[sr.scenePath] = parent.gameObject;
        }

        private void SortGroup(List<string> groups)
        {
            if (customSortGroup != null)
            {
                customSortGroup(groups);
                return;
            }

            groups.Sort((item1, item2) =>
            {
                if (item1.Contains("(")) return 1;
                if (item2.Contains("(")) return -1;
                return string.Compare(item1, item2, StringComparison.Ordinal);
            });
        }

        private int SortSceneRefs(FR2_SceneRef rs1, FR2_SceneRef rs2, Sort sortMode)
        {
            switch (sortMode)
            {
                case Sort.Type:
                    int typeCompare = string.Compare(rs1.targetType, rs2.targetType, StringComparison.Ordinal);
                    return typeCompare != 0 ? typeCompare : string.Compare(rs1.sceneFullPath, rs2.sceneFullPath, StringComparison.Ordinal);
                case Sort.Path:
                    return string.Compare(rs1.sceneFullPath, rs2.sceneFullPath, StringComparison.Ordinal);
                default:
                    return string.Compare(rs1.sceneFullPath, rs2.sceneFullPath, StringComparison.Ordinal);
            }
        }

        private int SortAssetRefs(FR2_Ref r1, FR2_Ref r2, Sort sortMode)
        {
            switch (sortMode)
            {
                case Sort.Type:
                    string type1 = r1.asset.extension ?? "";
                    string type2 = r2.asset.extension ?? "";
                    int typeCompare = string.Compare(type1, type2, StringComparison.Ordinal);
                    return typeCompare != 0 ? typeCompare : string.Compare(r1.asset.assetPath, r2.asset.assetPath, StringComparison.Ordinal);
                case Sort.Path:
                    return string.Compare(r1.asset.assetPath, r2.asset.assetPath, StringComparison.Ordinal);
                case Sort.Size:
                    int sizeCompare = r2.asset.fileSize.CompareTo(r1.asset.fileSize);
                    return sizeCompare != 0 ? sizeCompare : string.Compare(r1.asset.assetPath, r2.asset.assetPath, StringComparison.Ordinal);
                default:
                    return string.Compare(r1.asset.assetPath, r2.asset.assetPath, StringComparison.Ordinal);
            }
        }

        private int SortAsset(string term11, string term12, string term21, string term22, bool swap)
        {
            int v1 = string.Compare(term11, term12, StringComparison.Ordinal);
            int v2 = string.Compare(term21, term22, StringComparison.Ordinal);
            return swap ? v1 == 0 ? v2 : v1 : v2 == 0 ? v1 : v2;
        }

        internal void CollectAvailableTypeCounts(int[] counts)
        {
            if (!applyAssetPanelFilters) return;
            if (counts == null || counts.Length < FR2_AssetGroupDrawer.FILTERS.Length) return;
            Array.Clear(counts, 0, counts.Length);
            if (refs == null) return;

            bool filterBySearch = showSearch && !string.IsNullOrEmpty(searchTerm);
            string term1 = searchTerm;
            if (!caseSensitive && filterBySearch) term1 = term1.ToLower();
            string term2 = filterBySearch ? term1.Replace(" ", string.Empty) : string.Empty;
            int minScore = filterBySearch ? searchTerm.Length : 0;

            foreach (KeyValuePair<string, FR2_Ref> item in refs)
            {
                FR2_Ref r = item.Value;
                if (r.isSceneRef || r.asset == null) continue;
                if (!FR2_SettingExt.IsAssetSourceVisible(r.asset)) continue;
                if (FR2_Setting.IsAssetPathIgnored(r.asset.assetPath)) continue;
                if (!r.asset.IsInScope()) continue;

                if (filterBySearch)
                {
                    string name1 = r.asset.assetName;
                    string name2 = name1?.Replace(" ", string.Empty);
                    int score1 = FR2_Helper.StringMatch(term1, name1);
                    int score2 = FR2_Helper.StringMatch(term2, name2);
                    if (Mathf.Max(score1, score2) <= minScore) continue;
                }

                counts[r.type]++;
            }
        }
    }
}
