using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    // References between the objects of one prefab asset, kept once per prefab instead of once per scene instance.
    // Ids are instance ids of the prefab asset's own objects.
    internal class FR2_PrefabInternalRefs
    {
        internal struct Ref
        {
            public int sourceId;
            public int targetId;
            public string propertyPath;
        }

        private static readonly Dictionary<string, FR2_PrefabInternalRefs> _byPath = new Dictionary<string, FR2_PrefabInternalRefs>();

        public readonly Dictionary<int, List<Ref>> usesBySource = new Dictionary<int, List<Ref>>();
        public readonly Dictionary<int, List<Ref>> usedByTarget = new Dictionary<int, List<Ref>>();

        private Hash128 _hash;

        public bool IsEmpty => usesBySource.Count == 0;

        public static FR2_PrefabInternalRefs Get(string assetPath)
        {
            Hash128 hash = AssetDatabase.GetAssetDependencyHash(assetPath);
            if (_byPath.TryGetValue(assetPath, out var cached) && cached._hash == hash) return cached;

            var refs = new FR2_PrefabInternalRefs { _hash = hash };
            refs.Build(assetPath);
            _byPath[assetPath] = refs;
            return refs;
        }

        private void Build(string assetPath)
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (!root) return;

            var components = root.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < components.Length; i++)
            {
                var comp = components[i];
                if (!comp || comp is Transform || comp is ParticleSystem) continue;
                CollectComponent(comp, assetPath);
            }
        }

        private void CollectComponent(Component comp, string assetPath)
        {
            var serialized = new SerializedObject(comp);
            var it = serialized.GetIterator();
            bool enterChildren = true;

            while (it.Next(enterChildren))
            {
                enterChildren = it.propertyType == SerializedPropertyType.Generic
                                || it.propertyType == SerializedPropertyType.ManagedReference;
                if (it.propertyType != SerializedPropertyType.ObjectReference) continue;

                var target = it.objectReferenceValue;
                if (!target || !IsInternalTarget(comp, target, it.propertyPath, assetPath)) continue;

                var reference = new Ref { sourceId = FR2_Unity.GetInstanceId(comp), targetId = FR2_Unity.GetInstanceId(target), propertyPath = it.propertyPath };
                Add(usesBySource, reference.sourceId, reference);
                Add(usedByTarget, reference.targetId, reference);
            }

            serialized.Dispose();
        }

        // Same rules as the scene scan: no prefab bookkeeping properties, no self references, no parent/child transform links.
        private static bool IsInternalTarget(Component source, Object target, string propertyPath, string assetPath)
        {
            if (propertyPath == "m_CorrespondingSourceObject" || propertyPath == "m_PrefabInstance" || propertyPath == "m_PrefabAsset") return false;

            var targetGO = target as GameObject ?? (target as Component)?.gameObject;
            if (!targetGO || targetGO == source.gameObject) return false;
            if (AssetDatabase.GetAssetPath(target) != assetPath) return false;

            if (target is Transform targetTransform)
            {
                var sourceTransform = source.transform;
                if (targetTransform.parent == sourceTransform || sourceTransform.parent == targetTransform) return false;
            }

            return true;
        }

        private static void Add(Dictionary<int, List<Ref>> map, int key, Ref reference)
        {
            if (!map.TryGetValue(key, out var list))
            {
                list = new List<Ref>(2);
                map[key] = list;
            }
            list.Add(reference);
        }
    }
}
