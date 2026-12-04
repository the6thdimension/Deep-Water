// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#if UNITY_EDITOR

#region

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

#endregion

namespace NWH.Common.AssetInfo
{
    /// <summary>
    /// Base class for NWH package editor initialization: adds scripting defines and shows the welcome window on import.
    /// </summary>
    public class CommonInitializationMethods
    {
        private static readonly HashSet<string> _pendingWelcomeWindowAssets = new HashSet<string>();
        private static readonly Queue<AssetInfo> _welcomeWindowQueue = new Queue<AssetInfo>();
        private static readonly HashSet<string> _queuedWelcomeWindowKeys = new HashSet<string>();
        private static bool _queueProcessScheduled;
        private static bool _welcomeWindowOpen;
        /// <summary>
        /// Adds a scripting define symbol to the current build target if not already present.
        /// </summary>
        /// <param name="symbol">Scripting define symbol to add (e.g., "NWH_NVP2")</param>
        protected static void AddDefines(string symbol)
        {
            BuildTargetGroup buildTargetGroup = EditorUserBuildSettings.selectedBuildTargetGroup;
            // Standalone and Dedicated Server share a build target group but keep separate define sets.
            bool isServer = buildTargetGroup == BuildTargetGroup.Standalone &&
                            EditorUserBuildSettings.standaloneBuildSubtarget == StandaloneBuildSubtarget.Server;
            NamedBuildTarget namedBuildTarget = isServer
                                                    ? NamedBuildTarget.Server
                                                    : NamedBuildTarget.FromBuildTargetGroup(buildTargetGroup);
            string currentSymbols =
                PlayerSettings.GetScriptingDefineSymbols(namedBuildTarget);
            string[] symbols    = currentSymbols.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            string   newSymbols = string.Join(";", new HashSet<string>(symbols) { symbol, });
            if (currentSymbols != newSymbols)
            {
                PlayerSettings.SetScriptingDefineSymbols(namedBuildTarget, newSymbols);
            }
        }


        /// <summary>
        /// Queues the asset's welcome window, shown once per version (per-version EditorPrefs key)
        /// on editor start only. NWH_ALWAYS_SHOW_WELCOME_WINDOW forces it every time.
        /// </summary>
        /// <param name="assetName">Display name of the asset (must match AssetInfo.assetName)</param>
        protected static void ShowWelcomeWindow(string assetName)
        {
            _pendingWelcomeWindowAssets.Add(assetName);
        }


        private class WelcomeWindowAssetPostprocessor : AssetPostprocessor
        {
            private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets,
                                                       string[] movedAssets, string[] movedFromAssetPaths,
                                                       bool didDomainReload)
            {
                foreach (string assetName in _pendingWelcomeWindowAssets)
                {
                    QueueWelcomeWindow(assetName);
                }

                _pendingWelcomeWindowAssets.Clear();
            }
        }


        private static void QueueWelcomeWindow(string assetName)
        {
            if (!GetAssetInfo(assetName, out AssetInfo assetInfo))
            {
                return;
            }

            string key = GetWelcomeWindowKey(assetInfo);
#if NWH_ALWAYS_SHOW_WELCOME_WINDOW
            bool alreadyShown = SessionState.GetBool("NWH_SESSION_" + key, false);
#else
            bool alreadyShown = EditorPrefs.GetBool(key, false);
#endif
            if (alreadyShown || !_queuedWelcomeWindowKeys.Add(key))
            {
                return;
            }

            _welcomeWindowQueue.Enqueue(assetInfo);

            // Show windows after asset postprocessing completes.
            if (!_queueProcessScheduled && !_welcomeWindowOpen)
            {
                _queueProcessScheduled = true;
                EditorApplication.delayCall += ProcessWelcomeWindowQueue;
            }
        }


        /// <summary>
        /// Opens the welcome window for a single asset, bypassing the shown-once flag. Used by the menu items.
        /// </summary>
        /// <param name="assetName">Display name of the asset (must match AssetInfo.assetName)</param>
        protected static void OpenWelcomeWindow(string assetName)
        {
            if (!GetAssetInfo(assetName, out AssetInfo assetInfo))
            {
                return;
            }

            foreach (WelcomeMessageWindow window in Resources.FindObjectsOfTypeAll<WelcomeMessageWindow>())
            {
                if (window.assetInfo == assetInfo)
                {
                    window.Focus();
                    return;
                }
            }

            ConstructWelcomeWindow(assetInfo);
        }

        /// <summary>
        /// Processes queued welcome windows. Marks session as processed and shows first window.
        /// Called via EditorApplication.delayCall after asset postprocessing completes.
        /// </summary>
        private static void ProcessWelcomeWindowQueue()
        {
            _queueProcessScheduled = false;

            WelcomeMessageWindow[] existingWindows = Resources.FindObjectsOfTypeAll<WelcomeMessageWindow>();
            if (existingWindows.Length > 0)
            {
                _welcomeWindowOpen = true;
                existingWindows[0].onCloseCallback = OnWelcomeWindowClosed;
                return;
            }

            ShowNextWelcomeWindow();
        }


        /// <summary>
        /// Shows next welcome window from queue. Called when previous window closes.
        /// </summary>
        internal static void ShowNextWelcomeWindow()
        {
            if (_welcomeWindowOpen || _welcomeWindowQueue.Count == 0)
            {
                return;
            }

            AssetInfo assetInfo = _welcomeWindowQueue.Dequeue();
            _queuedWelcomeWindowKeys.Remove(GetWelcomeWindowKey(assetInfo));
            ConstructWelcomeWindow(assetInfo);
        }


        /// <summary>
        /// Creates and displays WelcomeMessageWindow with specified AssetInfo.
        /// Uses CreateInstance to allow multiple independent window instances.
        /// </summary>
        /// <param name="assetInfo">AssetInfo containing package metadata and URLs</param>
        private static void ConstructWelcomeWindow(AssetInfo assetInfo)
        {
            WelcomeMessageWindow window = ScriptableObject.CreateInstance<WelcomeMessageWindow>();
            window.assetInfo            = assetInfo;
            window.titleContent         = new GUIContent(assetInfo.assetName);
            window.onCloseCallback      = OnWelcomeWindowClosed;
            _welcomeWindowOpen          = true;
            window.Show();

            string key = GetWelcomeWindowKey(assetInfo);
#if NWH_ALWAYS_SHOW_WELCOME_WINDOW
            SessionState.SetBool("NWH_SESSION_" + key, true);
#else
            EditorPrefs.SetBool(key, true);
#endif
        }


        private static void OnWelcomeWindowClosed()
        {
            _welcomeWindowOpen = false;
            ShowNextWelcomeWindow();
        }


        private static string GetWelcomeWindowKey(AssetInfo assetInfo)
        {
            return $"{assetInfo.assetName}_{assetInfo.version}_WW";
        }


        /// <summary>
        /// Locates and loads AssetInfo asset by name using AssetDatabase search.
        /// Works with packages in both Assets/ and Packages/ folders.
        /// </summary>
        /// <param name="assetName">Asset name to search for</param>
        /// <param name="assetInfo">Loaded AssetInfo if found, null otherwise</param>
        /// <returns>True if AssetInfo was found and loaded successfully</returns>
        private static bool GetAssetInfo(string assetName, out AssetInfo assetInfo)
        {
            string searchFilter = $"{assetName} AssetInfo t:AssetInfo";
            string[] guids = AssetDatabase.FindAssets(searchFilter);

            if (guids.Length == 0)
            {
                Debug.LogWarning($"Could not find AssetInfo for '{assetName}'");
                assetInfo = null;
                return false;
            }

            string assetPath = AssetDatabase.GUIDToAssetPath(guids[0]);
            assetInfo = AssetDatabase.LoadAssetAtPath<AssetInfo>(assetPath);

            if (assetInfo == null)
            {
                Debug.LogWarning($"Could not load AssetInfo at path {assetPath}");
                return false;
            }

            return true;
        }
    }
}
#endif
