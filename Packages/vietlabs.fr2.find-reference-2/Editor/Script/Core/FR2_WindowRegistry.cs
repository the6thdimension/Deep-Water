using System;
using System.Collections.Generic;
using UnityEditor;

namespace vietlabs.fr2
{
    internal static class FR2_WindowRegistry
    {
        private static readonly HashSet<FR2_WindowAll> OpenWindows = new HashSet<FR2_WindowAll>();
        private static int _openCount;
        private static bool _pointerOverPanel;

        public static bool IsOpen => _openCount > 0;
        public static int OpenCount => _openCount;

        public static bool IsPointerOverPanel => _pointerOverPanel;

        public static bool HasKeyboardFocus
        {
            get
            {
                foreach (var window in OpenWindows)
                {
                    if (window != null && window.hasFocus) return true;
                }

                return false;
            }
        }

        public static bool IsPanelActiveForSceneRefresh =>
            IsOpen && (_pointerOverPanel || HasKeyboardFocus);

        public static event Action FirstOpened = delegate { };
        public static event Action LastClosed = delegate { };

        internal static void Register(FR2_WindowAll window)
        {
            if (window == null || !OpenWindows.Add(window)) return;

            bool wasClosed = _openCount == 0;
            _openCount++;
            if (wasClosed) FirstOpened();
        }

        internal static void Unregister(FR2_WindowAll window)
        {
            if (window == null || !OpenWindows.Remove(window)) return;

            _openCount--;
            if (_openCount < 0) _openCount = 0;
            if (_openCount == 0)
            {
                _pointerOverPanel = false;
                LastClosed();
            }
        }

        internal static void SetPointerOverPanel(bool over)
        {
            _pointerOverPanel = over;
        }

        internal static void RepaintAll()
        {
            foreach (var window in OpenWindows)
            {
                if (window != null) window.Repaint();
            }
        }
    }
}
