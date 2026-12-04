using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;

namespace vietlabs.fr2
{
    internal partial class FR2_Cache
    {
        internal List<List<string>> ScanSimilar(Action IgnoreWhenScan, Action IgnoreFolderWhenScan, List<string> nameEmbeddedPaths)
        {
            if (!isReady)
            {
                FR2_LOG.LogWarning("ScanSimilar() call when FR2_Cache is not ready!");
                return new List<List<string>>();
            }
            
            var dict = new Dictionary<string, List<FR2_Asset>>(_map.Count);
            foreach (KeyValuePair<string, FR2_Asset> item in _map)
            {
                if (item.Value == null) continue;
                if (item.Value.IsMissing || item.Value.IsFolder) continue;
                if (item.Value.inPlugins) continue;
                if (item.Value.inEditor) continue;
                if (item.Value.IsExcluded) continue;
                if (!item.Value.assetPath.StartsWith("Assets/")) continue;
                if (IsModelDerivedMaterial(item.Value)) continue;
                if (FR2_Setting.IsTypeExcluded(FR2_AssetGroupDrawer.GetIndex(item.Value.extension)))
                {
                    if (IgnoreWhenScan != null) IgnoreWhenScan();
                    continue;
                }

                if (FR2_DuplicateSignature.EmbedsName(item.Value.extension))
                {
                    nameEmbeddedPaths.Add(item.Value.assetPath);
                    continue;
                }

                // Sizes of unparsed files arrive in the background; grouping needs every size now.
                if (!item.Value.hasFileSize && !item.Value.IsCriticalAsset())
                    item.Value.SetStoredFileSize(FR2_FileSizeStore.GetOrRead(item.Value.guid, item.Value.assetPath));

                string hash = item.Value.fileInfoHash;
                if (string.IsNullOrEmpty(hash)) continue;

                if (!dict.TryGetValue(hash, out List<FR2_Asset> list))
                {
                    list = new List<FR2_Asset>();
                    dict.Add(hash, list);
                }

                list.Add(item.Value);
            }

            return dict.Values
                .Where(item => item.Count > 1)
                .Select(item => (size: item[0].fileSize, paths: item.Select(asset => asset.assetPath).ToList()))
                .OrderByDescending(item => item.size)
                .Select(item => item.paths)
                .ToList();
        }

        private static bool IsModelDerivedMaterial(FR2_Asset asset)
        {
            if (asset.extension != ".mat") return false;
            var usedBy = asset.UsedByMap;
            if (usedBy == null || usedBy.Count == 0) return false;
            foreach (var kvp in usedBy)
            {
                if (kvp.Value == null) continue;
                if (kvp.Value.type != FR2_Asset.AssetType.MODEL) return false;
            }
            return true;
        }

        private static bool ShouldExcludeFromUnused(FR2_Asset v, HashSet<string> addressable)
        {
            if (v.IsMissing || v.IsScript || v.IsFolder || v.assetPath.IsInSpecialFolder()) return true;
            if (!v.assetPath.StartsWith("Assets/")) return true;
            if (v.forcedIncludedInBuild) return true;
            if (v.assetName == "LICENSE") return true;

            var ignoreList = FR2_Setting.IgnoreAsset;
            foreach (var ignore in ignoreList)
            {
                if (v.assetPath.Equals(ignore, StringComparison.OrdinalIgnoreCase)) return true;
                if (v.assetPath.StartsWith(ignore, StringComparison.OrdinalIgnoreCase) &&
                    v.assetPath.Length > ignore.Length && v.assetPath[ignore.Length] == '/') return true;
            }

            string ext = FR2_StringCache.GetCachedExtension(v.assetPath);
            Type assetType = AssetDatabase.GetMainAssetTypeAtPath(v.assetPath);
            if (string.IsNullOrEmpty(ext) || assetType == typeof(DefaultAsset)) return true;

            if (SPECIAL_USE_ASSETS.Contains(v.assetPath)) return true;
            if (SPECIAL_EXTENSIONS.Contains(v.extension)) return true;
            if (v.type == FR2_Asset.AssetType.DLL) return true;
            if (v.type == FR2_Asset.AssetType.SCRIPT) return true;
            if (v.type == FR2_Asset.AssetType.UNKNOWN) return true;
            if (addressable.Contains(v.guid)) return true;
            if (v.IsExcluded) return true;
            if (!string.IsNullOrEmpty(v.AtlasName)) return true;
            if (!string.IsNullOrEmpty(v.AssetBundleName)) return true;
            if (!string.IsNullOrEmpty(v.AddressableName)) return true;
            return false;
        }

        private static HashSet<string> CollectBuildSceneGuids()
        {
            var guids = new HashSet<string>();
            AddSceneGuids(EditorBuildSettings.scenes, guids);
            AddBuildProfileSceneGuids(guids);
            return guids;
        }

        // BuildProfile exists only in Unity 6+, so it is read by reflection instead of a direct type reference
        private static void AddBuildProfileSceneGuids(HashSet<string> guids)
        {
            Type profileType = FR2_Unity.GetType("UnityEditor.Build.Profile.BuildProfile");
            PropertyInfo scenesProperty = profileType?.GetProperty("scenes", BindingFlags.Public | BindingFlags.Instance);
            if (scenesProperty == null) return;

            foreach (string profileGuid in AssetDatabase.FindAssets("t:BuildProfile"))
            {
                var profile = AssetDatabase.LoadAssetAtPath(AssetDatabase.GUIDToAssetPath(profileGuid), profileType);
                if (profile != null) AddSceneGuids(scenesProperty.GetValue(profile) as EditorBuildSettingsScene[], guids);
            }
        }

        private static void AddSceneGuids(EditorBuildSettingsScene[] scenes, HashSet<string> guids)
        {
            if (scenes == null) return;
            foreach (EditorBuildSettingsScene scene in scenes)
            {
                string guid = AssetPathToGUID(scene.path);
                if (!string.IsNullOrEmpty(guid)) guids.Add(guid);
            }
        }

        // A scene in any build list counts as used even when disabled; other scenes only in the aggressive check.
        private static bool IsSceneUsedAsRoot(FR2_Asset v, HashSet<string> buildScenes, bool aggressive)
        {
            if (v.extension != ".unity") return false;
            return !aggressive || buildScenes.Contains(v.guid);
        }

        internal List<FR2_Asset> ScanUnused(bool recursive = true, HashSet<string> directlyUnused = null)
        {
            if (!isReady)
            {
                FR2_LOG.LogWarning("ScanUnused() call when FR2_Cache is not ready!");
                return new List<FR2_Asset>();
            }

            // Get Addressable assets - optimized to avoid LINQ
            var addressable = new HashSet<string>();
            if (FR2_Addressable.isOk)
            {
                var addresses = FR2_Addressable.GetAddresses();
                foreach (var kvp in addresses)
                {
                    foreach (var guid in kvp.Value.assetGUIDs)
                    {
                        addressable.Add(guid);
                    }
                    foreach (var guid in kvp.Value.childGUIDs)
                    {
                        addressable.Add(guid);
                    }
                }
            }

            bool aggressive = FR2_SettingExt.aggressiveUnusedCheck;
            HashSet<string> buildScenes = aggressive ? CollectBuildSceneGuids() : null;
            var result = new List<FR2_Asset>();
            var unusedAssets = new HashSet<string>();
            
            foreach (KeyValuePair<string, FR2_Asset> item in _map)
            {
                FR2_Asset v = item.Value;
                
                if (ShouldExcludeFromUnused(v, addressable) || IsSceneUsedAsRoot(v, buildScenes, aggressive)) continue;

                if ((v.extension == ".spriteatlas" || v.extension == ".spriteatlasv2") && v.UsedByMap.Count > 0) continue;

                if (v.UsedByMap.Count == 0)
                {
                    result.Add(v);
                    unusedAssets.Add(v.guid);
                    directlyUnused?.Add(v.guid);
                }
            }
            
            // If not recursive, return the level 1 results
            if (!recursive)
            {
                result.Sort((item1, item2) => item1.extension == item2.extension
                    ? string.Compare(item1.assetPath, item2.assetPath, StringComparison.Ordinal)
                    : string.Compare(item1.extension, item2.extension, StringComparison.Ordinal));
                    
                return result;
            }
            
            // Recursive scan for higher level unused assets
            bool foundNewUnused = true;
            while (foundNewUnused)
            {
                foundNewUnused = false;
                var newUnusedAssets = new HashSet<string>();
                
                foreach (KeyValuePair<string, FR2_Asset> item in _map)
                {
                    FR2_Asset v = item.Value;
                    
                    if (unusedAssets.Contains(v.guid)) continue;
                    if (ShouldExcludeFromUnused(v, addressable) || IsSceneUsedAsRoot(v, buildScenes, aggressive)) continue;

                    if (v.UsedByMap.Count > 0)
                    {
                        bool onlyUsedByUnusedAssets = true;
                        foreach (var usedBy in v.UsedByMap)
                        {
                            if (!unusedAssets.Contains(usedBy.Key))
                            {
                                onlyUsedByUnusedAssets = false;
                                break;
                            }
                        }
                        
                        if (onlyUsedByUnusedAssets)
                        {
                            result.Add(v);
                            newUnusedAssets.Add(v.guid);
                            foundNewUnused = true;
                        }
                    }
                }
                
                unusedAssets.UnionWith(newUnusedAssets);
            }

            result.Sort((item1, item2) => item1.extension == item2.extension
                ? string.Compare(item1.assetPath, item2.assetPath, StringComparison.Ordinal)
                : string.Compare(item1.extension, item2.extension, StringComparison.Ordinal));

            return result;
        }
    }
} 