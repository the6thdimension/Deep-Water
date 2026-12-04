using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    // In RAM every object is keyed by its instance id (RuntimeID). GlobalObjectIds are resolved only for the
    // few objects that hold references, when the cache file is written or read.
    internal partial class SceneCache2
    {
        private static GlobalObjectId[] _batchGlobalIds;
        private static UnityObject[] _batchBuffer;
        private static readonly Dictionary<Type, bool> _managedRefTypeCache = new Dictionary<Type, bool>(64);

        private const int BATCH_SIZE = 1024;
        private const ulong RUNTIME_ID_FLAG = 0x8000_0000_0000_0000UL;

        private static ulong RuntimeID(UnityObject obj)
        {
            int instanceId = FR2_Unity.GetInstanceId(obj);
            if (instanceId == 0) return 0;
            return RUNTIME_ID_FLAG | (uint)instanceId;
        }

        public ulong GetID(UnityObject obj)
        {
            if (ReferenceEquals(obj, null)) return 0;
            if (!obj) return 0;
            return RuntimeID(obj);
        }

        public UnityObject GetObject(ulong id)
        {
            if ((id & RUNTIME_ID_FLAG) == 0) return null;
            return FR2_Unity.InstanceIdToObject((int)(uint)id);
        }

        // Stable id of a live object for the cache file; 0 when it has none (unsaved object, managed references).
        private ulong GetStableID(ulong runtimeId, Dictionary<ulong, ulong> cache)
        {
            if (cache.TryGetValue(runtimeId, out ulong stableId)) return stableId;

            var obj = GetObject(runtimeId);
            if (obj && !HasManagedReferenceType(obj))
            {
                var globalId = GlobalObjectId.GetGlobalObjectIdSlow(obj);
                if (globalId.identifierType != 0) stableId = ConvertToUlong(globalId);
            }

            cache[runtimeId] = stableId;
            return stableId;
        }

        private static bool HasManagedReferenceType(UnityObject obj)
        {
            if (obj is GameObject) return false;

            var type = obj.GetType();
            if (_managedRefTypeCache.TryGetValue(type, out bool cached)) return cached;

            bool result = CheckTypeForManagedReference(obj);
            _managedRefTypeCache[type] = result;
            return result;
        }

        private static bool CheckTypeForManagedReference(UnityObject obj)
        {
            var so = new SerializedObject(obj);
            var prop = so.GetIterator();
            bool enterChildren = true;
            while (prop.Next(enterChildren))
            {
                if (prop.propertyType == SerializedPropertyType.ManagedReference)
                {
                    so.Dispose();
                    return true;
                }
                enterChildren = prop.propertyType == SerializedPropertyType.Generic;
            }
            so.Dispose();
            return false;
        }

        // Both halves are 64-bit: packing them into one ulong with a shift made many prefab instances share an id.
        private static ulong ConvertToUlong(GlobalObjectId globalId)
        {
            ulong id = Mix64(Mix64(globalId.targetObjectId) + globalId.targetPrefabId);
            return id == 0 ? 1 : id;
        }

        private static ulong Mix64(ulong x)
        {
            x += 0x9E3779B97F4A7C15UL;
            x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
            x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
            return x ^ (x >> 31);
        }
    }
}
