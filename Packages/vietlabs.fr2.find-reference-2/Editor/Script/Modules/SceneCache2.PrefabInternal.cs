using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    // Unmodified prefab instances are not scanned (see HasReferenceOverride): the references between an instance's own
    // objects come from the prefab asset's shared record, minus the properties this instance overrides.
    internal partial class SceneCache2
    {
        private const int MAX_INSTANCE_VIEWS = 32;

        // The source mapping of an instance's objects does not change while it exists, so views outlive a query.
        // Instance objects are resolved from their source on demand: a query touches a handful of objects, while mapping
        // a whole instance up front costs one Unity call per object (300K for big levels). Overrides are read per property
        // (prefabOverride) for the same reason: the instance-wide modification list is read again by every query.
        private readonly Dictionary<int, PrefabInstanceView> _instanceViews = new Dictionary<int, PrefabInstanceView>();

        private class PrefabInstanceView
        {
            public FR2_PrefabInternalRefs refs;
            public string assetPath;
            public GameObject root;
            public GameObject rootSource;
            public readonly Dictionary<int, UnityObject> bySource = new Dictionary<int, UnityObject>();
        }

        private PrefabInstanceView GetInstanceView(GameObject go)
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(go)) return null;

            var root = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
            var rootSource = PrefabUtility.GetCorrespondingObjectFromSource(root);
            if (!rootSource) return null;

            string assetPath = AssetDatabase.GetAssetPath(rootSource);
            var refs = FR2_PrefabInternalRefs.Get(assetPath);
            if (refs.IsEmpty) return null;

            int rootId = FR2_Unity.GetInstanceId(root);
            _instanceViews.TryGetValue(rootId, out var view);
            if (view == null || view.refs != refs || view.assetPath != assetPath)
            {
                if (_instanceViews.Count >= MAX_INSTANCE_VIEWS) _instanceViews.Clear();
                view = new PrefabInstanceView { refs = refs, assetPath = assetPath, root = root, rootSource = rootSource };
                _instanceViews[rootId] = view;
            }

            return view;
        }

        private static readonly List<Component> _componentBuffer = new List<Component>();

        private static UnityObject FromSource(PrefabInstanceView view, int sourceId)
        {
            if (view.bySource.TryGetValue(sourceId, out var cached)) return cached;

            var instanceObject = FindInstanceObject(view, FR2_Unity.InstanceIdToObject(sourceId));
            view.bySource[sourceId] = instanceObject;
            return instanceObject;
        }

        private static UnityObject FindInstanceObject(PrefabInstanceView view, UnityObject source)
        {
            var sourceGO = source as GameObject ?? (source as Component)?.gameObject;
            if (!sourceGO) return null;

            var go = sourceGO == view.rootSource ? view.root : FindInstanceChild(view, sourceGO.transform);
            if (!go || source is GameObject) return go;

            go.GetComponents(_componentBuffer);
            foreach (var comp in _componentBuffer)
                if (comp && PrefabUtility.GetCorrespondingObjectFromSourceAtPath(comp, view.assetPath) == source) return comp;
            return null;
        }

        // Added (override) children can shift sibling indices, so the source's index is only the first guess.
        private static GameObject FindInstanceChild(PrefabInstanceView view, Transform source)
        {
            if (!source.parent) return null;
            var parent = FromSource(view, FR2_Unity.GetInstanceId(source.parent.gameObject)) as GameObject;
            if (!parent) return null;

            var parentTransform = parent.transform;
            int guess = source.GetSiblingIndex();
            if (guess < parentTransform.childCount && IsInstanceOf(view, parentTransform.GetChild(guess), source)) return parentTransform.GetChild(guess).gameObject;

            for (int i = 0; i < parentTransform.childCount; i++)
                if (i != guess && IsInstanceOf(view, parentTransform.GetChild(i), source)) return parentTransform.GetChild(i).gameObject;
            return null;
        }

        private static bool IsInstanceOf(PrefabInstanceView view, Transform instance, Transform source)
        {
            return PrefabUtility.GetCorrespondingObjectFromSourceAtPath(instance.gameObject, view.assetPath) == source.gameObject;
        }

        private static int SourceId(PrefabInstanceView view, UnityObject instanceObject)
        {
            var source = PrefabUtility.GetCorrespondingObjectFromSourceAtPath(instanceObject, view.assetPath);
            return source ? FR2_Unity.GetInstanceId(source) : 0;
        }

        // A property the instance no longer has (e.g. a shrunk array) does not hold the prefab's reference either.
        private static bool IsOverridden(SerializedObject serialized, string propertyPath)
        {
            var property = serialized.FindProperty(propertyPath);
            return property == null || property.prefabOverride;
        }

        private static void AddInternalReferencesFrom(GameObject go, PrefabInstanceView view, List<SceneRefInfo> result)
        {
            foreach (var comp in go.GetComponents<Component>())
            {
                if (!comp || comp is Transform) continue;
                if (!view.refs.usesBySource.TryGetValue(SourceId(view, comp), out var refs)) continue;

                using (var serialized = new SerializedObject(comp))
                {
                    for (int i = 0; i < refs.Count; i++)
                    {
                        var target = FromSource(view, refs[i].targetId);
                        if (!target) continue;
                        if (IsOverridden(serialized, refs[i].propertyPath)) continue;

                        result.Add(new SceneRefInfo { sourceComponent = comp, target = target, propertyPath = refs[i].propertyPath, isSceneObject = true });
                    }
                }
            }
        }

        private static void AddInternalUsedBy(UnityObject target, PrefabInstanceView view, List<SceneRefInfo> result)
        {
            if (!view.refs.usedByTarget.TryGetValue(SourceId(view, target), out var refs)) return;

            for (int i = 0; i < refs.Count; i++)
            {
                if (!(FromSource(view, refs[i].sourceId) is Component sourceComp) || !sourceComp) continue;
                using (var serialized = new SerializedObject(sourceComp))
                    if (IsOverridden(serialized, refs[i].propertyPath)) continue;

                result.Add(new SceneRefInfo { sourceComponent = sourceComp, target = target, propertyPath = refs[i].propertyPath, isSceneObject = true });
            }
        }

        // Badge count: does not resolve instance objects or overrides, so it stays cheap for every hierarchy row.
        private static int GetInternalUsageCount(GameObject go)
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(go)) return 0;

            var root = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
            var rootSource = PrefabUtility.GetCorrespondingObjectFromSource(root);
            if (!rootSource) return 0;

            string assetPath = AssetDatabase.GetAssetPath(rootSource);
            var refs = FR2_PrefabInternalRefs.Get(assetPath);
            if (refs.IsEmpty) return 0;

            int count = CountUsedBy(refs, PrefabUtility.GetCorrespondingObjectFromSourceAtPath(go, assetPath));
            foreach (var comp in go.GetComponents<Component>())
                if (comp) count += CountUsedBy(refs, PrefabUtility.GetCorrespondingObjectFromSourceAtPath(comp, assetPath));

            return count;
        }

        private static int CountUsedBy(FR2_PrefabInternalRefs refs, UnityObject source)
        {
            if (!source) return 0;
            return refs.usedByTarget.TryGetValue(FR2_Unity.GetInstanceId(source), out var list) ? list.Count : 0;
        }
    }
}
