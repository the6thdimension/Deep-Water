using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    public static class FR2_Initializer
    {
        [InitializeOnLoadMethod]
        static void Init()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;

            AssemblyReloadEvents.afterAssemblyReload -= DeferredReload;
            AssemblyReloadEvents.afterAssemblyReload += DeferredReload;
        }

        // Called by FR2_EditorLifecycle once Play mode has fully ended and the editor has settled.
        internal static void RefreshAfterPlayMode()
        {
            using (FR2_Scope.ProfileMethod(FR2_Profiler.Lifecycle.PlayModeEnteredEdit))
            {
                if (FR2_EditorGate.BatchModeBlocked) return;
                if (!FR2_SettingExt.IsAvailable || FR2_SettingExt.disable) return;
                if (FR2_EditorGate.IsRuntimeManualOnly) return;

                // Assets created or edited during Play were not tracked: feed them in now.
                FR2_Cache.ReplayAssetEventsFromPlayMode();

                if (!FR2_OperationGate.Policy.allowAssetAutoRefresh) return;

                Reload();
                FR2_Cache.IncrementalRefresh();
            }
        }

        private static void DeferredReload()
        {
            if (FR2_EditorGate.ShouldDeferWork)
            {
                FR2_Defer.Cancel(DeferredReload);
                FR2_Defer.Once(DeferredReload);
                return;
            }

            Reload();
            FR2_EditorLifecycle.CatchUpAfterDomainReload();
        }
        
        static void Reload()
        {
            using (FR2_Scope.ProfileMethod(FR2_Profiler.Lifecycle.Reload))
            {
                if (FR2_EditorGate.BatchModeBlocked) return;
                if (!FR2_SettingExt.IsAvailable || FR2_SettingExt.disable) return;
                if (!FR2_OperationGate.IsActive) return;
                FR2_Addressable.Scan();
                FR2_Cache.Reload();
            }
        }
    }
}
