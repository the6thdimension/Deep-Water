using UnityEngine.SceneManagement;

namespace vietlabs.fr2
{
    internal partial class SceneCache2
    {
        // Runtime ids belong to one scene instance; a reopened scene (new handle) has to load again.
        public bool IsLoadedFor(Scene scene) => _currentScene == scene;

        public void OnSceneLoaded(Scene scene)
        {
            if (!scene.IsValid()) return;
            if (!scene.isLoaded) return;

            FR2_LOG.Log($"SceneCache2: OnSceneLoaded for {scene.name} ({SceneGUID})");
            _currentScene = scene;

            if (TryLoadSession(scene))
            {
                ApplyLoadedState();
                return;
            }

            // The cache file, if any, is loaded by the coordinator as a time-sliced StartHydrate job.
            FR2_LOG.Log($"SceneCache2: No session snapshot for {scene.name} (cache file: {HasDiskCache})");
            _goIDs.Clear();
            _scannedGOIDs.Clear();
            CurrentStatus = Status.None;
        }

        private void ApplyLoadedState()
        {
            BuildInvertedIndex();
            BuildUsageCountMap();
            ApplyLoadedStatus();
        }

        private void ApplyLoadedStatus()
        {
            FR2_LOG.Log($"SceneCache2: LoadFromCache OK — goIDs={_goIDs.Count}, scannedGOs={_scannedGOIDs.Count}, usedByMap={_usedByMap.Count}, goUsedByCount={_goUsedByCount.Count}");

            if (_isPartialCache)
            {
                FR2_LOG.Log($"SceneCache2: Partial cache for {ScenePath} ({_scannedGOIDs.Count} GOs) — resuming scan");
                CurrentStatus = Status.Partial;
                return;
            }

            if (NeedsFullRefresh())
            {
                FR2_LOG.Log($"SceneCache2: Cache stale for {ScenePath} (hash changed) — serving stale, background rescan queued");
                CurrentStatus = Status.Dirty;
                return;
            }

            FR2_LOG.Log($"SceneCache2: Cache valid for {ScenePath}, building runtime structures");
            CurrentStatus = Status.Ready;
        }

        public void OnSceneUnloaded()
        {
            FR2_LOG.Log($"SceneCache2: OnSceneUnloaded for {ScenePath} ({SceneGUID})");

            StopScan();
            _currentScene = default;
            _goUsedByCount.Clear();
            _instanceViews.Clear();
            ClearSession();
            DisposeSerializedObjectCache();
        }
    }
}
