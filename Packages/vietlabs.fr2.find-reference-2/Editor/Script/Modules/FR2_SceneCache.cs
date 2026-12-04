using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace vietlabs.fr2
{
    internal class SceneRefInfo : IEquatable<SceneRefInfo>
    {
        public Component sourceComponent;
        public Object target;
        public string propertyPath;
        public bool isSceneObject;

        public bool IsBackwardRef => target != null && sourceComponent != null;
        public Object GetTargetComponent() => target;

        public GameObject GetGameObjectFromTarget()
        {
            if (ReferenceEquals(target, null)) return null;
            if (target is GameObject targetGO) return targetGO;
            if (target is Component targetComp)
            {
                if (ReferenceEquals(targetComp, null)) return null;
                return targetComp.gameObject;
            }
            return null;
        }

        public bool Equals(SceneRefInfo other)
        {
            if (other == null) return false;
            return sourceComponent == other.sourceComponent &&
                   target == other.target &&
                   propertyPath == other.propertyPath;
        }

        public override bool Equals(object obj) => obj is SceneRefInfo other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = sourceComponent?.GetHashCode() ?? 0;
                hash = hash * 31 + (target?.GetHashCode() ?? 0);
                hash = hash * 31 + (propertyPath?.GetHashCode() ?? 0);
                return hash;
            }
        }
    }

    internal enum SceneCacheStatus
    {
        None,
        Changed,
        Scanning,
        Ready
    }

    [Flags]
    internal enum SceneChangeFlags
    {
        None             = 0,
        PropertyChanged  = 1 << 0,
        Structure        = 1 << 1,
        ComponentAdded   = 1 << 2,
        ComponentRemoved = 1 << 3,
        SceneReset       = 1 << 4,
        UserRefresh      = 1 << 5,
        SceneModify      = PropertyChanged | ComponentAdded | ComponentRemoved,
        SceneAdditive    = Structure
    }

    internal partial class FR2_SceneCache
    {
        private static FR2_SceneCache _api;
        public static Action onReady;
        public static Action onReset;

        private SceneCacheStatus _status = SceneCacheStatus.None;
        private static readonly Dictionary<int, string> _instanceIdStringCache = new Dictionary<int, string>(1000);
        private bool _isDirty;
        private SceneChangeFlags _changeFlags = SceneChangeFlags.None;
        private bool _autoRefresh;
        private bool _focusCatchUpScan;
        private bool _isInvokingOnReady;
        private bool _refreshCacheScheduled;
        private bool _dirtyDuringScan;

        static FR2_SceneCache()
        {
            FR2_Cache.onReady -= EnsureActive;
            FR2_Cache.onReady += EnsureActive;
        }

        internal static void EnsureActive()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            var policy = FR2_OperationGate.Policy;
            if (_api == null && !policy.allowSceneCacheLoad && !policy.allowSceneAutoRefresh) return;
            var api = Api;
            if (api != null)
                api.AutoRefresh = FR2_SettingExt.isSceneAutoRefreshEnabled;
        }

        internal static void EnsureSceneCacheOnPanelOpen()
        {
            if (!FR2_OperationGate.Policy.allowSceneAutoBootstrap) return;
            var api = Api;
            if (api == null) return;
            if (api.HasAnyUsableSceneCache || api.Status == SceneCacheStatus.Scanning) return;
            if (!GameObjectExtensions.HasAnyLoadedScene()) return;
            api.RefreshCache(force: true);
        }

        internal static void CatchUpOnPanelFocus()
        {
            if (!FR2_OperationGate.Policy.sceneRefreshOnFocus) return;
            if (!FR2_WindowRegistry.IsPanelActiveForSceneRefresh) return;
            Api?.RefreshCache(force: false, focusCatchUp: true);
        }

        internal static void HydrateFromDiskIfNeeded()
        {
            if (!FR2_OperationGate.Policy.allowSceneAutoBootstrap) return;
            if (!FR2_Cache.hasCache) return;
            Api?.TryHydrateLoadedScenesFromDisk();
        }

        internal void TryHydrateLoadedScenesFromDisk()
        {
            if (FR2_SettingExt.disable) return;
            InitializeSceneCache2System();
            QueueInterruptedHydrates();

            if (_status == SceneCacheStatus.Scanning) return;

            if (!HasAnyUsableSceneCache) return;

            if (_status != SceneCacheStatus.None && _status != SceneCacheStatus.Changed) return;

            _status = SceneCacheStatus.Ready;
            _isDirty = false;
            _changeFlags = SceneChangeFlags.None;
            onReady?.Invoke();
            FR2_Event.DispatchGlobal<SceneCacheReadyEvent>();
        }

        public int current;
        public int total;
        public int totalScenes => _totalScenesInQueue;
        public int scenesCompleted => _scenesCompleted;
        public string currentSceneName { get; private set; }

        public FR2_SceneCache()
        {
            EditorSceneManager.activeSceneChangedInEditMode -= OnSceneChanged;
            EditorSceneManager.activeSceneChangedInEditMode += OnSceneChanged;

            SceneManager.activeSceneChanged -= OnSceneChanged;
            SceneManager.activeSceneChanged += OnSceneChanged;

            SceneManager.sceneLoaded -= OnSceneChanged;
            SceneManager.sceneLoaded += OnSceneChanged;

            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;

            Undo.postprocessModifications -= OnModify;
            Undo.postprocessModifications += OnModify;

            _autoRefresh = FR2_SettingExt.isSceneAutoRefreshEnabled;

            FR2_Cache.onReady -= OnAssetCacheReady;
            FR2_Cache.onReady += OnAssetCacheReady;
        }

        private void DeferredInit()
        {
            if (FR2_Cache.hasCache) OnAssetCacheReady();
        }

        public static bool hasCache => _api != null
            && (_api._status == SceneCacheStatus.Ready
                || _api._status == SceneCacheStatus.Changed
                || _api.HasAnyUsableSceneCache);

        // Disk-loaded scenes count even before any scan runs (Manual serves read-only cache)
        public bool HasAnyUsableSceneCache
        {
            get
            {
                if (_sceneCaches == null) return false;
                foreach (var kvp in _sceneCaches)
                {
                    if (kvp.Value != null && kvp.Value.HasServableData) return true;
                }
                return false;
            }
        }

        public bool HasPartialCaches
        {
            get
            {
                if (_sceneCaches == null) return false;
                foreach (var kvp in _sceneCaches)
                {
                    if (kvp.Value != null && kvp.Value.CurrentStatus == SceneCache2.Status.Partial)
                        return true;
                }
                return false;
            }
        }

        public static FR2_SceneCache Api
        {
            get
            {
                if (_api != null) return _api;
                var policy = FR2_OperationGate.Policy;
                if (!policy.allowSceneCacheLoad && !policy.allowSceneAutoRefresh) return null;
                if (!FR2_Cache.hasCache) return null;
                var instance = new FR2_SceneCache();
                _api = instance;
                instance.DeferredInit();
                return _api;
            }
        }

        internal static void PauseScans()
        {
            if (_api == null) return;
            bool wasScanning = _api._status == SceneCacheStatus.Scanning;
            _api.StopAllScans();
            _api._refreshCacheScheduled = false;
            if (!wasScanning) return;

            // StopScan drops the completion callback, so reset the manager here or it stays "Scanning" forever.
            // Changed = interrupted, rescan when the policy allows it again.
            _api._scanQueue.Clear();
            _api.currentSceneName = null;
            _api.current = 0;
            _api.total = 0;
            _api._scenesCompleted = 0;
            _api._totalScenesInQueue = 0;
            _api._status = SceneCacheStatus.Changed;
        }

        public static bool isReady => _api != null && _api._status == SceneCacheStatus.Ready;
        public static bool hasInit => _api != null && _api._status != SceneCacheStatus.None;

        public SceneCacheStatus Status
        {
            get => _status;
            set => _status = value;
        }

        public static string GetCachedInstanceIdString(int instanceId)
        {
            if (_instanceIdStringCache.TryGetValue(instanceId, out var cached)) return cached;
            var idString = instanceId.ToString();
            _instanceIdStringCache[instanceId] = idString;
            return idString;
        }

        public bool Dirty
        {
            get => _isDirty;
            set => _isDirty = value;
        }

        public bool AutoRefresh
        {
            get => _autoRefresh;
            set
            {
                if (_autoRefresh == value) return;
                _autoRefresh = value;
                if (!_autoRefresh) return;

                // The queue also takes a scene whose load or scan a pause stopped (cache None or Dirty), which the
                // incremental rescan skips.
                if (_isDirty) ScanAllLoadedScenesIncremental();
                QueueLoadedScenesWithUnscannedObjects();
            }
        }

        private void ScheduleRefreshCache()
        {
            if (!_autoRefresh) return;
            if (_refreshCacheScheduled) return;
            _refreshCacheScheduled = true;
            EditorApplication.delayCall += () =>
            {
                _refreshCacheScheduled = false;
                RefreshCache(false);
            };
        }

        public void RefreshCache(bool force, bool focusCatchUp = false)
        {
            var policy = FR2_OperationGate.Policy;
            bool focusRefresh = !force && focusCatchUp && policy.sceneRefreshOnFocus;
            _focusCatchUpScan = focusRefresh;
            try
            {
                if (!force)
                {
                    bool allowed = policy.allowSceneAutoRefresh
                        || (focusRefresh && FR2_WindowRegistry.IsPanelActiveForSceneRefresh);
                    if (!allowed) return;
                }
                if (FR2_SettingExt.disable) return;
                if (!FR2_Cache.hasCache) return;

                if (FR2_EditorGate.ShouldDeferWork)
                {
                    SetDirty();
                    return;
                }

                if (_status == SceneCacheStatus.Scanning)
                {
                    if (!force) return;

                    StopAllScans();
                    _scanQueue.Clear();
                    currentSceneName = null;
                    current = 0;
                    total = 0;
                    _scenesCompleted = 0;
                    _totalScenesInQueue = 0;
                }

                if (force || (_changeFlags & SceneChangeFlags.UserRefresh) != 0)
                {
                    RefreshSceneCache2(true);
                    return;
                }

                bool isSceneReset = (_changeFlags & SceneChangeFlags.SceneReset) != 0;

                if (!_autoRefresh && !focusRefresh)
                {
                    _isDirty = true;
                    _status = SceneCacheStatus.Changed;
                    return;
                }

                if (focusRefresh)
                {
                    QueueLoadedScenesForFocusCatchUp();
                    if (_status == SceneCacheStatus.Scanning || _scanQueue.Count > 0)
                        return;
                }

                bool isFirstTimeScan = _status == SceneCacheStatus.None;

                if (isFirstTimeScan)
                {
                    RefreshSceneCache2(false);
                    return;
                }

                if (isSceneReset)
                    FR2_LOG.Log($"refreshCache: proceeding with scene reset refresh (play mode change)");

                bool needsScan = _isDirty || _changeFlags != SceneChangeFlags.None;
                if (!needsScan)
                {
                    _status = SceneCacheStatus.Ready;
                    return;
                }

                RefreshSceneCache2(false);
            }
            finally
            {
                _focusCatchUpScan = false;
            }
        }

        private void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (FR2_SettingExt.disable) return;

            switch (state)
            {
                case PlayModeStateChange.EnteredPlayMode:
                    DoneScanning(SceneCacheStatus.None);
                    if (_autoRefresh)
                    {
                        _changeFlags |= SceneChangeFlags.SceneReset;
#if FR2_DEV
                        FR2_LOG.Log("[SceneCache] EnteredPlayMode → schedule refresh");
#endif
                        SetDirty();
                        ScheduleRefreshCache();
                    }
                    break;

                case PlayModeStateChange.ExitingPlayMode:
                    DoneScanning(SceneCacheStatus.None);
                    _ddolScene = default;
                    _ddolSceneGUID = null;
                    DropRuntimeSceneCaches();
                    onReset?.Invoke();
                    break;

                case PlayModeStateChange.EnteredEditMode:
                    if (_autoRefresh)
                    {
                        _changeFlags |= SceneChangeFlags.SceneReset;
#if FR2_DEV
                        FR2_LOG.Log("[SceneCache] EnteredEditMode → schedule refresh");
#endif
                        SetDirty();
                        ScheduleRefreshCache();
                    }
                    else if (FR2_SettingExt.isSceneTrackingEnabled)
                    {
                        SetDirty();
                    }
                    break;
            }
        }

        private void OnAssetCacheReady()
        {
            if (FR2_SettingExt.disable) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

            if (FR2_OperationGate.Policy.allowSceneAutoBootstrap)
                TryHydrateLoadedScenesFromDisk();

            if (_status != SceneCacheStatus.None) return;
            if (!_autoRefresh) return;

            if (!GameObjectExtensions.HasAnyLoadedScene())
                return;

            RefreshCache(false);
        }

        public void ScanGameObjectIfNeeded(GameObject go)
        {
            if (FR2_SettingExt.disable) return;
            if (!FR2_SettingExt.isSceneTrackingEnabled) return;
            if (!go) return;
            if (_status == SceneCacheStatus.Scanning) return;
            if (FR2_EditorGate.ShouldDeferWork) return;

            Scene scene = go.scene;
            if (!scene.IsValid()) return;

            if (TryQueueDDOLSceneForSelection(go))
            {
                return;
            }

            SceneCache2 sceneCache = GetSceneCacheForScene(scene);
            if (sceneCache == null) return;

            bool catchUpUnscanned = _autoRefresh
                || (FR2_OperationGate.Policy.sceneRefreshOnFocus && FR2_WindowRegistry.IsOpen);

            if (sceneCache.CurrentStatus == SceneCache2.Status.None)
            {
                if (!catchUpUnscanned) return;
                AddToScanQueue(sceneCache.SceneGUID);
                if (_status != SceneCacheStatus.Scanning)
                    EditorApplication.delayCall += ProcessQueueIfIdle;
                return;
            }

            if (!catchUpUnscanned) return;

            if (sceneCache.CurrentStatus == SceneCache2.Status.Scanning)
                return;

            if (!sceneCache.HasGameObject(go))
                ScanSelectedGameObjectTree(sceneCache, go, scene);
        }

        private void ScanSelectedGameObjectTree(SceneCache2 cache, GameObject go, Scene scene)
        {
            if (cache == null || !go || !scene.IsValid()) return;
            if (cache.CurrentStatus == SceneCache2.Status.Scanning) return;

            int instanceId = FR2_Unity.GetInstanceId(go);
            if (instanceId == 0) return;

            ScanGameObjectTrees(cache, new HashSet<int> { instanceId }, scene);
        }

        private void ScanGameObjectTrees(SceneCache2 cache, HashSet<int> instanceIds, Scene scene)
        {
            cache.ScanNewObjects(instanceIds, scene, () =>
            {
                FR2_HierarchyReferenceIndicator.ClearCache();
                EditorApplication.RepaintHierarchyWindow();
                FR2_WindowRegistry.RepaintAll();
                onReady?.Invoke();
                FR2_Event.DispatchGlobal<SceneCacheReadyEvent>();
            });
        }

        private static bool IsIgnorablePropertyPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (path[0] == 'p' && path.StartsWith("prevStates.", StringComparison.Ordinal)) return true;
            if (path[0] == 'c' && path.StartsWith("curState.", StringComparison.Ordinal)) return true;
            return path.IndexOf("selectedObjects", StringComparison.Ordinal) >= 0;
        }

        private static bool IsEditorOnlyTarget(Object target)
        {
            return target is Component comp && comp.gameObject != null &&
                   (comp.gameObject.hideFlags & HideFlags.HideAndDontSave) != 0;
        }

        private UndoPropertyModification[] OnModify(UndoPropertyModification[] modifications)
        {
            if (!FR2_OperationGate.Policy.allowSceneChangeTracking) return modifications;
            if (FR2_SettingExt.disable) return modifications;

            bool scanning = _status == SceneCacheStatus.Scanning;
            bool hasRelevantChange = false;
#if FR2_DEV
            int relevantCount = 0;
#endif

            for (var i = 0; i < modifications.Length; i++)
            {
                var mod = modifications[i];
                var curRef = mod.currentValue.objectReference;
                var prevRef = mod.previousValue.objectReference;

                if (curRef == prevRef) continue;
                if (IsIgnorablePropertyPath(mod.currentValue.propertyPath)) continue;

                var target = mod.currentValue.target ?? mod.previousValue.target;
                if (ReferenceEquals(target, null) || EditorUtility.IsPersistent(target)) continue;
                if (IsEditorOnlyTarget(target)) continue;

                int targetId = FR2_Unity.GetInstanceId(target);
                int goId = 0;
                if (target is Component modComp)
                {
                    var compGO = modComp.gameObject;
                    if (!ReferenceEquals(compGO, null))
                        goId = FR2_Unity.GetInstanceId(compGO);
                }

                // Churning objects are excluded so they can't trigger endless rescans
                if (FR2_ScenePolluters.IsPolluter(targetId) || (goId != 0 && FR2_ScenePolluters.IsPolluter(goId)))
                    continue;

                hasRelevantChange = true;
                FR2_ScenePolluters.RecordModification(target);

#if FR2_DEV
                relevantCount++;
#endif
            }

            if (!hasRelevantChange) return modifications;

            _changeFlags |= SceneChangeFlags.SceneModify;
            if (scanning) _dirtyDuringScan = true;
#if FR2_DEV
            FR2_LOG.Log($"[SceneCache] OnModify detected {relevantCount} scene reference change(s)");
#endif
            SetDirty();
            return modifications;
        }

        public void SetDirty([CallerMemberName] string source = "")
        {
            var prevStatus = _status;
            if (_status == SceneCacheStatus.Ready)
                _status = SceneCacheStatus.Changed;

            _isDirty = true;
            SetSceneCache2Dirty();

#if FR2_DEV
            FR2_LOG.Log($"[SceneCache] SetDirty from {source} | status {prevStatus}→{_status} flags={_changeFlags} isDirty={_isDirty}");
#endif
        }

        internal void SetScanComplete()
        {
            var prevStatus = _status;
            bool redirty = _dirtyDuringScan;
            _dirtyDuringScan = false;
            _status = SceneCacheStatus.Ready;
            currentSceneName = null;
            current = 0;
            total = 0;
            _isDirty = false;
            _changeFlags = SceneChangeFlags.None;

            // Changes recorded mid-scan were not part of it — keep them dirty for the next pass
            if (!redirty)
            {
                _pendingNewObjects.Clear();
            }
            else
            {
                _isDirty = true;
                _status = SceneCacheStatus.Changed;
                if (_autoRefresh) ScheduleRefreshCache();
            }

#if FR2_DEV
            FR2_LOG.Log($"[SceneCache] SetScanComplete | status {prevStatus}→{_status}, redirty={redirty}");
#endif
        }

        internal void NotifyScanComplete()
        {
            SetScanComplete();
            onReady?.Invoke();
            FR2_Event.DispatchGlobal<SceneCacheReadyEvent>();
        }

        public void ForceRefresh()
        {
#if FR2_DEV
            FR2_LOG.Log($"[SceneCache] ForceRefresh requested | status={_status} flags={_changeFlags} isDirty={_isDirty}");
#endif
            _changeFlags |= SceneChangeFlags.UserRefresh;
            SetDirty();
            RefreshCache(true);
        }

        public int GetGameObjectUsageCount(GameObject go)
        {
            if (ReferenceEquals(go, null)) return 0;
            if (!go) return 0;

            // Use the cache for the GameObject's own scene, not the "context" (selection/active).
            // GetCacheForContext() returns the selected/focused scene's cache, which causes
            // objects in non-focused scenes to get 0 because their scene's cache is never queried.
            SceneCache2 sceneCache = GetSceneCacheForScene(go.scene);
            if (sceneCache == null) return 0;
            if (!sceneCache.HasServableData) return 0;

            return sceneCache.GetGameObjectUsageCount(go);
        }

        private void DoneScanning(SceneCacheStatus updatedStatus)
        {
            _status = updatedStatus;
            current = 0;
            total = 0;
        }

        internal SceneCache2 GetCacheForContext()
        {
            InitializeSceneCache2System();

            var prefabStage = PrefabStageUtility.GetCurrentPrefabStage();
            if (prefabStage != null)
            {
                string prefabPath = prefabStage.assetPath;
                if (!string.IsNullOrEmpty(prefabPath))
                {
                    string prefabGUID = FR2_Cache.AssetPathToGUID(prefabPath);
                    if (!string.IsNullOrEmpty(prefabGUID))
                        return GetOrCreateSceneCache(prefabGUID, prefabPath);
                }
            }

            if (Selection.activeGameObject != null)
            {
                Scene selectedScene = Selection.activeGameObject.scene;
                if (selectedScene.IsValid())
                    return GetSceneCacheForScene(selectedScene);
            }

            Scene activeScene = FR2_Unity.GetActiveScene();
            if (activeScene.IsValid())
                return GetSceneCacheForScene(activeScene);

            for (int i = 0; i < FR2_Unity.SceneCount; i++)
            {
                Scene scene = FR2_Unity.GetSceneAt(i);
                if (scene.isLoaded) return GetSceneCacheForScene(scene);
            }

            return null;
        }

        private Scene GetTargetSceneForScan()
        {
            var prefabStage = PrefabStageUtility.GetCurrentPrefabStage();
            if (prefabStage != null) return prefabStage.scene;

            if (Selection.activeGameObject != null)
            {
                Scene selectedScene = Selection.activeGameObject.scene;
                if (selectedScene.IsValid()) return selectedScene;
            }

            Scene activeScene = FR2_Unity.GetActiveScene();
            if (activeScene.IsValid()) return activeScene;

            for (int i = 0; i < FR2_Unity.SceneCount; i++)
            {
                Scene scene = FR2_Unity.GetSceneAt(i);
                if (scene.isLoaded) return scene;
            }

            return default;
        }

        private static SceneCache2 GetReadyCacheOrScan(GameObject[] targets, Action<Dictionary<string, FR2_Ref>> onComplete)
        {
            Scene targetScene = default;
            for (int i = 0; i < targets.Length; i++)
            {
                if (!targets[i]) continue;
                var s = targets[i].scene;
                if (s.IsValid()) { targetScene = s; break; }
            }

            SceneCache2 sceneCache = targetScene.IsValid()
                ? Api.GetSceneCacheForScene(targetScene)
                : Api.GetCacheForContext();

            if (sceneCache == null)
            {
                onComplete?.Invoke(new Dictionary<string, FR2_Ref>());
                return null;
            }

            if (sceneCache.HasServableData) return sceneCache;

            if (!Api._autoRefresh)
            {
                onComplete?.Invoke(new Dictionary<string, FR2_Ref>());
                return null;
            }

            if (sceneCache.CurrentStatus == SceneCache2.Status.Scanning)
                return null;

            if (!targetScene.IsValid()) targetScene = Api.GetTargetSceneForScan();
            if (!targetScene.IsValid())
            {
                onComplete?.Invoke(new Dictionary<string, FR2_Ref>());
                return null;
            }

            string sceneGUID = sceneCache.SceneGUID;
            Api.AddToScanQueue(sceneGUID);
            if (Api._status != SceneCacheStatus.Scanning)
                Api.ProcessNextSceneInQueue(false);
            return null;
        }

        private static Dictionary<string, FR2_Ref> BuildTargetResults(GameObject[] targets)
        {
            var results = new Dictionary<string, FR2_Ref>(targets.Length * 10);
            for (int i = 0; i < targets.Length; i++)
            {
                var go = targets[i];
                if (!go || go.IsAssetObject()) continue;
                var key = GetCachedInstanceIdString(FR2_Unity.GetInstanceId(go));
                if (!results.ContainsKey(key))
                    results.Add(key, new FR2_SceneRef(0, go));
            }
            return results;
        }

        public static void FindSceneUseSceneObjectsAsync(GameObject[] targets, Action<Dictionary<string, FR2_Ref>> onComplete)
        {
            if (targets == null || targets.Length == 0) { onComplete?.Invoke(new Dictionary<string, FR2_Ref>()); return; }

            var cache = GetReadyCacheOrScan(targets, onComplete);
            if (cache != null) ScanForwardReferencesAsync(targets, cache, BuildTargetResults(targets), onComplete);
        }

        public static void FindSceneBackwardReferencesAsync(GameObject[] targets, Action<Dictionary<string, FR2_Ref>> onComplete)
        {
            if (targets == null || targets.Length == 0) { onComplete?.Invoke(new Dictionary<string, FR2_Ref>()); return; }

            var cache = GetReadyCacheOrScan(targets, onComplete);
            if (cache != null) ScanBackwardReferencesAsync(targets, cache, BuildTargetResults(targets), onComplete);
        }

        public static void FindSceneInSceneAsync(GameObject[] targets, Action<Dictionary<string, FR2_Ref>> onComplete)
        {
            if (targets == null || targets.Length == 0) { onComplete?.Invoke(new Dictionary<string, FR2_Ref>()); return; }

            var cache = GetReadyCacheOrScan(targets, onComplete);
            if (cache != null) ScanSceneInSceneAsync(targets, cache, BuildTargetResults(targets), onComplete);
        }

        private static void ScanForwardReferencesAsync(GameObject[] targets, SceneCache2 sceneCache, Dictionary<string, FR2_Ref> results, Action<Dictionary<string, FR2_Ref>> onComplete)
        {
            if (targets == null || targets.Length == 0) { onComplete?.Invoke(results); return; }

            var timeSlice = new FR2_TimeSlice(
                () => targets.Length,
                (idx) => {
                    var selectedGO = targets[idx];
                    if (ReferenceEquals(selectedGO, null)) return;

                    var refInfos = sceneCache.GetReferencesFrom(selectedGO);
                    var selectedGOInstanceId = FR2_Unity.GetInstanceId(selectedGO);

                    foreach (var refInfo in refInfos)
                    {
                        if (!refInfo.isSceneObject) continue;

                        var target = refInfo.target;
                        if (ReferenceEquals(target, null)) continue;

                        var targetGO = target.GetGameObjectFromTarget();
                        if (ReferenceEquals(targetGO, null)) continue;
                        if (FR2_Unity.GetInstanceId(targetGO) == selectedGOInstanceId) continue;

                        var targetKey = GetCachedInstanceIdString(FR2_Unity.GetInstanceId(target));
                        if (!results.ContainsKey(targetKey))
                            results.Add(targetKey, new FR2_SceneRef(1, target) { sourceRefs = new List<SceneRefInfo>() });

                        var targetRef = results[targetKey] as FR2_SceneRef;
                        targetRef.sourceRefs.Add(refInfo);
                        targetRef.MarkGroupingDirty();
                    }
                },
                () => onComplete?.Invoke(results)
            );
            timeSlice.jobName = "ForwardRefs";

            timeSlice.Start();
        }

        private static void ScanBackwardReferencesAsync(GameObject[] targets, SceneCache2 sceneCache, Dictionary<string, FR2_Ref> results, Action<Dictionary<string, FR2_Ref>> onComplete)
        {
            if (targets == null || targets.Length == 0) { onComplete?.Invoke(results); return; }

            var targetSet = new HashSet<GameObject>();
            for (int i = 0; i < targets.Length; i++)
            {
                var go = targets[i];
                if (!ReferenceEquals(go, null) && go) targetSet.Add(go);
            }

            if (targetSet.Count == 0) { onComplete?.Invoke(results); return; }

            var backwardRefsDict = sceneCache.GetUsedByReferences(targets);
            var allTargets = new List<GameObject>(backwardRefsDict.Keys);

            var timeSlice = new FR2_TimeSlice(
                () => allTargets.Count,
                (idx) => {
                    var target = allTargets[idx];
                    if (!backwardRefsDict.TryGetValue(target, out var refInfos)) return;

                    foreach (var refInfo in refInfos)
                    {
                        var sourceComp = refInfo.sourceComponent;
                        if (ReferenceEquals(sourceComp, null)) continue;

                        var sourceGO = sourceComp.gameObject;
                        if (ReferenceEquals(sourceGO, null)) continue;
                        if (targetSet.Contains(sourceGO)) continue;

                        var sourceKey = GetCachedInstanceIdString(FR2_Unity.GetInstanceId(sourceGO));
                        if (!results.ContainsKey(sourceKey))
                            results.Add(sourceKey, new FR2_SceneRef(1, sourceGO) { backwardRefs = new List<SceneRefInfo>() });

                        var backwardRef = results[sourceKey] as FR2_SceneRef;
                        backwardRef.backwardRefs.Add(refInfo);
                        backwardRef.MarkGroupingDirty();
                    }
                },
                () => onComplete?.Invoke(results)
            );
            timeSlice.jobName = "BackwardRefs";

            timeSlice.Start();
        }

        private static void ScanSceneInSceneAsync(GameObject[] objs, SceneCache2 sceneCache, Dictionary<string, FR2_Ref> results, Action<Dictionary<string, FR2_Ref>> onComplete)
        {
            if (objs == null || objs.Length == 0) { onComplete?.Invoke(results); return; }

            var targetComponents = new HashSet<Component>();
            var targetGameObjects = new HashSet<GameObject>();

            for (int i = 0; i < objs.Length; i++)
            {
                var go = objs[i];
                if (ReferenceEquals(go, null) || !go) continue;

                targetGameObjects.Add(go);
                var components = go.GetComponents<Component>();
                for (int j = 0; j < components.Length; j++)
                {
                    var comp = components[j];
                    if (!ReferenceEquals(comp, null)) targetComponents.Add(comp);
                }
            }

            if (targetGameObjects.Count == 0) { onComplete?.Invoke(results); return; }

            var backwardRefsDict = sceneCache.GetUsedByReferences(targetGameObjects.ToArray());
            var allTargets = new List<GameObject>(backwardRefsDict.Keys);

            var timeSlice = new FR2_TimeSlice(
                () => allTargets.Count,
                (idx) => {
                    var target = allTargets[idx];
                    if (!backwardRefsDict.TryGetValue(target, out var refInfos)) return;

                    foreach (var refInfo in refInfos)
                    {
                        var sourceComp = refInfo.sourceComponent;
                        if (ReferenceEquals(sourceComp, null)) continue;
                        if (targetComponents.Contains(sourceComp)) continue;

                        var key = GetCachedInstanceIdString(FR2_Unity.GetInstanceId(sourceComp));
                        if (!results.ContainsKey(key))
                            results.Add(key, new FR2_SceneRef(1, sourceComp) { backwardRefs = new List<SceneRefInfo>() });

                        var backwardRef = results[key] as FR2_SceneRef;
                        backwardRef.backwardRefs.Add(refInfo);
                        backwardRef.MarkGroupingDirty();
                    }
                },
                () => onComplete?.Invoke(results)
            );
            timeSlice.jobName = "SceneInScene";

            timeSlice.Start();
        }

        internal class HashValue : IEquatable<HashValue>
        {
            public bool isSceneObject;
            public int targetInstanceId;
            public int targetGameObjectInstanceId;
            public string propertyPath;

            public Object GetTarget()
            {
                return FR2_Unity.InstanceIdToObject(targetInstanceId);
            }

            public bool Equals(HashValue other)
            {
                if (ReferenceEquals(other, null)) return false;
                if (ReferenceEquals(this, other)) return true;
                return isSceneObject == other.isSceneObject &&
                    targetInstanceId == other.targetInstanceId &&
                    propertyPath == other.propertyPath;
            }

            public override bool Equals(object obj) => Equals(obj as HashValue);

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = 17;
                    hash = hash * 23 + isSceneObject.GetHashCode();
                    hash = hash * 23 + targetInstanceId;
                    hash = hash * 23 + (propertyPath?.GetHashCode() ?? 0);
                    return hash;
                }
            }

            public static bool operator ==(HashValue a, HashValue b) => Equals(a, b);
            public static bool operator !=(HashValue a, HashValue b) => !Equals(a, b);
        }

        private void OnSceneChanged(Scene scene, LoadSceneMode mode)
        {
            if (!FR2_OperationGate.Policy.allowSceneChangeTracking) return;
            if (FR2_SettingExt.disable) return;
#if FR2_DEV
            FR2_LOG.Log($"[SceneCache] OnSceneChanged (loaded) scene={scene.name} mode={mode}");
#endif
            _changeFlags |= SceneChangeFlags.SceneReset;
            SetDirty();
            ScheduleRefreshCache();
        }

        private void OnSceneChanged(Scene arg0, Scene arg1)
        {
            if (!FR2_OperationGate.Policy.allowSceneChangeTracking) return;
            if (FR2_SettingExt.disable) return;
#if FR2_DEV
            FR2_LOG.Log($"[SceneCache] OnSceneChanged (active) from={arg0.name} to={arg1.name} path={arg1.path}");
#endif
            if (_status == SceneCacheStatus.Scanning)
            {
                StopAllScans();
                _scanQueue.Clear();
                _status = SceneCacheStatus.Changed;
            }

            if (!arg1.IsValid() || string.IsNullOrEmpty(arg1.path))
            {
                SetDirty();
                ScheduleRefreshCache();
                return;
            }

            _changeFlags |= SceneChangeFlags.SceneReset;
            SetDirty();
            ScheduleRefreshCache();
        }

        private void StopAllScans()
        {
            if (_sceneCaches == null) return;
            foreach (var cache in _sceneCaches.Values)
            {
                if (cache.CurrentStatus == SceneCache2.Status.Scanning)
                    cache.StopScan();
            }
        }
    }
}
