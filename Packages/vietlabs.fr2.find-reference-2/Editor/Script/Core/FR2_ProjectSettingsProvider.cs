using System;
using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    internal static class FR2_ProjectSettingsProvider
    {
        private enum SettingsTab
        {
            General = 0,
            Filters = 1,
            Cache = 2,
            Advanced = 3
        }

        private const string SettingsPath = "Project/Find Reference 2";
        private const string TabPrefKey = "FR2.Settings.Tab";
        private const float ContentLeftPadding = 6f;
        private static readonly Color32 DefaultRowColor = new Color32(0, 0, 0, 12);

        private static readonly string[] TabLabels =
        {
            "General",
            "Filters",
            "Cache",
            "Advanced"
        };

        [SettingsProvider]
        public static SettingsProvider CreateProvider()
        {
            return new SettingsProvider(SettingsPath, SettingsScope.Project)
            {
                label = "Find Reference 2",
                guiHandler = DrawSettingsGUI,
                keywords = new[] { "FR2", "Find", "Reference", "Asset", "Cache", "Selection", "Ignore", "Filter" }
            };
        }

        internal static void Open()
        {
            SettingsService.OpenProjectSettings(SettingsPath);
        }

        private static void DrawSettingsGUI(string searchContext)
        {
            if (!FR2_SettingExt.IsAvailable)
                FR2_SettingExt.EnsureSettingsFile();

            var labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 180f;

            EditorGUILayout.Space(4);

            int tab = Mathf.Clamp(EditorPrefs.GetInt(TabPrefKey, (int)SettingsTab.General), 0, TabLabels.Length - 1);
            int newTab = GUILayout.Toolbar(tab, TabLabels);
            if (newTab != tab) EditorPrefs.SetInt(TabPrefKey, newTab);

            EditorGUILayout.Space(8);
            EditorGUI.BeginChangeCheck();

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(ContentLeftPadding);
                using (new EditorGUILayout.VerticalScope())
                {
                    switch ((SettingsTab)newTab)
                    {
                        case SettingsTab.General:
                            DrawGeneralTab();
                            break;
                        case SettingsTab.Filters:
                            FR2_AssetGroupDrawer.DrawSearchFilter();
                            EditorGUILayout.Space(8);
                            if (FR2_AssetGroupDrawer.DrawScopeFolder())
                                FR2_Setting.NotifyChanged(SettingKeys.ScopeFolder);
                            break;
                        case SettingsTab.Cache:
                            DrawCacheTab();
                            break;
                        case SettingsTab.Advanced:
                            DrawAdvancedTab();
                            break;
                    }
                }
            }

            if (EditorGUI.EndChangeCheck())
            {
                FR2_Setting.NotifyChanged(SettingKeys.ProjectSettings);
            }

            EditorGUIUtility.labelWidth = labelWidth;
        }

        private static void DrawGeneralTab()
        {
            DrawMiniHeader("General");

            SetToggle("Disabled", FR2_SettingExt.disable, v => FR2_SettingExt.disable = v);
            EditorGUILayout.HelpBox(
                "New projects start with Auto asset and scene refresh. Set Manual below to disable background tracking. Clear Disabled to use FR2.",
                MessageType.Info);

            if (FR2_EditorGate.IsRuntimeManualOnly)
            {
                EditorGUILayout.HelpBox(
                    "Play mode or batch mode: FR2 is off by default. When enabled, asset and scene modes behave as Manual — no change monitoring; use Refresh explicitly.",
                    MessageType.Info);
            }

            SetEnum("Asset refresh", FR2_SettingExt.assetRefreshMode, v => FR2_SettingExt.assetRefreshMode = v);
            switch (FR2_SettingExt.assetRefreshMode)
            {
                case FR2_AssetRefreshMode.Always:
                    EditorGUILayout.HelpBox("Always: track asset changes and refresh in the background (incremental).", MessageType.None);
                    break;
                case FR2_AssetRefreshMode.Auto:
                    EditorGUILayout.HelpBox("Auto: track changes and refresh while the FR2 panel is open.", MessageType.None);
                    break;
                case FR2_AssetRefreshMode.Minimal:
                    EditorGUILayout.HelpBox("Minimal: track changes and refresh only when the FR2 panel has focus.", MessageType.None);
                    break;
                case FR2_AssetRefreshMode.Manual:
                    EditorGUILayout.HelpBox(
                        "Manual: do not track asset changes. Full project refresh only when you use Refresh.",
                        MessageType.Warning);
                    break;
            }

            if (FR2_SettingExt.IsAssetChangeTrackingEnabled)
            {
                SetIntClamped(
                    "Dirty tracking limit",
                    FR2_SettingExt.dirtyTrackingLimit,
                    FR2_SettingExt.DirtyTrackingLimitMin,
                    FR2_SettingExt.DirtyTrackingLimitMax,
                    v => FR2_SettingExt.dirtyTrackingLimit = v);
            }

            SetEnum("Scene references", FR2_SettingExt.sceneRefreshMode, v => FR2_SettingExt.sceneRefreshMode = v);
            switch (FR2_SettingExt.sceneRefreshMode)
            {
                case FR2_SceneRefreshMode.Always:
                    EditorGUILayout.HelpBox(
                        "Always: build missing scene cache when the FR2 panel is open; track changes and refresh while the panel is visible.",
                        MessageType.None);
                    break;
                case FR2_SceneRefreshMode.Auto:
                    EditorGUILayout.HelpBox(
                        "Auto: build missing scene cache when the FR2 panel opens; track changes and refresh when the panel has focus (hover or click).",
                        MessageType.None);
                    break;
                case FR2_SceneRefreshMode.Manual:
                    EditorGUILayout.HelpBox(
                        "Manual: no scene change monitoring. FR2 never scans automatically — use the Scene panel refresh button (including when no cache exists).",
                        MessageType.Warning);
                    break;
                case FR2_SceneRefreshMode.Off:
                    EditorGUILayout.HelpBox(
                        "Off: scene references, hierarchy badges, and the Scene panel are disabled.",
                        MessageType.None);
                    break;
            }
            SetToggle("Manual Refresh", FR2_Setting.ManualRefreshSelection, v => FR2_Setting.ManualRefreshSelection = v);

            EditorGUILayout.Space(12);
            DrawDisplaySection();
        }

        private static void DrawDisplaySection()
        {
            DrawMiniHeader("Usage Count");

            FR2_Setting.DrawUsageCountRow(
                "Asset usage count",
                FR2_Setting.ShowReferenceCount,
                v => FR2_Setting.ShowReferenceCount = v,
                FR2_SettingExt.projectReferenceCountOffset,
                v => FR2_SettingExt.projectReferenceCountOffset = v,
                extensionMode: FR2_SettingExt.projectExtensionDisplay,
                setExtensionMode: v => FR2_SettingExt.projectExtensionDisplay = v,
                countStyle: FR2_SettingExt.projectCountStyle,
                setCountStyle: v => FR2_SettingExt.projectCountStyle = v);

            FR2_Setting.DrawUsageCountRow(
                "Scene GameObject usage count",
                FR2_SettingExt.showHierarchyReferenceCount,
                v => FR2_SettingExt.showHierarchyReferenceCount = v,
                FR2_SettingExt.hierarchyReferenceCountOffset,
                v => FR2_SettingExt.hierarchyReferenceCountOffset = v);

            EditorGUILayout.Space(8);
            SetToggle("Packages & Built-in", FR2_SettingExt.showPackagesAndBuiltIn,
                v => FR2_SettingExt.showPackagesAndBuiltIn = v);

            EditorGUILayout.Space(8);
            DrawMiniHeader("Appearance");
            DrawAlternateRowAppearance();
        }

        private static void DrawAlternateRowAppearance()
        {
            const float resetWidth = 60f;
            const float gap = 8f;

            Rect row = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
            float toggleWidth = GUI2.ToggleLeftWidth("Alternate Rows");
            bool alternateColor = FR2_Setting.AlternateRowColor;
            bool newAlternateColor = GUI2.ToggleLeft(
                new Rect(row.x, row.y, toggleWidth, row.height),
                "Alternate Rows",
                alternateColor);
            if (newAlternateColor != alternateColor) FR2_Setting.AlternateRowColor = newAlternateColor;

            float x = row.x + toggleWidth + gap;
            float colorWidth = row.xMax - x - resetWidth - 4f;

            EditorGUI.BeginDisabledGroup(!FR2_Setting.AlternateRowColor);
            Color32 rowColor = FR2_Setting.RowColor;
            Color32 newRowColor = EditorGUI.ColorField(
                new Rect(x, row.y, colorWidth, row.height),
                GUIContent.none,
                rowColor,
                false, true, false);
            if (GUI.Button(new Rect(row.xMax - resetWidth, row.y, resetWidth, row.height), "Reset"))
            {
                newRowColor = DefaultRowColor;
            }

            if (!newRowColor.Equals(rowColor)) FR2_Setting.RowColor = newRowColor;
            EditorGUI.EndDisabledGroup();
        }

        private static void DrawAdvancedTab()
        {
            DrawMiniHeader("Performance");

            int maxSel = FR2_SettingExt.maxSelectionCount;
            int newMaxSel = EditorGUILayout.IntSlider(
                T("Max Selection", "Skip scan when selecting more than this many items."),
                maxSel, 1, 500);
            if (newMaxSel != maxSel) FR2_SettingExt.maxSelectionCount = newMaxSel;

            int bfsCap = FR2_SettingExt.bfsFrontierCap;
            int newBfsCap = EditorGUILayout.IntField(
                T("BFS Cap", "Max nodes explored when finding references. 1,000 – 500,000."),
                bfsCap);
            newBfsCap = Mathf.Clamp(newBfsCap, 1000, 500000);
            if (newBfsCap != bfsCap) FR2_SettingExt.bfsFrontierCap = newBfsCap;

            EditorGUILayout.Space(12);
            DrawMiniHeader("Unused assets");

            SetToggle("Aggressive unused check", FR2_SettingExt.aggressiveUnusedCheck,
                v => FR2_SettingExt.aggressiveUnusedCheck = v);
            EditorGUILayout.HelpBox(
                "Off: assets used by any scene count as used, even scenes outside the Build Settings (example scenes). " +
                "On: scenes that are in no Build Settings or Build Profile scene list are treated as unused, and so are assets only they use.",
                MessageType.None);

            EditorGUILayout.Space(12);
            DrawMiniHeader("Diagnostics");

            SetToggle("DB Validation", FR2_SettingExt.dbValidation, v => FR2_SettingExt.dbValidation = v);
            SetToggle("Parser Verbose", FR2_SettingExt.parserVerbose, v => FR2_SettingExt.parserVerbose = v);
            SetToggle("Hide .gitignore Warning", FR2_SettingExt.hideGitIgnoreWarning,
                v => FR2_SettingExt.hideGitIgnoreWarning = v);
            SetToggle("Hide Tools Warning", FR2_SettingExt.hideToolsWarning,
                v => FR2_SettingExt.hideToolsWarning = v);
            SetToggle("Hide Unused Assets Info", FR2_SettingExt.hideUnusedInfo,
                v => FR2_SettingExt.hideUnusedInfo = v);

            EditorGUILayout.Space(12);
            DrawMiniHeader("Team defaults");
            EditorGUILayout.LabelField(
                "Settings, including the Ignore list, are saved on this machine. Export them and commit the file so teammates without local settings start from the same ones.",
                EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button("Export to ProjectSettings/fr2-settings.asset", GUILayout.Width(300f)))
                FR2_SettingExt.ExportTeamDefaults();

            if (!FR2_SettingExt.isGitProject) return;

            EditorGUILayout.Space(12);
            DrawMiniHeader("Git");

            using (new EditorGUI.IndentLevelScope())
            {
                if (FR2_SettingExt.gitIgnoreAdded)
                {
                    EditorGUILayout.LabelField("FR2_Cache.asset* is in .gitignore");
                }
                else if (GUILayout.Button("Add FR2_Cache to .gitignore", GUILayout.Width(200f)))
                {
                    FR2_GitUtil.AddFR2CacheToGitIgnore();
                    FR2_SettingExt.gitIgnoreAdded = true;
                    FR2_SettingExt.hideGitIgnoreWarning = true;
                }
            }
        }

        private static void DrawCacheTab()
        {
            DrawMiniHeader("Cache");

            EditorGUILayout.LabelField("Status", FR2_Cache.status.ToString());
            EditorGUILayout.LabelField("Cache", FR2_Cache.cacheStatus.ToString());

            if (FR2_Cache._inst != null)
            {
                int assetCount = FR2_Cache._inst._assets?.Count ?? 0;
                EditorGUILayout.LabelField("Assets", assetCount.ToString());
            }

            EditorGUILayout.Space(8);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Clear", GUILayout.Width(80f)))
                {
                    FR2_Cache.DeleteCache();
                }

                if (GUILayout.Button("Rebuild", GUILayout.Width(80f)))
                {
                    FR2_Cache.DeleteCache();
                    FR2_Cache.CreateCache();
                }
            }

            EditorGUILayout.Space(12);
            DrawMiniHeader("Ignore");
            FR2_AssetGroupDrawer.DrawIgnoreFolder();
        }

        private static void DrawMiniHeader(string label)
        {
            EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
        }

        private static GUIContent T(string label, string tooltip)
        {
            return FR2_GUIContent.FromString(label, tooltip);
        }

        private static void SetToggle(string label, bool current, Action<bool> apply)
        {
            bool value = EditorGUILayout.Toggle(label, current);
            if (value != current) apply(value);
        }

        private static void SetEnum<T>(string label, T current, Action<T> apply) where T : Enum
        {
            var value = (T)EditorGUILayout.EnumPopup(label, current);
            if (!Equals(value, current)) apply(value);
        }

        private static void SetIntClamped(string label, int current, int min, int max, Action<int> apply)
        {
            int value = EditorGUILayout.IntField(label, current);
            value = Mathf.Clamp(value, min, max);
            if (value != current) apply(value);
        }
    }
}
