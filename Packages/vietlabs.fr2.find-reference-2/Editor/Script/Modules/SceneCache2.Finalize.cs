using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    internal partial class SceneCache2
    {
        private void FinalizeScan()
        {
            StartFinalizeScan();
        }

        private void StartFinalizeScan()
        {
            FR2_LOG.Log($"SceneCache2: Finalizing scan for {ScenePath} — scannedGOs={_scannedGOIDs.Count}, goIDs={_goIDs.Count}");
            StartMapPhases(StartFinalizeSavePhase);
        }

        // Builds the UsedBy maps from _goIDs into the pending maps, time-sliced, then continues with afterMaps.
        private void StartMapPhases(System.Action afterMaps)
        {
            _finalizeTimeSlice?.Stop();
            _afterMapPhases = afterMaps;
            _finalizeGoEntries = new List<KeyValuePair<ulong, GOCacheEntry>>(_goIDs);
            _pendingUsedByMap = new Dictionary<ulong, List<UsedBySourceRef>>(_usedByMap.Count);
            _pendingGoUsedByCount = new Dictionary<ulong, int>(_goUsedByCount.Count);

            if (_finalizeGoEntries.Count == 0)
            {
                StartFinalizeUsageCountPhase();
                return;
            }

            _finalizeTimeSlice = new FR2_TimeSlice(
                () => ChunkCount(_finalizeGoEntries.Count),
                chunk =>
                {
                    int end = ChunkEnd(chunk, _finalizeGoEntries.Count);
                    for (int i = chunk * SLICE_CHUNK; i < end; i++) AppendInvertedIndexEntry(_finalizeGoEntries[i]);
                },
                StartFinalizeUsageCountPhase);
            _finalizeTimeSlice.jobName = "FinalizeScan/InvertedIndex";
            _finalizeTimeSlice.Start();
        }

        private static int ChunkCount(int count) => (count + SLICE_CHUNK - 1) / SLICE_CHUNK;
        private static int ChunkEnd(int chunk, int count) => Mathf.Min(count, (chunk + 1) * SLICE_CHUNK);

        private void AppendInvertedIndexEntry(KeyValuePair<ulong, GOCacheEntry> goEntry)
        {
            foreach (var compEntry in goEntry.Value.compsWithRefs)
            {
                ulong compID = compEntry.Key;
                CompRefs refs = compEntry.Value;
                if (refs.sceneRefs == null) continue;

                for (int i = 0; i < refs.sceneRefs.Count; i++)
                {
                    ulong targetID = refs.sceneRefs[i].targetId;
                    if (!_pendingUsedByMap.TryGetValue(targetID, out List<UsedBySourceRef> sources))
                    {
                        sources = new List<UsedBySourceRef>(4);
                        _pendingUsedByMap[targetID] = sources;
                    }

                    sources.Add(new UsedBySourceRef
                    {
                        sourceCompId = compID,
                        propertyPath = refs.sceneRefs[i].propertyPath ?? ""
                    });
                }
            }
        }

        private void StartFinalizeUsageCountPhase()
        {
            _finalizeUsedByEntries = new List<KeyValuePair<ulong, List<UsedBySourceRef>>>(_pendingUsedByMap);
            if (_finalizeUsedByEntries.Count == 0)
            {
                _afterMapPhases();
                return;
            }

            _finalizeTimeSlice = new FR2_TimeSlice(
                () => ChunkCount(_finalizeUsedByEntries.Count),
                chunk =>
                {
                    int end = ChunkEnd(chunk, _finalizeUsedByEntries.Count);
                    for (int i = chunk * SLICE_CHUNK; i < end; i++) AppendUsageCountEntry(_finalizeUsedByEntries[i]);
                },
                () => _afterMapPhases());
            _finalizeTimeSlice.jobName = "FinalizeScan/UsageCount";
            _finalizeTimeSlice.Start();
        }

        private void AppendUsageCountEntry(KeyValuePair<ulong, List<UsedBySourceRef>> kvp)
        {
            ulong targetID = kvp.Key;
            int count = kvp.Value.Count;

            UnityObject targetObj = GetObject(targetID);
            if (targetObj == null) return;

            GameObject targetGO = targetObj.GetGameObjectFromTarget();
            if (targetGO == null) return;

            ulong goID = GetID(targetGO);
            if (goID == 0) return;

            if (_pendingGoUsedByCount.TryGetValue(goID, out int existing))
                _pendingGoUsedByCount[goID] = existing + count;
            else
                _pendingGoUsedByCount[goID] = count;
        }

        private void StartFinalizeSavePhase()
        {
            FR2_LOG.Log($"SceneCache2: After maps — usedByMap={_pendingUsedByMap.Count}, goUsedByCount={_pendingGoUsedByCount.Count}");

            if (!CanPersist)
            {
                CompleteFinalizeScan();
                return;
            }

            if (!Directory.Exists(CACHE_DIRECTORY))
                Directory.CreateDirectory(CACHE_DIRECTORY);

            _finalizeSaveAssetHash = GetAssetHash() ?? "";
            _finalizeSaveBuffer = new StringBuilder(4096);
            AppendCacheHeader(_finalizeSaveBuffer, _finalizeSaveAssetHash, false);
            // An object that is not in the saved scene has no stable id yet, and GlobalObjectId needs ~0.7 s per such object
            // in a 300K scene; the file is written by the first finalize after the scene is saved or clean.
            _finalizeStableIds = !_currentScene.IsValid() || _currentScene.isDirty ? null : new Dictionary<ulong, ulong>(1024);
            _finalizeSessionBuffer = new StringBuilder(4096);
            AppendCacheHeader(_finalizeSessionBuffer, _finalizeSaveAssetHash, false);

            if (_finalizeGoEntries == null || _finalizeGoEntries.Count == 0)
            {
                WriteAndCompleteFinalize();
                return;
            }

            _finalizeTimeSlice = new FR2_TimeSlice(
                () => _finalizeGoEntries.Count,
                idx =>
                {
                    var entry = _finalizeGoEntries[idx];
                    if (_finalizeStableIds != null)
                        AppendGoCacheEntry(_finalizeSaveBuffer, entry.Key, entry.Value, _finalizeStableIds);
                    AppendGoCacheEntry(_finalizeSessionBuffer, entry.Key, entry.Value, null);
                },
                WriteAndCompleteFinalize);
            _finalizeTimeSlice.jobName = "FinalizeScan/Save";
            _finalizeTimeSlice.Start();
        }

        // A failed write must not leave the cache stuck in Scanning.
        private void WriteAndCompleteFinalize()
        {
            try { WriteFinalizeCacheFile(); }
            finally { CompleteFinalizeScan(); }
        }

        private void WriteFinalizeCacheFile()
        {
            if (_finalizeSaveBuffer == null || !CanPersist) return;

            _loadedAssetHash = _finalizeSaveAssetHash;
            StoreSession(_finalizeSessionBuffer.ToString());

            if (_finalizeStableIds == null)
            {
                FR2_LOG.Log($"SceneCache2: {ScenePath} has unsaved changes — cache file not updated");
                return;
            }

            string filePath = GetCacheFilePath();
            File.WriteAllText(filePath, _finalizeSaveBuffer.ToString());
            _hasDiskCache = _diskCacheChecked = true;
            FR2_LOG.Log($"SceneCache2: Saved cache to {filePath} ({_goIDs.Count} GameObjects)");
        }

        private void CompleteFinalizeScan()
        {
            _finalizeTimeSlice = null;
            _finalizeGoEntries = null;
            _finalizeUsedByEntries = null;
            _finalizeSaveBuffer = null;
            _finalizeStableIds = null;
            _finalizeSessionBuffer = null;
            _finalizeSaveAssetHash = null;

            SwapInPendingMaps();

            DisposeSerializedObjectCache();

            CurrentStatus = _dirtyDuringScan ? Status.Dirty : Status.Ready;
            _dirtyDuringScan = false;
            _pendingScanList.Clear();

            InvokeScanComplete();
        }

        // Queries kept serving the previous maps while the new ones were built.
        private void SwapInPendingMaps()
        {
            _usedByMap = _pendingUsedByMap;
            _goUsedByCount = _pendingGoUsedByCount;
            _pendingUsedByMap = null;
            _pendingGoUsedByCount = null;
            _instanceViews.Clear();
        }

        private void StopFinalizeScan()
        {
            _finalizeTimeSlice?.Stop();
            _finalizeTimeSlice = null;
            _finalizeGoEntries = null;
            _finalizeUsedByEntries = null;
            _finalizeSaveBuffer = null;
            _finalizeStableIds = null;
            _finalizeSessionBuffer = null;
            _finalizeSaveAssetHash = null;
            _pendingUsedByMap = null;
            _pendingGoUsedByCount = null;
        }
    }
}
