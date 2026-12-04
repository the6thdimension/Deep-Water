using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    internal class FR2_ClassRefUI
    {
        const float IconSize = 16f;
        const float ItemGap = 2f;

        static readonly Stack<FR2_ClassRefUI> _pool = new Stack<FR2_ClassRefUI>();
        static readonly Dictionary<Type, string> _typeNameCache = new Dictionary<Type, string>();
        static readonly Dictionary<Type, List<SceneRefInfo>> _groupScratch = new Dictionary<Type, List<SceneRefInfo>>();

        public Component sourceComponent;
        public GUIContent nameContent;
        public GUIContent iconContent;
        public GUIContent fullLabelContent;
        public GUIContent compactLabelContent;
        public int count;
        public readonly List<SceneRefInfo> refs = new List<SceneRefInfo>();
        public string tooltip;
        public int cyclingIndex = -1;
        public float fullItemWidth;
        public float compactItemWidth;

        public static FR2_ClassRefUI Rent() => _pool.Count > 0 ? _pool.Pop() : new FR2_ClassRefUI();

        public void Release()
        {
            sourceComponent = null;
            nameContent = null;
            iconContent = null;
            fullLabelContent = null;
            compactLabelContent = null;
            count = 0;
            refs.Clear();
            tooltip = null;
            cyclingIndex = -1;
            fullItemWidth = 0f;
            compactItemWidth = 0f;
            _pool.Push(this);
        }

        public static void ReleaseAll(List<FR2_ClassRefUI> items)
        {
            for (int i = 0; i < items.Count; i++)
                items[i].Release();
            items.Clear();
        }

        public static void BuildGrouped(IReadOnlyList<SceneRefInfo> refInfos, List<FR2_ClassRefUI> output, GUIStyle style)
        {
            ReleaseAll(output);
            ClearGroupScratch();
            if (refInfos == null || refInfos.Count == 0) return;

            for (int i = 0; i < refInfos.Count; i++)
            {
                var refInfo = refInfos[i];
                if (refInfo.sourceComponent == null) continue;

                var componentType = refInfo.sourceComponent.GetType();
                if (!_groupScratch.TryGetValue(componentType, out var refList))
                {
                    refList = new List<SceneRefInfo>();
                    _groupScratch[componentType] = refList;
                }
                refList.Add(refInfo);
            }

            foreach (var kvp in _groupScratch)
            {
                var item = Rent();
                item.Setup(kvp.Key, kvp.Value, style);
                output.Add(item);
            }

            output.Sort((a, b) => string.Compare(a.nameContent.text, b.nameContent.text, StringComparison.Ordinal));
        }

        static void ClearGroupScratch()
        {
            foreach (var kvp in _groupScratch)
                kvp.Value.Clear();
            _groupScratch.Clear();
        }

        void Setup(Type componentType, List<SceneRefInfo> compRefs, GUIStyle style)
        {
            sourceComponent = compRefs[0].sourceComponent;
            count = compRefs.Count;
            refs.AddRange(compRefs);

            string displayName = GetTypeName(componentType);
            nameContent = FR2_GUIContent.FromString(displayName);
            iconContent = EditorGUIUtility.ObjectContent(sourceComponent, componentType);

            string fullLabel = count > 1 ? displayName + " (" + count + ")" : displayName;
            fullLabelContent = FR2_GUIContent.FromString(fullLabel);
            compactLabelContent = count > 1 ? FR2_GUIContent.FromString("(" + count + ")") : null;

            var sb = new StringBuilder();
            for (int i = 0; i < compRefs.Count; i++)
            {
                var pp = compRefs[i].propertyPath;
                if (!string.IsNullOrEmpty(pp))
                {
                    pp = pp.Replace(".Array.data[", "[");
                    pp = pp.Replace("].Array.data[", "][");
                }
                if (sb.Length > 0) sb.Append('\n');
                sb.Append("  ").Append(displayName).Append('.').Append(pp);
            }
            tooltip = sb.ToString();

            float fullTextW = style.CalcSize(fullLabelContent).x;
            fullItemWidth = IconSize + ItemGap + fullTextW;

            if (compactLabelContent != null)
            {
                float compactTextW = style.CalcSize(compactLabelContent).x;
                compactItemWidth = IconSize + ItemGap + compactTextW;
            }
            else
            {
                compactItemWidth = IconSize;
            }
        }

        public void CycleHighlight()
        {
            if (refs.Count == 0) return;
            cyclingIndex = (cyclingIndex + 1) % refs.Count;
            var refInfo = refs[cyclingIndex];
            if (refInfo.sourceComponent != null)
                FR2_Unity.PingAndHighlight(refInfo.sourceComponent, refInfo.propertyPath);
        }

        static string GetTypeName(Type type)
        {
            if (_typeNameCache.TryGetValue(type, out string cachedName)) return cachedName;
            cachedName = type.Name;
            _typeNameCache.Add(type, cachedName);
            return cachedName;
        }
    }
}
