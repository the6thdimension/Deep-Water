using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    internal partial class FR2_WindowAll
    {
        protected void DrawScanProject()
        {
            bool writeImportLog = settings.writeImportLog;
            settings.writeImportLog = EditorGUILayout.Toggle("Write Import Log", settings.writeImportLog);
            if (writeImportLog != settings.writeImportLog)
            {
                EditorUtility.SetDirty(this);
            }

            if (GUILayout.Button("Scan project"))
            {
                FR2_Asset.shouldWriteImportLog = writeImportLog;
                FR2_Cache.DeleteCache();
                FR2_Cache.CreateCache();
            }
        }
        
        private const string CacheNotLoadedMessage =
            "FR2 cache is not loaded.\nWith Asset Refresh on Manual, FR2 waits after each script reload until you load the cache.";
        private const string LoadCacheLabel = "Load FR2 cache";
        private const float LoadCacheButtonHeight = 22f;

        private static bool AwaitingCacheLoad => FR2_OperationGate.Policy.awaitAssetCacheLoadRequest;

        // Content area of a reference panel: the Load prompt replaces the panel content while the cache waits.
        private static bool TryDrawLoadCache(Rect rect)
        {
            if (!AwaitingCacheLoad) return false;

            rect = GUI2.Padding(rect, 2f, 2f);
            float helpHeight = GUI2.HelpBoxFit(rect, CacheNotLoadedMessage, MessageType.Info);
            var buttonRect = new Rect(rect.x, rect.y + helpHeight + 2f, rect.width, LoadCacheButtonHeight);
            if (GUI.Button(buttonRect, LoadCacheLabel)) FR2_Cache.RequestCacheLoad();
            return true;
        }

        // Tools that need the cache: offer Load when it waits for the user, otherwise the first scan.
        private static void DrawToolNeedsCache(string scanMessage)
        {
            if (!AwaitingCacheLoad)
            {
                EditorGUILayout.HelpBox(scanMessage, MessageType.Info);
                return;
            }

            EditorGUILayout.HelpBox(CacheNotLoadedMessage, MessageType.Info);
            if (GUILayout.Button(LoadCacheLabel)) FR2_Cache.RequestCacheLoad();
        }

        protected bool CheckDrawImport()
        {
            FR2_Unity.RefreshEditorStatus();
            
            InitIfNeeded();

            if (FR2_Cache.cacheStatus == FR2_CacheStatus.Incompatible)
            {
                EditorGUILayout.HelpBox("Incompatible cache version found!!!\nFR2 will need a full refresh and according to your project's size this process may take several minutes to complete.",
                    MessageType.Warning);

                DrawScanProject();
                return false;
            }

            if (FR2_Cache.isReady) return DrawEnable();
            if (AwaitingCacheLoad) return true; // panels draw as usual, each content area offers Load

            if (!FR2_Cache.hasCache)
            {
                EditorGUILayout.HelpBox(
                    "FR2 cache not found!\nA first scan is needed to build the cache for all asset references.\nDepending on the size of your project, this process may take a few minutes to complete (this happens only once) but once finished, searching for asset references will be incredibly fast!",
                    MessageType.Warning);

                DrawScanProject();
                return true;
            }

            if (!DrawEnable()) return false;

            FR2_Cache.RecoverStalledPipeline();

            if (FR2_Cache.status == FR2_Status.ReadAsset || FR2_Cache.status == FR2_Status.BuildUsedByMap)
            {
                var (progress, text) = FR2_Cache.GetOverallProgress();
                
                // Show current asset path only during ReadAsset phase
                if (FR2_Cache.status == FR2_Status.ReadAsset)
                {
                    var progressInfo = FR2_Cache.GetReadFileProgress();
                    var currentAssetPath = progressInfo.assetPath;
                    if (!string.IsNullOrEmpty(currentAssetPath))
                    {
                        EditorGUILayout.LabelField(currentAssetPath, EditorStyles.miniLabel);
                    }
                }

                Rect rect = GUILayoutUtility.GetRect(1f, Screen.width, 18f, 18f);
                EditorGUI.ProgressBar(rect, progress, text);
                Repaint();
                return false;
            }
            
            // Show status message for any other non-ready state
            string statusMessage = GetCacheStatusMessage();
            if (!string.IsNullOrEmpty(statusMessage))
            {
                EditorGUILayout.HelpBox(statusMessage, MessageType.Info);
                Repaint();
                return false;
            }
            
            return false;
        }
        
        private bool ToolNeedsCache => isFocusingDuplicate || isFocusingUnused || isFocusingUsedInBuild;

        private string GetCacheStatusMessage()
        {
            if (FR2_EditorGate.IsSettling)
                return "Waiting for editor to settle…";

            if (FR2_EditorGate.ShouldDeferWork)
                return $"Paused: {FR2_EditorGate.DeferReason}…";

            if (FR2_Cache._inst == null) return "FR2 cache not initialized";
            
            switch (FR2_Cache.status)
            {
                case FR2_Status.None:
                    return "Initializing FR2 cache...";
                case FR2_Status.Initialized:
                    return "FR2 initialized - preparing cache...";
                case FR2_Status.Search4Cache:
                    return "Searching for existing cache...";
                case FR2_Status.Wait4CacheCreate:
                    return "Waiting for cache creation...";
                case FR2_Status.ValidateCache:
                    return "Validating cache...";
                case FR2_Status.Wait4Refresh:
                    return "Waiting for cache refresh...";
                case FR2_Status.InitCacheMap:
                    return "Initializing cache maps...";
                case FR2_Status.RefreshDB:
                    return "Refreshing asset database...";
                case FR2_Status.ReadAsset:
                    return "Reading assets...";
                case FR2_Status.BuildUsedByMap:
                    return "Building reference maps...";
                case FR2_Status.Ready:
                    return null; // Ready state - no message needed
                default:
                    return $"FR2 cache status: {FR2_Cache.status}";
            }
        }
    }
} 