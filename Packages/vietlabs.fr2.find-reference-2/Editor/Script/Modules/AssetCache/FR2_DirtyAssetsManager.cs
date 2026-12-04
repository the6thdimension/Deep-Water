using System.Collections.Generic;
using System.IO;

namespace vietlabs.fr2
{
    // Persisted list of assets changed since their content was last read, owned by FR2_Cache.
    // Nothing here runs while asset change tracking is off (Manual): the file is only read once
    // tracking first needs it (Load) and only written when it was loaded or changed.
    internal sealed class FR2_DirtyAssetsManager
    {
        internal const string DirtyFileName = "dirty-guids.txt";
        internal const string OverflowMarker = "!overflow";
        internal const string FR2_CachePersistenceDir = "Library/FR2";

        private readonly HashSet<string> _dirty = new HashSet<string>();
        private bool _loaded;
        private bool _pendingSave;
        private bool _trackingOverflow;

        internal bool IsLoaded => _loaded;
        internal int DirtyCount => _dirty.Count;
        internal bool TrackingOverflow => _trackingOverflow;

        // Merges the saved list into memory, so marks made before the first load are kept.
        internal void Load()
        {
            if (_loaded) return;
            _loaded = true;
            if (FR2_EditorGate.BatchModeBlocked) return;

            string path = GetPath();
            if (!File.Exists(path)) return;

            foreach (var line in File.ReadAllLines(path))
            {
                var guid = line.Trim();
                if (string.IsNullOrEmpty(guid)) continue;
                if (guid == OverflowMarker)
                {
                    _trackingOverflow = true;
                    continue;
                }

                _dirty.Add(guid);
            }
        }

        // true = guid is tracked (new or already queued), false = tracking rejected it (gate, overflow)
        internal bool MarkDirty(string guid)
        {
            if (FR2_EditorGate.BatchModeBlocked) return false;
            if (string.IsNullOrEmpty(guid)) return false;
            if (!FR2_OperationGate.Policy.allowAssetTracking) return false;

            Load();
            if (_trackingOverflow) return false;
            if (_dirty.Contains(guid)) return true;

            int limit = FR2_SettingExt.dirtyTrackingLimit;
            if (_dirty.Count >= limit)
            {
                TriggerOverflow();
                return false;
            }

            _dirty.Add(guid);
            ScheduleSave();
            return true;
        }

        internal void ClearDirty(string guid)
        {
            if (!_loaded || string.IsNullOrEmpty(guid)) return;
            if (!_dirty.Remove(guid)) return;
            ScheduleSave();
        }

        internal void ClearAll()
        {
            if (_dirty.Count == 0 && !_trackingOverflow && !_loaded) return;
            _loaded = true;
            _dirty.Clear();
            _trackingOverflow = false;
            ScheduleSave();
        }

        internal void ClearOverflow()
        {
            if (!_trackingOverflow) return;
            _trackingOverflow = false;
            ScheduleSave();
        }

        // Records that changes were missed, so the dirty list is incomplete and a full rescan is needed.
        internal void MarkOverflow()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            if (!FR2_OperationGate.Policy.allowAssetTracking || _trackingOverflow) return;
            TriggerOverflow();
        }

        internal bool IsDirty(string guid) => _dirty.Contains(guid);

        internal void HydrateRuntimeDirty(HashSet<string> runtimeDirty)
        {
            if (runtimeDirty == null || _trackingOverflow) return;
            foreach (var guid in _dirty)
                runtimeDirty.Add(guid);
        }

        // Before a domain reload: persist only what this domain actually knows about.
        internal void SaveIfLoaded()
        {
            if (_loaded) SaveDirtyAssetsImmediate();
        }

        private void TriggerOverflow()
        {
            _loaded = true;
            _dirty.Clear();
            _trackingOverflow = true;
            SaveDirtyAssetsImmediate();
        }

        private void ScheduleSave()
        {
            if (_pendingSave) return;
            _pendingSave = true;
            FR2_Defer.Once(FlushSave);
        }

        private void FlushSave()
        {
            _pendingSave = false;
            SaveDirtyAssetsImmediate();
        }

        internal void SaveDirtyAssetsImmediate()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            string path = GetPath();
            if (_dirty.Count == 0 && !_trackingOverflow)
            {
                if (File.Exists(path)) File.Delete(path);
                return;
            }

            Directory.CreateDirectory(FR2_CachePersistenceDir);
            if (_trackingOverflow)
            {
                var lines = new List<string>(_dirty.Count + 1) { OverflowMarker };
                lines.AddRange(_dirty);
                File.WriteAllLines(path, lines);
                return;
            }

            File.WriteAllLines(path, _dirty);
        }

        private static string GetPath() => Path.Combine(FR2_CachePersistenceDir, DirtyFileName);
    }
}
