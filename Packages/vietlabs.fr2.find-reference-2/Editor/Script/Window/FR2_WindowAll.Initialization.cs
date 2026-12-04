using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static vietlabs.fr2.FR2_Scope;
using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    internal partial class FR2_WindowAll
    {
        private void InitializeComponents()
        {
            
            // Initialize UI components first to ensure selection exists before selection manager events
            InitializeUIComponents();
            InitializeNavigationHistory();
            InitializeDrawers();
            InitializeTools();
            InitializeDrawerProperties();
            
            InitTabs();
            InitPanes();
            
            // Initialize selection manager AFTER everything else is ready
            InitializeSelectionManager();
            
            if (FR2_Cache.isReady)
            {
                RefreshActiveTab();
                RefreshFR2View();
            }
            else
            {
                // Debug.LogWarning("FR2 is not Ready just yet!");    
                FR2_Cache.onReady -= RefreshActiveTab;
                FR2_Cache.onReady += RefreshActiveTab;
                FR2_Cache.onReady -= RefreshFR2View;
                FR2_Cache.onReady += RefreshFR2View;
            }
            
            Repaint();
        }

        void RefreshActiveTab()
        {
            if (tabs == null || toolTabs == null)
            {
                return;
            }
            
            if (settings.toolMode)
            {
                toolTabs.onTabChange?.Invoke();
            }
            else
            {
                tabs.onTabChange?.Invoke();
            }
            
            // If selection was out of sync due to cache not being ready, sync now
            if (isSelectionOutOfSync && selection != null && FR2_OperationGate.Policy.allowSelectionTracking)
            {
                selection.SyncFromGlobalSelection();
                RefreshFR2View();
                isSelectionOutOfSync = false;
            }
        }
        

        private void InitializeNavigationHistory()
        {
            if (navigationHistory == null) navigationHistory = new FR2_NavigationHistory();
            navigationHistory.SetWindow(this);
        }

        private Action<SelectionChangedEvent> _onSelectionChangedHandler;
        private Action<SettingChangedEvent> _onSettingChangedHandler;
        private Action<IgnoreChangedEvent> _onIgnoreChangedHandler;
        private System.Action _delayedInitialSelectionSync;

        private void InitializeSelectionManager()
        {
            UnregisterSelectionManager();
            _onSelectionChangedHandler = _ => OnSelectionManagerChanged();
            _onSettingChangedHandler = e => OnSettingsChanged(e.key);
            _onIgnoreChangedHandler = _ => OnSettingsChanged(null);
            FR2_Event.AddGlobalListener(_onSelectionChangedHandler);
            FR2_Event.AddGlobalListener(_onSettingChangedHandler);
            FR2_Event.AddGlobalListener(_onIgnoreChangedHandler);
        }

        private void UnregisterSelectionManager()
        {
            if (_onSelectionChangedHandler != null)
            {
                FR2_Event.RemoveGlobalListener(_onSelectionChangedHandler);
                _onSelectionChangedHandler = null;
            }
            if (_onSettingChangedHandler != null)
            {
                FR2_Event.RemoveGlobalListener(_onSettingChangedHandler);
                _onSettingChangedHandler = null;
            }
            if (_onIgnoreChangedHandler != null)
            {
                FR2_Event.RemoveGlobalListener(_onIgnoreChangedHandler);
                _onIgnoreChangedHandler = null;
            }
        }

        private void OnSettingsChanged(string settingKey)
        {
            if (UsesDrawer == null) return;

            if (settingKey == SettingKeys.SceneRefreshMode)
                RefreshPanelVisible();

            if (settingKey == SettingKeys.ScopeFolder || settingKey == null)
                RefreshScopeRowToggleContent();

            if (settingKey == SettingKeys.ScopeFolder
                || settingKey == SettingKeys.TypeFilter
                || settingKey == SettingKeys.HidePackagesAndBuiltIn)
            {
                MarkAssetPanelDrawersDirty();
            }
            else
            {
                MarkDirty();
            }
            Repaint();
        }

        private void InitializeDrawers()
        {
            UsesDrawer = FR2_DrawerFactory.CreateAssetDrawer(this,
                "[Selected Assets] are not [USING] (depends on / contains reference to) any other assets!",
                () => cachedUsesMessage);

            UsedByDrawer = FR2_DrawerFactory.CreateAssetDrawer(this,
                "[Selected Assets] are not [USED BY] any other assets!",
                () => cachedUsedByMessage,
                () => !isFocusingUsedBy);

            SceneToAssetDrawer = FR2_DrawerFactory.CreateAssetDrawer(this,
                "[Selected GameObjects] are not [USING] any assets!",
                () => CachedSelectionMessage(ref cachedSceneToAssetMessage, "USING", " any assets"));

            AddressableDrawer = new FR2_AddressableDrawer(this, () => settings.assetView.sortMode, () => settings.assetView.groupMode);
            Duplicated = new FR2_DuplicateTree2(this, () => settings.toolView.sortMode, () => settings.toolView.groupMode);

            RefInScene = FR2_DrawerFactory.CreateSceneDrawer(this, settings.sceneUsedByView,
                "[Selected Assets] are not [USED BY] any GameObjects in current scene!",
                () => CachedSelectionMessage(ref cachedRefInSceneMessage, "USED BY", " any GameObjects in current scene"));

            RefSceneInScene = FR2_DrawerFactory.CreateSceneDrawer(this, settings.sceneUsedByView,
                "[Selected GameObjects] are not [USED BY] any GameObjects in current scene!",
                () => CachedSelectionMessage(ref cachedRefSceneInSceneMessage, "USED BY", " any other GameObjects"));

            SceneUsesDrawer = FR2_DrawerFactory.CreateSceneDrawer(this, settings.sceneUsesView,
                "[Selected GameObjects] are not [USING] any GameObjects in current scene!",
                () => CachedSelectionMessage(ref cachedSceneUsesMessage, "USING", " any other objects"));

            RefUnUse = FR2_DrawerFactory.CreateToolDrawer(this,
                "Wow! No unused assets found!",
                () => !isFocusingUnused);

            assetDrawers = new FR2_DrawerGroup(UsesDrawer, UsedByDrawer, SceneToAssetDrawer, AddressableDrawer.drawer);
            sceneDrawers = new FR2_DrawerGroup(RefInScene, SceneUsesDrawer, RefSceneInScene);
            toolDrawers = new FR2_DrawerGroup(RefUnUse);
        }

        private void InitializeTools()
        {
            UsedInBuild = new FR2_UsedInBuild(this, () => settings.toolView.sortMode, () => settings.toolView.groupMode);
            MissingReference = new FR2_MissingReference(this, () => settings.toolView.sortMode, () => settings.toolView.groupMode);
            AssetOrganizer = new FR2_AssetOrganizer(this, () => settings.toolView.sortMode, () => settings.toolView.groupMode);
            DeleteEmptyFolder = new FR2_DeleteEmptyFolder(this, () => settings.toolView.sortMode, () => settings.toolView.groupMode);
            SplitBundle = new FR2_SplitBundleDrawer(this, () => settings.toolView.sortMode, () => settings.toolView.groupMode);
            SplitBundle.separateNotShared = settings.separateNotShared;
        }

        private void InitializeUIComponents()
        {
            selection = new FR2_Selection(this, () => settings.assetView.sortMode, () => settings.assetView.groupMode);
            selection.OnSelectionChanged -= OnLocalSelectionChanged;
            selection.OnSelectionChanged += OnLocalSelectionChanged;
            bookmark = new FR2_Bookmark(this, () => settings.assetView.sortMode, () => FR2_RefDrawer.GroupMode.None);
            
            // Setup bookmark cache invalidation callback - each drawer will invalidate its own cache
            FR2_Event.AddGlobalListener<BookmarkChangedEvent>(_ => {
                assetDrawers?.InvalidateGroupCache();
                sceneDrawers?.InvalidateGroupCache();
                toolDrawers?.InvalidateGroupCache();
            });
            
            _delayedInitialSelectionSync = RunDelayedInitialSelectionSync;
            FR2_Defer.Once(_delayedInitialSelectionSync);
        }

        private void RunDelayedInitialSelectionSync()
        {
            if (selection == null) return;
            if (!FR2_Cache.isReady) return;
            if (!FR2_OperationGate.Policy.allowSelectionTracking) return;
            if (!FR2_WindowRegistry.IsOpen) return;

            selection.SyncFromGlobalSelection();
            isSelectionOutOfSync = false;
            RefreshFR2View();
        }

        private void OnLocalSelectionChanged()
        {
            // When local selection changes (user interacts with selection panel), 
            // refresh the Uses/Used By tabs to reflect the current selection
            if (selection != null)
            {
                // Debug.Log($"OnLocalSelectionChanged - Count: {selection.Count}, IsSelectingAsset: {selection.isSelectingAsset}, GuidCount: {selection.guidSet.Count}");
                RefreshFR2View();
            }
        }

        private void InitializeDrawerProperties()
        {
            this.CacheAllDrawers();
        }

        private void RefreshSelectedAssets()
        {
            if (!FR2_Cache.isReady) return;

            var guidsToRefresh = new HashSet<string>();

            var selectedGuids = selection?.guidSet;
            if (selectedGuids != null)
            {
                foreach (string guid in selectedGuids)
                    guidsToRefresh.Add(guid);
            }

            CollectAssetGuidsFromDrawer(GetAssetDrawer(), guidsToRefresh);
            if (guidsToRefresh.Count == 0) return;

            foreach (string guid in guidsToRefresh)
                RefreshCachedAsset(guid);

            FR2_Cache.IncrementalRefresh(force: true);
            GetAssetDrawer()?.SetDirty();
            WillRepaint = true;
        }

        private static void CollectAssetGuidsFromDrawer(FR2_RefDrawer drawer, HashSet<string> guids)
        {
            if (drawer?.refs == null) return;

            foreach (KeyValuePair<string, FR2_Ref> kvp in drawer.refs)
            {
                FR2_Ref rf = kvp.Value;
                if (rf == null || rf.isSceneRef) continue;

                string guid = rf.asset?.guid;
                if (string.IsNullOrEmpty(guid)) guid = kvp.Key;
                if (!string.IsNullOrEmpty(guid)) guids.Add(guid);
            }
        }

        private void RefreshAddressables()
        {
            FR2_Addressable.Scan();

            if (!FR2_Cache.isReady)
            {
                AddressableDrawer?.RefreshView();
                WillRepaint = true;
                return;
            }

            Dictionary<string, FR2_Addressable.AddressInfo> addresses = FR2_Addressable.GetAddresses();
            if (addresses != null)
            {
                foreach (KeyValuePair<string, FR2_Addressable.AddressInfo> kvp in addresses)
                {
                    foreach (string guid in kvp.Value.assetGUIDs)
                        RefreshCachedAsset(guid);
                    foreach (string guid in kvp.Value.childGUIDs)
                        RefreshCachedAsset(guid);
                }

                FR2_Cache.IncrementalRefresh(force: true);
            }

            AddressableDrawer?.SetDirty();
            AddressableDrawer?.RefreshView();
            WillRepaint = true;
        }

        private static void RefreshCachedAsset(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return;

            if (!FR2_Cache._map.ContainsKey(guid))
            {
                FR2_Cache.GetAsset(guid, true);
            }
            else
            {
                var asset = FR2_Cache._map[guid];
                if (asset != null) asset.LoadFileInfo();
                FR2_Cache.RefreshAsset(guid, true);
            }
        }

        private void InitPanes()
        {
            sp2 = new FR2_SplitView(this)
            {
                isHorz = false,
                splits = new List<FR2_SplitView.Info>
                {
                    new FR2_SplitView.Info
                    {
                        title = new GUIContent("Scene", FR2_Icon.Scene.image),
                        draw = DrawScene,
                        visible = settings.scene && FR2_SettingExt.sceneRefreshMode != FR2_SceneRefreshMode.Off,
                        sizePolicy = FR2_SplitView.Info.SizePolicy.Flexible,
                        minPixel = 100f,
                        GetDynamicTitle = GetScenePanelTitle,
                        GetDrawerDirtyState = IsScenePanelDirty,
                        GetManualModeTitleHint = IsScenePanelManualTitleHint,
                        OnRefresh = () => FR2_SceneCache.Api?.ForceRefresh(),
                        GetBookmarkCount = () => GetSceneDrawer()?.GetBookmarkedCount() ?? 0,
                        OnBookmarkClick = () => GetSceneDrawer()?.CommitBookmarked(),
                        DrawTitleBarControls = DrawSceneTitleBarControls
                    },
                    new FR2_SplitView.Info
                    {
                        title = new GUIContent("Assets", FR2_Icon.Asset.image),
                        draw = DrawAsset,
                        visible = settings.asset,
                        sizePolicy = FR2_SplitView.Info.SizePolicy.Flexible,
                        minPixel = 100f,
                        GetDynamicTitle = GetAssetPanelTitle,
                        GetDrawerDirtyState = IsAssetPanelDirty,
                        GetManualModeTitleHint = IsAssetPanelManualTitleHint,
                        OnRefresh = RefreshSelectedAssets,
                        GetBookmarkCount = () => GetAssetDrawer()?.GetBookmarkedCount() ?? 0,
                        OnBookmarkClick = () => GetAssetDrawer()?.CommitBookmarked(),
                        DrawTitleBarControls = DrawAssetTitleBarControls,
                        IsScopeExpanded = () => settings.scopeRowExpanded || settings.filterRowExpanded || settings.typeRowExpanded,
                        GetScopeExpandedHeight = GetAssetScopeExpandedHeight,
                        DrawScopeExpandedRow = DrawScopeExpandedRow
                    },
                    new FR2_SplitView.Info
                    {
                        title = new GUIContent("Addressables", FR2_Icon.AssetBundle.image),
                        draw = rect => AddressableDrawer.Draw(rect),
                        visible = false,
                        sizePolicy = FR2_SplitView.Info.SizePolicy.Flexible,
                        minPixel = 100f,
                        OnRefresh = RefreshAddressables,
                        DrawTitleBarControls = DrawAddressableTitleBarControls
                    }
                }
            };

            sp2.SetupSplitParents();
            sp2.dirty = true;

            sp1 = new FR2_SplitView(this)
            {
                isHorz = true,
                splits = new List<FR2_SplitView.Info>
                {
                    new FR2_SplitView.Info
                    {
                        title = null, //new GUIContent("Selection"),
                        draw = DrawSelectionPanel,
                        weight = 0f,
                        visible = settings.selection,
                        sizePolicy = FR2_SplitView.Info.SizePolicy.KeepPixel,
                        preferredPixel = settings.selectionPanelPixel
                    },
                    new FR2_SplitView.Info
                    {
                        title = null,
                        draw = _ => sp2.Draw(_),
                        weight = 1f,
                        visible = true,
                        sizePolicy = FR2_SplitView.Info.SizePolicy.Flexible
                    },
                    new FR2_SplitView.Info
                    {
                        title = new GUIContent("Details", FR2_Icon.Hierarchy.image),
                        draw = DrawDetailsPanel,
                        weight = 0f,
                        visible = settings.details,
                        sizePolicy = FR2_SplitView.Info.SizePolicy.KeepPixel,
                        preferredPixel = settings.detailsPanelPixel,
                        DrawTitleBarControls = DrawDetailsTitleBarControls
                    },
                    new FR2_SplitView.Info
                    {
                        title = new GUIContent("Bookmark", FR2_Icon.Favorite.image),
                        draw = _ => bookmark.Draw(_),
                        weight = 0f,
                        visible = settings.bookmark,
                        sizePolicy = FR2_SplitView.Info.SizePolicy.KeepPixel,
                        preferredPixel = settings.bookmarkPanelPixel,
                        DrawTitleBarControls = DrawBookmarkTitleBarControls
                    }
                }
            };

            sp1.SetupSplitParents();
            sp1.dirty = true;
            sp1.OnSplitterChanged = SavePanelSizes;
            
            Repaint();
            WillRepaint = true;
        }
        
        private void SavePanelSizes()
        {
            // Save panel sizes back to settings for persistence
            // Debug.Log($"[RESIZE_DEBUG] SavePanelSizes called - RESIZE DETECTED");
            for (int i = 0; i < sp1.splits.Count; i++)
            {
                var split = sp1.splits[i];
                if (split.sizePolicy != FR2_SplitView.Info.SizePolicy.KeepPixel) continue;
                
                float oldValue = 0f;
                
                // Map split index to corresponding setting
                switch (i)
                {
                    case 0: // Selection panel
                        oldValue = settings.selectionPanelPixel;
                        settings.selectionPanelPixel = split.preferredPixel;
                        break;
                    case 2: // Details panel  
                        oldValue = settings.detailsPanelPixel;
                        settings.detailsPanelPixel = split.preferredPixel;
                        break;
                    case 3: // Bookmark panel
                        oldValue = settings.bookmarkPanelPixel;
                        settings.bookmarkPanelPixel = split.preferredPixel;
                        break;
                }
                
            }
            
            // Mark the window dirty so Unity saves the serialized settings
            EditorUtility.SetDirty(this);
            // Debug.Log($"[RESIZE_DEBUG] Settings saved - Bookmark: {settings.bookmarkPanelPixel:F1}, Details: {settings.detailsPanelPixel:F1}");
        }

        private static void SetTabTooltips(FR2_TabView view, params string[] tooltips)
        {
            for (var i = 0; i < view.labels.Length && i < tooltips.Length; i++)
            {
                view.labels[i].tooltip = tooltips[i];
            }
        }

        private void InitTabs()
        {
            toolTabs = FR2_TabView.Create(this, false, "Duplicate", "GUID", "Unused", "In Build", "Others");
            SetTabTooltips(toolTabs,
                "Find identical assets (even renamed) and merge them without breaking references",
                "Inspect or merge asset GUIDs. Merging has no undo",
                "List assets that nothing references. Deleted assets are backed up to Library/FR2/",
                "List everything your enabled Build Settings scenes depend on",
                "Missing scripts, folder organizer, empty folders, split dependencies");
            toolTabs.current = settings.toolTabIndex;
            toolTabs.onTabChange = () =>
            {
                settings.toolTabIndex = toolTabs.current;

                if (toolTabs.current == 0) // Duplicate
                {
                    if (Duplicated != null)
                    {
                        Duplicated.SetDirty();
                        Duplicated.RefreshSort();
                    }
                }

                if (toolTabs.current == 1) // GUID
                {
                    // GUIDs tool doesn't use drawer system, no action needed
                }

                if (toolTabs.current == 2) // Unused
                {
                    if (RefUnUse != null && FR2_Cache.isReady)
                    {
                        RefUnUse.ResetUnusedAsset(settings.recursiveUnusedScan);
                        RefUnUse.SetDirty();
                        RefUnUse.RefreshSort();
                    }
                }

                if (toolTabs.current == 3) // UsedInBuild
                {
                    if (UsedInBuild != null)
                    {
                        UsedInBuild.SetDirty();
                        UsedInBuild.RefreshSort();
                    }
                }

                if (toolTabs.current == 4) // Others
                {
                    if (settings.othersTabIndex == OthersTabSplitBundle)
                        RefreshSplitBundleFromSelection();
                }
                
                RefreshUnusedHighlight();

                // Ensure proper group mode restrictions for tools that need them
                if (toolTabs.IsFocusingAny(2, 3)) // Unused or UsedInBuild
                {
                    if (!allowedToolModes.Contains(settings.toolView.groupMode))
                    {
                        settings.toolView.groupMode = FR2_RefDrawer.GroupMode.Type;
                    }
                }
                
                Repaint();
            };
            
            if (FR2_Addressable.asmStatus == FR2_Addressable.ASMStatus.AsmNotFound)
            { // No Addressable
                tabs = FR2_TabView.Create(this, false, // , "Tools"
                    "Uses", "Used By"
                );
            } else
            {
                tabs = FR2_TabView.Create(this, false, // , "Tools"
                    "Uses", "Used By", "Addressables"
                );
            }
            
            SetTabTooltips(tabs,
                "Uses: the assets the selection depends on (its dependencies)",
                "Used By: the assets and scene objects that depend on the selection (what breaks if you delete it)",
                "Addressables: every group and address in the project, plus the assets they pull in");

            tabs.onTabChange = () =>
            {
                settings.mainTabIndex = tabs.current;
                OnTabChange();
            };
            tabs.current = settings.mainTabIndex;
            
            const float IconW = 24f;
            const float LockButtonW = 150f; // Fixed width for lock button with text
            const float BookmarkW = 44f;
            tabs.offsetFirst = IconW * 2 + LockButtonW; // prev, next, lock(with text)
            tabs.offsetLast = BookmarkW;

            tabs.callback = new DrawCallback
            {
                BeforeDraw = rect =>
                {
                    if (navigationHistory == null) navigationHistory = new FR2_NavigationHistory();
                    
                    rect.width = IconW;
                    
                    // Previous button
                    bool canGoBack = navigationHistory.CanGoBack;
                    using (GUIEnable(canGoBack))
                    {
                        if (FR2_ToolbarButton.Button(rect, FR2_GUIContent.FromString("<", "Go Back")))
                        {
                            navigationHistory.GoBack();
                            GUIUtility.ExitGUI();
                        }
                    }
                    rect.x += IconW;
                    
                    bool canGoForward = navigationHistory.CanGoForward;
                    using (GUIEnable(canGoForward))
                    {
                        if (FR2_ToolbarButton.Button(rect, FR2_GUIContent.FromString(">", "Go Forward")))
                        {
                            navigationHistory.GoForward();
                            GUIUtility.ExitGUI();
                        }
                    }
                    rect.x += IconW;
                    
                    // Lock/SmartLock button area - fixed width with text content
                    rect.width = LockButtonW;
                    
                    {
                        // Normal lock button with selection count
                        UnityObject[] fr2CurrentSelection = GetFR2Selection();
                        int selectionCount = fr2CurrentSelection?.Length ?? 0;
                        
                        // Split the button area - left side for selection info, right side for lock icon
                        Rect selectionRect = rect;
                        selectionRect.width = LockButtonW - 30f; // Leave space for lock icon
                        
                        Rect lockIconRect = rect;
                        lockIconRect.x = selectionRect.xMax;
                        lockIconRect.width = 30f;
                        
                        // Selection info button (clicking toggles selection visibility)
                        string selectionText = selectionCount > 0 ? $"Selection ({selectionCount})" : "Selection";
                        GUIContent selectionContent = new GUIContent(selectionText, "Click to toggle selection panel");
                        
                        var selState = isSelectionOutOfSync ? ToolbarButtonState.Warning
                            : settings.selection ? ToolbarButtonState.Active
                            : ToolbarButtonState.Normal;
                        if (FR2_ToolbarButton.Button(selectionRect, selectionContent, selState))
                        {
                            settings.selection = !settings.selection;
                            sp1.SetSplitVisible(0, settings.selection);
                            WillRepaint = true;
                        }
                        
                        bool hasSelection = selection.Count > 0;
                        GUIContent pinContent = new GUIContent(
                            _isLocked ? FR2_Icon.Lock.image : FR2_Icon.Unlock.image,
                            _isLocked ? "Unlock selection (allow Unity selection to update FR2)"
                                      : hasSelection ? "Lock current selection" : "No selection to lock"
                        );
                        
                        using (GUIEnable(hasSelection || _isLocked ? (bool?)null : false))
                        {
                            var lockState = _isLocked ? ToolbarButtonState.Active : ToolbarButtonState.Normal;
                            if (FR2_ToolbarButton.Button(lockIconRect, pinContent, lockState)) ToggleLock();
                        }
                    }
                },

                AfterDraw = rect =>
                {
                    rect.xMin = rect.xMax - BookmarkW;
                    {
                        rect.width = BookmarkW;
                        int bookmarkCount = FR2_Bookmark.Count;
                        bool hasBookmarks = bookmarkCount > 0;

                        var bookmarkTitle = FR2_GUIContent.FromTexture(FR2_Icon.Favorite.image, "Show / Hide Bookmarks");
                        bookmarkTitle.text = hasBookmarks
                            ? (bookmarkCount > 99 ? "99+" : $"{bookmarkCount}")
                            : string.Empty;

                        var bmOff = hasBookmarks ? ToolbarButtonState.Active : ToolbarButtonState.Normal;
                        var bmState = settings.bookmark ? ToolbarButtonState.Active : bmOff;
                        if (FR2_ToolbarButton.Toggle(rect, ref settings.bookmark, bookmarkTitle, bmOff))
                        {
                            sp1.SetSplitVisible(3, settings.bookmark);
                            Repaint();
                        }
                    }
                }
            };
        }



    }
}