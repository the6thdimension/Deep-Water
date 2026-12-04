using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using static vietlabs.fr2.FR2_Scope;
using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    internal static class FR2_ScopeFilterPanel
    {
        private static float RowHeight => EditorStyles.toolbar.fixedHeight;
        private const float BottomPadding = 0f;
        private const float LeftPadding = 12f;
        private const float RightPadding = 12f;
        private const float LabelW = 42f;
        private const float TagClearW = 14f;
        private const float TagGap = 2f;
        private const float GroupGap = 8f;

        private static readonly Vector2 ChipIconSize = new Vector2(14f, 14f);
        private static GUIStyle _chipStyle;
        private static GUIStyle _rowLabelStyle;
        private static GUIStyle _typeBlockStyle;
        private static float _typeChipsIndent;
        private static float _firstRowChipX;
        private static FR2_SearchView _searchView;
        private static readonly int[] _typeCounts = new int[FR2_AssetGroupDrawer.FILTERS.Length];
        private static readonly List<int> _availableTypes = new List<int>();
        private static readonly List<List<int>> _typeLines = new List<List<int>>();
        private static readonly List<List<int>> _layoutTypeLines = new List<List<int>>();
        private static readonly List<int> _typeLineBuffer = new List<int>();
        private static int _layoutTypeLineCount = 1;
        private static GUIContent _hiddenByTypeContent;

        private static readonly GUIContent _scopeLabel = FR2_GUIContent.FromString("Scope:");
        private static readonly GUIContent _filterLabel = FR2_GUIContent.FromString("Filter:");
        private static readonly GUIContent _typeLabel = FR2_GUIContent.FromString("Type:");
        private static readonly GUIContent _assetsScopeContent = FR2_GUIContent.FromString("Assets", "Whole project (turns off the folder scopes below, they stay for later)");
        private static readonly GUIContent _allTypesContent = FR2_GUIContent.FromString("All", "Include all asset types");
        private static readonly GUIContent _tagClearContent = FR2_GUIContent.FromString("×");

        internal static float ComputeExpandedHeight(
            float panelWidth,
            FR2_RefDrawer drawer,
            bool showScopeRow,
            bool showFilterRow,
            bool showTypeRow)
        {
            float h = BottomPadding;
            if (showScopeRow) h += RowHeight;
            if (showFilterRow) h += RowHeight;
            if (showTypeRow)
            {
                float contentWidth = Mathf.Max(panelWidth - LeftPadding - RightPadding, 1f);
                if (Event.current.type == EventType.Layout)
                    RefreshTypeLineLayout(drawer, contentWidth);
                h += RowHeight * _layoutTypeLineCount;
            }
            return h;
        }

        internal static bool Draw(
            Rect rect,
            FR2_RefDrawer drawer,
            bool showScopeRow,
            bool showFilterRow,
            bool showTypeRow,
            ref string searchTerm,
            ref bool caseSensitive,
            Action onSearchChanged,
            Action onFilterChanged)
        {
            bool changed = false;
            Rect contentRect = GetContentRect(rect);
            HandleDragHover(rect, out bool dragAccepted);

            if (dragAccepted)
            {
                onFilterChanged?.Invoke();
                changed = true;
            }

            if (showTypeRow && Event.current.type == EventType.Layout)
                RefreshTypeLineLayout(drawer, contentRect.width);

            GUILayout.BeginArea(contentRect);
            changed |= DrawRows(showScopeRow, showFilterRow, showTypeRow, ref searchTerm, ref caseSensitive, onSearchChanged, onFilterChanged);
            GUILayout.Space(BottomPadding);
            GUILayout.EndArea();

            return changed;
        }

        // For callers already inside a GUILayout flow: rows take their own space, so no height needs to be precomputed.
        internal static bool DrawInLayout(
            float panelWidth,
            FR2_RefDrawer drawer,
            bool showScopeRow,
            bool showFilterRow,
            bool showTypeRow,
            ref string searchTerm,
            ref bool caseSensitive,
            Action onSearchChanged,
            Action onFilterChanged)
        {
            if (showTypeRow && Event.current.type == EventType.Layout)
                RefreshTypeLineLayout(drawer, Mathf.Max(panelWidth - LeftPadding - RightPadding, 1f));

            Rect rect = EditorGUILayout.BeginHorizontal();
            GUILayout.Space(LeftPadding);
            GUILayout.BeginVertical();
            bool changed = DrawRows(showScopeRow, showFilterRow, showTypeRow, ref searchTerm, ref caseSensitive, onSearchChanged, onFilterChanged);
            GUILayout.EndVertical();
            GUILayout.Space(RightPadding);
            GUILayout.EndHorizontal();

            HandleDragHover(rect, out bool dragAccepted);
            if (!dragAccepted) return changed;

            onFilterChanged?.Invoke();
            return true;
        }

        private static bool DrawRows(
            bool showScopeRow,
            bool showFilterRow,
            bool showTypeRow,
            ref string searchTerm,
            ref bool caseSensitive,
            Action onSearchChanged,
            Action onFilterChanged)
        {
            bool changed = false;
            if (showScopeRow) changed |= DrawScopeRow(onFilterChanged);
            if (showFilterRow) changed |= DrawFilterRow(ref searchTerm, ref caseSensitive, onSearchChanged);
            if (showTypeRow) changed |= DrawTypeRow(onFilterChanged);
            return changed;
        }

        private static Rect GetContentRect(Rect rect)
        {
            return new Rect(
                rect.x + LeftPadding,
                rect.y,
                Mathf.Max(rect.width - LeftPadding - RightPadding, 1f),
                rect.height);
        }

        // Same fixed rect and zero margin on every row so the first control starts at one x in Scope, Filter and Type.
        private static void DrawRowLabel(GUIContent content)
        {
            if (_rowLabelStyle == null) _rowLabelStyle = new GUIStyle(EditorStyles.label) { margin = new RectOffset(0, 0, 0, 0), alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Overflow };
            Rect r = GUILayoutUtility.GetRect(LabelW, RowHeight, GUILayout.Width(LabelW), GUILayout.Height(RowHeight));
            GUI.Label(r, content, _rowLabelStyle);
        }

        private static bool DrawFilterRow(
            ref string searchTerm,
            ref bool caseSensitive,
            Action onSearchChanged)
        {
            bool changed = false;

            using (HzLayout(EditorStyles.toolbar, GUILayout.Height(RowHeight)))
            {
                DrawRowLabel(_filterLabel);

                if (_searchView == null) _searchView = new FR2_SearchView();
                if (_searchView.DrawToolbar(ref searchTerm, ref caseSensitive))
                {
                    onSearchChanged?.Invoke();
                    changed = true;
                }
            }

            return changed;
        }

        private static bool DrawScopeRow(Action onFilterChanged)
        {
            bool changed = false;
            bool assetsScopeOn = FR2_SettingExt.enabledScopeFolderCount == 0;
            var scopes = FR2_SettingExt.scopeFolderPaths;

            using (HzLayout(EditorStyles.toolbar, GUILayout.Height(RowHeight)))
            {
                DrawRowLabel(_scopeLabel);

                bool showPackages = FR2_SettingExt.showPackageAssets;
                if (FR2_ToolbarButton.ToggleLayout(ref showPackages, FR2_Icon.Package))
                {
                    FR2_SettingExt.showPackageAssets = showPackages;
                    onFilterChanged?.Invoke();
                    changed = true;
                }

                bool showBuiltin = FR2_SettingExt.showBuiltinAssets;
                if (FR2_ToolbarButton.ToggleLayout(ref showBuiltin, FR2_Icon.Builtin))
                {
                    FR2_SettingExt.showBuiltinAssets = showBuiltin;
                    onFilterChanged?.Invoke();
                    changed = true;
                }

                float assetsW = EditorStyles.toolbarButton.CalcSize(_assetsScopeContent).x;
                bool newAssetsScope = GUILayout.Toggle(
                    assetsScopeOn, _assetsScopeContent, EditorStyles.toolbarButton, GUILayout.Width(assetsW));
                if (newAssetsScope && !assetsScopeOn)
                {
                    FR2_SettingExt.DisableAllScopeFolders();
                    onFilterChanged?.Invoke();
                    changed = true;
                }

                if (scopes.Count > 0)
                {
                    GUILayout.Space(GroupGap);
                    for (int i = 0; i < scopes.Count; i++)
                    {
                        if (i > 0) GUILayout.Space(TagGap);
                        if (DrawScopeTag(scopes[i], onFilterChanged)) changed = true;
                    }
                }

                GUILayout.FlexibleSpace();
            }

            return changed;
        }

        private static bool DrawScopeTag(string scope, Action onFilterChanged)
        {
            var labelContent = FR2_GUIContent.FromString(GetScopeChipLabel(scope), scope);
            float labelW = EditorStyles.toolbarButton.CalcSize(labelContent).x;
            bool enabled = FR2_SettingExt.IsScopeFolderEnabled(scope);

            if (GUILayout.Toggle(enabled, labelContent, EditorStyles.toolbarButton, GUILayout.Width(labelW)) != enabled)
            {
                FR2_SettingExt.ToggleScopeFolder(scope);
                onFilterChanged?.Invoke();
                return true;
            }

            if (GUILayout.Button(_tagClearContent, EditorStyles.toolbarButton, GUILayout.Width(TagClearW)))
            {
                FR2_SettingExt.RemoveScopeFolder(scope);
                onFilterChanged?.Invoke();
                return true;
            }

            return false;
        }

        private static bool DrawTypeRow(Action onFilterChanged)
        {
            bool changed = false;
            float allW = EditorStyles.toolbarButton.CalcSize(_allTypesContent).x;

            if (_typeBlockStyle == null) _typeBlockStyle = new GUIStyle(EditorStyles.toolbar) { fixedHeight = 0f, padding = EditorStyles.toolbar.padding, margin = EditorStyles.toolbar.margin };
            GUILayout.BeginVertical(_typeBlockStyle);
            GUILayout.BeginHorizontal(GUIStyle.none, GUILayout.Height(RowHeight));
            DrawRowLabel(_typeLabel);
            float rowStartX = GUILayoutUtility.GetLastRect().x;

            bool allIncluded = FR2_Setting.IsIncludeAllType();
            bool newAll = GUILayout.Toggle(allIncluded, _allTypesContent, EditorStyles.toolbarButton, GUILayout.Width(allW));
            if (newAll != allIncluded)
            {
                if (newAll) FR2_Setting.IncludeAllType();
                else FR2_Setting.ExcludeAllType();
                onFilterChanged?.Invoke();
                changed = true;
            }

            if (_layoutTypeLines.Count > 0 && _layoutTypeLines[0].Count > 0)
            {
                GUILayout.Space(GroupGap);
                if (Event.current.type == EventType.Repaint && _typeChipsIndent <= 0f) _typeChipsIndent = GUILayoutUtility.GetLastRect().xMax - rowStartX;
                changed |= DrawTypeChips(_layoutTypeLines[0], onFilterChanged, 0);
            }

            GUILayout.FlexibleSpace();
            if (_hiddenByTypeContent != null) GUILayout.Label(_hiddenByTypeContent, EditorStyles.miniBoldLabel);
            GUILayout.EndHorizontal();

            for (int line = 1; line < _layoutTypeLines.Count; line++)
            {
                GUILayout.BeginHorizontal(GUIStyle.none, GUILayout.Height(RowHeight));
                GUILayout.Space(_typeChipsIndent);
                changed |= DrawTypeChips(_layoutTypeLines[line], onFilterChanged, line);
                GUILayout.EndHorizontal();
            }

            GUILayout.EndVertical();
            return changed;
        }

        // Wrapped rows start in a fresh group, so their first chip lands slightly off the first row's; nudge the indent by the measured gap.
        private static void TrackFirstChipX(int line, float x)
        {
            if (line == 0) { _firstRowChipX = x; return; }
            if (line != 1) return;
            _typeChipsIndent += _firstRowChipX - x;
        }

        private static void RefreshTypeLineLayout(FR2_RefDrawer drawer, float contentWidth)
        {
            CollectAvailableTypes(drawer);
            float allW = EditorStyles.toolbarButton.CalcSize(_allTypesContent).x;
            PlanTypeLines(contentWidth, LabelW + allW + GroupGap);
            _layoutTypeLineCount = Mathf.Max(1, _typeLines.Count);
            _layoutTypeLines.Clear();
            for (int i = 0; i < _typeLines.Count; i++)
                _layoutTypeLines.Add(new List<int>(_typeLines[i]));
        }

        private static void PlanTypeLines(float panelWidth, float firstRowPrefixWidth)
        {
            _typeLines.Clear();
            if (_availableTypes.Count == 0) return;

            _typeLineBuffer.Clear();
            float lineWidth = Mathf.Max(panelWidth, 1f);
            float used = firstRowPrefixWidth;
            float chipW = FR2_AssetGroupDrawer.TypeChipWidth;

            for (int i = 0; i < _availableTypes.Count; i++)
            {
                int idx = _availableTypes[i];

                if (_typeLineBuffer.Count > 0 && used + chipW > lineWidth)
                {
                    _typeLines.Add(new List<int>(_typeLineBuffer));
                    _typeLineBuffer.Clear();
                    used = firstRowPrefixWidth;
                }

                _typeLineBuffer.Add(idx);
                used += chipW;
            }

            if (_typeLineBuffer.Count > 0)
                _typeLines.Add(new List<int>(_typeLineBuffer));
        }

        private static bool DrawTypeChips(List<int> typeIndices, Action onFilterChanged, int line)
        {
            bool changed = false;
            float chipW = FR2_AssetGroupDrawer.TypeChipWidth;
            if (_chipStyle == null) _chipStyle = new GUIStyle(EditorStyles.toolbarButton) { fontSize = 10 };
            Vector2 oldIconSize = EditorGUIUtility.GetIconSize();
            EditorGUIUtility.SetIconSize(ChipIconSize);
            for (int i = 0; i < typeIndices.Count; i++)
            {
                int idx = typeIndices[i];
                int count = _typeCounts[idx];
                var content = FR2_AssetGroupDrawer.GetFilterToggleContent(idx, count);
                bool included = !FR2_Setting.IsTypeExcluded(idx);
                bool newIncluded = GUILayout.Toggle(included, content, _chipStyle, GUILayout.Width(chipW));
                if (i == 0 && Event.current.type == EventType.Repaint) TrackFirstChipX(line, GUILayoutUtility.GetLastRect().x);
                if (newIncluded != included)
                {
                    FR2_Setting.ToggleTypeExclude(idx);
                    onFilterChanged?.Invoke();
                    changed = true;
                }
            }
            EditorGUIUtility.SetIconSize(oldIconSize);
            return changed;
        }

        private static void CollectAvailableTypes(FR2_RefDrawer drawer)
        {
            Array.Clear(_typeCounts, 0, _typeCounts.Length);
            _availableTypes.Clear();
            if (drawer != null) drawer.CollectAvailableTypeCounts(_typeCounts);

            int hiddenByType = 0;
            for (int i = 0; i < _typeCounts.Length; i++)
            {
                if (_typeCounts[i] == 0) continue;
                _availableTypes.Add(i);
                if (FR2_Setting.IsTypeExcluded(i)) hiddenByType += _typeCounts[i];
            }

            _hiddenByTypeContent = hiddenByType == 0
                ? null
                : FR2_GUIContent.FromString(hiddenByType + " hidden by type", "Assets hidden because their type is switched off");
        }

        private static bool HandleDragHover(Rect rect, out bool dragAccepted)
        {
            dragAccepted = false;
            Event evt = Event.current;
            if (evt.type != EventType.DragUpdated && evt.type != EventType.DragPerform) return false;
            if (!rect.Contains(evt.mousePosition)) return false;

            bool hasFolder = false;
            foreach (UnityObject obj in DragAndDrop.objectReferences)
            {
                string path = AssetDatabase.GetAssetPath(obj);
                if (!string.IsNullOrEmpty(path) && AssetDatabase.IsValidFolder(path))
                {
                    hasFolder = true;
                    break;
                }
            }

            if (!hasFolder) return false;

            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            if (evt.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                foreach (UnityObject obj in DragAndDrop.objectReferences)
                {
                    string path = AssetDatabase.GetAssetPath(obj);
                    if (string.IsNullOrEmpty(path) || !AssetDatabase.IsValidFolder(path)) continue;
                    if (FR2_SettingExt.AddScopeFolder(path))
                    {
                        dragAccepted = true;
                    }
                }
                evt.Use();
                return true;
            }

            Color highlight = EditorGUIUtility.isProSkin
                ? new Color(0.3f, 0.55f, 0.85f, 0.25f)
                : new Color(0.2f, 0.45f, 0.9f, 0.2f);
            EditorGUI.DrawRect(rect, highlight);

            var dropStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = EditorGUIUtility.isProSkin ? Color.white : Color.black }
            };
            GUI.Label(rect, "Drop folder to add scope", dropStyle);
            evt.Use();
            return true;
        }

        private static string GetScopeChipLabel(string scopePath)
        {
            if (string.IsNullOrEmpty(scopePath)) return scopePath;
            string name = Path.GetFileName(scopePath);
            return string.IsNullOrEmpty(name) ? scopePath : name;
        }
    }
}
