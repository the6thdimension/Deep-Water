// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#if UNITY_EDITOR

#region

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

#endregion

namespace NWH.NUI
{
    public static class EditorCache
    {
        // One typed dictionary per kind. A single dynamic-keyed cache does not work across
        // asmdefs on .NET 2.0.
        private static readonly Dictionary<string, float> heightCache = new();

        private static readonly Dictionary<string, ReorderableList> reorderableListCache = new();

        private static readonly Dictionary<string, bool>      guiWasEnabledCache = new();
        private static readonly Dictionary<string, NUIEditor> nuiEditorCache     = new();
        private static readonly Dictionary<string, Texture2D> texture2DCache     = new();

        // Owner-scoped stores. The outer key is the drawer key, the inner key a plain literal
        // supplied at the call site, so a per-frame lookup costs no string concatenation.
        private static readonly Dictionary<string, PropertyBucket>            serializedPropertyCache = new();
        private static readonly Dictionary<string, Dictionary<string, float>> subHeightCache          = new();

        // A bucket holds its SerializedObject alive, so dead owners are swept once the store grows
        // past this. Sweeping runs on bucket creation only, which stops after the inspector warms up.
        private const int propertyBucketSweepThreshold = 64;

        // Sub keys come from call-site text, which a caller may build per frame. Drop the bucket
        // rather than let it grow without limit.
        private const int subHeightEntryLimit = 256;

        private static readonly List<string> sweepScratch = new();


        private sealed class PropertyBucket
        {
            public readonly Dictionary<string, SerializedProperty> properties = new();
            public          SerializedObject                       owner;
        }

        public static bool GetHeightCacheValue(string key, ref float value)
        {
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            if (heightCache.TryGetValue(key, out float cached))
            {
                value = cached;
                return true;
            }

            return false;
        }


        public static bool GetReorderableListCacheValue(string key, ref ReorderableList value)
        {
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            if (reorderableListCache.TryGetValue(key, out ReorderableList cached))
            {
                value = cached;
                return true;
            }

            return false;
        }


        public static bool GetGuiWasEnabledCValue(string key, ref bool value)
        {
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            if (guiWasEnabledCache.TryGetValue(key, out bool cached))
            {
                value = cached;
                return true;
            }

            return false;
        }


        public static bool GetNUIEditorCacheValue(string key, ref NUIEditor value)
        {
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            if (nuiEditorCache.TryGetValue(key, out NUIEditor cached))
            {
                value = cached;
                return true;
            }

            return false;
        }


        /// <summary>
        /// Reads a height stored under a drawer key plus a call-site sub key.
        /// </summary>
        public static bool GetSubHeightCacheValue(string ownerKey, string subKey, ref float value)
        {
            if (string.IsNullOrEmpty(ownerKey) || subKey == null)
            {
                return false;
            }

            if (subHeightCache.TryGetValue(ownerKey, out Dictionary<string, float> bucket) &&
                bucket.TryGetValue(subKey, out float cached))
            {
                value = cached;
                return true;
            }

            return false;
        }


        public static bool SetSubHeightCacheValue(string ownerKey, string subKey, float value)
        {
            if (string.IsNullOrEmpty(ownerKey) || subKey == null)
            {
                return false;
            }

            if (!subHeightCache.TryGetValue(ownerKey, out Dictionary<string, float> bucket))
            {
                bucket                   = new Dictionary<string, float>();
                subHeightCache[ownerKey] = bucket;
            }

            if (bucket.Count >= subHeightEntryLimit && !bucket.ContainsKey(subKey))
            {
                bucket.Clear();
            }

            bucket[subKey] = value;
            return true;
        }


        public static bool GetTexture2DCacheValue(string key, ref Texture2D value)
        {
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            if (texture2DCache.TryGetValue(key, out Texture2D cached))
            {
                value = cached;
                return true;
            }

            return false;
        }


        /// <summary>
        /// Returns the resolved-property store for one drawer key, keyed by relative property name.
        /// </summary>
        /// <remarks>
        /// SerializedProperty is a path cursor into a SerializedObject, so an entry stays valid for as
        /// long as that SerializedObject does. The bucket is emptied when Unity hands the drawer a
        /// different SerializedObject for the same key, which is what happens on editor recreation.
        /// A bucket also keeps its SerializedObject alive, so buckets whose target is gone are swept
        /// before a new one is added.
        /// </remarks>
        public static Dictionary<string, SerializedProperty> GetSerializedPropertyBucket(string key,
            SerializedObject                                                                    owner)
        {
            if (string.IsNullOrEmpty(key) || owner == null)
            {
                return null;
            }

            if (!serializedPropertyCache.TryGetValue(key, out PropertyBucket bucket))
            {
                if (serializedPropertyCache.Count >= propertyBucketSweepThreshold)
                {
                    SweepSerializedPropertyCache();
                }

                bucket                       = new PropertyBucket();
                serializedPropertyCache[key] = bucket;
            }

            if (!ReferenceEquals(bucket.owner, owner))
            {
                bucket.properties.Clear();
                bucket.owner = owner;
            }

            return bucket.properties;
        }


        /// <summary>
        /// Drops buckets whose SerializedObject no longer has a live target.
        /// </summary>
        private static void SweepSerializedPropertyCache()
        {
            sweepScratch.Clear();

            foreach (KeyValuePair<string, PropertyBucket> entry in serializedPropertyCache)
            {
                if (!IsOwnerAlive(entry.Value.owner))
                {
                    sweepScratch.Add(entry.Key);
                }
            }

            for (int i = 0; i < sweepScratch.Count; i++)
            {
                if (serializedPropertyCache.TryGetValue(sweepScratch[i], out PropertyBucket bucket))
                {
                    bucket.properties.Clear();
                    bucket.owner = null;
                }

                serializedPropertyCache.Remove(sweepScratch[i]);
            }

            sweepScratch.Clear();
        }


        private static bool IsOwnerAlive(SerializedObject owner)
        {
            if (owner == null)
            {
                return false;
            }

            try
            {
                // a disposed SerializedObject throws here rather than returning null
                return owner.targetObject != null;
            }
            catch (NullReferenceException)
            {
                return false;
            }
        }


        public static bool SetHeightCacheValue(string key, float value)
        {
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            heightCache[key] = value;
            return true;
        }


        public static bool SetReorderableListCacheValue(string key, ReorderableList value)
        {
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            reorderableListCache[key] = value;
            return true;
        }


        public static bool SetGuiWasEnabledCacheValue(string key, bool value)
        {
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            guiWasEnabledCache[key] = value;
            return true;
        }


        public static bool SetNUIEditorCacheValue(string key, NUIEditor value)
        {
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            nuiEditorCache[key] = value;
            return true;
        }


        public static bool SetTexture2DCacheValue(string key, Texture2D value)
        {
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            texture2DCache[key] = value;
            return true;
        }


        /// <summary>
        /// Clears all cached data. Nothing calls this automatically; the caches otherwise live until the next domain reload.
        /// </summary>
        public static void ClearAll()
        {
            heightCache.Clear();
            subHeightCache.Clear();
            reorderableListCache.Clear();
            guiWasEnabledCache.Clear();
            nuiEditorCache.Clear();
            texture2DCache.Clear();
            serializedPropertyCache.Clear();
            NUIDrawer.ClearTextCaches();
        }
    }
}

#endif