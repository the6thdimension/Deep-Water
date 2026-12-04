using System;
using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    internal static class FR2_EditorGate
    {
        // Batch mode runs FR2 only when the command line passes -fr2Batch (see FR2_CI).
        private static readonly bool _batchRequested = Array.IndexOf(Environment.GetCommandLineArgs(), "-fr2Batch") >= 0;

        public static bool IsBatchRun => Application.isBatchMode && _batchRequested;
        public static bool BatchModeBlocked => Application.isBatchMode && !_batchRequested;

        private static int _settleFramesRemaining;
        private static bool _settleActive;

        static FR2_EditorGate()
        {
            AssemblyReloadEvents.afterAssemblyReload += BeginSettling;
            EditorApplication.playModeStateChanged += _ => BeginSettling();
            BeginSettling();
        }

        internal static void BeginSettling()
        {
            if (BatchModeBlocked) return;
            _settleActive = true;
            _settleFramesRemaining = 2;
            EditorApplication.update -= TickSettling;
            EditorApplication.update += TickSettling;
        }

        private static void TickSettling()
        {
            if (BatchModeBlocked)
            {
                _settleActive = false;
                EditorApplication.update -= TickSettling;
                return;
            }

            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return;

            if (_settleFramesRemaining > 0)
            {
                _settleFramesRemaining--;
                return;
            }

            _settleActive = false;
            EditorApplication.update -= TickSettling;
        }

        public static bool IsSettling => !BatchModeBlocked && _settleActive;

        public static bool IsRuntimeManualOnly =>
            !BatchModeBlocked
            && (EditorApplication.isPlayingOrWillChangePlaymode || Application.isBatchMode);

        public static string DeferReason
        {
            get
            {
                if (BatchModeBlocked) return "batch mode";
                if (IsSettling) return "editor settling";
                if (EditorApplication.isCompiling) return "compiling";
                if (EditorApplication.isUpdating) return "importing assets";
                if (DragAndDrop.activeControlID != 0) return "drag in progress";
                return null;
            }
        }

        public static bool ShouldDeferWork => DeferReason != null;
    }
}
