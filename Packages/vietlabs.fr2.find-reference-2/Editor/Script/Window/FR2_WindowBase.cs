using UnityEditor;
using UnityEngine;
namespace vietlabs.fr2
{

    public abstract class FR2_WindowBase : EditorWindow, IWindow
    {
        public bool WillRepaint { get; set; }

        public void AddItemsToMenu(GenericMenu menu)
        {
            menu.AddDisabledItem(FR2_GUIContent.FromString("FR2 - v" + FR2_Help.Version));
            menu.AddSeparator(string.Empty);

            menu.AddItem(
                FR2_GUIContent.FromString("New FR2 Panel", "Open a second FR2 panel, e.g. lock one on Used By while another shows Uses or a tool"),
                false,
                FR2_WindowAll.OpenAnotherPanel);

            menu.AddItem(FR2_GUIContent.FromString("Enable"), !FR2_SettingExt.disable, () =>
            {
                FR2_SettingExt.disable = !FR2_SettingExt.disable;
                if (!FR2_SettingExt.disable) FR2_Cache.Initialize();
            });

            AddAssetRefreshMenu(menu);
            AddSceneRefreshMenu(menu);

            // Manual waits for a load request, which Refresh sends
            if (FR2_Cache._inst != null || FR2_OperationGate.Policy.awaitAssetCacheLoadRequest)
                menu.AddItem(FR2_GUIContent.FromString("Refresh"), false, FR2.Refresh);
            else
                menu.AddDisabledItem(FR2_GUIContent.FromString("Refresh (initializing...)"));

            menu.AddSeparator(string.Empty);

            FR2_Help.AddHelpMenu(menu);
        }
        
        private static void AddAssetRefreshMenu(GenericMenu menu)
        {
            var mode = FR2_SettingExt.assetRefreshMode;
            string root = $"Asset Refresh: {mode}";

            menu.AddItem(
                FR2_GUIContent.FromString($"{root}/Always"),
                mode == FR2_AssetRefreshMode.Always,
                () =>
                {
                    FR2_SettingExt.assetRefreshMode = FR2_AssetRefreshMode.Always;
                    FR2_Cache.IncrementalRefresh();
                });
            menu.AddItem(
                FR2_GUIContent.FromString($"{root}/Auto"),
                mode == FR2_AssetRefreshMode.Auto,
                () => { FR2_SettingExt.assetRefreshMode = FR2_AssetRefreshMode.Auto; });
            menu.AddItem(
                FR2_GUIContent.FromString($"{root}/Minimal"),
                mode == FR2_AssetRefreshMode.Minimal,
                () => { FR2_SettingExt.assetRefreshMode = FR2_AssetRefreshMode.Minimal; });
            menu.AddItem(
                FR2_GUIContent.FromString($"{root}/Manual"),
                mode == FR2_AssetRefreshMode.Manual,
                () => { FR2_SettingExt.assetRefreshMode = FR2_AssetRefreshMode.Manual; });
        }

        private static void AddSceneRefreshMenu(GenericMenu menu)
        {
            var mode = FR2_SettingExt.sceneRefreshMode;
            string root = $"Scene Refresh: {mode}";

            menu.AddItem(
                FR2_GUIContent.FromString($"{root}/Always"),
                mode == FR2_SceneRefreshMode.Always,
                () => { FR2_SettingExt.sceneRefreshMode = FR2_SceneRefreshMode.Always; });
            menu.AddItem(
                FR2_GUIContent.FromString($"{root}/Auto"),
                mode == FR2_SceneRefreshMode.Auto,
                () => { FR2_SettingExt.sceneRefreshMode = FR2_SceneRefreshMode.Auto; });
            menu.AddItem(
                FR2_GUIContent.FromString($"{root}/Manual"),
                mode == FR2_SceneRefreshMode.Manual,
                () => { FR2_SettingExt.sceneRefreshMode = FR2_SceneRefreshMode.Manual; });
            menu.AddItem(
                FR2_GUIContent.FromString($"{root}/Off"),
                mode == FR2_SceneRefreshMode.Off,
                () => { FR2_SettingExt.sceneRefreshMode = FR2_SceneRefreshMode.Off; });
        }

        public abstract void OnSelectionChange();
        protected abstract void OnGUI();

        protected bool DrawEnable()
        {
            if (!FR2_SettingExt.disable)
            {
                if (FR2_Cache._inst == null) return false;
                return true;
            }

            var message = EditorApplication.isPlayingOrWillChangePlaymode
                ? "Find Reference 2 is paused in Play mode. Enable it to search live objects, then use the window menu > Refresh to scan the objects created at runtime."
                : "Find Reference 2 is disabled!";
            EditorGUILayout.HelpBox(message, MessageType.Warning);
            if (GUILayout.Button("Enable")) FR2_SettingExt.disable = false;
            return false;
        }
    }
}
