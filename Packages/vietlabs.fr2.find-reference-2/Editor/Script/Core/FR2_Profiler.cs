namespace vietlabs.fr2
{
    /// <summary>
    /// Unity Profiler sample names for FR2. Use with FR2_Scope.ProfileMethod().
    /// Hierarchical names group in the Profiler timeline without Deep Profile.
    ///
    /// Async work: methods that call FR2_TimeSlice.Start() only profile their synchronous
    /// setup here; per-frame work appears under FR2/TimeSlice/{jobName}.
    /// Avoid per-item samples in scan/GUI hot paths — they distort captures and add overhead.
    /// </summary>
    internal static class FR2_Profiler
    {
        internal static class Lifecycle
        {
            public const string Reload = "FR2/Lifecycle/Reload";
            public const string PlayModeEnteredEdit = "FR2/Lifecycle/PlayMode.EnteredEdit";
            public const string CacheInitialize = "FR2/Lifecycle/Cache.Initialize";
            public const string CacheDelayInit = "FR2/Lifecycle/Cache.DelayInit";
        }

        internal static class Cache
        {
            public const string IncrementalRefresh = "FR2/Cache/IncrementalRefresh";
            public const string ReadAssetContent = "FR2/Cache/ReadAssetContent";
            public const string ReadAssetComplete = "FR2/Cache/ReadAssetComplete";
            public const string BuildUsedByMap = "FR2/Cache/BuildUsedByMap";
            public const string BuildUsedByMapComplete = "FR2/Cache/BuildUsedByMapComplete";
            public const string RefreshDB = "FR2/Cache/RefreshDB";
            public const string RefreshDBComplete = "FR2/Cache/RefreshDBComplete";
            public const string SetAsReady = "FR2/Cache/SetAsReady";
            public const string AssetPostprocess = "FR2/Cache/AssetPostprocess";
            public const string InitHelper = "FR2/Cache/InitHelper";
        }

        internal static class Scene
        {
            public const string SceneLoaded = "FR2/Scene/SceneLoaded";
            public const string SceneUnloaded = "FR2/Scene/SceneUnloaded";
            public const string HierarchyChanged = "FR2/Scene/HierarchyChanged";
            public const string ObjectChangeEvents = "FR2/Scene/ObjectChangeEvents";
            public const string PrefabOpened = "FR2/Scene/PrefabOpened";
            public const string PrefabClosing = "FR2/Scene/PrefabClosing";
            public const string ProcessSceneGUID = "FR2/Scene/ProcessSceneGUID";
            public const string RefreshSceneCache = "FR2/Scene/RefreshSceneCache";
            public const string ScanIncremental = "FR2/Scene/ScanIncremental";
            public const string ScanFull = "FR2/Scene/ScanFull";
            public const string ScanNewObjects = "FR2/Scene/ScanNewObjects";
        }

        internal static class Search
        {
            public const string FindRefs = "FR2/Search/FindRefs";
            public const string CollectObjectReferenceProperties = "FR2/Search/CollectObjectReferenceProperties";
        }

        internal static class Selection
        {
            public const string SelectionChanged = "FR2/Selection/SelectionChanged";
            public const string ProcessBatchSync = "FR2/Selection/ProcessBatchSync";
        }

        internal static class UI
        {
            /// <summary>Scene-cache lookup on hierarchy badge cache miss (not per cached row draw).</summary>
            public const string HierarchyBadgeLookup = "FR2/UI/HierarchyBadge.Lookup";
            /// <summary>Project-window usage badge resolve + draw (only when counts are enabled).</summary>
            public const string ProjectBadge = "FR2/UI/ProjectBadge";
        }

        internal static string TimeSlice(string jobName) =>
            string.IsNullOrEmpty(jobName) ? "FR2/TimeSlice" : $"FR2/TimeSlice/{jobName}";
    }
}
