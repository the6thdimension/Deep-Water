using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityObject = UnityEngine.Object;


namespace vietlabs.fr2
{
    internal partial class FR2_SceneRef
    {
        private static Dictionary<string, FR2_Ref> refs = new Dictionary<string, FR2_Ref>();
        private static string[] cacheAssetGuids;
        private static Action<Dictionary<string, FR2_Ref>> onFindRefInSceneComplete;

        public static void FindSceneUseSceneObjectsAsync(GameObject[] targets, Action<Dictionary<string, FR2_Ref>> onComplete)
        {
            FR2_SceneCache.FindSceneUseSceneObjectsAsync(targets, onComplete);
        }

        public static void FindSceneBackwardReferencesAsync(GameObject[] targets, Action<Dictionary<string, FR2_Ref>> onComplete)
        {
            FR2_SceneCache.FindSceneBackwardReferencesAsync(targets, onComplete);
        }

        public static void FindSceneInSceneAsync(GameObject[] targets, Action<Dictionary<string, FR2_Ref>> onComplete)
        {
            FR2_SceneCache.FindSceneInSceneAsync(targets, onComplete);
        }

        public static Dictionary<string, FR2_Ref> FindRefInScene(
            string[] assetGUIDs, bool depth,
            Action<Dictionary<string, FR2_Ref>> onComplete)
        {
            cacheAssetGuids = assetGUIDs;
            onFindRefInSceneComplete = onComplete;
            if (FR2_SceneCache.hasCache)
            {
                FindRefInScene();
            }
            else
            {
                FR2_SceneCache.onReady -= FindRefInScene;
                FR2_SceneCache.onReady += FindRefInScene;
            }

            return refs;
        }

        private static void FindRefInScene()
        {
            refs.InitializeOrClear();

            for (var i = 0; i < cacheAssetGuids.Length; i++)
            {
                var asset = FR2_Cache.GetAsset(cacheAssetGuids[i]);
                if (asset == null) continue;

                Add(refs, asset, 0);
                ApplyFilter(refs, asset);
            }

            if (onFindRefInSceneComplete != null) onFindRefInSceneComplete(refs);
            FR2_SceneCache.onReady -= FindRefInScene;
        }

        private static void ApplyFilter(Dictionary<string, FR2_Ref> refs, FR2_Asset asset)
        {
            string targetPath = FR2_Cache.GUIDToAssetPath(asset.guid);
            if (string.IsNullOrEmpty(targetPath)) return;

            if (targetPath != asset.assetPath) asset.MarkAsMoved();

            var target = AssetDatabase.LoadAssetAtPath(targetPath, typeof(UnityObject));
            if (target == null) return;

            var hitGUIDs = SearchSceneCachesForAssets(refs, new[] { asset.guid });

            if (hitGUIDs.Count == 0 && IsLeafAsset(asset))
                ResolveIndirectSceneRefs(refs, asset);
        }

        // Users of a leaf asset, up to 4 levels out, descending only through users no scene object references.
        // Each level is one batched search: a texture can have hundreds of users, and each search walks the whole scene cache.
        private static void ResolveIndirectSceneRefs(Dictionary<string, FR2_Ref> refs, FR2_Asset asset)
        {
            var visited = new HashSet<string> { asset.guid };
            var level = new List<FR2_Asset> { asset };
            var users = new Dictionary<string, FR2_Asset>();

            for (int depth = 0; depth <= 3 && level.Count > 0; depth++)
            {
                users.Clear();
                foreach (FR2_Asset parent in level)
                    CollectUsers(parent, visited, users);

                var hitGUIDs = SearchSceneCachesForAssets(refs, users.Keys);
                level.Clear();
                foreach (var kvp in users)
                    if (!hitGUIDs.Contains(kvp.Key)) level.Add(kvp.Value);
            }
        }

        // UsedByMap can be circular (A uses B, B uses A); visited keeps every asset to one search.
        private static void CollectUsers(FR2_Asset asset, HashSet<string> visited, Dictionary<string, FR2_Asset> users)
        {
            var usedByMap = asset.UsedByMap;
            if (usedByMap == null) return;

            foreach (var kvp in usedByMap)
            {
                FR2_Asset user = kvp.Value;
                if (user == null || user.IsMissing) continue;
                if (string.IsNullOrEmpty(FR2_Cache.GUIDToAssetPath(user.guid))) continue;
                if (visited.Add(user.guid)) users[user.guid] = user;
            }
        }

        private static bool IsLeafAsset(FR2_Asset asset)
        {
            string ext = asset.extension;
            if (string.IsNullOrEmpty(ext)) return false;
            switch (ext)
            {
                case ".png": case ".jpg": case ".jpeg": case ".tga": case ".psd":
                case ".tif": case ".tiff": case ".gif": case ".bmp": case ".exr":
                case ".hdr": case ".svg":
                case ".shader": case ".shadergraph": case ".shadersubgraph":
                case ".cginc": case ".hlsl": case ".glslinc":
                case ".wav": case ".mp3": case ".ogg": case ".aif": case ".aiff":
                case ".flac": case ".it": case ".mod": case ".s3m": case ".xm":
                case ".ttf": case ".otf": case ".fnt":
                case ".cubemap": case ".renderTexture":
                    return true;
                default:
                    return false;
            }
        }

        private static HashSet<string> SearchSceneCachesForAssets(Dictionary<string, FR2_Ref> refs, ICollection<string> assetGUIDs)
        {
            var hitGUIDs = new HashSet<string>();
            var api = FR2_SceneCache.Api;
            if (api == null || assetGUIDs.Count == 0) return hitGUIDs;

            for (int i = 0; i < FR2_Unity.SceneCount; i++)
            {
                Scene scene = FR2_Unity.GetSceneAt(i);
                if (!scene.isLoaded) continue;

                SceneCache2 sceneCache = api.GetSceneCacheForScene(scene);
                if (sceneCache == null) continue;
                if (!sceneCache.HasServableData) continue;

                AddDetailedResults(refs, sceneCache.FindDetailedReferencesToAssets(assetGUIDs), hitGUIDs);
            }

            AddUnloadedSceneResults(refs, api, assetGUIDs, hitGUIDs);

            var prefabStage = PrefabStageUtility.GetCurrentPrefabStage();
            if (prefabStage != null)
            {
                SceneCache2 prefabCache = api.GetSceneCacheForScene(prefabStage.scene);
                if (prefabCache != null && prefabCache.HasServableData)
                {
                    AddDetailedResults(refs, prefabCache.FindDetailedReferencesToAssets(assetGUIDs), hitGUIDs);
                }
                else if (hitGUIDs.Count == 0 && FR2_OperationGate.Policy.allowSceneAutoBootstrap)
                {
                    FR2_SceneCache.onReady -= FindRefInScene;
                    FR2_SceneCache.onReady += FindRefInScene;

                    if (prefabCache == null || prefabCache.CurrentStatus != SceneCache2.Status.Scanning)
                        api.RefreshSceneCache2(false);
                }
            }

            return hitGUIDs;
        }

        private const string UnloadedScenesGroup = "Scenes not loaded";

        private static readonly Dictionary<string, (DateTime stamp, SceneCache2 cache)> _diskCaches = new Dictionary<string, (DateTime, SceneCache2)>();

        // Scenes that are not open but were scanned before (this session or an earlier one): one row per scene, double-click opens it at the exact object
        private static void AddUnloadedSceneResults(Dictionary<string, FR2_Ref> refs, FR2_SceneCache api, ICollection<string> assetGUIDs, HashSet<string> hitGUIDs)
        {
            var caches = ScannedSceneCaches(api);
            foreach (string guid in assetGUIDs)
            {
                var target = FR2_Cache.GetAsset(guid);
                if (target == null) continue;

                foreach (var cache in caches)
                    if (AddUnloadedRow(refs, cache, target) > 0) hitGUIDs.Add(guid);
            }
        }

        private static List<SceneCache2> ScannedSceneCaches(FR2_SceneCache api)
        {
            var caches = new List<SceneCache2>();
            var seen = new HashSet<string>();
            if (api.AllSceneCaches != null)
            {
                foreach (var cache in api.AllSceneCaches)
                {
                    if (cache.IsRuntimeScene || !cache.HasServableData) continue;
                    seen.Add(cache.SceneGUID);
                    caches.Add(cache);
                }
            }

            if (!Directory.Exists(SceneCache2.CacheDirectory)) return caches;
            foreach (var file in Directory.GetFiles(SceneCache2.CacheDirectory, "*.cache"))
            {
                var guid = Path.GetFileNameWithoutExtension(file);
                if (seen.Contains(guid)) continue;

                var cache = DiskCache(guid, file);
                if (cache != null) caches.Add(cache);
            }

            return caches;
        }

        // Cache files of scenes that are not in memory are read once and kept until the file changes
        private static SceneCache2 DiskCache(string guid, string file)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith(".unity", StringComparison.Ordinal)) return null;

            var stamp = File.GetLastWriteTimeUtc(file);
            if (_diskCaches.TryGetValue(guid, out var known) && known.stamp == stamp) return known.cache;

            var cache = new SceneCache2(guid, path);
            if (!cache.LoadFromCache()) cache = null;
            _diskCaches[guid] = (stamp, cache);
            return cache;
        }

        private static int AddUnloadedRow(Dictionary<string, FR2_Ref> refs, SceneCache2 cache, FR2_Asset target)
        {
            if (!cache.ScenePath.EndsWith(".unity", StringComparison.Ordinal)) return 0;
            if (SceneManager.GetSceneByPath(cache.ScenePath).isLoaded) return 0;

            var sceneAsset = FR2_Cache.GetAsset(cache.SceneGUID);
            if (sceneAsset == null || refs.ContainsKey(sceneAsset.guid)) return 0;
            if (cache.CountObjectsReferencingAsset(target.guid) == 0) return 0;

            refs.Add(sceneAsset.guid, new FR2_Ref(1, 1, sceneAsset, target, UnloadedScenesGroup));
            return 1;
        }

        private static void AddDetailedResults(Dictionary<string, FR2_Ref> refs, Dictionary<string, Dictionary<GameObject, List<SceneRefInfo>>> byAsset, HashSet<string> hitGUIDs)
        {
            foreach (var kvp in byAsset)
                if (AddDetailedResults(refs, kvp.Value) > 0) hitGUIDs.Add(kvp.Key);
        }

        private static int AddDetailedResults(Dictionary<string, FR2_Ref> refs, Dictionary<GameObject, List<SceneRefInfo>> detailed)
        {
            int count = 0;
            foreach (var kvp in detailed)
            {
                var go = kvp.Key;
                if (!go) continue;
                count++;

                var targetId = FR2_Unity.GetInstanceId(go).ToString();
                if (!refs.ContainsKey(targetId))
                    refs.Add(targetId, new FR2_SceneRef(1, go));

                if (kvp.Value.Count > 0 && refs[targetId] is FR2_SceneRef sr)
                {
                    sr.sourceRefs.AddRange(kvp.Value);
                    sr.MarkGroupingDirty();
                }
            }
            return count;
        }

        private static void Add(Dictionary<string, FR2_Ref> refs, FR2_Asset asset, int depth)
        {
            string targetId = asset.guid;
            if (!refs.ContainsKey(targetId)) refs.Add(targetId, new FR2_Ref(0, depth, asset, null));
        }

        private static void Add(Dictionary<string, FR2_Ref> refs, UnityObject target, int depth)
        {
            if (target == null) return;
            var targetId = FR2_Unity.GetInstanceId(target).ToString();
            if (!refs.ContainsKey(targetId)) refs.Add(targetId, new FR2_SceneRef(depth, target));
        }
    }
}
