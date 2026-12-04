using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    // Tints unused assets in the Project panel while the Unused tab is active: red = unused, yellow = unused only if recursive.
    internal static class FR2_UnusedHighlight
    {
        private static readonly Color Red = new Color(1f, 0.25f, 0.25f, 0.15f);
        private static readonly Color Yellow = new Color(1f, 0.85f, 0.1f, 0.15f);
        private static readonly Dictionary<string, bool> _recursiveOnly = new Dictionary<string, bool>();

        internal static void Clear()
        {
            if (_recursiveOnly.Count == 0) return;
            _recursiveOnly.Clear();
            EditorApplication.RepaintProjectWindow();
        }

        // Reuses the Unused tab's scan result instead of scanning again.
        internal static void Rebuild(Dictionary<string, FR2_Ref> unused, HashSet<string> directlyUnused)
        {
            _recursiveOnly.Clear();
            foreach (string guid in unused.Keys) _recursiveOnly[guid] = !directlyUnused.Contains(guid);
            EditorApplication.RepaintProjectWindow();
        }

        internal static void Draw(string guid, Rect rect)
        {
            if (_recursiveOnly.Count == 0) return;
            if (!_recursiveOnly.TryGetValue(guid, out bool recursiveOnly)) return;
            if (rect.height < 20f) rect.xMin = 0f;
            EditorGUI.DrawRect(rect, recursiveOnly ? Yellow : Red);
        }
    }
}
