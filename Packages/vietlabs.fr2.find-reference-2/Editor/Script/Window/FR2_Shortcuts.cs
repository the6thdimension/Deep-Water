using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace vietlabs.fr2
{
    // Rebind in Edit > Shortcuts > Find Reference 2.
    internal static class FR2_Shortcuts
    {
        [Shortcut("Find Reference 2/Open or focus window", KeyCode.F, ShortcutModifiers.Alt | ShortcutModifiers.Shift)]
        private static void OpenWindow() => FR2_WindowAll.OpenOrFocus();

        [Shortcut("Find Reference 2/Lock or unlock selection", KeyCode.L, ShortcutModifiers.Alt | ShortcutModifiers.Shift)]
        private static void ToggleLock()
        {
            var windows = Resources.FindObjectsOfTypeAll<FR2_WindowAll>();
            if (windows.Length > 0) windows[0].ToggleLock();
        }

        [Shortcut("Find Reference 2/Refresh", KeyCode.R, ShortcutModifiers.Alt | ShortcutModifiers.Shift)]
        private static void Refresh() => FR2.Refresh();
    }
}
