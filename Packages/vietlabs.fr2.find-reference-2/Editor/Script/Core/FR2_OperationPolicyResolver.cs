namespace vietlabs.fr2
{
    internal struct FR2_PolicyResolveContext
    {
        public bool batchBlocked;
        public bool batchRun;
        public bool settingsAvailable;
        public bool disabled;
        public bool userDisabled;
        public bool panelOpen;
        public bool cacheLoadRequested;
        public bool runtimeManualOnly;
        public FR2_AssetRefreshMode assetRefresh;
        public FR2_SceneRefreshMode sceneRefresh;
        public bool showAssetOverlay;
        public bool showSceneOverlay;

        public static FR2_PolicyResolveContext FromEditor()
        {
            if (FR2_SettingExt.IsAvailable)
                FR2_SettingExt.EnsureLoadedFromDisk();

            return new FR2_PolicyResolveContext
            {
                batchBlocked = FR2_EditorGate.BatchModeBlocked,
                batchRun = FR2_EditorGate.IsBatchRun,
                settingsAvailable = FR2_SettingExt.IsAvailable,
                disabled = FR2_SettingExt.disable,
                userDisabled = FR2_SettingExt.userDisabled,
                panelOpen = FR2_WindowRegistry.IsOpen,
                cacheLoadRequested = FR2_Cache.cacheLoadRequested,
                runtimeManualOnly = FR2_EditorGate.IsRuntimeManualOnly,
                assetRefresh = FR2_SettingExt.assetRefreshMode,
                sceneRefresh = FR2_SettingExt.sceneRefreshMode,
                showAssetOverlay = FR2_Setting.ShowReferenceCount,
                showSceneOverlay = FR2_SettingExt.showHierarchyReferenceCount
            };
        }
    }

    internal static class FR2_OperationPolicyResolver
    {
        internal static bool IsAssetChangeTrackingEnabled(FR2_AssetRefreshMode assetRefresh, bool runtimeManualOnly) =>
            !runtimeManualOnly && assetRefresh != FR2_AssetRefreshMode.Manual;

        internal static bool PolicyAllowsScheduledAssetRefresh(in FR2_OperationPolicy policy, bool force) =>
            force || policy.allowAssetAutoRefresh || policy.refreshOnPanelOpen || policy.refreshOnFocus;

        internal static bool PolicyAllowsImportScheduledAssetRefresh(in FR2_OperationPolicy policy) =>
            policy.allowAssetAutoRefresh
            || (policy.refreshOnPanelOpen && FR2_WindowRegistry.IsOpen)
            || (policy.refreshOnFocus && FR2_WindowRegistry.IsPanelActiveForSceneRefresh);

        internal static bool PolicyNeedsInitialRefreshDb(in FR2_OperationPolicy policy) =>
            policy.allowFullBootstrap;

        internal static FR2_OperationPolicy Resolve(in FR2_PolicyResolveContext ctx)
        {
            if (ctx.batchBlocked)
                return FR2_OperationPolicy.Inactive;

            if (!ctx.settingsAvailable || ctx.disabled || ctx.userDisabled)
                return FR2_OperationPolicy.Inactive;

            if (ctx.batchRun)
                return new FR2_OperationPolicy
                {
                    isActive = true,
                    allowAssetCacheLoad = true,
                    allowFullBootstrap = true,
                    allowPersistCacheAsset = true
                };

            // Manual leaves the asset cache unloaded until the user asks for it.
            bool assetLoad = ctx.cacheLoadRequested || ctx.assetRefresh != FR2_AssetRefreshMode.Manual;

            if (ctx.runtimeManualOnly)
                return ResolveRuntimeManual(ctx.panelOpen, assetLoad, ctx.sceneRefresh, ctx.showAssetOverlay, ctx.showSceneOverlay);

            bool tracking = IsAssetChangeTrackingEnabled(ctx.assetRefresh, false);
            bool assetRefreshAlways = tracking && ctx.assetRefresh == FR2_AssetRefreshMode.Always;

            if (!ctx.panelOpen)
            {
                if (!tracking && !assetRefreshAlways)
                    return FR2_OperationPolicy.Inactive;

                return new FR2_OperationPolicy
                {
                    isActive = true,
                    allowAssetTracking = tracking,
                    allowAssetCacheLoad = assetRefreshAlways,
                    allowFullBootstrap = assetRefreshAlways,
                    allowAssetAutoRefresh = assetRefreshAlways,
                    allowAssetOverlay = assetRefreshAlways && ctx.showAssetOverlay,
                    allowPersistCacheAsset = assetRefreshAlways
                };
            }

            return ResolvePanelOpen(tracking, ctx.assetRefresh, ctx.sceneRefresh, assetLoad, ctx.showAssetOverlay, ctx.showSceneOverlay);
        }

        private static FR2_OperationPolicy ResolveRuntimeManual(
            bool panelOpen,
            bool assetLoad,
            FR2_SceneRefreshMode sceneRefresh,
            bool showAssetOverlay,
            bool showSceneOverlay)
        {
            bool sceneLoad = sceneRefresh != FR2_SceneRefreshMode.Off;
            bool assetPanelLoad = panelOpen && assetLoad;

            return new FR2_OperationPolicy
            {
                isActive = true,
                allowAssetCacheLoad = assetPanelLoad,
                awaitAssetCacheLoadRequest = panelOpen && !assetLoad,
                allowFullBootstrap = assetPanelLoad,
                allowPersistCacheAsset = assetPanelLoad,
                allowAssetTracking = false,
                allowSelectionTracking = panelOpen,
                allowAssetOverlay = showAssetOverlay && assetPanelLoad,
                allowSceneCacheLoad = panelOpen && sceneLoad,
                allowSceneChangeTracking = false,
                allowSceneAutoRefresh = false,
                sceneRefreshOnFocus = false,
                allowSceneAutoBootstrap = false,
                allowSceneOverlay = showSceneOverlay && sceneLoad && panelOpen
            };
        }

        private static FR2_OperationPolicy ResolvePanelOpen(
            bool tracking,
            FR2_AssetRefreshMode assetRefresh,
            FR2_SceneRefreshMode sceneRefresh,
            bool assetLoad,
            bool showAssetOverlay,
            bool showSceneOverlay)
        {
            bool refreshAlways = tracking && assetRefresh == FR2_AssetRefreshMode.Always;
            bool refreshOnPanelOpen = tracking && assetRefresh == FR2_AssetRefreshMode.Auto;
            bool refreshOnFocus = tracking && assetLoad && assetRefresh == FR2_AssetRefreshMode.Minimal;

            bool sceneOff = sceneRefresh == FR2_SceneRefreshMode.Off;
            bool sceneAuto = sceneRefresh == FR2_SceneRefreshMode.Auto;
            bool sceneAlways = sceneRefresh == FR2_SceneRefreshMode.Always;
            bool sceneLoad = !sceneOff;
            bool sceneTracking = sceneAlways || sceneAuto;

            return new FR2_OperationPolicy
            {
                isActive = true,
                allowAssetCacheLoad = assetLoad,
                awaitAssetCacheLoadRequest = !assetLoad,
                allowAssetTracking = tracking,
                allowAssetAutoRefresh = refreshAlways,
                refreshOnPanelOpen = refreshOnPanelOpen,
                refreshOnFocus = refreshOnFocus,
                allowAssetOverlay = showAssetOverlay && assetLoad,
                allowSceneCacheLoad = sceneLoad,
                allowSceneChangeTracking = sceneTracking,
                allowSceneAutoRefresh = sceneAlways,
                sceneRefreshOnFocus = sceneAuto,
                allowSceneAutoBootstrap = sceneAlways || sceneAuto,
                allowSceneOverlay = showSceneOverlay && sceneLoad,
                allowSelectionTracking = true,
                allowFullBootstrap = assetLoad,
                allowPersistCacheAsset = assetLoad
            };
        }
    }
}
