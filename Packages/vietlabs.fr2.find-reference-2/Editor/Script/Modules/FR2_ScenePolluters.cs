using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    /// <summary>
    /// Tracks scene GameObjects/Components that churn (modified constantly by editor scripts)
    /// and excludes them from change detection so they don't trigger endless rescans.
    /// Persisted as GlobalObjectId strings so entries survive domain reloads and scene reopens.
    /// Polluters are still scanned whenever a scan runs — they just don't trigger scans.
    /// </summary>
    internal static class FR2_ScenePolluters
    {
        private const string FileName = "polluters-scenes.txt";
        private const int PromoteStrikes = 3;
        private const float StrikeWindowSeconds = 5f;
        private const int PersistedCap = 256;

        private static readonly HashSet<string> _persisted = new HashSet<string>();
        private static readonly HashSet<string> _unresolved = new HashSet<string>();
        private static readonly HashSet<int> _instanceIds = new HashSet<int>();
        private static readonly Dictionary<int, (int strikes, float windowStart)> _strikes = new Dictionary<int, (int, float)>();
        private static bool _loaded;
        private static bool _pendingSave;

        private static string FilePath => Path.Combine(FR2_DirtyAssetsManager.FR2_CachePersistenceDir, FileName);

        internal static bool IsPolluter(int instanceId)
        {
            if (instanceId == 0) return false;
            EnsureLoaded();
            return _instanceIds.Contains(instanceId);
        }

        internal static void RecordModification(UnityObject target)
        {
            if (ReferenceEquals(target, null)) return;
            EnsureLoaded();

            int id = FR2_Unity.GetInstanceId(target);
            if (id == 0 || _instanceIds.Contains(id)) return;

            float now = Time.realtimeSinceStartup;
            if (!_strikes.TryGetValue(id, out var entry) || now - entry.windowStart > StrikeWindowSeconds)
                entry = (0, now);
            entry.strikes++;

            if (entry.strikes < PromoteStrikes)
            {
                _strikes[id] = entry;
                return;
            }

            _strikes.Remove(id);
            Promote(target, id);
        }

        private static void Promote(UnityObject target, int instanceId)
        {
            var go = target as GameObject ?? (target as Component)?.gameObject;
            if (go == null) return;

            // GlobalObjectId is only stable for objects in saved scenes/prefabs
            if (!go.scene.IsValid() || string.IsNullOrEmpty(go.scene.path)) return;

            string idString = GlobalObjectId.GetGlobalObjectIdSlow(target).ToString();
            if (string.IsNullOrEmpty(idString)) return;
            if (!_persisted.Contains(idString) && _persisted.Count >= PersistedCap) return;
            if (!_persisted.Add(idString)) return;

            _instanceIds.Add(instanceId);
            int goId = FR2_Unity.GetInstanceId(go);
            if (goId != 0) _instanceIds.Add(goId);

            FR2_LOG.Log($"[FR2] Scene polluter excluded from change tracking: {go.name} ({go.scene.name})");
            ScheduleSave();
        }

        internal static void ResolvePending()
        {
            EnsureLoaded();
            if (_unresolved.Count == 0) return;

            List<string> resolved = null;
            foreach (var idString in _unresolved)
            {
                if (!GlobalObjectId.TryParse(idString, out var goid))
                {
                    (resolved ??= new List<string>()).Add(idString);
                    continue;
                }

                var obj = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(goid);
                if (ReferenceEquals(obj, null)) continue; // scene not loaded — retry later

                int id = FR2_Unity.GetInstanceId(obj);
                if (id != 0) _instanceIds.Add(id);
                var go = obj as GameObject ?? (obj as Component)?.gameObject;
                if (go != null) _instanceIds.Add(FR2_Unity.GetInstanceId(go));
                (resolved ??= new List<string>()).Add(idString);
            }

            if (resolved == null) return;
            for (var i = 0; i < resolved.Count; i++)
                _unresolved.Remove(resolved[i]);
        }

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;

            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    var s = line.Trim();
                    if (s.Length == 0) continue;
                    if (_persisted.Add(s)) _unresolved.Add(s);
                }
            }
            catch (Exception e)
            {
                FR2_LOG.LogWarning(e);
            }
        }

        private static void ScheduleSave()
        {
            if (_pendingSave) return;
            _pendingSave = true;
            FR2_Defer.Once(FlushSave);
        }

        private static void FlushSave()
        {
            _pendingSave = false;
            try
            {
                if (_persisted.Count == 0)
                {
                    if (File.Exists(FilePath)) File.Delete(FilePath);
                    return;
                }

                Directory.CreateDirectory(FR2_DirtyAssetsManager.FR2_CachePersistenceDir);
                File.WriteAllLines(FilePath, _persisted);
            }
            catch (Exception e)
            {
                FR2_LOG.LogWarning(e);
            }
        }
    }
}
