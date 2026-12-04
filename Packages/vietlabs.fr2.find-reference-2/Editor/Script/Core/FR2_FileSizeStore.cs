using System.Collections.Generic;
using System.IO;
using UnityEditor;

namespace vietlabs.fr2
{
    // File sizes of assets FR2 does not parse (audio, video, DLLs...). They are not in the asset cache, so their sizes live in
    // this small per-machine list instead of the asset list. Separate data: it has its own version, FR2_Cache never bumps for it.
    // Sizes are read in the background, only for rows that are drawn, and shown once they arrive.
    internal static class FR2_FileSizeStore
    {
        private const int VERSION = 1;
        private const string FILE_PATH = "Library/FR2/filesizes.bin";
        private const int PRUNE_MIN_COUNT = 10000;
        private const int COMPACT_SLACK = 1000;
        private const long REMOVED = -1;

        private static Dictionary<string, long> _sizes;
        private static readonly List<FR2_Asset> _queue = new List<FR2_Asset>();
        private static readonly HashSet<string> _requested = new HashSet<string>();
        private static FR2_TimeSlice _readSlice;
        private static FR2_TimeSlice _pruneSlice;
        private static readonly List<KeyValuePair<string, long>> _pending = new List<KeyValuePair<string, long>>();
        private static bool _fileReady;
        private static int _fileRecords;
        private static bool _saveScheduled;
        private static int _pruneAt = PRUNE_MIN_COUNT;

        // Bumped whenever sizes arrive, so drawers re-measure their columns.
        internal static int version { get; private set; }

        private static Dictionary<string, long> Sizes
        {
            get
            {
                if (_sizes == null) Load();
                return _sizes;
            }
        }

        // Size remembered from an earlier session; 0 when unknown.
        internal static long GetKnown(string guid) => Sizes.TryGetValue(guid, out long size) ? size : 0;

        // Blocking read for the Duplicates scan, which has to know every file's size up front.
        internal static long GetOrRead(string guid, string path)
        {
            if (string.IsNullOrEmpty(guid)) return 0;
            if (Sizes.TryGetValue(guid, out long size)) return size;
            if (!File.Exists(path)) return 0;

            size = new FileInfo(path).Length;
            Set(guid, size);
            return size;
        }

        internal static void Request(FR2_Asset asset)
        {
            if (!_requested.Add(asset.guid)) return;

            _queue.Add(asset);
            if (_readSlice != null && !_readSlice.isStopped) return;

            _readSlice = new FR2_TimeSlice(() => _queue.Count, ReadSize, OnReadComplete) { jobName = "FileSizes" };
            _readSlice.Start();
        }

        // The file changed: forget its size so it is read again when the row is drawn.
        internal static void OnImported(string[] paths)
        {
            if (paths == null) return;
            for (var i = 0; i < paths.Length; i++)
            {
                var guid = FR2_Cache.AssetPathToGUID(paths[i]);
                if (string.IsNullOrEmpty(guid) || !Sizes.Remove(guid)) continue;

                Append(guid, REMOVED);
                _requested.Remove(guid);
                if (FR2_Cache._map != null && FR2_Cache._map.TryGetValue(guid, out FR2_Asset asset)) asset.SetStoredFileSize(0);
            }
        }

        private static void ReadSize(int index)
        {
            var asset = _queue[index];
            var path = asset.assetPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

            long size = new FileInfo(path).Length;
            Set(asset.guid, size);
            asset.SetStoredFileSize(size);
        }

        private static void OnReadComplete()
        {
            _queue.Clear();
            _readSlice = null;
            version++;
            FR2_WindowRegistry.RepaintAll();
            if (_sizes.Count >= _pruneAt) Prune();
        }

        // Entries of deleted assets stay until the list grows large, then they are dropped in the background.
        private static void Prune()
        {
            if (_pruneSlice != null && !_pruneSlice.isStopped) return;

            var guids = new List<string>(_sizes.Keys);
            _pruneSlice = new FR2_TimeSlice(
                () => guids.Count,
                i =>
                {
                    if (string.IsNullOrEmpty(FR2_Cache.GUIDToAssetPath(guids[i]))) _sizes.Remove(guids[i]);
                },
                () =>
                {
                    _pruneSlice = null;
                    _pruneAt = System.Math.Max(PRUNE_MIN_COUNT, _sizes.Count * 2);
                    _fileReady = false; // rewrite the file from the pruned list
                    ScheduleSave();
                }) { jobName = "FileSizesPrune" };
            _pruneSlice.Start();
        }

        private static void Set(string guid, long size)
        {
            Sizes[guid] = size;
            Append(guid, size);
        }

        private static void Append(string guid, long size)
        {
            _pending.Add(new KeyValuePair<string, long>(guid, size));
            ScheduleSave();
        }

        // Append-only: records are guid + size, a later record replaces an earlier one and REMOVED drops the entry.
        private static void Load()
        {
            _sizes = new Dictionary<string, long>();
            if (!File.Exists(FILE_PATH)) return;

            using (var reader = new BinaryReader(File.OpenRead(FILE_PATH)))
            {
                if (reader.BaseStream.Length < sizeof(int) || reader.ReadInt32() != VERSION) return;

                _fileReady = true;
                try
                {
                    while (reader.BaseStream.Position < reader.BaseStream.Length)
                    {
                        var guid = reader.ReadString();
                        long size = reader.ReadInt64();
                        _fileRecords++;
                        if (size == REMOVED) _sizes.Remove(guid);
                        else _sizes[guid] = size;
                    }
                }
                catch (EndOfStreamException)
                {
                    // the last record was cut short by a crash: keep everything before it
                    _fileReady = false; // the next save rewrites the file so new records do not follow the torn bytes
                }
            }
            _pruneAt = System.Math.Max(PRUNE_MIN_COUNT, _sizes.Count * 2);
        }

        private static void ScheduleSave()
        {
            if (_saveScheduled) return;
            _saveScheduled = true;
            EditorApplication.delayCall += Save;
        }

        private static void Save()
        {
            _saveScheduled = false;
            if (FR2_EditorGate.BatchModeBlocked) return;

            Directory.CreateDirectory(Path.GetDirectoryName(FILE_PATH));
            if (!_fileReady || _fileRecords > _sizes.Count * 2 + COMPACT_SLACK) Rewrite();
            else AppendPending();
            _pending.Clear();
        }

        private static void AppendPending()
        {
            using (var stream = new FileStream(FILE_PATH, FileMode.Append))
            using (var writer = new BinaryWriter(stream))
            {
                for (var i = 0; i < _pending.Count; i++) WriteRecord(writer, _pending[i].Key, _pending[i].Value);
            }
            _fileRecords += _pending.Count;
        }

        // Drops superseded and removed records.
        private static void Rewrite()
        {
            using (var writer = new BinaryWriter(File.Create(FILE_PATH)))
            {
                writer.Write(VERSION);
                foreach (var kv in _sizes) WriteRecord(writer, kv.Key, kv.Value);
            }
            _fileReady = true;
            _fileRecords = _sizes.Count;
        }

        private static void WriteRecord(BinaryWriter writer, string guid, long size)
        {
            writer.Write(guid);
            writer.Write(size);
        }
    }
}
