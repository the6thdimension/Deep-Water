using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEditor;
using UnityEngine;


namespace vietlabs.fr2
{
    internal enum FR2_CacheStatus
    {
        None,
        NotExist,
        Found,
        
        Created,
        Incompatible,
        UsingCache, // not yet perform first refresh
        
        PendingChanges, // dirty, already perform first refresh
        Clean // clean, already perform first refresh
    }

    internal enum FR2_Status
    {
        None,
        Initialized,
        Search4Cache,
        
        Wait4CacheCreate, // In case cache not exist
        ValidateCache, 
        
        Wait4Refresh, // In case cache is Incompatible
        InitCacheMap, // build AssetMap from _assets
        
        RefreshDB,
        ReadAsset, // Incremental changes (asset import / moved / deleted)
        BuildUsedByMap, 
        Ready
    }

    partial class FR2_Cache
    {
        internal static bool isReady => _status == FR2_Status.Ready;
        internal static bool hasCache => _cacheStatus >= FR2_CacheStatus.Found;
        private static readonly FR2_DirtyAssetsManager _dirtyStore = new FR2_DirtyAssetsManager();
        internal static FR2_DirtyAssetsManager dirtyStore => _dirtyStore;

        // The saved dirty list is read only while asset change tracking is on (never in Manual).
        internal static void EnsureDirtyStoreLoaded()
        {
            if (FR2_OperationGate.Policy.allowAssetTracking) _dirtyStore.Load();
        }

        private static void HydrateTrackedDirty()
        {
            if (!FR2_OperationGate.Policy.allowAssetTracking) return;
            _dirtyStore.Load();
            _dirtyStore.HydrateRuntimeDirty(_dirtyAssets);
        }

        private static void FlushDirtyStore() => _dirtyStore.SaveIfLoaded();

        internal static bool hasDirtyAsset => _dirtyAssets.Count > 0;

        internal static bool hasTrackedDirtyAsset =>
            hasDirtyAsset && FR2_OperationGate.Policy.allowAssetTracking;
        public static FR2_Status status => _status;
        public static FR2_CacheStatus cacheStatus => _cacheStatus;
        
        [SerializeField] private int _timeStamp;
        
        internal static float refreshProgress
        {
            get
            {
                if (readTS == null) return 0f;
                
                var c = readTS.currentIndex;
                var total =  _reading.Count;
                return c / (float)total;
            }
        }
        
        internal static (int current, int total, string assetPath) GetReadFileProgress()
        {
            if (readTS == null) return default;
            
            var c = readTS.currentIndex;
            var total = _reading.Count;
            
            if (total == 0) return (0, 0, string.Empty);
            if (c >= total) c = total - 1;
            
            var assetPath = _reading[c].assetPath;
            return (c, total, assetPath);
        }
        
        internal static (float progress, string text) GetOverallProgress()
        {
            if (_status == FR2_Status.RefreshDB && refreshDBTS != null && !refreshDBTS.isStopped)
                return (0f, $"Checking asset files: {refreshDBTS.currentIndex}/{refreshDBTS.total}");

            if (_status == FR2_Status.ReadAsset && readTS != null)
            {
                var c = readTS.currentIndex;
                var total = Mathf.Max(1, readTS.total);
                var file = Path.GetFileName(GetReadFileProgress().assetPath);
                return (c / (float)total * 0.95f, $"Reading {file}: {c}/{total}");
            }

            if (_status == FR2_Status.BuildUsedByMap)
            {
                var (phase, ts) = GetActiveBuildPhase();
                if (ts == null) return (0.95f, "Building reference map");

                var c = ts.currentIndex;
                var total = Mathf.Max(1, ts.total);
                var progress = ts == buildUsedByTS ? 0.95f + c / (float)total * 0.05f : 0.95f;
                return (progress, $"{phase}: {c}/{total}");
            }

            return (0f, $"Preparing ({_status})");
        }

        internal static string GetScanPhase()
        {
            if (_status == FR2_Status.RefreshDB) return "Checking files";
            if (_status == FR2_Status.ReadAsset) return "Reading assets";
            if (_status == FR2_Status.BuildUsedByMap) return GetActiveBuildPhase().phase ?? "Building reference map";
            return "Preparing";
        }

        private static (string phase, FR2_TimeSlice ts) GetActiveBuildPhase()
        {
            if (clearUsedByTS != null && !clearUsedByTS.isStopped) return ("Clearing reference map", clearUsedByTS);
            if (injectAtlasTS != null && !injectAtlasTS.isStopped) return ("Linking sprite atlases", injectAtlasTS);
            if (folderInjectTS != null && !folderInjectTS.isStopped) return ("Linking atlas folders", folderInjectTS);
            if (buildUsedByTS != null && !buildUsedByTS.isStopped) return ("Building reference map", buildUsedByTS);
            return (null, null);
        }

        internal static int delayRefreshCounter;
        [NonSerialized] private static bool _refreshScheduled;
        [NonSerialized] private static bool _bootstrapStarted;
        // Static on purpose: a domain reload clears it, so Manual waits for the user again.
        [NonSerialized] private static bool _cacheLoadRequested;
        internal static bool cacheLoadRequested => _cacheLoadRequested;
        
        [NonSerialized] private static bool _focusRefreshActive;
        [NonSerialized] internal static readonly HashSet<string> _alwaysDirtyAssets = new HashSet<string>();
        [NonSerialized] private static readonly Dictionary<string, int> _consecutiveRedirtyStrikes = new Dictionary<string, int>();
        [NonSerialized] private static readonly Dictionary<string, int> _alwaysDirtyCleanPasses = new Dictionary<string, int>();
        private const int AlwaysDirtyCap = 64;
        private const int RedirtyPromoteStrikes = 2;
        private const int AlwaysDirtyDemoteCleanPasses = 2;
        private const string PolluterFileName = "polluters-assets.txt";
        [NonSerialized] private static bool _pollutersLoaded;
        [NonSerialized] private static bool _polluterSavePending;

        private static string PolluterFilePath =>
            Path.Combine(FR2_DirtyAssetsManager.FR2_CachePersistenceDir, PolluterFileName);

        // Polluters survive domain reloads — otherwise every compile re-learns them via 2 refresh loops
        internal static void LoadPolluters()
        {
            if (_pollutersLoaded) return;
            _pollutersLoaded = true;
            try
            {
                if (!File.Exists(PolluterFilePath)) return;
                foreach (var line in File.ReadAllLines(PolluterFilePath))
                {
                    var guid = line.Trim();
                    if (guid.Length == 0) continue;
                    if (_alwaysDirtyAssets.Count < AlwaysDirtyCap) _alwaysDirtyAssets.Add(guid);
                }
            }
            catch (Exception e)
            {
                FR2_LOG.LogWarning(e);
            }
        }

        private static void ScheduleSavePolluters()
        {
            if (_polluterSavePending) return;
            _polluterSavePending = true;
            FR2_Defer.Once(FlushPolluterSave);
        }

        private static void FlushPolluterSave()
        {
            _polluterSavePending = false;
            if (FR2_EditorGate.BatchModeBlocked) return;
            try
            {
                if (_alwaysDirtyAssets.Count == 0)
                {
                    if (File.Exists(PolluterFilePath)) File.Delete(PolluterFilePath);
                    return;
                }

                Directory.CreateDirectory(FR2_DirtyAssetsManager.FR2_CachePersistenceDir);
                File.WriteAllLines(PolluterFilePath, _alwaysDirtyAssets);
            }
            catch (Exception e)
            {
                FR2_LOG.LogWarning(e);
            }
        }

        internal static bool ShouldSkipDirtyMark(string guid) =>
            !string.IsNullOrEmpty(guid) && _alwaysDirtyAssets.Contains(guid);

        internal static void UpdatePolluterTracking(IReadOnlyList<FR2_Asset> readAssets)
        {
            if (readAssets == null) return;

            for (var i = 0; i < readAssets.Count; i++)
            {
                var asset = readAssets[i];
                if (asset == null || string.IsNullOrEmpty(asset.guid)) continue;
                var guid = asset.guid;

                if (_dirtyAssets.Contains(guid))
                {
                    if (!_consecutiveRedirtyStrikes.TryGetValue(guid, out var strikes))
                        strikes = 0;
                    strikes++;
                    _consecutiveRedirtyStrikes[guid] = strikes;
                    if (strikes >= RedirtyPromoteStrikes && _alwaysDirtyAssets.Count < AlwaysDirtyCap)
                    {
                        if (_alwaysDirtyAssets.Add(guid))
                            ScheduleSavePolluters();
                    }
                }
                else
                {
                    _consecutiveRedirtyStrikes.Remove(guid);
                }
            }

            if (_alwaysDirtyAssets.Count == 0) return;

            var toRemove = new List<string>();
            foreach (var guid in _alwaysDirtyAssets)
            {
                if (_dirtyAssets.Contains(guid))
                {
                    _alwaysDirtyCleanPasses[guid] = 0;
                    continue;
                }

                if (!_alwaysDirtyCleanPasses.TryGetValue(guid, out var clean))
                    clean = 0;
                clean++;
                _alwaysDirtyCleanPasses[guid] = clean;
                if (clean >= AlwaysDirtyDemoteCleanPasses)
                    toRemove.Add(guid);
            }

            for (var i = 0; i < toRemove.Count; i++)
            {
                var guid = toRemove[i];
                _alwaysDirtyAssets.Remove(guid);
                _alwaysDirtyCleanPasses.Remove(guid);
                _consecutiveRedirtyStrikes.Remove(guid);
            }

            if (toRemove.Count > 0)
                ScheduleSavePolluters();
        }

        internal static void AppendAlwaysDirtyToReading()
        {
            if (_alwaysDirtyAssets.Count == 0) return;
            foreach (var guid in _alwaysDirtyAssets)
            {
                if (guid == _instGUID) continue;
                var asset = GetAssetByGUID(guid, true);
                if (asset == null) continue;
                if (_reading.Contains(asset)) continue;
                asset.MarkAsDirty();
                _reading.Add(asset);
            }
        }

        internal static void TryStartBootstrap()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            if (_bootstrapStarted) return;
            if (isReady) return;
            if (_status != FR2_Status.None) return;
            if (!FR2_SettingExt.IsAvailable || FR2_SettingExt.disable || FR2_SettingExt.userDisabled) return;

            var policy = FR2_OperationGate.Policy;
            if (!policy.allowFullBootstrap && !policy.allowAssetCacheLoad) return;

            StartBootstrap();
        }

        internal static void RequestCacheLoad()
        {
            if (_cacheLoadRequested) return;
            _cacheLoadRequested = true;
            FR2_OperationGate.Invalidate();
        }

        internal static void StartBootstrap()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            if (_bootstrapStarted) return;
            if (isReady) return;
            if (_status != FR2_Status.None) return;
            if (!FR2_SettingExt.IsAvailable || FR2_SettingExt.disable || FR2_SettingExt.userDisabled) return;

            var policy = FR2_OperationGate.Policy;
            if (!policy.allowFullBootstrap && !policy.allowAssetCacheLoad) return;

            _bootstrapStarted = true;
            _cacheLoadRequested = true; // a later switch to Manual keeps the loaded map
            HydrateTrackedDirty();
            LoadPolluters();

            EditorApplication.update -= DelayInit;
            EditorApplication.update += DelayInit;
        }

        internal static void PauseOperations()
        {
            EditorApplication.update -= DelayInit;
            EditorApplication.update -= CheckDelayRefresh;
            _refreshScheduled = false;
            _bootstrapStarted = false;
            CancelScheduledBuildUsedByMap();

            if (_reading.Count > 0)
            {
                for (var i = 0; i < _reading.Count; i++)
                    _dirtyAssets.Add(_reading[i].guid);
                _reading.Clear();
            }

            if (_status == FR2_Status.ReadAsset) _status = FR2_Status.InitCacheMap;
            _focusRefreshActive = false;

            readTS?.Stop();
            refreshDBTS?.Stop();
            injectAtlasTS?.Stop();
            clearUsedByTS?.Stop();
            folderInjectTS?.Stop();
            buildUsedByTS?.Stop();
        }

        internal static void ClearTrackedDirtyState()
        {
            _dirtyAssets.Clear();
            _dirtyStore.ClearAll();
        }

        internal static void CatchUpOnOpen()
        {
            if (FR2_EditorGate.ShouldDeferWork) return;
            EnsureDirtyStoreLoaded();
            RecoverStalledPipeline();
            var policy = FR2_OperationGate.Policy;
            if (!FR2_OperationPolicyResolver.PolicyAllowsScheduledAssetRefresh(policy, false)) return;
            if (!isReady && !hasDirtyAsset) return;
            if (!isReady)
            {
                TryStartBootstrap();
                return;
            }

            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

            // Past the tracking limit the dirty list is incomplete: Check4Changes rescans everything.
            if (_dirtyStore.TrackingOverflow) Check4Changes(true);
            else if (hasDirtyAsset) IncrementalRefresh(force: true);
        }

        internal static void EnsureBootstrapAtNone()
        {
            if (_status != FR2_Status.None) return;
            if (FR2_EditorGate.BatchModeBlocked || FR2_EditorGate.ShouldDeferWork) return;
            if (!FR2_WindowRegistry.IsOpen) return;

            FR2_SettingExt.EnsureSettingsFile();
            FR2_SettingExt.EnsureLoadedFromDisk();
            if (!FR2_SettingExt.IsAvailable || FR2_SettingExt.disable || FR2_SettingExt.userDisabled) return;

            var policy = FR2_OperationGate.Policy;
            if (!policy.allowFullBootstrap && !policy.allowAssetCacheLoad)
            {
                if (!FR2_OperationGate.IsActive)
                    FR2_OperationGate.Invalidate();
                policy = FR2_OperationGate.Policy;
                if (!policy.allowFullBootstrap && !policy.allowAssetCacheLoad) return;
            }

            if (_bootstrapStarted)
            {
                EditorApplication.update -= DelayInit;
                _bootstrapStarted = false;
            }

            TryStartBootstrap();
        }

        internal static void RecoverStalledPipeline()
        {
            if (_status == FR2_Status.None)
            {
                EnsureBootstrapAtNone();
                return;
            }

            if (_inst == null || isReady) return;

            if (_buildUsedByScheduled && !IsCacheWorkRunning())
            {
                CancelScheduledBuildUsedByMap();
                if (_status == FR2_Status.BuildUsedByMap)
                    BeginBuildUsedByMap();
                else
                    ContinueCachePipeline();
                return;
            }

            if (IsCacheWorkRunning()) return;
            if (_status == FR2_Status.ReadAsset)
            {
                if (_reading.Count > 0)
                {
                    for (var i = 0; i < _reading.Count; i++)
                        _dirtyAssets.Add(_reading[i].guid);
                    _reading.Clear();
                }

                ContinueCachePipeline();
                return;
            }

            if (_status == FR2_Status.BuildUsedByMap)
            {
                if (!IsCacheWorkRunning())
                    CancelScheduledBuildUsedByMap();
                BeginBuildUsedByMap();
                return;
            }

            if (_status == FR2_Status.RefreshDB)
            {
                // The full scan was interrupted (PauseOperations): never promote the partial cache to Ready.
                // Stay paused until the policy allows bootstrap again, then restart the scan from scratch.
                if (!FR2_OperationPolicyResolver.PolicyNeedsInitialRefreshDb(FR2_OperationGate.Policy)) return;
                _status = FR2_Status.InitCacheMap;
                RefreshDB();
                return;
            }

            if (_status != FR2_Status.InitCacheMap) return;
            ContinueCachePipeline();
        }

        internal static bool IsCacheWorkRunning()
        {
            return (refreshDBTS != null && !refreshDBTS.isStopped)
                || (readTS != null && !readTS.isStopped)
                || (buildUsedByTS != null && !buildUsedByTS.isStopped)
                || (injectAtlasTS != null && !injectAtlasTS.isStopped)
                || (clearUsedByTS != null && !clearUsedByTS.isStopped)
                || (folderInjectTS != null && !folderInjectTS.isStopped);
        }

        private static void ContinueCachePipeline()
        {
            if (_inst._assets.Count == 0)
            {
                if (FR2_OperationPolicyResolver.PolicyNeedsInitialRefreshDb(FR2_OperationGate.Policy)
                    && _status == FR2_Status.InitCacheMap)
                {
                    RefreshDB();
                    return;
                }

                BuildUsedByMap();
                return;
            }

            if (hasDirtyAsset && FR2_OperationPolicyResolver.PolicyAllowsScheduledAssetRefresh(FR2_OperationGate.Policy, _focusRefreshActive))
                ReadAssetContent();
            else
                BuildUsedByMap();
        }

        internal static void IncrementalRefresh(bool force = false)
        {
            using (FR2_Scope.ProfileMethod(FR2_Profiler.Cache.IncrementalRefresh))
            {
                if (!FR2_OperationPolicyResolver.PolicyAllowsScheduledAssetRefresh(FR2_OperationGate.Policy, force))
                    return;
                if (FR2_SettingExt.disable) return;
                if (_status <= FR2_Status.Wait4Refresh) return;

                if (_refreshScheduled) return;
                _refreshScheduled = true;
                if (force) _focusRefreshActive = true;

                FR2_LOG.Log($"{nameof(FR2_Cache)}::{nameof(IncrementalRefresh)}()");
                delayRefreshCounter = 3;
                EditorApplication.update -= CheckDelayRefresh;
                EditorApplication.update += CheckDelayRefresh;
            }
        }

        internal static void CheckDelayRefresh()
        {
            if (FR2_EditorGate.ShouldDeferWork) return;

            var refreshPolicy = FR2_OperationGate.Policy;
            if (!FR2_OperationPolicyResolver.PolicyAllowsScheduledAssetRefresh(refreshPolicy, _focusRefreshActive))
            {
                EditorApplication.update -= CheckDelayRefresh;
                _refreshScheduled = false;
                return;
            }
            
            if (_status <= FR2_Status.Wait4Refresh)
            {
                EditorApplication.update -= CheckDelayRefresh;
                _refreshScheduled = false;
                FR2_LOG.Log($"{nameof(FR2_Cache)}::{nameof(CheckDelayRefresh)}() | Invalid status: Cache not ready!");
                return;
            }

            if (FR2_SettingExt.disable)
            {
                EditorApplication.update -= CheckDelayRefresh;
                _refreshScheduled = false;
                return;
            }

            if (--delayRefreshCounter > 0) return;

            EditorApplication.update -= CheckDelayRefresh;
            _refreshScheduled = false;

            // Dirty assets marked during a running cycle are picked up by SetAsReady.
            if (_status == FR2_Status.ReadAsset || _status == FR2_Status.BuildUsedByMap) return;

            ReadAssetContent();
        }
        
        [NonSerialized] private static bool _pendingDirty;
        [NonSerialized] private static bool _explicitPersistRequested;
        
        private static bool CanPersistCacheAsset =>
            FR2_OperationGate.Policy.allowPersistCacheAsset || _explicitPersistRequested;

        internal static void MarkDirty()
        {
            if (_inst == null || !CanPersistCacheAsset) return;
            
            if (_status == FR2_Status.ReadAsset || _status == FR2_Status.BuildUsedByMap || _status == FR2_Status.RefreshDB)
            {
                _pendingDirty = true;
                return;
            }
            
            _pendingDirty = false;
            PersistCacheAsset();
        }
        
        private static void FlushPendingDirty()
        {
            if (!_pendingDirty || _inst == null || !CanPersistCacheAsset) return;
            _pendingDirty = false;
            PersistCacheAsset();
        }

        private static void PersistCacheAsset()
        {
            if (_inst == null || !CanPersistCacheAsset) return;
            AssetDatabase.StartAssetEditing();
            try
            {
                EditorUtility.SetDirty(_inst);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
        }

        // Asset events are not tracked while Play mode is active (FR2 can be disabled in Play mode). Keep the paths
        // so the return to Edit mode can replay them through normal tracking, which respects the refresh settings.
        private const int PlayModeEventLimit = 5000;
        private static readonly HashSet<string> _playImported = new HashSet<string>();
        private static readonly HashSet<string> _playDeleted = new HashSet<string>();
        private static readonly HashSet<string> _playMoved = new HashSet<string>();
        private static bool _playEventsOverflow;

        internal static void NoteAssetEventsDuringPlayMode(string[] imported, string[] deleted, string[] moved)
        {
            NotePlayEvents(_playImported, imported);
            NotePlayEvents(_playDeleted, deleted);
            NotePlayEvents(_playMoved, moved);
        }

        private static void NotePlayEvents(HashSet<string> set, string[] paths)
        {
            foreach (string path in paths)
            {
                if (_playImported.Count + _playDeleted.Count + _playMoved.Count >= PlayModeEventLimit)
                {
                    _playEventsOverflow = true;
                    return;
                }

                set.Add(path);
            }
        }

        internal static void ReplayAssetEventsFromPlayMode()
        {
            var imported = _playImported.ToArray();
            var deleted = _playDeleted.ToArray();
            var moved = _playMoved.ToArray();
            bool overflow = _playEventsOverflow;
            _playImported.Clear();
            _playDeleted.Clear();
            _playMoved.Clear();
            _playEventsOverflow = false;

            // Too many events to keep: flag the dirty list as incomplete, like a tracking overflow in Edit mode,
            // so the next catch-up rescans the project when the refresh settings allow it.
            if (overflow) _dirtyStore.MarkOverflow();

            MarkAssetPathContentDirty(imported);
            MarkAssetPathChanged(moved);
            MarkAssetPathDeleted(deleted);
        }

        internal static void MarkAssetPathContentDirty(params string[] assetPaths) =>
            MarkAssetPathContentDirty(assetPaths, userInitiated: false);

        internal static void MarkAssetPathContentDirty(string[] assetPaths, bool userInitiated)
        {
            if (!userInitiated && !FR2_OperationGate.Policy.allowAssetTracking) return;
            if (!userInitiated)
            {
                _dirtyStore.Load();
                if (_dirtyStore.TrackingOverflow) return;
            }
            for (var i = 0; i < assetPaths.Length; i++)
            {
                var guid = AssetPathToGUID(assetPaths[i]);
                if (string.IsNullOrEmpty(guid)) continue;
                if (guid == _instGUID) continue;
                if (ShouldSkipDirtyMark(guid)) continue;
                if (!userInitiated && !_dirtyStore.MarkDirty(guid)) continue;
                if (userInitiated)
                    _dirtyStore.MarkDirty(guid);
                _dirtyAssets.Add(guid);

                var asset = GetAssetByGUID(guid, false);
                asset?.MarkAsDirty();
            }
        }
        
        internal static void MarkAssetPathDeleted(params string[] assetPaths)
        {
            if (!FR2_OperationGate.Policy.allowAssetTracking) return;
            for (var i = 0; i < assetPaths.Length; i++)
            {
                var path = assetPaths[i];
                var guid = AssetPathToGUID(path);
                if (guid == _instGUID) continue;
                
                // Remove stale cache entries for deleted assets
                if (!string.IsNullOrEmpty(guid))
                {
                    guidToPathCache.Remove(guid);
                    missingGUIDs.Remove(guid);
                }
                if (!string.IsNullOrEmpty(path)) pathToGuidCache.Remove(path);
                
                var asset = GetAssetByGUID(guid, false);
                asset?.MarkAsDeleted();
            }
        }

        internal static void MarkAssetPathDeleted(IList<string> assetPaths)
        {
            if (!FR2_OperationGate.Policy.allowAssetTracking) return;
            for (var i = 0; i < assetPaths.Count; i++)
            {
                var path = assetPaths[i];
                var guid = AssetPathToGUID(path);
                if (guid == _instGUID) continue;
                
                // Remove stale cache entries for deleted assets
                if (!string.IsNullOrEmpty(guid))
                {
                    guidToPathCache.Remove(guid);
                    missingGUIDs.Remove(guid);
                }
                if (!string.IsNullOrEmpty(path)) pathToGuidCache.Remove(path);
                
                var asset = GetAssetByGUID(guid, false);
                asset?.MarkAsDeleted();
            }
        }
        
        internal static void MarkAssetPathChanged(params string[] assetPaths)
        {
            if (!FR2_OperationGate.Policy.allowAssetTracking) return;
            for (var i = 0; i < assetPaths.Length; i++)
            {
                var path = assetPaths[i];
                var guid = AssetPathToGUID(path);
                if (guid == _instGUID) continue;
                
                // Invalidate stale path<->guid cache entries for the old path
                if (!string.IsNullOrEmpty(guid) && guidToPathCache.TryGetValue(guid, out string oldPath))
                {
                    pathToGuidCache.Remove(oldPath);
                    guidToPathCache.Remove(guid);
                }
                
                var asset = GetAssetByGUID(guid, false);
                asset?.MarkAsMoved();
            }
        }
        
        
        internal static void Reload()
        {
            if (FR2_SettingExt.disable) return;
            if (_status == FR2_Status.None) return;
            if (_status < FR2_Status.Ready) return;
            FR2_LOG.Log($"{nameof(FR2_Cache)}::{nameof(Reload)}()");
            Initialize();
        }

        public static FR2_Asset GetAsset(string guid, bool autoNew = false)
        {
            if (_status != FR2_Status.Ready)
            {
                FR2_LOG.LogWarning("External call GetAsset() when cache is not Ready!");
            }
            
            return GetAssetByGUID(guid, autoNew);
        }
        
        public static void RefreshAsset(string guid, bool force)
        {
            MarkAssetPathContentDirty(new[] { GUIDToAssetPath(guid) }, force);
        }
        
        public static void RefreshSelection()
        {
            FR2_LOG.Log($"{nameof(FR2_Cache)}::{nameof(RefreshSelection)}()");
            MarkAssetPathContentDirty(Selection.assetGUIDs
                .Select(GUIDToAssetPath)
                .ToArray());
        }
        
        public static void ClearPerformanceCaches()
        {
            guidToPathCache.Clear();
            pathToGuidCache.Clear();
            instanceIdStringCache.Clear();
            instanceIdToGuidLocalIdCache.Clear();
            instanceIdToGuidCache.Clear();
            
            // Clear object to GUID cache in FR2_Ref
            FR2_Ref.ClearObjectToGuidCache();
        }
        
        public static string GUIDToAssetPath(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return string.Empty;
            if (guidToPathCache.TryGetValue(guid, out string cachedPath)) return cachedPath;
            
            cachedPath = AssetDatabase.GUIDToAssetPath(guid);
            if (!string.IsNullOrEmpty(cachedPath))
            {
                guidToPathCache[guid] = cachedPath;
                pathToGuidCache[cachedPath] = guid;
            }
            
            return cachedPath ?? string.Empty;
        }
        
        public static string AssetPathToGUID(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return string.Empty;
            if (pathToGuidCache.TryGetValue(assetPath, out string cachedGuid)) return cachedGuid;
            
            cachedGuid = AssetDatabase.AssetPathToGUID(assetPath);
            if (!string.IsNullOrEmpty(cachedGuid))
            {
                pathToGuidCache[assetPath] = cachedGuid;
                guidToPathCache[cachedGuid] = assetPath;
            }
            
            return cachedGuid ?? string.Empty;
        }
        
        public static string GetInstanceIdString(int instanceId)
        {
            if (instanceIdStringCache.TryGetValue(instanceId, out string cached)) return cached;

            string result = instanceId.ToString();
            instanceIdStringCache[instanceId] = result;
            return result;
        }
        
        public static bool TryGetGUIDAndLocalFileIdentifier(UnityEngine.Object obj, out string guid, out long localId)
        {
            if (!EditorUtility.IsPersistent(obj))
            {
                guid = string.Empty;
                localId = -1;
                return false;
            }

            int instanceId = FR2_Unity.GetInstanceId(obj);
            if (instanceIdToGuidLocalIdCache.TryGetValue(instanceId, out var cached))
            {
                guid = cached.guid;
                localId = cached.localId;
                return !string.IsNullOrEmpty(guid);
            }
            
            if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(obj, out guid, out localId))
            {
                instanceIdToGuidLocalIdCache[instanceId] = (guid, localId);
                return true;
            }
            
            guid = string.Empty;
            localId = -1;
            return false;
        }

        public static string GetGuidByInstanceId(int instanceId)
        {
            if (instanceIdToGuidCache.TryGetValue(instanceId, out string cached)) return cached;

            string assetPath = FR2_Unity.GetAssetPathByInstanceId(instanceId);
            string guid = string.IsNullOrEmpty(assetPath) ? string.Empty : AssetPathToGUID(assetPath);
            instanceIdToGuidCache[instanceId] = guid;
            return guid;
        }

        public static void Check4Changes(bool force = false)
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            if (_status == FR2_Status.Wait4CacheCreate) return; // no cache until the user scans; CreateCache runs the first refresh
            if (force) _explicitPersistRequested = true;
            EnsureDirtyStoreLoaded();
            if (!force && !FR2_OperationPolicyResolver.PolicyAllowsScheduledAssetRefresh(FR2_OperationGate.Policy, false))
                return;

            if (force && (_dirtyStore.TrackingOverflow
                || !FR2_SettingExt.IsAssetChangeTrackingEnabled))
            {
                RequestFullRefreshScan();
                _focusRefreshActive = true;
                RefreshDB();
                return;
            }

            FR2_LOG.Log($"{nameof(FR2_Cache)}::{nameof(Check4Changes)}()");
            if (force) _focusRefreshActive = true;
            RefreshDB();
        }

        internal static void RequestFullRefreshScan()
        {
            _dirtyStore.ClearOverflow();
        }

        private static void TryQueueAssetIfContentChangedOnDisk(FR2_Asset asset)
        {
            if (asset == null || !asset.IsCriticalAsset()) return;
            asset.LoadFileInfo();
            if (!asset.isDirty && !asset.ContentChangedOnDisk()) return;
            asset.MarkAsDirty();
            _dirtyAssets.Add(asset.guid);
        }
        
        public static void DelayCheck4Changes()
        {
            FR2_Defer.Cancel(RunDelayCheck4Changes);
            FR2_Defer.Once(RunDelayCheck4Changes);
        }

        private static void RunDelayCheck4Changes() => Check4Changes(true);

    }
    
    
    
    internal partial class FR2_Cache : ScriptableObject
    {
        private const string CACHE_VERSION = "2.6.20";
        
        [SerializeField] internal List<FR2_Asset> _assets = new List<FR2_Asset>();
        
        [SerializeField] private string _cacheVersion;
        
        [NonSerialized] private static FR2_Status _status = FR2_Status.None;
        [NonSerialized] private static FR2_CacheStatus _cacheStatus = FR2_CacheStatus.None;
        [NonSerialized] internal static bool isInvoking_onReady = false;
        
        [NonSerialized] internal static FR2_Cache _inst;
        [NonSerialized] internal static string _instGUID;
        [NonSerialized] internal static readonly Dictionary<string, FR2_Asset> _map = new Dictionary<string, FR2_Asset>(10000);
        [NonSerialized] internal static readonly HashSet<string> _dirtyAssets = new HashSet<string>();
        [NonSerialized] internal static readonly HashSet<string> missingGUIDs = new HashSet<string>();
        
        // OPTIMIZED: Centralized caches for performance
        [NonSerialized] internal static readonly Dictionary<string, string> guidToPathCache = new Dictionary<string, string>(10000);
        [NonSerialized] internal static readonly Dictionary<string, string> pathToGuidCache = new Dictionary<string, string>(10000);
        [NonSerialized] internal static readonly Dictionary<int, string> instanceIdStringCache = new Dictionary<int, string>(5000);
        [NonSerialized] internal static readonly Dictionary<int, (string guid, long localId)> instanceIdToGuidLocalIdCache = new Dictionary<int, (string, long)>(5000);
        [NonSerialized] internal static readonly Dictionary<int, string> instanceIdToGuidCache = new Dictionary<int, string>(5000);
        
        private static FR2_Asset GetAssetByGUID(string guid, bool autoNew = false)
        {
            return GetAssetByGUID(guid, null, autoNew);
        }
        
        private static FR2_Asset GetAssetByGUID(string guid, string knownPath, bool autoNew)
        {
            if (_instGUID == guid) return null;
            if (_map.TryGetValue(guid, out var result)) return result;
            
            if (string.IsNullOrEmpty(knownPath) && missingGUIDs.Contains(guid)) return null;
            if (!autoNew) return null;
            
            string assetPath = knownPath;
            if (string.IsNullOrEmpty(assetPath))
            {
                assetPath = GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(assetPath))
                {
                    missingGUIDs.Add(guid);
                    return null;
                }
            }
            else
            {
                guidToPathCache[guid] = assetPath;
            }
            
            missingGUIDs.Remove(guid);
            
            var asset = new FR2_Asset(guid);
            asset.LoadPathInfo();
            asset.refreshStamp = cacheStamp;
            _map.Add(guid, asset);
            if (!asset.IsCriticalAsset())
            {
                asset.SetStoredFileSize(FR2_FileSizeStore.GetKnown(guid));
                return asset;
            }
            
            _inst._assets.Add(asset);
            _dirtyAssets.Add(guid);
            asset.MarkAsDirty();
            
            return asset;
        }
        
        [HideInCallstack]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool MatchesStatus(string funcName, params FR2_Status[] expected)
        {
            for (var i = 0; i < expected.Length; i++)
            {
                if (_status != expected[i]) continue;
#if FR2_DEV
                FR2_LOG.Log($"{nameof(FR2_Cache)}::{funcName}()");
#endif
                return true;
            }
            
#if FR2_DEV
            var str = string.Join(", ", expected.Select(item=>item.ToString()).ToArray());
            FR2_LOG.LogWarning($"{nameof(FR2_Cache)}::{funcName}() : Invalid status {_status}, expected {str}");
#endif
            return false;
        }
        
        
        [InitializeOnLoadMethod]
        internal static void Initialize()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            using (FR2_Scope.ProfileMethod(FR2_Profiler.Lifecycle.CacheInitialize))
            {
                _cacheStatus = FR2_CacheStatus.None;
                _status = FR2_Status.None;
                _bootstrapStarted = false;

                if (readTS != null) readTS.Stop();
                if (refreshDBTS != null) refreshDBTS.Stop();
                if (injectAtlasTS != null) injectAtlasTS.Stop();
                if (clearUsedByTS != null) clearUsedByTS.Stop();
                if (folderInjectTS != null) folderInjectTS.Stop();
                if (buildUsedByTS != null) buildUsedByTS.Stop();

                FR2_LOG.Log($"{nameof(FR2_Cache)}::{nameof(Initialize)}()");
                EditorApplication.update -= DelayInit;

                AssemblyReloadEvents.beforeAssemblyReload -= FlushPolluterSave;
                AssemblyReloadEvents.beforeAssemblyReload += FlushPolluterSave;
                AssemblyReloadEvents.beforeAssemblyReload -= FlushDirtyStore;
                AssemblyReloadEvents.beforeAssemblyReload += FlushDirtyStore;
            }
        }

        static void DelayInit()
        {
            using (FR2_Scope.ProfileMethod(FR2_Profiler.Lifecycle.CacheDelayInit))
            {
                if (EditorApplication.isCompiling) return;
                if (FR2_EditorGate.ShouldDeferWork) return;
                if (!FR2_SettingExt.IsAvailable || FR2_SettingExt.userDisabled || FR2_SettingExt.disable)
                {
                    EditorApplication.update -= DelayInit;
                    _bootstrapStarted = false;
                    return;
                }

                var policy = FR2_OperationGate.Policy;
                if (!policy.allowFullBootstrap && !policy.allowAssetCacheLoad)
                {
                    EditorApplication.update -= DelayInit;
                    _bootstrapStarted = false;
                    return;
                }

                EditorApplication.update -= DelayInit;
                if (isReady)
                {
                    _bootstrapStarted = false;
                    return;
                }

                RepaintFR2Windows();
                if (!MatchesStatus(nameof(Initialize), FR2_Status.None))
                {
                    _bootstrapStarted = false;
                    return;
                }

                if (_inst == null)
                {
                    _status = FR2_Status.Initialized;
                    Search4Cache();
                    return;
                }

                _cacheStatus = FR2_CacheStatus.Found;
                _status = FR2_Status.Search4Cache;
                _bootstrapStarted = false;
                ValidateCacheVersion();
            }
        }

        internal static void Search4Cache()
        {
            if (_inst != null)
            {
                FR2_LOG.LogWarning($"{nameof(FR2_Cache)}::{nameof(Search4Cache)}() | Something wrong? _inst existed | status = {_status}");
            }

            {
                _dirtyAssets.Clear();
                _reading.Clear();
                _map.Clear();
                missingGUIDs.Clear();
                _instGUID = string.Empty;
                _cacheStatus = FR2_CacheStatus.None;
                _status = FR2_Status.Search4Cache;    
            }
            
            var guids = AssetDatabase.FindAssets("t:fr2_cache");
            if (guids.Length > 0)
            {
                for (var i = 0; i < guids.Length; i++)
                {
                    var path = FR2_Cache.GUIDToAssetPath(guids[i]);
                    _inst = AssetDatabase.LoadAssetAtPath<FR2_Cache>(path);
                    if (_inst != null) break;
                }
            }
            
            if (_inst == null)
            {
                _cacheStatus = FR2_CacheStatus.NotExist;
                _status = FR2_Status.Wait4CacheCreate;
                FR2_LOG.LogWarning($"{nameof(FR2_Cache)}::{nameof(Search4Cache)}() | FR2_Cache not found - wait for create!");
                return;
            }
            
            _cacheStatus = FR2_CacheStatus.Found;
            _instGUID = AssetPathToGUID(AssetDatabase.GetAssetPath(_inst));
            ValidateCacheVersion();
        }
        
        internal static void ValidateCacheVersion()
        {
            if (!MatchesStatus(nameof(ValidateCacheVersion), FR2_Status.Search4Cache)) return;
            
            _status = FR2_Status.ValidateCache;
            
            if (_inst._cacheVersion != CACHE_VERSION)
            {
                _cacheStatus = FR2_CacheStatus.Incompatible;
                _status = FR2_Status.Wait4Refresh;
                FR2_LOG.LogWarning($"{nameof(FR2_Cache)}::{nameof(ValidateCacheVersion)}() | Incompatible cache version - Waiting for Refresh!");
                return;
            }
            
            InitCacheMap();
        }

        internal static void CreateCache()
        {
            if (!MatchesStatus(nameof(CreateCache), FR2_Status.Wait4CacheCreate, FR2_Status.Wait4Refresh)) return;
            _inst = CreateInstance<FR2_Cache>();
            _inst._cacheVersion = CACHE_VERSION;
            
            try
            {
                AssetDatabase.CreateAsset(_inst, DEFAULT_CACHE_PATH);
            }
            catch (Exception e)
            {
                if (AssetDatabase.LoadAssetAtPath<FR2_Cache>(DEFAULT_CACHE_PATH) == null)
                {
                    Debug.LogError($"[FR2] CreateAsset failed: {e.Message}\nA third-party AssetPostprocessor may be broken. Check your Firebase/Google VersionHandler plugin.");
                    return;
                }
            }
            
            EditorUtility.SetDirty(_inst);
            
            _cacheStatus = FR2_CacheStatus.Created;
            _instGUID = AssetPathToGUID(AssetDatabase.GetAssetPath(_inst));
            _focusRefreshActive = true; // an explicit scan reads every asset, whatever the refresh mode
            RefreshDB();
        }
        
        internal static void DeleteCache()
        {
            if (_inst == null) return;
            try
            {
                var path = AssetDatabase.GetAssetPath(_inst);
                _inst._assets.Clear();
                _inst = null;
                _map.Clear();

                if (readTS != null)
                {
                    readTS.Stop();
                    readTS = null;
                }
                
                if (refreshDBTS != null)
                {
                    refreshDBTS.Stop();
                    refreshDBTS = null;
                }
                
                if (buildUsedByTS != null)
                {
                    buildUsedByTS.Stop();
                    buildUsedByTS = null;
                }
                
                _status = FR2_Status.Wait4CacheCreate;
                _cacheStatus = FR2_CacheStatus.NotExist;
                
                AssetDatabase.DeleteAsset(path);
            }
            catch (Exception e)
            {
                FR2_LOG.Log(e);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }
        
        
        private static void InitCacheMap()
        {
            if (!MatchesStatus( nameof(InitCacheMap), FR2_Status.ValidateCache)) return;
            
            _status = FR2_Status.InitCacheMap;
            _cacheStatus = FR2_CacheStatus.UsingCache;
            RepaintFR2Windows();
            _map.Clear();
            
            var arr = _inst._assets;
            for (var i = arr.Count-1; i >= 0; i--)
            {
                var asset = arr[i];
                if (!_map.ContainsKey(asset.guid))
                {
                    _map.Add(asset.guid, asset);
                    if (FR2_OperationGate.Policy.allowAssetTracking
                        && asset.isDirty && asset.hasBeenScanned)
                        _dirtyAssets.Add(asset.guid);
                    continue;
                }
                
                FR2_LOG.LogWarning($"{nameof(FR2_Cache)}::{nameof(InitCacheMap)}() | Duplicated asset found <{asset.guid}>!");
                arr.RemoveAt(i);
            }
            
            HydrateTrackedDirty();

            // Past the tracking limit the dirty list is incomplete (changes made in Play mode, for one), so a cache
            // loaded from disk can be stale: rescan it like an empty one.
            if ((_inst._assets.Count == 0 || _dirtyStore.TrackingOverflow)
                && FR2_OperationPolicyResolver.PolicyNeedsInitialRefreshDb(FR2_OperationGate.Policy))
            {
                RequestFullRefreshScan();
                RefreshDB();
                return;
            }

            ContinueCachePipeline();
        }
        
        private static void RefreshDB()
        {
            using (FR2_Scope.ProfileMethod(FR2_Profiler.Cache.RefreshDB))
            {
            if (!MatchesStatus(nameof(RefreshDB)
                    , FR2_Status.Ready, FR2_Status.InitCacheMap, FR2_Status.Wait4CacheCreate)) return;
            
            _status = FR2_Status.RefreshDB;
            _cacheStatus = FR2_CacheStatus.PendingChanges;
            RepaintFR2Windows();

            var ts = ++_inst._timeStamp;
            var allAssetPaths = AssetDatabase.GetAllAssetPaths();
            
            refreshDBTS = new FR2_TimeSlice(
                () => allAssetPaths.Length,
                (idx) => {
                    var path = allAssetPaths[idx];
                    if (IsSkippedByRefreshScan(path)) return;
                    if (AssetDatabase.IsValidFolder(path)) return;
                    if (!FR2_Parser.IsReadable(path))
                    {
                        #if FR2_DEV
                        {
                            var guid1 = AssetPathToGUID(path);
                            var asset1 = GetAssetByGUID(guid1, true);
                            if (asset1.IsCriticalAsset()) Debug.LogWarning($"Asset isCritical() found but why it's not readable???\n{path}");
                        }
                        #endif       
                        RegisterUnparsedAsset(path, ts);
                        return;
                    }
                    if (path.EndsWith("/")) return;

                    var asset = TrackScannedPath(path, ts);
                    if (asset == null) return;
                    TryQueueAssetIfContentChangedOnDisk(asset);
                },
                RefreshDBComplete
            );
            refreshDBTS.jobName = "RefreshDB";
            
            refreshDBTS.Start();
            }
        }
        
        // Audio, video, fonts and other unparsed files get an asset with a basic file size and nothing else, so Unused, Duplicates and the size column see them.
        private static void RegisterUnparsedAsset(string path, int ts)
        {
            if (!path.StartsWith("Assets/", StringComparison.Ordinal)) return;

            var asset = TrackScannedPath(path, ts);
            asset?.SetStoredFileSize(FR2_FileSizeStore.GetOrRead(asset.guid, path));
        }

        private static bool IsSkippedByRefreshScan(string path) => path.Contains("FindReference2") || path.Contains("FR2_Cache");

        // Stamps the asset as present and adopts the path the scan found it at. With import tracking off (Manual mode,
        // batch) MarkAssetPathChanged never runs, so the scan is the only place a move is seen.
        private static FR2_Asset TrackScannedPath(string path, int ts)
        {
            var asset = GetAssetByGUID(AssetPathToGUID(path), path, true);
            if (asset == null) return null;
            asset.refreshStamp = ts;
            if (asset.assetPath == path) return asset;

            pathToGuidCache.Remove(asset.assetPath);
            asset.MarkAsMoved();
            asset.LoadPathInfo();
            return asset;
        }

        // Imported unparsed files join the map too (their sizes are read in the background); before the cache is ready the refresh pass covers them.
        internal static void RegisterImportedUnparsed(string[] paths)
        {
            if (!isReady || paths == null) return;
            for (var i = 0; i < paths.Length; i++)
            {
                var path = paths[i];
                if (!path.StartsWith("Assets/", StringComparison.Ordinal) || FR2_Parser.IsReadable(path)) continue;
                if (IsSkippedByRefreshScan(path) || AssetDatabase.IsValidFolder(path)) continue;

                var asset = GetAssetByGUID(AssetPathToGUID(path), path, true);
                if (asset != null && !asset.hasFileSize) FR2_FileSizeStore.Request(asset);
            }
        }

        private static void RefreshDBComplete()
        {
            using (FR2_Scope.ProfileMethod(FR2_Profiler.Cache.RefreshDBComplete))
            {
            if (!MatchesStatus(nameof(RefreshDBComplete), FR2_Status.RefreshDB)) return;
            
            var ts = _inst._timeStamp;
            var arr = _inst._assets;
            
            for (var i = arr.Count-1; i >= 0; i--)
            {
                var asset = arr[i];
                if (asset.refreshStamp == ts) continue;
                
                asset.MarkAsDeleted();
                arr.RemoveAt(i);
                FR2_LOG.Log($"Asset removed at {i}? {asset.assetPath} | {asset.IsCriticalAsset()} | {asset.IsMissing}");
            }

            // Unparsed assets live only in the map; one the scan did not see under Assets/ was deleted.
            foreach (var asset in _map.Values)
            {
                if (asset.refreshStamp == ts || asset.IsMissing || asset.IsFolder || asset.IsCriticalAsset()) continue;
                var path = asset.assetPath;
                if (!path.StartsWith("Assets/", StringComparison.Ordinal) || IsSkippedByRefreshScan(path)) continue;
                asset.MarkAsDeleted();
            }

            FR2_LOG.Log($"{nameof(FR2_Cache)}::{nameof(RefreshDBComplete)}() | Processed {arr.Count} assets");
            RepaintFR2Windows();

            ContinueCachePipeline();
            }
        }
        
        private static FR2_TimeSlice readTS;
        private static int _totalRead;
        private static readonly List<FR2_Asset> _reading = new List<FR2_Asset>();
        private static bool _needsFullBuildAfterRead;
        
        private static FR2_TimeSlice refreshDBTS;
        private static FR2_TimeSlice buildUsedByTS;
        private static FR2_TimeSlice injectAtlasTS;
        private static FR2_TimeSlice clearUsedByTS;
        private static FR2_TimeSlice folderInjectTS;
        private static readonly List<FR2_Asset> _atlasAssets = new List<FR2_Asset>(32);
        private static readonly List<FR2_Asset> _mapAssetsForClear = new List<FR2_Asset>(4096);
        private static readonly List<(FR2_Asset atlas, string prefix)> _folderInjectQueue = new List<(FR2_Asset, string)>(16);
        private static FR2_Asset[] _mapSnapshot;
        private static bool _buildUsedByScheduled;
        
        private enum UsedByDiffStatus : byte { Remove, Exist, New }
        private static readonly Dictionary<string, UsedByDiffStatus> _usedByDiff = new Dictionary<string, UsedByDiffStatus>(64);
        
        internal static void ReadAssetContent()
        {
            using (FR2_Scope.ProfileMethod(FR2_Profiler.Cache.ReadAssetContent))
            {
            if (!FR2_OperationPolicyResolver.PolicyAllowsScheduledAssetRefresh(FR2_OperationGate.Policy, _focusRefreshActive))
                return;
            if (FR2_EditorGate.ShouldDeferWork)
            {
                ScheduleReadAssetContent();
                return;
            }

            if (_status != FR2_Status.RefreshDB && _status != FR2_Status.Ready && _status != FR2_Status.InitCacheMap)
            {
                FR2_LOG.LogWarning($"{nameof(FR2_Cache)}::{nameof(ReadAssetContent)}() | status={_status}, dirtyCount={_dirtyAssets.Count}, readingCount={_reading.Count}");
                return;
            }

            _needsFullBuildAfterRead = _status != FR2_Status.Ready;

            if (_reading.Count > 0)
            {
                for (var i = 0; i < _reading.Count; i++)
                {
                    _dirtyAssets.Add(_reading[i].guid);
                }
                
                _reading.Clear();
            }
            
            _status = FR2_Status.ReadAsset;
            RepaintFR2Windows();
            _totalRead = 0;

            foreach (var guid in _dirtyAssets)
            {
                missingGUIDs.Remove(guid);
            }

            foreach (var guid in _dirtyAssets)
            {
                if (guid == _instGUID) continue;
                
                var asset = GetAssetByGUID(guid, true);
                if (asset == null)
                {
                    FR2_LOG.LogWarning($"{nameof(FR2_Cache)}::{nameof(ReadAssetContent)}() | Asset not found <{guid}>!");
                    continue;
                }
                
                asset.MarkAsDirty();
                _reading.Add(asset);
            }
            
            _dirtyAssets.Clear();
            AppendAlwaysDirtyToReading();
            readTS = new FR2_TimeSlice(()=> _reading.Count, (idx) =>
            {
                var asset = _reading[idx];
                asset.LoadFileInfo();
                
                if (!asset.isDirty) return;
                
                if (!_needsFullBuildAfterRead)
                {
                    _usedByDiff.Clear();
                    foreach (var key in asset.UseGUIDs.Keys)
                        _usedByDiff[key] = UsedByDiffStatus.Remove;
                }
                
                asset.LoadContentFast();
                
                if (!_needsFullBuildAfterRead)
                {
                    foreach (var key in asset.UseGUIDs.Keys)
                    {
                        if (_usedByDiff.ContainsKey(key)) _usedByDiff[key] = UsedByDiffStatus.Exist;
                        else _usedByDiff[key] = UsedByDiffStatus.New;
                    }
                    
                    foreach (var kvp in _usedByDiff)
                    {
                        if (kvp.Value == UsedByDiffStatus.Exist) continue;
                        
                        if (kvp.Value == UsedByDiffStatus.Remove)
                        {
                            var target = GetAssetByGUID(kvp.Key, false);
                            target?.RemoveUsedBy(asset.guid);
                        }
                        else
                        {
                            var target = GetAssetByGUID(kvp.Key, true);
                            target?.AddUsedBy(asset.guid, asset);
                        }
                    }
                }
                
#if FR2_DEV
                if (asset.isDirty)
                {
                    FR2_LOG.LogWarning($"Dirty right after read? {asset.assetPath}\n{asset.isDirty} | {asset.fileInfoDirty} | {asset.fileContentDirty} | {asset.hasBeenScanned} | {asset.type}");
                }
#endif
                
                _totalRead++;
            },
            ReadAssetComplete);
            readTS.jobName = "ReadAsset";
            
            readTS.Start();
            }
        }

        private static void ReadAssetComplete()
        {
            using (FR2_Scope.ProfileMethod(FR2_Profiler.Cache.ReadAssetComplete))
            {
            if (!MatchesStatus(nameof(ReadAssetComplete), FR2_Status.ReadAsset)) return;

            UpdatePolluterTracking(_reading);
            _focusRefreshActive = false;
            
            for (var i = 0; i < _reading.Count; i++)
            {
                var readGuid = _reading[i].guid;
                if (!_dirtyAssets.Contains(readGuid))
                    _dirtyStore.ClearDirty(readGuid);
            }

            _reading.Clear();
            FR2_LOG.Log($"{nameof(FR2_Cache)}::{nameof(ReadAssetComplete)}() | LastContentRead: {_totalRead}");
            RepaintFR2Windows();
            
            if (_needsFullBuildAfterRead)
            {
                _needsFullBuildAfterRead = false;
                BuildUsedByMap();
            }
            else
            {
                SetAsReady();
            }
            }
        }

        private static void ClearTransientUseGUIDs()
        {
            foreach (var asset in _inst._assets)
                asset.ClearTransientUseGUIDs();
        }

        private static void InjectAtlasReverseEdgesForAsset(FR2_Asset asset)
        {
            if (asset.extension != ".spriteatlas" && asset.extension != ".spriteatlasv2") return;

            var deps = AssetDatabase.GetDependencies(asset.assetPath, false);
            foreach (var dep in deps)
            {
                var depGuid = AssetPathToGUID(dep);
                if (string.IsNullOrEmpty(depGuid)) continue;
                var depAsset = GetAssetByGUID(depGuid, false);
                if (depAsset == null) continue;

                if (depAsset.IsFolder)
                    _folderInjectQueue.Add((asset, depAsset.assetPath + "/"));
                else
                    depAsset.AddUseGUIDTransient(asset.guid);
            }
        }

        private static void ScheduleReadAssetContent()
        {
            FR2_Defer.Cancel(ReadAssetContent);
            FR2_Defer.Once(ReadAssetContent);
        }

        private static void CancelScheduledBuildUsedByMap()
        {
            _buildUsedByScheduled = false;
            FR2_Defer.Cancel(RunScheduledBuildUsedByMap);
        }

        private static void ScheduleBuildUsedByMap()
        {
            if (_buildUsedByScheduled) return;
            _buildUsedByScheduled = true;
            FR2_Defer.Cancel(RunScheduledBuildUsedByMap);
            FR2_Defer.Once(RunScheduledBuildUsedByMap);
        }

        private static void RunScheduledBuildUsedByMap()
        {
            _buildUsedByScheduled = false;
            BeginBuildUsedByMap();
        }

        private static void StartClearUsedByPhase()
        {
            clearUsedByTS?.Stop();
            var arr = _inst._assets;
            clearUsedByTS = new FR2_TimeSlice(
                () => arr.Count,
                idx => arr[idx]?.UsedByMap?.Clear(),
                StartClearMapUsedByPhase);
            clearUsedByTS.jobName = "ClearUsedBy/Assets";
            clearUsedByTS.Start();
        }

        private static void StartClearMapUsedByPhase()
        {
            _mapAssetsForClear.Clear();
            foreach (var kvp in _map)
                _mapAssetsForClear.Add(kvp.Value);

            if (_mapAssetsForClear.Count == 0)
            {
                StartInjectAtlasPhase();
                return;
            }

            clearUsedByTS = new FR2_TimeSlice(
                () => _mapAssetsForClear.Count,
                idx => _mapAssetsForClear[idx]?.UsedByMap?.Clear(),
                StartInjectAtlasPhase);
            clearUsedByTS.jobName = "ClearUsedBy/Map";
            clearUsedByTS.Start();
        }

        private static void StartInjectAtlasPhase()
        {
            _atlasAssets.Clear();
            _folderInjectQueue.Clear();
            foreach (var asset in _inst._assets)
            {
                if (asset.extension == ".spriteatlas" || asset.extension == ".spriteatlasv2")
                    _atlasAssets.Add(asset);
            }

            if (_atlasAssets.Count == 0)
            {
                StartBuildUsedByTimeSlice();
                return;
            }

            injectAtlasTS?.Stop();
            injectAtlasTS = new FR2_TimeSlice(
                () => _atlasAssets.Count,
                idx => InjectAtlasReverseEdgesForAsset(_atlasAssets[idx]),
                StartFolderInjectPhase);
            injectAtlasTS.jobName = "InjectAtlas";
            injectAtlasTS.Start();
        }

        private static void StartFolderInjectPhase()
        {
            if (_folderInjectQueue.Count == 0)
            {
                StartBuildUsedByTimeSlice();
                return;
            }

            _mapSnapshot = new FR2_Asset[_map.Count];
            int i = 0;
            foreach (var kvp in _map)
                _mapSnapshot[i++] = kvp.Value;

            folderInjectTS?.Stop();
            folderInjectTS = new FR2_TimeSlice(
                () => _mapSnapshot.Length,
                idx => ApplyFolderInjectionsForMapEntry(_mapSnapshot[idx]),
                () =>
                {
                    _mapSnapshot = null;
                    _folderInjectQueue.Clear();
                    StartBuildUsedByTimeSlice();
                });
            folderInjectTS.jobName = "InjectAtlas/Folders";
            folderInjectTS.Start();
        }

        private static void ApplyFolderInjectionsForMapEntry(FR2_Asset child)
        {
            if (child == null || child.IsFolder || child.IsMissing) return;

            for (int i = 0; i < _folderInjectQueue.Count; i++)
            {
                var item = _folderInjectQueue[i];
                if (!child.assetPath.StartsWith(item.prefix, StringComparison.OrdinalIgnoreCase)) continue;
                child.AddUseGUIDTransient(item.atlas.guid);
            }
        }

        private static void StartBuildUsedByTimeSlice()
        {
            var arr = _inst._assets;
            buildUsedByTS = new FR2_TimeSlice(
                () => arr.Count,
                (idx) => {
                    var asset = arr[idx];
                    if (asset.IsMissing) return;
                    
                    foreach (var kvp in asset.UseGUIDs)
                    {
                        var toAsset = GetAssetByGUID(kvp.Key, true);
                        if (toAsset == null) continue;
                        toAsset.AddUsedBy(asset.guid, asset);
                    }

                    if (asset._transientUseGUIDs == null) return;
                    foreach (var tGuid in asset._transientUseGUIDs)
                    {
                        var toAsset = GetAssetByGUID(tGuid, false);
                        if (toAsset == null) continue;
                        toAsset.AddUsedBy(asset.guid, asset);
                    }
                },
                BuildUsedByMapComplete
            );
            buildUsedByTS.jobName = "BuildUsedByMap";

            buildUsedByTS.Start();
        }

        private static void BuildUsedByMap()
        {
            using (FR2_Scope.ProfileMethod(FR2_Profiler.Cache.BuildUsedByMap))
            {
            if (!MatchesStatus(nameof(BuildUsedByMap)
                    , FR2_Status.InitCacheMap
                    , FR2_Status.RefreshDB
                    , FR2_Status.ReadAsset)
            ) return;

            BeginBuildUsedByMap();
            }
        }

        private static void BeginBuildUsedByMap()
        {
            if (FR2_EditorGate.ShouldDeferWork)
            {
                ScheduleBuildUsedByMap();
                return;
            }

            injectAtlasTS?.Stop();
            injectAtlasTS = null;
            clearUsedByTS?.Stop();
            clearUsedByTS = null;
            folderInjectTS?.Stop();
            folderInjectTS = null;
            buildUsedByTS?.Stop();
            _folderInjectQueue.Clear();

            ClearTransientUseGUIDs();
            _status = FR2_Status.BuildUsedByMap;
            RepaintFR2Windows();
            StartClearUsedByPhase();
        }
        
        private static void BuildUsedByMapComplete()
        {
            using (FR2_Scope.ProfileMethod(FR2_Profiler.Cache.BuildUsedByMapComplete))
            {
            if (!MatchesStatus(nameof(BuildUsedByMapComplete), FR2_Status.BuildUsedByMap)) return;
            
            FR2_LOG.Log($"{nameof(FR2_Cache)}::{nameof(BuildUsedByMapComplete)}() | Built UsedBy map for {_inst._assets.Count} assets");
            SetAsReady();
            }
        }

        private static void SetAsReady()
        {
            using (FR2_Scope.ProfileMethod(FR2_Profiler.Cache.SetAsReady))
            {
            if (!MatchesStatus(nameof(SetAsReady), FR2_Status.InitCacheMap, FR2_Status.BuildUsedByMap, FR2_Status.ReadAsset)) return;
            
            _status = FR2_Status.Ready;
            if (!FR2_OperationGate.Policy.allowAssetTracking)
                _dirtyAssets.Clear();
            _cacheStatus = hasTrackedDirtyAsset ? FR2_CacheStatus.PendingChanges : FR2_CacheStatus.Clean;
            
            // NOW it's safe to persist — all processing is done, no more feedback loop risk
            FlushPendingDirty();
            MarkDirty();
            
            FR2_LOG.Log($"{nameof(FR2_Cache)}::{nameof(SetAsReady)}() | onReady subscribers: {onReady?.GetInvocationList()?.Length ?? 0}");
            isInvoking_onReady = true;
            onReady?.Invoke();
            FR2_Event.DispatchGlobal<CacheReadyEvent>();
            FR2_ThirdPartyDetector.AutoDetectOnFirstReady();
            isInvoking_onReady = false;
            
            if (!hasTrackedDirtyAsset)
                _dirtyStore.ClearAll();

            _explicitPersistRequested = false;
            _focusRefreshActive = false;

            if (hasTrackedDirtyAsset)
                IncrementalRefresh();
            
            RepaintFR2Windows();
            }
        }
        
        private static void RepaintFR2Windows()
        {
            FR2_WindowRegistry.RepaintAll();
        }
    }
}