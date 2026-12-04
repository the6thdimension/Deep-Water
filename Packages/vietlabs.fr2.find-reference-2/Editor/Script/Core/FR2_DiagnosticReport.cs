using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace vietlabs.fr2
{
    /// <summary>
    /// Builds a paste-ready technical report (system, FR2 + cache state, settings, recent FR2 problems)
    /// so users can attach one block of text to a bug report.
    /// Personal paths are scrubbed; no asset contents are included.
    /// </summary>
    internal static class FR2_DiagnosticReport
    {
        private const int MaxLogEntries = 20;
        private const int MaxMessageChars = 400;
        private const int MaxStackLines = 4;

        private static readonly Queue<string> RecentProblems = new Queue<string>();
        private static readonly object Gate = new object();

        [InitializeOnLoadMethod]
        private static void HookLog()
        {
            Application.logMessageReceived -= OnLog;
            Application.logMessageReceived += OnLog;
        }

        private static void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Log) return;
            if (message == null) return;
            bool fromFr2 = message.Contains("FR2") || (stack != null && stack.Contains("vietlabs.fr2"));
            if (!fromFr2) return;

            var sb = new StringBuilder();
            sb.Append(DateTime.Now.ToString("HH:mm:ss")).Append(" [").Append(type).Append("] ");
            sb.Append(Trim(message, MaxMessageChars));
            if (!string.IsNullOrEmpty(stack))
            {
                var lines = stack.Split('\n');
                for (var i = 0; i < lines.Length && i < MaxStackLines; i++)
                {
                    if (lines[i].Length > 0) sb.Append("\n      ").Append(Trim(lines[i].Trim(), 200));
                }
            }

            lock (Gate)
            {
                RecentProblems.Enqueue(sb.ToString());
                while (RecentProblems.Count > MaxLogEntries) RecentProblems.Dequeue();
            }
        }

        public static void CopyToClipboard()
        {
            EditorGUIUtility.systemCopyBuffer = Build();
        }

        public static string Build()
        {
            var sb = new StringBuilder(4096);
            sb.AppendLine("=== Find Reference 2 - system info ===");
            sb.AppendLine("Generated (UTC): " + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine();

            AppendSystem(sb);
            AppendFr2(sb);
            AppendCache(sb);
            AppendSettings(sb);
            AppendProblems(sb);

            sb.AppendLine("--- Privacy ---");
            sb.AppendLine("Home and project folders are replaced by <home> and <project>. No asset contents are included. Asset paths may appear in the settings (ignore / scope lists).");
            return Scrub(sb.ToString());
        }

        // ------------------------------------------------------------------ sections

        private static void AppendSystem(StringBuilder sb)
        {
            sb.AppendLine("--- System ---");
            sb.AppendLine("OS: " + SystemInfo.operatingSystem);
            sb.AppendLine("OS architecture: " + RuntimeInformation.OSArchitecture
                          + " (editor process: " + RuntimeInformation.ProcessArchitecture + ")");
            sb.AppendLine("CPU: " + SystemInfo.processorType + " x" + SystemInfo.processorCount);
            sb.AppendLine("RAM: " + SystemInfo.systemMemorySize + " MB");
            sb.AppendLine("GPU: " + SystemInfo.graphicsDeviceName + " (" + SystemInfo.graphicsDeviceType + ")");
            sb.AppendLine("Unity: " + Application.unityVersion + " (" + Application.platform + ")");
            sb.AppendLine("Build target: " + EditorUserBuildSettings.activeBuildTarget);
            sb.AppendLine("Render pipeline: " + (GraphicsSettings.currentRenderPipeline != null
                ? GraphicsSettings.currentRenderPipeline.GetType().Name
                : "Built-in"));
            sb.AppendLine("Asset serialization: " + EditorSettings.serializationMode);
            sb.AppendLine("Editor state: playing=" + Application.isPlaying
                          + ", batchMode=" + Application.isBatchMode
                          + ", compiling=" + EditorApplication.isCompiling
                          + ", updating=" + EditorApplication.isUpdating);
            sb.AppendLine();
        }

        private static void AppendFr2(StringBuilder sb)
        {
            sb.AppendLine("--- Find Reference 2 ---");
            sb.AppendLine("FR2 version: " + FR2_Help.Version);
            var pkg = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(FR2_DiagnosticReport).Assembly);
            sb.AppendLine("Installed as: " + (pkg != null ? "UPM package (" + pkg.source + ")" : "Assets folder"));
#if FR2_DEV
            sb.AppendLine("Developer mode: ON (FR2_DEV)");
#else
            sb.AppendLine("Developer mode: off");
#endif
            sb.AppendLine("FR2 windows open: " + FR2_WindowRegistry.OpenCount);
            sb.AppendLine("Addressables: assembly=" + FR2_Addressable.asmStatus + ", project=" + FR2_Addressable.projectStatus);
            sb.AppendLine("Operation policy (enabled flags): " + EnabledPolicyFlags());
            sb.AppendLine();
        }

        private static void AppendCache(StringBuilder sb)
        {
            sb.AppendLine("--- Cache ---");
            sb.AppendLine("Cache status: " + FR2_Cache.cacheStatus + " / pipeline status: " + FR2_Cache.status + " / ready: " + FR2_Cache.isReady);
            bool loaded = FR2_Cache.IsLoaded;
            sb.AppendLine("Cache loaded in memory: " + loaded + (loaded ? string.Empty : " (FR2 loads it when its window opens or a refresh runs)"));
            sb.AppendLine("Assets tracked by FR2: " + (loaded ? FR2_Cache.TrackedAssetCount.ToString() : "n/a"));
            sb.AppendLine("Assets in project (AssetDatabase): " + AssetDatabase.GetAllAssetPaths().Length);
            sb.AppendLine("Pending changed assets: " + FR2_Cache.hasDirtyAsset);
            sb.AppendLine("Cache version: " + (FR2_Cache.StoredCacheVersion ?? "n/a (not loaded)") + " (expected " + FR2_Cache.ExpectedCacheVersion + ")");

            string path = FR2_Cache.CacheAssetPath;
            sb.AppendLine("Cache asset: " + (string.IsNullOrEmpty(path) ? "not found" : path));
            if (!string.IsNullOrEmpty(path))
                sb.AppendLine("Cache asset size: " + (File.Exists(path) ? FormatBytes(new FileInfo(path).Length) : "file missing"));

            var scene = FR2_SceneCache.Api;
            sb.AppendLine("Scene cache: " + (scene != null ? scene.Status.ToString() : "not initialised"));
            sb.AppendLine();
        }

        private static void AppendSettings(StringBuilder sb)
        {
            sb.AppendLine("--- Settings (Library/FR2) ---");
            sb.AppendLine("Key settings: assetRefresh=" + FR2_SettingExt.assetRefreshMode
                          + ", sceneRefresh=" + FR2_SettingExt.sceneRefreshMode
                          + ", disabled=" + FR2_SettingExt.userDisabled
                          + ", dirtyTrackingLimit=" + FR2_SettingExt.dirtyTrackingLimit
                          + ", showHierarchyCount=" + FR2_SettingExt.showHierarchyReferenceCount);
            sb.AppendLine("Full dump (enum values are numeric):");
            sb.AppendLine(FR2_SettingExt.ToDiagnosticJson());
            sb.AppendLine();
        }

        private static void AppendProblems(StringBuilder sb)
        {
            sb.AppendLine("--- Recent FR2 warnings / errors (this editor session) ---");
            lock (Gate)
            {
                if (RecentProblems.Count == 0) sb.AppendLine("none captured");
                foreach (string entry in RecentProblems) sb.AppendLine(entry);
            }

            sb.AppendLine();
        }

        // ------------------------------------------------------------------ helpers

        private static string EnabledPolicyFlags()
        {
            var policy = FR2_OperationGate.Policy;
            var on = new List<string>();
            foreach (var field in typeof(FR2_OperationPolicy).GetFields())
            {
                if (field.FieldType == typeof(bool) && (bool)field.GetValue(policy)) on.Add(field.Name);
            }

            return on.Count == 0 ? "none (FR2 inactive)" : string.Join(", ", on);
        }

        private static string Scrub(string text)
        {
            // The project lives under the home folder, so replace it first.
            text = ReplacePath(text, Path.GetDirectoryName(Application.dataPath), "<project>");
            return ReplacePath(text, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "<home>");
        }

        // Unity reports paths with '/', System.IO with the platform separator: replace both spellings.
        private static string ReplacePath(string text, string path, string token)
        {
            if (string.IsNullOrEmpty(path)) return text;
            return text.Replace(path.Replace('\\', '/'), token).Replace(path.Replace('/', '\\'), token);
        }

        private static string Trim(string s, int max) => s.Length <= max ? s : s.Substring(0, max) + "...";

        private static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024f).ToString("0.0") + " KB";
            return (bytes / (1024f * 1024f)).ToString("0.0") + " MB";
        }
    }
}
