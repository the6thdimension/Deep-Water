using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine.SceneManagement;

namespace vietlabs.fr2
{
    internal partial class SceneCache2
    {
        private const int CACHE_VERSION = 10;
        private const string CACHE_DIRECTORY = "Library/FR2/SceneCache";

        private string _loadedAssetHash;
        private bool _isPartialCache;

        public static string CacheDirectory => CACHE_DIRECTORY;

        public static string GetCachePath(string sceneGUID) => $"{CACHE_DIRECTORY}/{sceneGUID}.cache";

        private string GetCacheFilePath() => GetCachePath(SceneGUID);

        private bool CanPersist => !string.IsNullOrEmpty(ScenePath) && 
                                   (ScenePath.EndsWith(".unity") || ScenePath.EndsWith(".prefab"));

        private string GetAssetHash()
        {
            if (!CanPersist) return null;
            return AssetDatabase.GetAssetDependencyHash(ScenePath).ToString();
        }

        public bool NeedsFullRefresh()
        {
            if (string.IsNullOrEmpty(_loadedAssetHash)) return true;
            return _loadedAssetHash != GetAssetHash();
        }

        private static void AppendCacheHeader(StringBuilder sb, string assetHash, bool partial)
        {
            sb.Append("{\"v\":");
            sb.Append(CACHE_VERSION);
            sb.Append(",\"hash\":\"");
            sb.Append(assetHash ?? "");
            sb.Append('"');
            if (partial) sb.Append(",\"partial\":true");
            sb.AppendLine("}");
        }

        // The file keeps stable ids (entries whose objects are gone or have no stable id are not written);
        // the session snapshot passes null and keeps runtime ids.
        private ulong IdForWrite(ulong runtimeId, Dictionary<ulong, ulong> stableIds)
        {
            return stableIds == null ? runtimeId : GetStableID(runtimeId, stableIds);
        }

        private void AppendGoCacheEntry(StringBuilder sb, ulong goID, GOCacheEntry entry, Dictionary<ulong, ulong> stableIds)
        {
            ulong stableGoID = IdForWrite(goID, stableIds);
            if (stableGoID == 0) return;

            sb.Append("G:");
            sb.AppendLine(stableGoID.ToString());

            if (!string.IsNullOrEmpty(entry.sourcePrefabGUID))
            {
                sb.Append("P:");
                sb.AppendLine(entry.sourcePrefabGUID);
            }

            if (!string.IsNullOrEmpty(entry.variantPrefabGUID))
            {
                sb.Append("V:");
                sb.AppendLine(entry.variantPrefabGUID);
            }

            foreach (var compEntry in entry.compsWithRefs)
            {
                ulong compID = compEntry.Key;
                CompRefs refs = compEntry.Value;

                ulong stableCompID = compID == 0 ? 0 : IdForWrite(compID, stableIds);
                if (compID != 0 && stableCompID == 0) continue;

                // The C: line also owns the A: lines below it, so a component with only asset refs still writes one.
                if (refs.HasReferences)
                {
                    int lineStart = sb.Length;
                    sb.Append("C:");
                    sb.Append(stableCompID.ToString());
                    sb.Append("->");
                    int written = 0;
                    for (int i = 0; i < refs.sceneRefs.Count; i++)
                    {
                        ulong stableTarget = IdForWrite(refs.sceneRefs[i].targetId, stableIds);
                        if (stableTarget == 0) continue;

                        if (written++ > 0) sb.Append(' ');
                        sb.Append(stableTarget.ToString());
                        if (!string.IsNullOrEmpty(refs.sceneRefs[i].propertyPath))
                        {
                            sb.Append('|');
                            sb.Append(refs.sceneRefs[i].propertyPath);
                        }
                    }
                    if (written == 0 && refs.assets.Count == 0) sb.Length = lineStart;
                    else sb.AppendLine();
                }

                if (refs.assets != null)
                {
                    for (int i = 0; i < refs.assets.Count; i++)
                    {
                        AssetRef assetRef = refs.assets[i];
                        sb.Append("A:");
                        sb.Append(assetRef.guid);
                        sb.Append(' ');
                        sb.Append(assetRef.localFileId.ToString());
                        if (!string.IsNullOrEmpty(assetRef.propertyPath))
                        {
                            sb.Append(' ');
                            sb.Append(assetRef.propertyPath);
                        }
                        sb.AppendLine();
                    }
                }
            }
        }

        // Checkpoint of an unfinished scan; complete caches are written by the finalize save phase.
        public void SavePartialCache()
        {
            if (!CanPersist) return;
            if (_goIDs.Count > 500)
            {
                FR2_LOG.Log($"SceneCache2: Skipping sync partial save for large scene ({_goIDs.Count} GOs); will persist on finalize.");
                return;
            }

            if (!Directory.Exists(CACHE_DIRECTORY))
                Directory.CreateDirectory(CACHE_DIRECTORY);

            string filePath = GetCacheFilePath();
            var sb = new StringBuilder(4096);

            AppendCacheHeader(sb, "", true);

            var stableIds = new Dictionary<ulong, ulong>(256);
            foreach (var goEntry in _goIDs)
                AppendGoCacheEntry(sb, goEntry.Key, goEntry.Value, stableIds);

            File.WriteAllText(filePath, sb.ToString());
            _hasDiskCache = _diskCacheChecked = true;
            FR2_LOG.Log($"SceneCache2: Saved cache to {filePath} ({_goIDs.Count} GameObjects, partial)");
        }

        private static void TranslateEntry(GOCacheEntry entry, ulong runtimeGoID, Dictionary<ulong, ulong> lookup)
        {
            var comps = new Dictionary<ulong, CompRefs>(entry.compsWithRefs.Count);
            foreach (var compEntry in entry.compsWithRefs)
            {
                ulong runtimeCompID = 0;
                if (compEntry.Key != 0 && !lookup.TryGetValue(compEntry.Key, out runtimeCompID)) continue;

                TranslateSceneRefs(compEntry.Value.sceneRefs, lookup);
                comps[runtimeCompID] = compEntry.Value;
            }

            entry.goID = runtimeGoID;
            entry.compsWithRefs = comps;
        }

        private static void TranslateSceneRefs(List<SceneObjRef> sceneRefs, Dictionary<ulong, ulong> lookup)
        {
            int kept = 0;
            for (int i = 0; i < sceneRefs.Count; i++)
            {
                var sceneRef = sceneRefs[i];
                if (!lookup.TryGetValue(sceneRef.targetId, out ulong runtimeTarget)) continue;

                sceneRef.targetId = runtimeTarget;
                sceneRefs[kept++] = sceneRef;
            }
            sceneRefs.RemoveRange(kept, sceneRefs.Count - kept);
        }

        private static readonly Dictionary<int, string> _stringPool = new Dictionary<int, string>(256);
        private static readonly char[] _lineBreaks = { '\n', '\r' };

        private static string Intern(string text, int start, int length)
        {
            int hash = 0;
            for (int i = start; i < start + length; i++)
                hash = hash * 31 + text[i];

            if (_stringPool.TryGetValue(hash, out string cached)
                && cached.Length == length
                && string.CompareOrdinal(cached, 0, text, start, length) == 0)
                return cached;

            string result = text.Substring(start, length);
            _stringPool[hash] = result;
            return result;
        }

        // Parses the text in place by line ranges; no per-line or per-char allocation. Resumable, so a scene cache
        // load can parse a chunk of the text per time slice item.
        private sealed class ParsedCache
        {
            public readonly Dictionary<ulong, GOCacheEntry> goIDs = new Dictionary<ulong, GOCacheEntry>(1024);
            public string assetHash;
            public bool partial;
            public bool done;
            public bool failed;

            private readonly string _text;
            private int _pos;
            private bool _headerParsed;
            private GOCacheEntry _currentGO;
            private CompRefs _currentCompRefs;

            // A null text (no file) fails at once.
            public ParsedCache(string text)
            {
                _text = text;
                done = failed = text == null;
            }

            public int ChunksLeft(int chunkChars) => done ? 0 : 1 + (_text.Length - _pos) / chunkChars;

            // Parses whole lines until at least maxChars more are read.
            public void Parse(int maxChars)
            {
                if (done) return;

                int length = _text.Length;
                int stop = maxChars < length - _pos ? _pos + maxChars : length;
                while (_pos < stop)
                {
                    int start = _pos;
                    int end = _text.IndexOfAny(_lineBreaks, _pos);
                    if (end < 0) end = length;
                    _pos = end + 1;
                    if (end < length && _text[end] == '\r' && _pos < length && _text[_pos] == '\n') _pos++;
                    if (end == start) continue;
                    if (ParseLine(start, end)) continue;

                    done = failed = true;
                    return;
                }

                done = _pos >= length;
            }

            private bool ParseLine(int start, int end)
            {
                if (!_headerParsed)
                {
                    _headerParsed = true;
                    return _text[start] == '{' && ParseHeader(_text, start, end, this);
                }

                if (end - start < 2 || _text[start + 1] != ':') return true;

                switch (_text[start])
                {
                    case 'G':
                        if (!TryParseUlong(_text, start + 2, end, out ulong goID)) return false;
                        _currentGO = new GOCacheEntry(goID);
                        goIDs[goID] = _currentGO;
                        _currentCompRefs = null;
                        return true;

                    case 'P':
                        if (_currentGO != null)
                            _currentGO.sourcePrefabGUID = Intern(_text, start + 2, end - start - 2);
                        return true;

                    case 'V':
                        if (_currentGO != null)
                            _currentGO.variantPrefabGUID = Intern(_text, start + 2, end - start - 2);
                        return true;

                    case 'C':
                        return _currentGO != null && ParseComponentLine(_text, start, end, _currentGO, out _currentCompRefs);

                    case 'A':
                        return _currentGO != null && ParseAssetLine(_text, start, end, _currentGO, ref _currentCompRefs);
                }

                return true;
            }
        }

        private void ApplyParsedCache(ParsedCache parsed)
        {
            _goIDs = parsed.goIDs;
            _scannedGOIDs.Clear();
            foreach (ulong goID in parsed.goIDs.Keys) _scannedGOIDs.Add(goID);
            _loadedAssetHash = parsed.assetHash;
            _isPartialCache = parsed.partial;
        }

        public bool LoadFromCache()
        {
            if (!CanPersist) return false;

            string filePath = GetCacheFilePath();
            if (!File.Exists(filePath)) return false;

            ParsedCache parsed = ParseCache(File.ReadAllText(filePath, Encoding.UTF8));
            if (parsed == null) return false;
            ApplyParsedCache(parsed);

            FR2_LOG.Log($"SceneCache2: Loaded cache from {filePath} ({_goIDs.Count} GameObjects, hash={_loadedAssetHash})");
            return true;
        }

        // Null when the text is not a readable cache of this CACHE_VERSION.
        private static ParsedCache ParseCache(string text)
        {
            var parsed = new ParsedCache(text);
            parsed.Parse(text.Length);
            return parsed.failed ? null : parsed;
        }

        private static bool ParseHeader(string text, int start, int end, ParsedCache parsed)
        {
            int version = 0;
            string hash = null;

            int vIndex = text.IndexOf("\"v\":", start, end - start, StringComparison.Ordinal);
            if (vIndex >= 0)
            {
                int vStart = vIndex + 4;
                int vEnd = text.IndexOf(',', vStart, end - vStart);
                if (vEnd < 0) vEnd = text.IndexOf('}', vStart, end - vStart);
                if (vEnd > vStart) version = ParseInt(text, vStart, vEnd);
            }

            int hIndex = text.IndexOf("\"hash\":\"", start, end - start, StringComparison.Ordinal);
            if (hIndex >= 0)
            {
                int hStart = hIndex + 8;
                int hEnd = text.IndexOf('"', hStart, end - hStart);
                if (hEnd > hStart) hash = Intern(text, hStart, hEnd - hStart);
            }

            bool partial = text.IndexOf("\"partial\":true", start, end - start, StringComparison.Ordinal) >= 0;

            if (version != CACHE_VERSION)
            {
                FR2_LOG.Log($"SceneCache2: Cache version mismatch (file={version}, expected={CACHE_VERSION})");
                return false;
            }

            parsed.assetHash = hash;
            parsed.partial = partial;
            return true;
        }

        private static bool ParseComponentLine(string text, int start, int end, GOCacheEntry currentGO, out CompRefs compRefs)
        {
            compRefs = null;
            int arrowIndex = text.IndexOf("->", start + 2, end - start - 2, StringComparison.Ordinal);
            if (arrowIndex < 0) return false;

            if (!TryParseUlong(text, start + 2, arrowIndex, out ulong compID)) return false;

            if (!currentGO.compsWithRefs.TryGetValue(compID, out compRefs))
            {
                compRefs = new CompRefs();
                currentGO.compsWithRefs[compID] = compRefs;
            }

            int pos = arrowIndex + 2;
            while (pos < end)
            {
                int spaceIdx = text.IndexOf(' ', pos, end - pos);
                int refEnd = spaceIdx >= 0 ? spaceIdx : end;

                int pipeIdx = text.IndexOf('|', pos, refEnd - pos);
                int idEnd = pipeIdx >= 0 ? pipeIdx : refEnd;

                if (!TryParseUlong(text, pos, idEnd, out ulong refID)) return false;
                string propPath = pipeIdx >= 0 ? Intern(text, pipeIdx + 1, refEnd - pipeIdx - 1) : null;
                compRefs.sceneRefs.Add(new SceneObjRef(refID, propPath));

                pos = refEnd + 1;
            }

            return true;
        }

        private static bool ParseAssetLine(string text, int start, int end, GOCacheEntry currentGO, ref CompRefs currentCompRefs)
        {
            int firstSpace = text.IndexOf(' ', start + 2, end - start - 2);
            if (firstSpace < 0) return false;

            string guid = Intern(text, start + 2, firstSpace - start - 2);

            int secondSpace = text.IndexOf(' ', firstSpace + 1, end - firstSpace - 1);
            int fileIdEnd = secondSpace >= 0 ? secondSpace : end;

            if (!TryParseUlong(text, firstSpace + 1, fileIdEnd, out ulong localFileId)) return false;
            string propertyPath = secondSpace >= 0 ? Intern(text, secondSpace + 1, end - secondSpace - 1) : null;

            if (currentCompRefs == null)
            {
                currentCompRefs = new CompRefs();
                currentGO.compsWithRefs[0] = currentCompRefs;
            }

            currentCompRefs.assets.Add(new AssetRef(guid, localFileId, propertyPath));
            return true;
        }

        private static int ParseInt(string text, int start, int end)
        {
            int result = 0;
            for (int i = start; i < end; i++)
            {
                char c = text[i];
                if (c < '0' || c > '9') break;
                result = result * 10 + (c - '0');
            }
            return result;
        }

        private static bool TryParseUlong(string text, int start, int end, out ulong result)
        {
            result = 0;
            if (start >= end) return false;
            for (int i = start; i < end; i++)
            {
                char c = text[i];
                if (c < '0' || c > '9') return false;
                result = result * 10 + (ulong)(c - '0');
            }
            return true;
        }
    }
}
