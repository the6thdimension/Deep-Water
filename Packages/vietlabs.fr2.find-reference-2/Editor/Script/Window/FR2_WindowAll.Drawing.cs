using System;
using UnityEditor;
using UnityEngine;
using static vietlabs.fr2.FR2_Scope;
using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    internal partial class FR2_WindowAll
    {
        private void DrawScenePanel(Rect rect)
        {
            FR2_RefDrawer drawer = isFocusingUses
                ? IsSelectingAssets ? null : SceneUsesDrawer
                : IsSelectingAssets ? RefInScene : RefSceneInScene;
            
            if (TryDrawLoadCache(rect)) return;

            if (!FR2_Cache.hasCache)
            {
                (drawer ?? RefInScene).DrawNoCache(rect);
                return;
            }

            if (drawer == null) return;

            var api = FR2_SceneCache.Api;
            if (api == null) return;

            bool isScanning = api.Status == SceneCacheStatus.Scanning || 
                             !string.IsNullOrEmpty(api.currentSceneName);
            
            if (isScanning)
            {
                DrawSceneCacheProgress(rect);
                rect.yMin += 18f;
            }

            drawer.Draw(rect);
        }

        private void DrawSceneCacheProgress(Rect rect)
        {
            var api = FR2_SceneCache.Api;
            if (api == null) return;

            Rect rr = rect;
            rr.height = 16f;

            if (api.Status == SceneCacheStatus.Scanning)
            {
                int scenes = api.totalScenes;
                int done = api.scenesCompleted;
                int cur = api.current, tot = api.total;
                string sceneName = api.currentSceneName;

                float progress;
                string progressText;

                if (scenes <= 1)
                {
                    progress = tot > 0 ? Mathf.Clamp01(cur * 1f / tot) : 0f;
                    string sceneInfo = !string.IsNullOrEmpty(sceneName) ? $" [{sceneName}]" : "";
                    progressText = tot > 0 ? $"Scanning: {cur} / {tot}{sceneInfo}" : $"Loading{sceneInfo}...";
                }
                else
                {
                    float sceneProgress = tot > 0 ? Mathf.Clamp01(cur * 1f / tot) : 0f;
                    progress = Mathf.Clamp01((done + sceneProgress) / scenes);
                    string sceneInfo = !string.IsNullOrEmpty(sceneName) ? $" [{sceneName}]" : "";
                    progressText = $"Scene {done + 1} / {scenes}{sceneInfo}";
                }

                EditorGUI.ProgressBar(rr, progress, progressText);
                WillRepaint = true;
                return;
            }
            
            string statusText;
            switch (api.Status)
            {
                case SceneCacheStatus.None:
                    statusText = "Scene cache is not ready!";
                    break;
                case SceneCacheStatus.Changed:
                    statusText = "Scene changed - results might be incomplete";
                    break;
                case SceneCacheStatus.Scanning:
                    statusText = "Preparing to scan scene objects...";
                    break;
                case SceneCacheStatus.Ready:
                    statusText = api.HasPartialCaches
                        ? "Scene cache ready (partial — some results may be incomplete)"
                        : "Scene cache ready";
                    break;
                default:
                    statusText = "Unknown status";
                    break;
            }
            
            EditorGUI.ProgressBar(rr, 0f, statusText);
        }



        private void DrawAssetPanel(Rect rect)
        {
            if (TryDrawLoadCache(rect)) return;

            FR2_RefDrawer drawer = GetAssetDrawer();
            if (drawer == null) return;
            drawer.Draw(rect);

            if (!drawer.showDetail) return;

            settings.details = true;
            drawer.showDetail = false;
            sp1.SetSplitVisible(2, settings.details);
            Repaint();
        }

        private void DrawGitWarningPanel()
        {
            if (!FR2_SettingExt.isGitProject || FR2_SettingExt.gitIgnoreAdded || FR2_SettingExt.hideGitIgnoreWarning) return;
            
            using (FR2_Scope.HzLayout())
            {
                // Left side: Warning message
                using (FR2_Scope.VtLayout(GUILayout.ExpandWidth(true)))
                {
                    EditorGUILayout.HelpBox("You should add **/FR2_Cache.asset* to your .gitignore file to avoid committing cache files.", MessageType.Warning);
                }
                
                // Right side: Buttons stacked vertically
                using (FR2_Scope.VtLayout(FR2_Theme.Current.ApplyButtonWidth))
                {
                    if (GUILayout.Button("Apply", FR2_Theme.Current.CompactButtonHeight))
                    {
                        FR2_GitUtil.AddFR2CacheToGitIgnore();
                        FR2_SettingExt.gitIgnoreAdded = true;
                    }

                    if (GUILayout.Button("Ignore", FR2_Theme.Current.CompactButtonHeight))
                    {
                        FR2_SettingExt.hideGitIgnoreWarning = true;
                    }
                }
            }
        }

        internal bool DrawButton(Rect rect, ref bool show, GUIContent icon)
        {
            if (!FR2_ToolbarButton.Toggle(rect, ref show, icon)) return false;
            EditorUtility.SetDirty(this);
            WillRepaint = true;
            return true;
        }

        internal float DrawAssetTitleBarControls(Rect titleRect, float rightEdge, float leftStartX)
        {
            var vs = settings.assetView;
            ValidateGroupMode(ref vs.groupMode, FR2_RefDrawer.AssetGroupModes);
            if (vs.sortModeED == null) vs.sortModeED = new FR2_EnumDrawer { tooltip = "Sort By" };
            if (vs.groupModeED == null || !GroupModesMatch(vs.groupModeED, FR2_RefDrawer.AssetGroupModes))
            {
                vs.groupModeED = new FR2_EnumDrawer
                {
                    tooltip = "Group By",
                    fr2_enum = FR2_EnumDrawer.EnumInfo.GetSubset(FR2_RefDrawer.AssetGroupModes)
                };
            }

            var tb = new FR2_TitleBarBuilder(titleRect, rightEdge, leftStartX);

            tb = AddFilterPanelToggles(tb)
                .AddCsvButton(() => ExportPanelCSV(GetAssetDrawer()))
                .AddDropdown(vs.sortModeED, ref vs.sortMode, v => { assetDrawers?.NotifySortChanged(); }, 65f)
                .AddDropdown(vs.groupModeED, ref vs.groupMode, v => { assetDrawers?.NotifyGroupModeChanged(); }, 100f)
                .AddToggle(ref vs.showFileSize, FR2_Icon.Filesize, v => { ApplyToAssetDrawers(d => d.showFileSize = v); assetDrawers?.NotifyDisplayChanged(); })
                .AddToggle(ref vs.showExtension, FR2_Icon.FileExtension, v => { ApplyToAssetDrawers(d => d.showExtension = v); assetDrawers?.NotifyDisplayChanged(); })
                .AddToggle(ref vs.showBundleName, FR2_Icon.AssetBundle, v => { ApplyToAssetDrawers(d => d.showAssetBundleName = v); assetDrawers?.NotifyDisplayChanged(); })
                .AddToggle(ref vs.showFullPath, FR2_Icon.FullPath, v => { ApplyToAssetConfigs(d => d.showFullPath = v); assetDrawers?.NotifyDisplayChanged(); });

            if (tb.Changed) { EditorUtility.SetDirty(this); WillRepaint = true; }
            return tb.X;
        }
        
        internal float DrawSceneTitleBarControls(Rect titleRect, float rightEdge, float leftStartX)
        {
            var vs = isFocusingUses ? settings.sceneUsesView : settings.sceneUsedByView;
            var validModes = GetSceneGroupModesForContext();
            ValidateGroupMode(ref vs.groupMode, validModes);
            
            if (vs.groupModeED == null || !GroupModesMatch(vs.groupModeED, validModes))
            {
                vs.groupModeED = new FR2_EnumDrawer
                {
                    tooltip = "Group By",
                    fr2_enum = FR2_EnumDrawer.EnumInfo.GetSubset(validModes)
                };
            }

            var tb = new FR2_TitleBarBuilder(titleRect, rightEdge, leftStartX);
            
            tb = tb.AddCsvButton(() => ExportPanelCSV(GetSceneDrawer()))
                .AddDropdown(vs.groupModeED, ref vs.groupMode, v => { sceneDrawers?.NotifyGroupModeChanged(); }, 130f)
                .AddToggle(ref vs.showFullPath, FR2_Icon.FullPath, v => { ApplyToSceneConfigs(d => d.showFullPath = v); sceneDrawers?.NotifyDisplayChanged(); });

            if (tb.Changed) { EditorUtility.SetDirty(this); WillRepaint = true; }
            return tb.X;
        }
        
        private FR2_RefDrawer.GroupMode[] GetSceneGroupModesForContext()
        {
            if (isFocusingUses) return FR2_RefDrawer.SceneGOUsesModes;
            if (IsSelectingAssets) return FR2_RefDrawer.SceneAssetUsedByModes;
            return FR2_RefDrawer.SceneGOUsedByModes;
        }
        
        private static bool GroupModesMatch(FR2_EnumDrawer ed, FR2_RefDrawer.GroupMode[] modes)
        {
            return ed?.fr2_enum != null && ed.fr2_enum.values == modes;
        }
        
        internal float DrawDetailsTitleBarControls(Rect titleRect, float rightEdge, float leftStartX)
        {
            var tb = new FR2_TitleBarBuilder(titleRect, rightEdge, leftStartX);
            tb = tb.AddCsvButton(() => ExportPanelCSV(GetDetailDrawerSource()));
            return tb.X;
        }

        internal float DrawBookmarkTitleBarControls(Rect titleRect, float rightEdge, float leftStartX)
        {
            var tb = new FR2_TitleBarBuilder(titleRect, rightEdge, leftStartX);
            tb = tb.AddCsvButton(ExportBookmarkCSV);
            return tb.X;
        }

        internal float DrawAddressableTitleBarControls(Rect titleRect, float rightEdge, float leftStartX)
        {
            var vs = settings.assetView;
            ValidateGroupMode(ref vs.groupMode, FR2_RefDrawer.AddressableGroupModes);
            if (vs.sortModeED == null) vs.sortModeED = new FR2_EnumDrawer { tooltip = "Sort By" };
            if (vs.groupModeED == null || !GroupModesMatch(vs.groupModeED, FR2_RefDrawer.AddressableGroupModes))
            {
                vs.groupModeED = new FR2_EnumDrawer
                {
                    tooltip = "Group By",
                    fr2_enum = FR2_EnumDrawer.EnumInfo.GetSubset(FR2_RefDrawer.AddressableGroupModes)
                };
            }

            var tb = new FR2_TitleBarBuilder(titleRect, rightEdge, leftStartX);
            
            tb = tb.AddCsvButton(() => ExportPanelCSV(AddressableDrawer?.drawer))
                .AddDropdown(vs.sortModeED, ref vs.sortMode, v => { assetDrawers?.NotifySortChanged(); }, 65f)
                .AddDropdown(vs.groupModeED, ref vs.groupMode, v => { assetDrawers?.NotifyGroupModeChanged(); }, 100f)
                .AddToggle(ref vs.showFileSize, FR2_Icon.Filesize, v => { ApplyToAssetDrawers(d => d.showFileSize = v); assetDrawers?.NotifyDisplayChanged(); })
                .AddToggle(ref vs.showExtension, FR2_Icon.FileExtension, v => { ApplyToAssetDrawers(d => d.showExtension = v); assetDrawers?.NotifyDisplayChanged(); })
                .AddToggle(ref vs.showFullPath, FR2_Icon.FullPath, v => { ApplyToAssetConfigs(d => d.showFullPath = v); assetDrawers?.NotifyDisplayChanged(); });

            if (tb.Changed) { EditorUtility.SetDirty(this); WillRepaint = true; }
            return tb.X;
        }

        internal void DrawToolViewBar()
        {
            bool hasTree = isFocusingDuplicate || isFocusingUnused || isFocusingUsedInBuild;
            if (!hasTree) return;

            DrawToolViewBarContent(ConfigureUnusedToolBarLeft);
        }

        internal void DrawSplitBundleViewBar()
        {
            DrawToolViewBarContent(ConfigureSplitBundleToolBarLeft, 160f);
        }

        private FR2_TitleBarBuilder ConfigureUnusedToolBarLeft(FR2_TitleBarBuilder tb)
        {
            return tb.AddToggle(
                ref settings.recursiveUnusedScan,
                new GUIContent("Recursive", "Search unused assets recursively"),
                v => { RefUnUse.ResetUnusedAsset(v); RefreshUnusedHighlight(); })
                .AddToggle(
                ref settings.highlightUnusedInProject,
                new GUIContent("Highlight", "Highlight unused assets in the Project panel: red = unused, yellow = unused only if recursive"),
                v => RefreshUnusedHighlight());
        }

        internal void RefreshUnusedHighlight()
        {
            if (!settings.highlightUnusedInProject || !settings.toolMode || !isFocusingUnused || !FR2_Cache.isReady || RefUnUse.refs == null)
            {
                FR2_UnusedHighlight.Clear();
                return;
            }
            FR2_UnusedHighlight.Rebuild(RefUnUse.refs, RefUnUse.directlyUnused);
        }

        private FR2_TitleBarBuilder ConfigureSplitBundleToolBarLeft(FR2_TitleBarBuilder tb)
        {
            return tb.AddToggle(
                ref settings.separateNotShared,
                new GUIContent("Separate", "Separate non-shared assets by source"),
                v =>
                {
                    SplitBundle.separateNotShared = v;
                    SplitBundle.SetDirty();
                    SplitBundle.RefreshSort();
                });
        }

        private void DrawToolViewBarContent(Func<FR2_TitleBarBuilder, FR2_TitleBarBuilder> configureLeft, float leftInset = 0f)
        {
            var vs = settings.toolView;
            ValidateGroupMode(ref vs.groupMode, FR2_RefDrawer.ToolGroupModes);
            if (vs.sortModeED == null) vs.sortModeED = new FR2_EnumDrawer { tooltip = "Sort By" };
            if (vs.groupModeED == null)
            {
                vs.groupModeED = new FR2_EnumDrawer
                {
                    tooltip = "Group By",
                    fr2_enum = FR2_EnumDrawer.EnumInfo.GetSubset(FR2_RefDrawer.ToolGroupModes)
                };
            }

            bool filterPanelVisible = IsFilterPanelVisible();
            Rect barRect = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none, GUILayout.ExpandWidth(true), GUILayout.Height(20f));
            GUI2.Rect(barRect, Color.black, 0.2f);

            var mainRowRect = barRect;
            var tb = FR2_TitleBarBuilder.ForBar(mainRowRect);
            if (configureLeft != null) tb = configureLeft(tb);

            tb = AddFilterPanelToggles(tb)
                .AddCsvButton(ExportToolPanelCSV)
                .AddDropdown(vs.sortModeED, ref vs.sortMode, v => { NotifyAllToolSortChanged(); }, 65f)
                .AddDropdown(vs.groupModeED, ref vs.groupMode, v => { NotifyAllToolGroupModeChanged(); }, 100f)
                .AddToggle(ref vs.showFileSize, FR2_Icon.Filesize, v => { ApplyToToolDrawers(d => d.showFileSize = v); NotifyAllToolDisplayChanged(); })
                .AddToggle(ref vs.showExtension, FR2_Icon.FileExtension, v => { ApplyToToolDrawers(d => d.showExtension = v); NotifyAllToolDisplayChanged(); })
                .AddToggle(ref vs.showBundleName, FR2_Icon.AssetBundle, v => { ApplyToToolDrawers(d => d.showAssetBundleName = v); NotifyAllToolDisplayChanged(); })
                .AddToggle(ref vs.showFullPath, FR2_Icon.FullPath, v => { ApplyToToolConfigs(d => d.showFullPath = v); NotifyAllToolDisplayChanged(); });

            if (tb.Changed) { EditorUtility.SetDirty(this); WillRepaint = true; }

            if (!filterPanelVisible) return;
            if (!DrawToolScopeExpandedRow(Mathf.Max(position.width - leftInset - 8f, 200f))) return;

            MarkDirty();
            WillRepaint = true;
        }

        // The drawer whose items feed the type chips of the current tool tab (Duplicate filters on its own).
        private FR2_RefDrawer GetToolFilterDrawer()
        {
            if (isFocusingUnused) return RefUnUse;
            if (isFocusingUsedInBuild) return UsedInBuild?.Drawer;
            return SplitBundle?.Drawer;
        }

        private bool DrawToolScopeExpandedRow(float width)
        {
            FR2_RefDrawer drawer = GetToolFilterDrawer();
            return FR2_ScopeFilterPanel.DrawInLayout(
                width,
                drawer,
                settings.scopeRowExpanded,
                settings.filterRowExpanded,
                settings.typeRowExpanded,
                ref _toolbarSearchTerm,
                ref _toolbarCaseSensitive,
                OnToolbarSearchChanged,
                OnToolbarFilterChanged);
        }
        
        private void ApplyToAssetDrawers(Action<FR2_RefDrawer.AssetDrawingConfig> action)
        {
            assetDrawers?.ApplyToAssetConfigs(action);
        }
        
        private void ApplyToAssetConfigs(Action<FR2_RefDrawer.RefDrawerConfig> action)
        {
            assetDrawers?.ApplyToConfigs(action);
        }
        
        private void ApplyToSceneConfigs(Action<FR2_RefDrawer.RefDrawerConfig> action)
        {
            sceneDrawers?.ApplyToConfigs(action);
        }
        
        private void ApplyToToolDrawers(Action<FR2_RefDrawer.AssetDrawingConfig> action)
        {
            toolDrawers?.ApplyToAssetConfigs(action);
            if (UsedInBuild?.Drawer?.AssetConfig != null) action(UsedInBuild.Drawer.AssetConfig);
            if (SplitBundle?.Drawer?.AssetConfig != null) action(SplitBundle.Drawer.AssetConfig);
        }
        
        private void ApplyToToolConfigs(Action<FR2_RefDrawer.RefDrawerConfig> action)
        {
            toolDrawers?.ApplyToConfigs(action);
            if (UsedInBuild?.Drawer?.Config != null) action(UsedInBuild.Drawer.Config);
            if (SplitBundle?.Drawer?.Config != null) action(SplitBundle.Drawer.Config);
        }
        
        private void NotifyAllToolDisplayChanged()
        {
            toolDrawers?.NotifyDisplayChanged();
            UsedInBuild?.Drawer?.Config?.NotifyDisplayChanged();
            SplitBundle?.Drawer?.Config?.NotifyDisplayChanged();
        }
        
        private void NotifyAllToolSortChanged()
        {
            toolDrawers?.NotifySortChanged();
            UsedInBuild?.RefreshSort();
            Duplicated?.RefreshSort();
            SplitBundle?.RefreshSort();
        }
        
        private void NotifyAllToolGroupModeChanged()
        {
            toolDrawers?.NotifyGroupModeChanged();
            UsedInBuild?.SetDirty(); UsedInBuild?.RefreshSort();
            Duplicated?.SetDirty(); Duplicated?.RefreshSort();
            SplitBundle?.SetDirty(); SplitBundle?.RefreshSort();
        }

        private static void ValidateGroupMode(ref FR2_RefDrawer.GroupMode groupMode, FR2_RefDrawer.GroupMode[] validModes)
        {
            for (int i = 0; i < validModes.Length; i++)
            {
                if (validModes[i] == groupMode) return;
            }
            groupMode = validModes[0];
        }

        private bool IsFilterPanelVisible()
        {
            return settings.scopeRowExpanded || settings.filterRowExpanded || settings.typeRowExpanded;
        }

        private FR2_TitleBarBuilder AddFilterPanelToggles(FR2_TitleBarBuilder tb)
        {
            if (_scopeRowToggleContent == null) RefreshScopeRowToggleContent();

            FR2_RefDrawer filterDrawer = settings.toolMode ? GetToolFilterDrawer() : GetAssetDrawer();
            tb = tb.AddToggle(ref settings.scopeRowExpanded, _scopeRowToggleContent, v =>
            {
                EditorUtility.SetDirty(this);
                WillRepaint = true;
            }, filterDrawer?.HiddenByScopeCount ?? 0);
            tb = tb.AddToggle(ref settings.filterRowExpanded, FR2_Icon.SearchRow, v =>
            {
                EditorUtility.SetDirty(this);
                WillRepaint = true;
            }, filterDrawer?.HiddenBySearchCount ?? 0);
            return tb.AddToggle(ref settings.typeRowExpanded, FR2_Icon.TypeRow, v =>
            {
                EditorUtility.SetDirty(this);
                WillRepaint = true;
            }, filterDrawer?.HiddenByTypeCount ?? 0);
        }

        private float GetAssetScopeExpandedHeight(float panelWidth)
        {
            return FR2_ScopeFilterPanel.ComputeExpandedHeight(
                panelWidth,
                GetAssetDrawer(),
                settings.scopeRowExpanded,
                settings.filterRowExpanded,
                settings.typeRowExpanded);
        }

        private bool DrawScopeExpandedRow(Rect rect)
        {
            return FR2_ScopeFilterPanel.Draw(
                rect,
                GetAssetDrawer(),
                settings.scopeRowExpanded,
                settings.filterRowExpanded,
                settings.typeRowExpanded,
                ref _toolbarSearchTerm,
                ref _toolbarCaseSensitive,
                OnToolbarSearchChanged,
                OnToolbarFilterChanged);
        }

        private void OnToolbarSearchChanged()
        {
            ApplyToolbarSearchToDrawers();
            MarkAssetPanelDrawersDirty();
        }

        private void OnToolbarFilterChanged()
        {
            MarkAssetPanelDrawersDirty();
            RefreshScopeRowToggleContent();
        }

        private void RefreshScopeRowToggleContent()
        {
            int scopeCount = FR2_SettingExt.enabledScopeFolderCount;
            string scopeLabel = scopeCount == 0
                ? "Whole Project"
                : scopeCount == 1
                    ? TruncateScopeLabel(FR2_SettingExt.firstEnabledScopeFolder, 24)
                    : $"{scopeCount} folders";
            _scopeRowToggleContent = FR2_GUIContent.FromTexture(
                FR2_Icon.Folder.image,
                $"Scope: {scopeLabel}\nShow scope filter row");
        }

        private void ApplyToolbarSearchToDrawers()
        {
            assetDrawers?.ApplySearch(_toolbarSearchTerm, _toolbarCaseSensitive);
            toolDrawers?.ApplySearch(_toolbarSearchTerm, _toolbarCaseSensitive);
            if (UsedInBuild?.Drawer != null)
            {
                UsedInBuild.Drawer.searchTerm = _toolbarSearchTerm;
                UsedInBuild.Drawer.caseSensitive = _toolbarCaseSensitive;
            }
            if (SplitBundle?.Drawer != null)
            {
                SplitBundle.Drawer.searchTerm = _toolbarSearchTerm;
                SplitBundle.Drawer.caseSensitive = _toolbarCaseSensitive;
            }
            if (Duplicated != null)
            {
                Duplicated.searchTerm = _toolbarSearchTerm;
                Duplicated.caseSensitive = _toolbarCaseSensitive;
            }
        }

        private static string TruncateScopeLabel(string path, int maxChars)
        {
            if (string.IsNullOrEmpty(path) || path.Length <= maxChars) return path;
            return "..." + path.Substring(path.Length - maxChars + 3);
        }
    }
}