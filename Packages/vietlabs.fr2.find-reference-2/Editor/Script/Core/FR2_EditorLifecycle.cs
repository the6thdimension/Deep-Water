using UnityEditor;

namespace vietlabs.fr2
{
    internal static class FR2_EditorLifecycle
    {
        [InitializeOnLoadMethod]
        private static void Initialize()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;

            FR2_WindowRegistry.FirstOpened -= OnPanelOpened;
            FR2_WindowRegistry.FirstOpened += OnPanelOpened;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            FR2_EditorGate.BeginSettling();

            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                FR2_Cache.PauseOperations();
                return;
            }

            // Poll from EditorApplication.update: the work must wait until Play has fully ended, and a
            // delayCall armed on the way out of Play may never be flushed, leaving FR2 inactive.
            EditorApplication.update -= PollPlayModeReturn;
            EditorApplication.update += PollPlayModeReturn;
        }

        private static void PollPlayModeReturn()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (FR2_EditorGate.ShouldDeferWork) return;

            EditorApplication.update -= PollPlayModeReturn;

            FR2_OperationGate.Invalidate();
            FR2_Initializer.RefreshAfterPlayMode();
            if (!FR2_WindowRegistry.IsOpen) return;
            FR2_Cache.CatchUpOnOpen();
        }

        private static void OnPanelOpened()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            if (FR2_EditorGate.ShouldDeferWork)
            {
                FR2_Defer.Cancel(DeferredPanelOpened);
                FR2_Defer.Once(DeferredPanelOpened);
                return;
            }

            RunPanelOpenedWork();
        }

        private static void DeferredPanelOpened()
        {
            if (FR2_EditorGate.ShouldDeferWork)
            {
                FR2_Defer.Cancel(DeferredPanelOpened);
                FR2_Defer.Once(DeferredPanelOpened);
                return;
            }

            RunPanelOpenedWork();
        }

        private static void RunPanelOpenedWork()
        {
            FR2_SettingExt.EnsureSettingsFile();
            FR2_SettingExt.EnsureLoadedFromDisk();
            FR2_OperationGate.Invalidate();
            if (FR2_SettingExt.disable || FR2_SettingExt.userDisabled) return;

            var policy = FR2_OperationGate.Policy;
            if (!policy.allowFullBootstrap && !policy.allowAssetCacheLoad) return;

            FR2_Cache.EnsureBootstrapAtNone();
            FR2_Cache.StartBootstrap();
            FR2_Cache.CatchUpOnOpen();
            FR2_SceneCache.EnsureSceneCacheOnPanelOpen();
            if (FR2_Cache.isReady)
                FR2_SceneCache.HydrateFromDiskIfNeeded();
            FR2_SelectionManager.EnsureActive();
            FR2_WindowAll.UpdateSceneCacheAutoRefreshStatic();
        }

        internal static void CatchUpAfterDomainReload()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            if (!FR2_WindowRegistry.IsOpen) return;

            FR2_SettingExt.EnsureSettingsFile();
            FR2_SettingExt.EnsureLoadedFromDisk();
            FR2_OperationGate.Invalidate();

            if (FR2_SettingExt.disable || FR2_SettingExt.userDisabled) return;

            var policy = FR2_OperationGate.Policy;
            if (!policy.refreshOnPanelOpen || !policy.sceneRefreshOnFocus) return;

            if (FR2_EditorGate.ShouldDeferWork)
            {
                FR2_Defer.Cancel(CatchUpAfterDomainReload);
                FR2_Defer.Once(CatchUpAfterDomainReload);
                return;
            }

            RunPanelOpenedWork();
            FR2_WindowRegistry.RepaintAll();
        }

        internal static void OnPanelFocus()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            var policy = FR2_OperationGate.Policy;
            if (policy.refreshOnFocus || policy.refreshOnPanelOpen)
                FR2_Cache.CatchUpOnOpen();
            FR2_SceneCache.CatchUpOnPanelFocus();
        }

        internal static void OnPanelPointerActivity()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            FR2_SceneCache.CatchUpOnPanelFocus();
        }
    }
}
