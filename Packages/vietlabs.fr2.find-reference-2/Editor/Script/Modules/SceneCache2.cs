using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    internal partial class SceneCache2
    {
        public enum Status
        {
            None,
            Dirty,
            Scanning,
            Ready,
            Partial
        }

        public string SceneGUID { get; private set; }
        public string ScenePath { get; private set; }
        public Status CurrentStatus { get; internal set; }
        public bool IsRuntimeScene => SceneGUID.StartsWith("__runtime_", StringComparison.Ordinal);

        private string _cachePath;
        private bool _hasDiskCache;
        private bool _diskCacheChecked;

        public string CachePath
        {
            get
            {
                if (_cachePath == null) _cachePath = GetCachePath(SceneGUID);
                return _cachePath;
            }
        }

        public bool HasDiskCache
        {
            get
            {
                if (!_diskCacheChecked)
                {
                    _hasDiskCache = System.IO.File.Exists(CachePath);
                    _diskCacheChecked = true;
                }
                return _hasDiskCache;
            }
        }

        private Dictionary<ulong, GOCacheEntry> _goIDs;
        private HashSet<ulong> _scannedGOIDs;

        private Dictionary<ulong, int> _goUsedByCount;

        private Dictionary<ulong, List<UsedBySourceRef>> _usedByMap;
        private readonly Dictionary<ulong, GameObject> _usedByQueryTargets = new Dictionary<ulong, GameObject>(16);

        private bool _dirtyDuringScan;
        private Dictionary<ulong, ulong> _finalizeStableIds;
        private Dictionary<ulong, List<UsedBySourceRef>> _pendingUsedByMap;
        private Dictionary<ulong, int> _pendingGoUsedByCount;
        private System.Text.StringBuilder _finalizeSessionBuffer;
        private FR2_TimeSlice _scanTimeSlice;
        // One slice item is a chunk: a single GameObject (~15 µs) or map entry costs far less than FR2_TimeSlice's
        // 64-items-per-frame cap assumes, and per-item slicing turns a 10K-entry pass into ~150 frames.
        private const int SLICE_CHUNK = 64;

        private FR2_TimeSlice _finalizeTimeSlice;
        private System.Action _afterMapPhases;
        private List<GameObject> _pendingScanList;
        private Action _onScanComplete;

        private List<KeyValuePair<ulong, GOCacheEntry>> _finalizeGoEntries;
        private List<KeyValuePair<ulong, List<UsedBySourceRef>>> _finalizeUsedByEntries;
        private System.Text.StringBuilder _finalizeSaveBuffer;
        private string _finalizeSaveAssetHash;

        public Action<int, int> OnScanProgress { get; set; }

        private Dictionary<Component, SerializedObject> _serializedObjectCache;

        private bool _excludeSelfRef = true;
        private readonly List<Component> _reusableComponentList = new List<Component>(32);

        public SceneCache2(string sceneGUID, string scenePath)
        {
            if (string.IsNullOrEmpty(sceneGUID))
                throw new ArgumentException("Scene GUID cannot be null or empty", nameof(sceneGUID));

            SceneGUID = sceneGUID;
            ScenePath = scenePath ?? string.Empty;
            CurrentStatus = Status.None;

            _goIDs = new Dictionary<ulong, GOCacheEntry>(256);
            _scannedGOIDs = new HashSet<ulong>();

            _goUsedByCount = new Dictionary<ulong, int>(256);

            _usedByMap = new Dictionary<ulong, List<UsedBySourceRef>>(256);

            _pendingScanList = new List<GameObject>(128);

            _serializedObjectCache = new Dictionary<Component, SerializedObject>(256);
        }

        public bool HasGameObject(GameObject go)
        {
            if (!go) return false;
            ulong id = GetID(go);
            return id != 0 && _scannedGOIDs.Contains(id);
        }

        public bool HasUnscannedObjects(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return false;
            if (CurrentStatus == Status.Scanning) return false;

            var rootObjects = scene.GetRootGameObjects();
            for (int i = 0; i < rootObjects.Length; i++)
            {
                if (IsAnyUnscanned(rootObjects[i])) return true;
            }

            return false;
        }

        private bool IsAnyUnscanned(GameObject go)
        {
            if (!go) return false;
            if (!_scannedGOIDs.Contains(GetID(go))) return true;

            var transform = go.transform;
            for (int i = 0; i < transform.childCount; i++)
            {
                if (IsAnyUnscanned(transform.GetChild(i).gameObject)) return true;
            }

            return false;
        }

        // Stale or incomplete data is still worth showing; None means nothing was ever loaded or scanned.
        public bool HasServableData => CurrentStatus == Status.Ready
                                       || CurrentStatus == Status.Partial
                                       || CurrentStatus == Status.Dirty;

        // Dirty means "a complete cache went stale": it is not set on an unscanned cache,
        // and a change during a running scan is held back until the scan finishes.
        public void SetDirty()
        {
            if (CurrentStatus == Status.Scanning)
            {
                _dirtyDuringScan = true;
                return;
            }

            if (CurrentStatus == Status.Ready) CurrentStatus = Status.Dirty;
        }
    }
}
