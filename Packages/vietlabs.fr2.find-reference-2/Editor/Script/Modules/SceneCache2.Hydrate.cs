using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    // The cache file keys objects by stable id (GlobalObjectId). Loading it maps those ids to the live objects'
    // runtime ids, which needs a GlobalObjectId for every GameObject and component of the scene. The file is parsed,
    // then the hierarchy walked and the ids mapped, time-sliced; then the entries are translated and the UsedBy maps
    // built (shared with the scan's finalize), also time-sliced.
    // Parsed entries stay staged until the end, so an interrupted load leaves nothing half-translated for StopScan
    // to save over the file.
    internal partial class SceneCache2
    {
        private const int PARSE_CHUNK_CHARS = 8192;

        private ParsedCache _hydrateParse;
        private readonly Stack<Transform> _hydrateWalk = new Stack<Transform>(256);
        private int _hydrateItems;
        private Dictionary<ulong, GOCacheEntry> _hydrateGoIDs;
        private List<KeyValuePair<ulong, GOCacheEntry>> _hydrateEntries;
        private Dictionary<ulong, ulong> _hydrateLookup;
        private List<UnityObject> _hydrateBatch;
        private readonly List<GameObject> _hydrateObjects = new List<GameObject>(128);

        public bool CanHydrate => CurrentStatus == Status.None && CanPersist && HasDiskCache;
        private bool IsHydrating => _hydrateLookup != null;

        public void StartHydrate(Scene scene, Action onComplete)
        {
            _currentScene = scene;
            _onScanComplete = onComplete;
            _goIDs.Clear();
            _scannedGOIDs.Clear();

            _hydrateParse = new ParsedCache(File.Exists(CachePath) ? File.ReadAllText(CachePath, Encoding.UTF8) : null);
            _hydrateLookup = new Dictionary<ulong, ulong>(4096);
            _hydrateBatch = new List<UnityObject>(BATCH_SIZE);
            _hydrateObjects.Clear();
            _hydrateWalk.Clear();
            _hydrateItems = 0;
            var roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++) _hydrateWalk.Push(roots[i].transform);

            CurrentStatus = Status.Scanning;

            // The parse chunks come first, then the count grows with the walk; a failed parse ends it.
            _scanTimeSlice = new FR2_TimeSlice(
                countFunc: () => _hydrateItems + _hydrateParse.ChunksLeft(PARSE_CHUNK_CHARS) + (_hydrateParse.failed ? 0 : _hydrateWalk.Count),
                action: HydrateChunk,
                onComplete: StartHydrateTranslate,
                onProgress: (current, total) => OnScanProgress?.Invoke(current, total)
            );
            _scanTimeSlice.jobName = $"Hydrate:{scene.name}";
            _scanTimeSlice.Start();
        }

        private void HydrateChunk(int item)
        {
            _hydrateItems = item + 1;
            if (!_hydrateParse.done)
            {
                _hydrateParse.Parse(PARSE_CHUNK_CHARS);
                return;
            }

            for (int n = 0; n < SLICE_CHUNK && _hydrateWalk.Count > 0; n++)
            {
                var transform = _hydrateWalk.Pop();
                if (!transform) continue;

                _hydrateObjects.Add(transform.gameObject);
                AddToHydrateLookup(transform.gameObject);
                for (int i = 0; i < transform.childCount; i++) _hydrateWalk.Push(transform.GetChild(i));
            }
        }

        // An unreadable file (older CACHE_VERSION, bad data) is deleted so the scan that follows writes a fresh one.
        private void FailHydrate()
        {
            ClearHydrate();
            if (File.Exists(CachePath)) File.Delete(CachePath);
            _diskCacheChecked = false;
            CurrentStatus = Status.None;
            InvokeScanComplete();
        }

        private void AddToHydrateLookup(GameObject go)
        {
            if (!go) return;

            AddToHydrateBatch(go);
            go.GetComponents(_reusableComponentList);
            for (int i = 0; i < _reusableComponentList.Count; i++)
            {
                var comp = _reusableComponentList[i];
                if (!comp) continue;
                if (HasManagedReferenceType(comp)) continue;
                AddToHydrateBatch(comp);
            }
        }

        private void AddToHydrateBatch(UnityObject obj)
        {
            _hydrateBatch.Add(obj);
            if (_hydrateBatch.Count == BATCH_SIZE) FlushHydrateBatch();
        }

        private void FlushHydrateBatch()
        {
            int count = _hydrateBatch.Count;
            if (count == 0) return;

            if (_batchBuffer == null) _batchBuffer = new UnityObject[BATCH_SIZE];
            if (_batchGlobalIds == null) _batchGlobalIds = new GlobalObjectId[BATCH_SIZE];

            for (int i = 0; i < BATCH_SIZE; i++)
                _batchBuffer[i] = i < count ? _hydrateBatch[i] : null;

            GlobalObjectId.GetGlobalObjectIdsSlow(_batchBuffer, _batchGlobalIds);

            for (int i = 0; i < count; i++)
            {
                var obj = _hydrateBatch[i];
                if (!obj) continue;

                var globalId = _batchGlobalIds[i];
                if (globalId.identifierType == 0) continue;

                _hydrateLookup[ConvertToUlong(globalId)] = RuntimeID(obj);
            }

            _hydrateBatch.Clear();
        }

        // Entries whose objects are gone are dropped. The chunks after the entries mark the walked GameObjects scanned.
        private void StartHydrateTranslate()
        {
            ParsedCache parsed = _hydrateParse;
            if (parsed.failed)
            {
                FailHydrate();
                return;
            }

            FlushHydrateBatch();
            _loadedAssetHash = parsed.assetHash;
            _isPartialCache = parsed.partial;
            _hydrateGoIDs = parsed.goIDs;
            _goIDs = new Dictionary<ulong, GOCacheEntry>(_hydrateGoIDs.Count);
            _hydrateEntries = new List<KeyValuePair<ulong, GOCacheEntry>>(_hydrateGoIDs);
            FR2_LOG.Log($"SceneCache2: Loaded cache for {_currentScene.name} ({_hydrateGoIDs.Count} entries, {_hydrateObjects.Count} GameObjects)");
            int entryChunks = ChunkCount(_hydrateEntries.Count);
            int markChunks = CanMarkWalkedObjectsScanned() ? ChunkCount(_hydrateObjects.Count) : 0;

            _scanTimeSlice = new FR2_TimeSlice(
                countFunc: () => entryChunks + markChunks,
                action: chunk =>
                {
                    if (chunk < entryChunks) TranslateHydrateChunk(chunk);
                    else MarkWalkedObjectsScanned(chunk - entryChunks);
                },
                onComplete: () => StartMapPhases(CompleteHydrate)
            );
            _scanTimeSlice.jobName = $"HydrateTranslate:{_currentScene.name}";
            _scanTimeSlice.Start();
        }

        private void TranslateHydrateChunk(int chunk)
        {
            int end = ChunkEnd(chunk, _hydrateEntries.Count);
            for (int i = chunk * SLICE_CHUNK; i < end; i++)
            {
                var goEntry = _hydrateEntries[i];
                if (!_hydrateLookup.TryGetValue(goEntry.Key, out ulong runtimeGoID)) continue;

                TranslateEntry(goEntry.Value, runtimeGoID, _hydrateLookup);
                _goIDs[runtimeGoID] = goEntry.Value;
                _scannedGOIDs.Add(runtimeGoID);
            }
        }

        private void CompleteHydrate()
        {
            _finalizeTimeSlice = null;
            _finalizeGoEntries = null;
            _finalizeUsedByEntries = null;
            SwapInPendingMaps();
            ClearHydrate();
            ApplyLoadedStatus();

            if (_dirtyDuringScan && CurrentStatus == Status.Ready) CurrentStatus = Status.Dirty;
            _dirtyDuringScan = false;
            InvokeScanComplete();
        }

        // A complete file is only written for a fully scanned scene without unsaved changes. While its hash still
        // matches, every GameObject of the scene was scanned; the file lists only those with references.
        // An edit later in the load makes the cache Dirty, and a Dirty cache gets a full scan.
        private bool CanMarkWalkedObjectsScanned() => !_isPartialCache && !_currentScene.isDirty && !NeedsFullRefresh();

        private void MarkWalkedObjectsScanned(int chunk)
        {
            int end = ChunkEnd(chunk, _hydrateObjects.Count);
            for (int i = chunk * SLICE_CHUNK; i < end; i++)
            {
                var go = _hydrateObjects[i];
                if (go) _scannedGOIDs.Add(RuntimeID(go));
            }
        }

        private void ClearHydrate()
        {
            _hydrateParse = null;
            _hydrateWalk.Clear();
            _hydrateGoIDs = null;
            _hydrateEntries = null;
            _hydrateLookup = null;
            _hydrateBatch = null;
            _hydrateObjects.Clear();
        }

        private void InvokeScanComplete()
        {
            // Cleared before invoking: the callback may start the next job, which sets its own callback.
            var onComplete = _onScanComplete;
            _onScanComplete = null;
            onComplete?.Invoke();
        }
    }
}
