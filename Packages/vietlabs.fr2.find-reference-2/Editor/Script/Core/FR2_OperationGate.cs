using UnityEditor;

namespace vietlabs.fr2
{
    internal static class FR2_OperationGate
    {
        private static FR2_OperationPolicy _cached;
        private static int _pauseAssetRefreshDepth;
        private static bool _resolved;

        // Resolved on first read so imports during editor startup are tracked before the first deferred Invalidate.
        public static ref readonly FR2_OperationPolicy Policy
        {
            get
            {
                if (!_resolved) ResolvePolicy();
                return ref _cached;
            }
        }

        public static bool IsActive => Policy.isActive;

        [InitializeOnLoadMethod]
        private static void Initialize()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;

            FR2_WindowRegistry.FirstOpened -= OnWindowTransition;
            FR2_WindowRegistry.FirstOpened += OnWindowTransition;
            FR2_WindowRegistry.LastClosed -= OnWindowTransition;
            FR2_WindowRegistry.LastClosed += OnWindowTransition;
            FR2_Event.AddGlobalListener<SettingChangedEvent>(_ => ScheduleInvalidate());
            FR2_Defer.Once(DeferredInvalidateAfterLoad);
        }

        private static void OnWindowTransition()
        {
            ScheduleInvalidate();
            FR2_CacheHelper.TryInitProjectOverlay();
        }

        internal static void PushPauseAssetAutoRefresh()
        {
            _pauseAssetRefreshDepth++;
            FR2_Cache.PauseOperations();
            Invalidate();
        }

        internal static void PopPauseAssetAutoRefresh()
        {
            if (_pauseAssetRefreshDepth > 0)
                _pauseAssetRefreshDepth--;
            Invalidate();
            if (_pauseAssetRefreshDepth == 0)
                FR2_Defer.Once(CatchUpAfterPause);
        }

        // Changes seen during the pause stay tracked; refresh them once the bulk operation is done.
        private static void CatchUpAfterPause()
        {
            if (FR2_EditorGate.ShouldDeferWork)
            {
                FR2_Defer.Once(CatchUpAfterPause);
                return;
            }

            FR2_Cache.CatchUpOnOpen();
        }

        private static void DeferredInvalidateAfterLoad()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            ScheduleInvalidate();
        }

        private static void ScheduleInvalidate()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            FR2_Defer.Cancel(RunScheduledInvalidate);
            FR2_Defer.Once(RunScheduledInvalidate);
        }

        private static void RunScheduledInvalidate()
        {
            FR2_Defer.Cancel(RunScheduledInvalidate);
            if (FR2_EditorGate.ShouldDeferWork)
            {
                ScheduleInvalidate();
                return;
            }

            Invalidate();
        }

        internal static void Invalidate()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;

            var previous = Policy;
            ResolvePolicy();
            ApplyPolicyDowngrade(previous, _cached);
            FR2_Cache.EnsureDirtyStoreLoaded();
            FR2_Cache.TryStartBootstrap();
            FR2_Cache.RecoverStalledPipeline();
            FR2_SceneCache.EnsureActive();
            FR2_CacheHelper.TryInitProjectOverlay();
        }

        private static void ResolvePolicy()
        {
            _resolved = true;
            _cached = FR2_OperationPolicyResolver.Resolve(FR2_PolicyResolveContext.FromEditor());
            if (_pauseAssetRefreshDepth > 0)
                ApplyPauseAssetAutoRefreshOverride(ref _cached);
        }

        private static void ApplyPauseAssetAutoRefreshOverride(ref FR2_OperationPolicy policy)
        {
            policy.allowAssetAutoRefresh = false;
            policy.refreshOnPanelOpen = false;
            policy.refreshOnFocus = false;
        }

        private static void ApplyPolicyDowngrade(FR2_OperationPolicy previous, FR2_OperationPolicy next)
        {
            if (previous.allowFullBootstrap && !next.allowFullBootstrap)
                FR2_Cache.PauseOperations();

            if (previous.allowAssetTracking && !next.allowAssetTracking)
            {
                FR2_Cache.PauseOperations();
                FR2_Cache.ClearTrackedDirtyState();
            }

            if (previous.allowSelectionTracking && !next.allowSelectionTracking)
                FR2_SelectionManager.Pause();

            if ((previous.allowSceneChangeTracking || previous.allowSceneAutoRefresh)
                && !next.allowSceneChangeTracking && !next.allowSceneAutoRefresh)
            {
                FR2_LOG.Log($"FR2_OperationGate: scene tracking off, pausing scene scans (panelOpen={FR2_WindowRegistry.IsOpen}, runtimeManual={FR2_EditorGate.IsRuntimeManualOnly}, settings={FR2_SettingExt.IsAvailable}, sceneRefresh={FR2_SettingExt.sceneRefreshMode})");
                FR2_SceneCache.PauseScans();
            }
        }
    }
}
