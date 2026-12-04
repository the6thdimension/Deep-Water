namespace vietlabs.fr2
{
    internal struct FR2_OperationPolicy
    {
        public bool isActive;
        public bool allowAssetCacheLoad;
        public bool awaitAssetCacheLoadRequest;
        public bool allowAssetTracking;
        public bool allowAssetAutoRefresh;
        public bool refreshOnPanelOpen;
        public bool refreshOnFocus;
        public bool allowAssetOverlay;
        public bool allowSceneCacheLoad;
        public bool allowSceneChangeTracking;
        public bool allowSceneAutoRefresh;
        public bool sceneRefreshOnFocus;
        public bool allowSceneAutoBootstrap;
        public bool allowSceneOverlay;
        public bool allowSelectionTracking;
        public bool allowFullBootstrap;
        public bool allowPersistCacheAsset;

        internal static FR2_OperationPolicy Inactive => default;
    }
}
