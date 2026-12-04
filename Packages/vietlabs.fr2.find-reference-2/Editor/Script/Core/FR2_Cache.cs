using System;
using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    internal partial class FR2_Cache : ScriptableObject
    {
        internal static bool suppressRefresh;

        // Read-only state for the error report (FR2_DiagnosticReport).
        internal static int TrackedAssetCount => _inst != null ? _inst._assets.Count : 0;
        internal static string StoredCacheVersion => _inst != null ? _inst._cacheVersion : null;
        internal static string ExpectedCacheVersion => CACHE_VERSION;
        internal static bool IsLoaded => _inst != null;

        internal static string CacheAssetPath
        {
            get
            {
                if (_inst != null) return AssetDatabase.GetAssetPath(_inst);
                string[] guids = AssetDatabase.FindAssets("t:fr2_cache");
                return guids.Length > 0 ? AssetDatabase.GUIDToAssetPath(guids[0]) : null;
            }
        }
    }
}
