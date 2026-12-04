using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    /// <summary>Single place for documentation / support links shown inside the tool.</summary>
    internal static class FR2_Help
    {
        public const string DocsUrl = "https://vietlabs.wordpress.com/find-reference-2/";
        public const string VideoUrl = "https://www.youtube.com/watch?v=JdLBik3B07Y";
        public const string ForumUrl = "https://discussions.unity.com/t/find-references-2-a-powerful-asset-reference-management-tool/621807";
        public const string SupportEmail = "thienhaflash@gmail.com";
        public const string StoreUrl = "https://assetstore.unity.com/packages/tools/utilities/find-reference-2-59092";

        private const string FallbackVersion = "2.6.20";
        private static string _version;

        /// <summary>
        /// Package version read from package.json when FR2 is installed as a UPM package; an Assets-folder install
        /// (Asset Store) has no package info and reports the last known release. Resolved once per domain.
        /// </summary>
        public static string Version => _version ??= ResolveVersion();

        private static string ResolveVersion()
        {
            var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(FR2_Help).Assembly);
            return info != null && !string.IsNullOrEmpty(info.version) ? info.version : FallbackVersion;
        }

        public const string GettingStartedAsset = "FR2_GettingStarted";
        public const string FaqAsset = "FR2_FAQ";

        public static void Open(string url)
        {
            Application.OpenURL(url);
        }

        /// <summary>Pings the offline Quick Start guide shipped in Documentation/, falling back to the web docs.</summary>
        public static void OpenGettingStarted() => OpenLocalDoc(GettingStartedAsset);

        /// <summary>Pings the offline FAQ / troubleshooting page, falling back to the web docs.</summary>
        public static void OpenFaq() => OpenLocalDoc(FaqAsset);

        private static void OpenLocalDoc(string assetName)
        {
            string[] guids = AssetDatabase.FindAssets(assetName);
            if (guids.Length > 0)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[0]);
                var obj = AssetDatabase.LoadMainAssetAtPath(path);
                if (obj != null)
                {
                    Selection.activeObject = obj;
                    EditorGUIUtility.PingObject(obj);
                    return;
                }
            }

            Open(DocsUrl);
        }

        public static void AddHelpMenu(GenericMenu menu)
        {
            menu.AddItem(FR2_GUIContent.FromString("Welcome Guide..."), false, FR2_WelcomeWindow.Open);
            menu.AddItem(FR2_GUIContent.FromString("Help/Quick Start Guide"), false, OpenGettingStarted);
            menu.AddItem(FR2_GUIContent.FromString("Help/FAQ and Troubleshooting"), false, OpenFaq);
            menu.AddSeparator("Help/");
            menu.AddItem(FR2_GUIContent.FromString("Help/Online Documentation"), false, () => Open(DocsUrl));
            menu.AddItem(FR2_GUIContent.FromString("Help/Intro Video"), false, () => Open(VideoUrl));
            menu.AddItem(FR2_GUIContent.FromString("Help/Forum (questions and bug reports)"), false, () => Open(ForumUrl));
            menu.AddItem(FR2_GUIContent.FromString("Help/Asset Store page"), false, () => Open(StoreUrl));
            menu.AddSeparator("Help/");
            menu.AddItem(FR2_GUIContent.FromString("Help/Copy System Info", "Copy system, FR2 and cache details to the clipboard, ready to paste into a bug report"), false,
                () => { FR2_DiagnosticReport.CopyToClipboard(); EditorWindow.focusedWindow?.ShowNotification(new GUIContent("System info copied to clipboard")); });
            menu.AddItem(FR2_GUIContent.FromString("Help/Email Support (" + SupportEmail + ")"), false,
                () => Open("mailto:" + SupportEmail + "?subject=" + System.Uri.EscapeDataString("Find Reference 2 v" + Version + " support")));
        }
    }
}
