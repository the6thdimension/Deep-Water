using System;

namespace vietlabs.fr2
{
    internal partial class FR2_WindowAll
    {
        private const int MainTabUsedBy = 1;
        private const int ToolTabDuplicate = 0;
        private const int ToolTabUnused = 2;

        internal static void OpenAtUsedBy() => OpenAndRun(w => w.GoToMainTab(MainTabUsedBy));
        internal static void OpenAtUnused() => OpenAndRun(w => w.GoToToolTab(ToolTabUnused));
        internal static void OpenAtDuplicate() => OpenAndRun(w => w.GoToToolTab(ToolTabDuplicate));

        private static void OpenAndRun(Action<FR2_WindowAll> action)
        {
            var window = OpenOrFocus();
            if (window != null) action(window);
        }

        private void GoToMainTab(int index)
        {
            if (tabs == null) return;

            settings.toolMode = false;
            tabs.current = index;
            settings.mainTabIndex = index;
            OnTabChange();
            WillRepaint = true;
        }

        private void GoToToolTab(int index)
        {
            if (toolTabs == null) return;

            settings.toolMode = true;
            toolTabs.current = index;
            settings.toolTabIndex = index;
            toolTabs.onTabChange?.Invoke();
            WillRepaint = true;
        }
    }
}
