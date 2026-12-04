using UnityEditor;

namespace vietlabs.fr2
{
    // Shows the asset scan in Unity's Background Tasks window and status bar, with Cancel and Pause/Resume.
    internal static class FR2_ScanProgress
    {
        private const int IDLE_TICKS_TO_FINISH = 10;
        private const double DEFER_LOG_SECONDS = 5;

        private static int _id = -1;
        private static int _idleTicks;
        private static string _phase;
        private static bool _paused;
        private static double _deferredSince;
        private static bool _deferLogged;

        [InitializeOnLoadMethod]
        private static void Init()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            if (_id >= 0)
            {
                bool paused = Progress.Exists(_id) && Progress.GetStatus(_id) == Progress.Status.Paused;
                if (paused != _paused)
                {
                    _paused = paused;
                    if (paused) FR2_Cache.PauseOperations();
                    else FR2_Cache.RecoverStalledPipeline();
                }
            }

            if (_paused) return;

            if (!FR2_Cache.IsCacheWorkRunning())
            {
                if (_id >= 0 && ++_idleTicks >= IDLE_TICKS_TO_FINISH) Finish();
                return;
            }

            _idleTicks = 0;
            var phase = FR2_Cache.GetScanPhase();
            if (phase != _phase) Start(phase);

            (float progress, string text) = FR2_Cache.GetOverallProgress();
            var deferReason = FR2_EditorGate.DeferReason;
            if (deferReason != null) text = ReportDeferred(deferReason);
            else _deferredSince = 0;
            Progress.Report(_id, progress, text);
        }

        private static string ReportDeferred(string reason)
        {
            var now = EditorApplication.timeSinceStartup;
            if (_deferredSince == 0)
            {
                _deferredSince = now;
                _deferLogged = false;
            }

            if (!_deferLogged && now - _deferredSince > DEFER_LOG_SECONDS)
            {
                _deferLogged = true;
                FR2_LOG.LogWarning($"FR2 scan waiting for {reason} for more than {DEFER_LOG_SECONDS}s");
            }

            return "Waiting: " + reason;
        }

        // The status bar shows only the task name, so each phase is its own task.
        private static void Start(string phase)
        {
            if (_id >= 0) Progress.Remove(_id);
            _phase = phase;
            _id = Progress.Start("FR2: " + phase);
            Progress.RegisterCancelCallback(_id, () =>
            {
                FR2_Cache.PauseOperations();
                return true;
            });
            Progress.RegisterPauseCallback(_id, _ => true);
        }

        private static void Finish()
        {
            if (Progress.Exists(_id))
                Progress.Finish(_id, FR2_Cache.isReady ? Progress.Status.Succeeded : Progress.Status.Canceled);

            _id = -1;
            _phase = null;
        }
    }
}
