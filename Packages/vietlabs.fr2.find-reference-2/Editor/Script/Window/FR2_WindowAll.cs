using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static vietlabs.fr2.FR2_Scope;
using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    internal partial class FR2_WindowAll : FR2_WindowBase, IHasCustomMenu
    {
        internal const float ASSET_SELECTION_PAD_LEFT = 40f;
        internal const float SCENE_SELECTION_PAD_LEFT = 40f;
        internal const float BOOKMARK_SELECTION_PAD_LEFT = 24f;
        internal const float TOOL_SELECTION_PAD_LEFT = 44f;
        internal const float SELECTION_PANEL_PAD_LEFT = 6f;
        
        [SerializeField] internal PanelSettings settings = new PanelSettings();

        [MenuItem("Window/Find Reference 2")]
        private static void ShowWindow()
        {
            FR2_SettingExt.EnsureSettingsFile();
            var _window = CreateInstance<FR2_WindowAll>();
            _window.InitIfNeeded();
            FR2_Unity.SetWindowTitle(_window, "FR2");
            _window.Show();
        }

        /// <summary>
        /// Always opens an additional FR2 panel. Panels share one cache but each keeps its own tab,
        /// lock, tool mode and grouping, so several kinds of information can be visible at once.
        /// </summary>
        internal static void OpenAnotherPanel() => ShowWindow();

        /// <summary>Focuses the existing FR2 window or opens a new one.</summary>
        internal static FR2_WindowAll OpenOrFocus()
        {
            var open = Resources.FindObjectsOfTypeAll<FR2_WindowAll>();
            if (open.Length == 0)
            {
                ShowWindow();
                open = Resources.FindObjectsOfTypeAll<FR2_WindowAll>();
            }

            if (open.Length == 0) return null;
            open[0].Show();
            open[0].Focus();
            return open[0];
        }

        [NonSerialized] internal FR2_Bookmark bookmark;
        [NonSerialized] internal FR2_Selection selection;
        [NonSerialized] internal FR2_UsedInBuild UsedInBuild;
        [NonSerialized] internal FR2_DuplicateTree2 Duplicated;
        [NonSerialized] internal FR2_RefDrawer RefUnUse;
        [NonSerialized] internal FR2_MissingReference MissingReference;
        [NonSerialized] internal FR2_AssetOrganizer AssetOrganizer;
        [NonSerialized] internal FR2_DeleteEmptyFolder DeleteEmptyFolder;
        [NonSerialized] internal FR2_SplitBundleDrawer SplitBundle;

        [NonSerialized] internal FR2_RefDrawer UsesDrawer; // [Selected Assets] are [USING] (depends on / contains reference to) ---> those assets
        [NonSerialized] internal FR2_RefDrawer UsedByDrawer; // [Selected Assets] are [USED BY] <---- those assets 
        [NonSerialized] internal FR2_RefDrawer SceneToAssetDrawer; // [Selected GameObjects in current Scene] are [USING] ---> those assets
        [NonSerialized] internal FR2_AddressableDrawer AddressableDrawer;


        [NonSerialized] internal FR2_RefDrawer RefInScene; // [Selected Assets] are [USED BY] <---- those components in current Scene 
        [NonSerialized] internal FR2_RefDrawer SceneUsesDrawer; // [Selected GameObjects] are [USING] ---> those components / GameObjects in current scene
        [NonSerialized] internal FR2_RefDrawer RefSceneInScene; // [Selected GameObjects] are [USED BY] <---- those components / GameObjects in current scene
        
        [NonSerialized] internal FR2_SmartLock smartLock = new FR2_SmartLock();
        [NonSerialized] private FR2_NavigationHistory navigationHistory = new FR2_NavigationHistory();
        
        [NonSerialized] internal FR2_DrawerGroup assetDrawers;
        [NonSerialized] internal FR2_DrawerGroup sceneDrawers;
        [NonSerialized] internal FR2_DrawerGroup toolDrawers;

        [NonSerialized] private string _toolbarSearchTerm = string.Empty;
        [NonSerialized] private bool _toolbarCaseSensitive;
        [NonSerialized] private GUIContent _scopeRowToggleContent;

        internal static float ScopeExpandedRowHeight => EditorStyles.toolbar.fixedHeight * 3f;

        // FR2_Theme singleton provides centralized UI constants
        [NonSerialized] internal FR2_Theme theme;

        // Simple flag to track selection sync status for UI highlighting
        [NonSerialized] internal bool isSelectionOutOfSync;
        
        
        // Cached contextual messages for drawers
        [NonSerialized] private string cachedUsesMessage;
        [NonSerialized] private string cachedUsedByMessage;
        [NonSerialized] private string cachedSceneToAssetMessage;
        [NonSerialized] private string cachedRefInSceneMessage;
        [NonSerialized] private string cachedRefSceneInSceneMessage;
        [NonSerialized] private string cachedSceneUsesMessage;
        [NonSerialized] private UnityObject[] lastCachedSelection;

        public void Reload()
        {
            InitializeComponents();
        }

        private GUIContent GetScenePanelTitle()
        {
            string titleText = "Scene";
            string tooltip = "Scene references";

            // Check scene status for title text modifications
            if (FR2_SceneCache.Api != null)
            {
                switch (FR2_SceneCache.Api.Status)
                {
                    case SceneCacheStatus.Scanning:
                        int cur = FR2_SceneCache.Api.current;
                        int total = FR2_SceneCache.Api.total;
                        if (total > 0)
                        {
                            titleText += $" (scanning {cur}/{total})";
                            tooltip = $"Currently scanning scene objects: {cur} of {total}";
                        }
                        else
                        {
                            titleText += " (scanning...)";
                            tooltip = "Currently scanning scene objects";
                        }
                        break;
                    case SceneCacheStatus.None:
                        titleText += " (not ready)";
                        tooltip = "Scene cache is not initialized";
                        break;
                    case SceneCacheStatus.Changed:
                        tooltip = "Scene changed - results might be incomplete";
                        break;
                    case SceneCacheStatus.Ready:
                        tooltip = "Scene cache ready";
                        break;
                }
            }

            return FR2_GUIContent.From(titleText, FR2_Icon.Scene.image, tooltip);
        }

        private GUIContent GetAssetPanelTitle()
        {
            string titleText = "Assets";
            string tooltip = "Asset references";

            // Check asset status for title text modifications
            
            if (AwaitingCacheLoad)
            {
                titleText += " (not loaded)";
                tooltip = "The FR2 cache waits for you to load it";
            }
            else if (!FR2_Cache.hasCache)
            {
                titleText += " (needs scan)";
                tooltip = "Run the first project scan to see asset references";
            }
            else if (!FR2_Cache.isReady)
            {
                titleText += " (processing...)";
                tooltip = $"Processing assets: {(FR2_Cache.refreshProgress * 100):F0}%";
            }
            else if (FR2_Cache.hasTrackedDirtyAsset)
            {
                tooltip = "Assets changed - cache needs refresh";
            }
            else
            {
                tooltip = "Asset cache ready";
            }
            
            return FR2_GUIContent.From(titleText, FR2_Icon.Asset.image, tooltip);
        }

        
        private bool ScenePanelHasContent()
        {
            if (!FR2_SceneCache.hasCache) return false;
            
            FR2_RefDrawer drawer = isFocusingUses
                ? IsSelectingAssets ? null : SceneUsesDrawer
                : IsSelectingAssets ? RefInScene : RefSceneInScene;
                
            return drawer != null && drawer.HasContent;
        }
        
        private bool AssetPanelHasContent()
        {
            if (!FR2_Cache.isReady) return false;
            
            FR2_RefDrawer drawer = GetAssetDrawer();
            return drawer != null && drawer.HasContent;
        }
        
        private bool BookmarkPanelHasContent()
        {
            return bookmark != null && FR2_Bookmark.Count > 0;
        }

        private bool IsScenePanelDirty()
        {
            if (FR2_SceneCache.Api == null) return false;
            
            // Show yellow title for various scene issues
            return FR2_SceneCache.Api.Status == SceneCacheStatus.Changed ||
                   FR2_SceneCache.Api.Status == SceneCacheStatus.None ||
                   FR2_SceneCache.Api.Status == SceneCacheStatus.Scanning;
        }

        private bool IsAssetPanelDirty()
        {
            return !FR2_Cache.isReady || FR2_Cache.hasTrackedDirtyAsset;
        }

        private bool IsScenePanelManualTitleHint()
        {
            if (IsScenePanelDirty()) return false;
            var mode = FR2_SettingExt.sceneRefreshMode;
            return mode == FR2_SceneRefreshMode.Manual || mode == FR2_SceneRefreshMode.Off;
        }

        private bool IsAssetPanelManualTitleHint()
        {
            if (IsAssetPanelDirty()) return false;
            return !FR2_SettingExt.IsAssetChangeTrackingEnabled;
        }
        
        [NonSerialized] private bool _isLocked;
        protected bool lockSelection => _isLocked;
        
        internal void LockSelection()
        {
            _isLocked = true;
            WillRepaint = true;
        }

        internal void ToggleLock()
        {
            _isLocked = !_isLocked;
            if (!_isLocked)
            {
                selection.SyncFromGlobalSelection();
                if (FR2_Cache.isReady) RefreshFR2View();
            }
            WillRepaint = true;
        }

        // Helper properties to access unified selection manager
        private bool IsSelectingAssets => selection?.isSelectingAsset ?? false;
        private bool IsSelectingSceneObjects => selection?.isSelectingSceneObject ?? false;
        
        private void RefreshContextualMessages()
        {
            var currentSelection = GetFR2Selection();
            
            if (lastCachedSelection != null && AreSelectionsEqual(lastCachedSelection, currentSelection))
            {
                return;
            }
            
            lastCachedSelection = currentSelection;
            ClearSceneMessages();

            if (UsesDrawer.IsEmpty) cachedUsesMessage = FR2_ContextualMessageBuilder.Generate(currentSelection, "USING");
            if (UsedByDrawer.IsEmpty) cachedUsedByMessage = FR2_ContextualMessageBuilder.Generate(currentSelection, "USED BY");
        }

        // Scene drawers build their empty-state message on first draw; it is dropped whenever the selection changes.
        private string CachedSelectionMessage(ref string cache, string action, string suffix) =>
            cache ??= FR2_ContextualMessageBuilder.Generate(GetFR2Selection(), action, suffix);

        private void ClearSceneMessages()
        {
            cachedSceneToAssetMessage = null;
            cachedRefInSceneMessage = null;
            cachedRefSceneInSceneMessage = null;
            cachedSceneUsesMessage = null;
        }

        private void ClearAllCachedUIElements()
        {
            // Clear cached contextual messages
            cachedUsesMessage = null;
            cachedUsedByMessage = null;
            ClearSceneMessages();
            lastCachedSelection = null;
        }
        
        private static readonly HashSet<UnityObject> _selCompareSet = new HashSet<UnityObject>();
        
        private static bool AreSelectionsEqual(UnityObject[] selection1, UnityObject[] selection2)
        {
            if (selection1 == null && selection2 == null) return true;
            if (selection1 == null || selection2 == null) return false;
            if (selection1.Length != selection2.Length) return false;

            _selCompareSet.Clear();
            for (int i = 0; i < selection1.Length; i++)
                _selCompareSet.Add(selection1[i]);

            for (int i = 0; i < selection2.Length; i++)
            {
                if (!_selCompareSet.Contains(selection2[i])) return false;
            }
            return true;
        }

        private void OnEnable()
        {
            FR2_SettingExt.EnsureSettingsFile();
            FR2_WindowRegistry.Register(this);
            FR2_Unity.SetWindowTitle(this, "FR2");
            FR2_Unity.RefreshEditorStatus();
            wantsMouseMove = true;

            // Initialize theme based on current Unity skin (needed because it's NonSerialized)
            theme = EditorGUIUtility.isProSkin ? FR2_Theme.Dark : FR2_Theme.Light;

            InitIfNeeded();
            if (_onSettingChangedHandler == null)
                InitializeSelectionManager();

            RegisterSceneCacheCallbacks();
            FR2_Cache.onReady -= OnAssetCacheReady;
            FR2_Cache.onReady += OnAssetCacheReady;
            UpdateSceneCacheAutoRefresh();
            Repaint();
        }

        private void OnDisable()
        {
            if (_delayedInitialSelectionSync != null)
            {
                FR2_Defer.Cancel(_delayedInitialSelectionSync);
                _delayedInitialSelectionSync = null;
            }

            FR2_UnusedHighlight.Clear();
            FR2_WindowRegistry.Unregister(this);
            FR2_Cache.onReady -= OnAssetCacheReady;
            FR2_Cache.onReady -= RefreshActiveTab;
            FR2_Cache.onReady -= RefreshFR2View;
            FR2_SceneCache.onReady -= OnSceneCacheReady;
            FR2_SceneCache.onReset -= OnSceneCacheReset;
            UnregisterSelectionManager();
        }
        
        private void OnFocus()
        {
            FR2_Unity.RefreshEditorStatus();
            FR2_EditorLifecycle.OnPanelFocus();
        }

        private void RegisterSceneCacheCallbacks()
        {
            FR2_SceneCache.onReady -= OnSceneCacheReady;
            FR2_SceneCache.onReady += OnSceneCacheReady;
            FR2_SceneCache.onReset -= OnSceneCacheReset;
            FR2_SceneCache.onReset += OnSceneCacheReset;
        }

        // Leaving Play mode restores the scene and destroys the objects the scene rows point at;
        // the rows come back from OnSceneCacheReady once the cache is ready again.
        private void OnSceneCacheReset()
        {
            SceneUsesDrawer?.SetRefs(new Dictionary<string, FR2_Ref>());
            RefSceneInScene?.SetRefs(new Dictionary<string, FR2_Ref>());
            RefInScene?.SetRefs(new Dictionary<string, FR2_Ref>());
            ClearSceneMessages();
            lastCachedSelection = null;
            Repaint();
        }

        private void OnSceneCacheReady()
        {
            WillRepaint = true;
            lastCachedSelection = null;

            if (selection != null && selection.Count > 0 && FR2_Cache.isReady)
                RefreshFR2View();

            Repaint();
        }

        private void OnAssetCacheReady()
        {
            WillRepaint = true;
            ClearAllCachedUIElements();
            AddressableDrawer?.SetDirty();

            if (selection != null && FR2_OperationGate.Policy.allowSelectionTracking)
            {
                selection.SyncFromGlobalSelection();
                isSelectionOutOfSync = false;
            }

            RefreshFR2View();
            if (isFocusingAddressable) AddressableDrawer?.RefreshView();
            Repaint();
        }



        private void DrawThirdPartyNotification()
        {
            if (FR2_ThirdPartyDetector.pendingDetection == null) return;
            using (FR2_Scope.HzLayout())
            {
                EditorGUILayout.HelpBox(FR2_ThirdPartyDetector.pendingDetectionMessage, MessageType.Info);
                if (GUILayout.Button("Exclude All", GUILayout.Width(80f)))
                {
                    FR2_ThirdPartyDetector.AcceptPendingDetection();
                    FR2_Cache.IncrementalRefresh();
                }
                if (GUILayout.Button("Dismiss", GUILayout.Width(60f)))
                {
                    FR2_ThirdPartyDetector.DismissPendingDetection();
                }
            }
        }

        private void UpdateSceneCacheAutoRefresh()
        {
            UpdateSceneCacheAutoRefreshStatic();
        }

        internal static void UpdateSceneCacheAutoRefreshStatic()
        {
            if (FR2_SceneCache.Api != null)
                FR2_SceneCache.Api.AutoRefresh = FR2_SettingExt.isSceneAutoRefreshEnabled;
        }

        protected void InitIfNeeded()
        {
            if (UsesDrawer != null) return;
            InitializeComponents();
            RefreshScopeRowToggleContent();
        }

        private void UnlockAndSyncSelection()
        {
            selection.SyncFromGlobalSelection();
            isSelectionOutOfSync = false;
        }
        
        private bool isScenePanelVisible
        {
            get
            {
                if (FR2_SettingExt.sceneRefreshMode == FR2_SceneRefreshMode.Off) return false;
                if (isFocusingAddressable) return false;

                if (IsSelectingAssets && isFocusingUses) return false;
                if (!IsSelectingAssets && isFocusingUsedBy) return true;

                return settings.scene;
            }
        }
        
        private bool isAssetPanelVisible
        {
            get
            {
                if (isFocusingAddressable) return false;

                if (IsSelectingAssets && isFocusingUses) return true;
                if (!IsSelectingAssets && isFocusingUsedBy) return false;

                return settings.asset;
            }
        }


        [NonSerialized] public FR2_SplitView sp1; // container : Selection / sp2 / Bookmark 
        [NonSerialized] public FR2_SplitView sp2; // Scene / Assets
        
        [NonSerialized] private FR2_TabView tabs;
        [NonSerialized] private FR2_TabView toolTabs;
        private void DrawScene(Rect rect)
        {
            DrawScenePanel(rect);
        }
    
        private void DrawAsset(Rect rect)
        {
            DrawAssetPanel(rect);
        }

        private void DrawSelectionPanel(Rect rect)
        {
            if (selection == null) return;
            
            if (_selectionTooLarge)
            {
                int totalCount = FR2_SelectionManager.TryGetActive(out var manager) ? manager.TotalCount : 0;
                int maxCount = FR2_SettingExt.maxSelectionCount;
                string message = $"Selection too large ({totalCount} items). Inspection skipped.\nMax allowed: {maxCount} (Edit > Project Settings > Find Reference 2)";
                
                Rect msgRect = rect;
                msgRect.x += 4f;
                msgRect.width -= 8f;
                rect.yMin += GUI2.HelpBoxFit(msgRect, message, MessageType.Info) + 4f;
            }
            
            selection.Draw(rect);
        }

        private void DrawDetailsPanel(Rect rect)
        {
            var drawer = GetDetailDrawerSource();
            if (drawer != null)
            {
                drawer.DrawDetails(rect);
            }
            else
            {
                GUI2.HelpBoxFit(rect, "No details available - select an item in the main panel to see details", MessageType.Info);
            }
        }

        private FR2_RefDrawer GetDetailDrawerSource()
        {
            if (isFocusingAddressable) return AddressableDrawer?.drawer;
            if (isFocusingUses)
            {
                return IsSelectingAssets ? UsesDrawer : SceneToAssetDrawer;
            }
            else if (isFocusingUsedBy)
            {
                return IsSelectingAssets ? UsedByDrawer : RefSceneInScene;
            }
            return null;
        }

        protected override void OnGUI()
        {
            OnGUI2();
        }




        public bool isFocusingUses => tabs?.IsFocusing(0) ?? false;
        public bool isFocusingUsedBy => tabs?.IsFocusing(1) ?? false;
        public bool isFocusingAddressable => tabs?.IsFocusing(2) ?? false;

        // 
        public bool isFocusingDuplicate => toolTabs?.IsFocusing(0) ?? false;
        public bool isFocusingGUIDs => toolTabs?.IsFocusing(1) ?? false;
        public bool isFocusingUnused => toolTabs?.IsFocusing(2) ?? false;
        public bool isFocusingUsedInBuild => toolTabs?.IsFocusing(3) ?? false;
        public bool isFocusingOthers => toolTabs?.IsFocusing(4) ?? false;
        public bool isFocusingSplitBundle => isFocusingOthers && settings.othersTabIndex == OthersTabSplitBundle;

        private static readonly HashSet<FR2_RefDrawer.GroupMode> allowedToolModes = new HashSet<FR2_RefDrawer.GroupMode>(FR2_RefDrawer.ToolGroupModes);

        private void OnTabChange()
        {
            if (deleteUnused != null) deleteUnused.hasConfirm = false;
            if (UsedInBuild != null) UsedInBuild.SetDirty();

            if (isFocusingAddressable)
            {
                ValidateGroupMode(ref settings.assetView.groupMode, FR2_RefDrawer.AddressableGroupModes);
                AddressableDrawer?.RefreshView();
            }

            // Fix: Refresh panel visibility when switching between Uses/Used By tabs
            RefreshPanelVisible();
        }


        private void DrawPanelToggles(Rect bar)
        {
            var rect = bar;
            rect.width = theme.IconButtonSize;

            var sceneOff = ScenePanelHasContent() ? ToolbarButtonState.Warning : ToolbarButtonState.Normal;
            if (FR2_SettingExt.sceneRefreshMode != FR2_SceneRefreshMode.Off
                && FR2_ToolbarButton.Toggle(rect, ref settings.scene, FR2_GUIContent.FromTexture(FR2_Icon.Scene.image, "Show / Hide Scene References"), sceneOff))
            {
                if (!settings.asset && !settings.scene)
                {
                    settings.asset = true;
                    sp2.SetSplitVisible(1, settings.asset);
                }

                RefreshPanelVisible();
                Repaint();
            }

            rect.x += rect.width;
            var assetOff = AssetPanelHasContent() ? ToolbarButtonState.Warning : ToolbarButtonState.Normal;
            if (FR2_ToolbarButton.Toggle(rect, ref settings.asset, FR2_GUIContent.FromTexture(FR2_Icon.Asset.image, "Show / Hide Asset References"), assetOff))
            {
                if (!settings.asset && !settings.scene)
                {
                    settings.scene = true;
                    sp2.SetSplitVisible(0, settings.scene);
                }

                RefreshPanelVisible();
                Repaint();
            }

            rect.x += rect.width;
            if (FR2_ToolbarButton.Toggle(rect, ref settings.details, FR2_GUIContent.FromTexture(FR2_Icon.Details.image, "Show / Hide Details")))
            {
                sp1.SetSplitVisible(2, settings.details);
                Repaint();
            }
        }

        protected bool DrawFooter()
        {
            float h = theme.IconButtonSize;
            var bottomBar = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none, GUILayout.Height(h), GUILayout.ExpandWidth(true));
            if (!settings.toolMode) DrawPanelToggles(bottomBar);
            bottomBar = bottomBar.LPad(theme.FooterButtonsOffset);

            var (toolRect, rest) = bottomBar.ExtractRight(theme.IconButtonSize);
            bool wasToolMode = settings.toolMode;
            DrawButton(toolRect, ref settings.toolMode, FR2_Icon.CustomTool);
            if (wasToolMode != settings.toolMode) RefreshUnusedHighlight();

            var (settingsRect, _) = rest.ExtractRight(theme.IconButtonSize);
            if (FR2_ToolbarButton.Button(settingsRect, FR2_GUIContent.FromTexture(FR2_Icon.Setting.image, "Open Project Settings")))
                FR2_ProjectSettingsProvider.Open();

            return false;
        }




        // Save status to temp variable so the result will be consistent between Layout & Repaint
        internal static int delayRepaint;
        private static bool checkDrawImportResult;
        private static bool checkDrawImportNoCache;


        private void OnGUI2()
        {
            if (Event.current.type == EventType.Layout) FR2_Unity.RefreshEditorStatus();
            if (EditorApplication.isCompiling)
            {
                EditorGUILayout.HelpBox("Compiling scripts, please wait!", MessageType.Warning);
                Repaint();
                return;
            }
            
            if (FR2_SettingExt.disable)
            {
                DrawEnable();
                return;
            }
            
#if FR2_DEV
            GUILayout.BeginHorizontal();
            {
                EditorGUILayout.ObjectField(FR2_Cache._inst, typeof(FR2_Cache), false);
                EditorGUILayout.EnumPopup(FR2_Cache.status);
            }
            GUILayout.EndHorizontal();
#endif
            if (EditorApplication.isUpdating)
            {
                EditorGUILayout.HelpBox("Importing assets, please wait!", MessageType.Warning);
                Repaint();
                return;
            }

            if (FR2_Cache.status == FR2_Status.None && !AwaitingCacheLoad)
            {
                FR2_Cache.EnsureBootstrapAtNone();
                FR2_Cache.TryStartBootstrap();
                EditorGUILayout.HelpBox("Initializing FR2 cache, please wait...", MessageType.Info);
                Repaint();
                return;
            }
            if (FR2_Cache._inst == null && FR2_Cache.cacheStatus >= FR2_CacheStatus.Found)
            {
                FR2_LOG.LogWarning("Did you just deleted the FR2_Cache.asset?");
                if (Event.current.type == EventType.Layout)
                    FR2_Defer.Once(FR2_Cache.Initialize);
                EditorGUILayout.HelpBox("FR2 Cache missing, reinitializing...", MessageType.Warning);
                return;
            }
            
            if (sp1 == null) InitPanes();
            
            if (Event.current.type == EventType.MouseMove || Event.current.type == EventType.ScrollWheel || Event.current.type == EventType.MouseLeaveWindow || Event.current.type == EventType.MouseEnterWindow)
            {
                WillRepaint = true;
                bool over = Event.current.type != EventType.MouseLeaveWindow;
                if (FR2_WindowRegistry.IsPointerOverPanel != over)
                {
                    FR2_WindowRegistry.SetPointerOverPanel(over);
                    FR2_EditorLifecycle.OnPanelPointerActivity();
                }
            }
            
            UpdateSceneCacheAutoRefresh();
            DrawThirdPartyNotification();

            if (!FR2_CacheHelper.inited) FR2_CacheHelper.InitHelper();
            
            var result = CheckDrawImport();
            if (Event.current.type == EventType.Layout)
            {
                checkDrawImportResult = result;
                checkDrawImportNoCache = result && !FR2_Cache.isReady;
            }

            if (!checkDrawImportResult) return;

            if (settings.toolMode)
            {
                if (!FR2_SettingExt.hideToolsWarning)
                {
                    using (FR2_Scope.HzLayout())
                    {
                        EditorGUILayout.HelpBox(FR2_GUIContent.From(
                            "Tools are POWERFUL & DANGEROUS! Only use if you know what you are doing!!!",
                            FR2_Icon.Warning.image));
                        if (GUILayout.Button("  x", EditorStyles.label, theme.CloseButtonWidth, theme.WarningCloseButtonHeight))
                            FR2_SettingExt.hideToolsWarning = true;
                    }
                }

                DrawGitWarningPanel();

                toolTabs.DrawLayout();
                if (checkDrawImportNoCache && ToolNeedsCache)
                {
                    DrawToolNeedsCache("This tool needs the FR2 cache. Run the one-time project scan above.");
                    GUILayout.FlexibleSpace();
                }
                else
                {
                    DrawToolViewBar();
                    DrawTools();
                }
            }
            else
            {
                DrawGitWarningPanel();

                tabs.DrawLayout();
                sp1.DrawLayout();
            }

            DrawFooter();

            if (!WillRepaint) return;
            WillRepaint = false;
            Repaint();
        }
    }
}