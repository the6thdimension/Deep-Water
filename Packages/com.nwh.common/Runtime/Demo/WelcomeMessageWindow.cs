// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#if UNITY_EDITOR

#region

using System.Collections.Generic;
using System.IO;
using System.Linq;
using NWH.NUI;
using UnityEditor;
using UnityEditor.PackageManager.UI;
using UnityEditor.SceneManagement;
using UnityEngine;

#endregion

namespace NWH.Common.AssetInfo
{
    /// <summary>
    /// EditorWindow displaying welcome message with package information and useful links.
    /// Shown on first import or version update via CommonInitializationMethods.
    /// </summary>
    public class WelcomeMessageWindow : EditorWindow
    {
        /// <summary>
        /// AssetInfo containing package metadata and URLs to display.
        /// </summary>
        public AssetInfo assetInfo;

        /// <summary>
        /// Callback invoked when window is closed. Used to trigger next window in queue.
        /// </summary>
        internal System.Action onCloseCallback;

        /// <summary>
        /// Currently selected sidebar category index.
        /// </summary>
        private int selectedSidebarIndex = 0;

        /// <summary>
        /// Cached logo texture for package branding.
        /// </summary>
        private Texture2D logoTexture;

        /// <summary>
        /// Scroll position for content area.
        /// </summary>
        private Vector2 scrollPosition;

        /// <summary>
        /// Samples of this package plus the shared NWH Common sample, in import order.
        /// Rebuilt after an import.
        /// </summary>
        [System.NonSerialized]
        private List<SampleEntry> sampleEntries;

        /// <summary>
        /// Package the displayed AssetInfo belongs to. Null when the asset is not installed as a package.
        /// </summary>
        [System.NonSerialized]
        private UnityEditor.PackageManager.PackageInfo ownerPackage;

        /// <summary>
        /// One sample row: the sample, its size on disk and the sample folders already in the project.
        /// </summary>
        private struct SampleEntry
        {
            public Sample   sample;
            public long     sizeBytes;
            public bool     isPrerequisite;
            public bool     isInteractive;
            public bool     hasScene;
            public string[] existingImports;
        }



        /// <summary>
        /// Unity callback when window is enabled. Logo is loaded lazily in OnGUI; assetInfo is not set until after OnEnable.
        /// </summary>
        private void OnEnable()
        {
        }


        /// <summary>
        /// Loads package-specific logo texture with fallback to generic NWH logo.
        /// </summary>
        private void LoadLogoTexture()
        {
            if (assetInfo == null)
            {
                return;
            }

            // package-specific logo by asset name
            string assetName = assetInfo.assetName;
            string logoPath = null;

            if (assetName.Contains("Vehicle Physics"))
            {
                logoPath = "NWH Vehicle Physics 2/Editor/logo_light";
            }
            else if (assetName.Contains("Dynamic Water Physics"))
            {
                logoPath = "Dynamic Water Physics 2/Logos/dwp_logo";
            }
            else if (assetName.Contains("Aerodynamics"))
            {
                logoPath = "NWH Aerodynamics/Editor/NAE Logo";
            }
            else if (assetName.Contains("Wheel Controller"))
            {
                logoPath = "Wheel Controller 3D/Editor/logo_wc3d_light";
            }

            if (!string.IsNullOrEmpty(logoPath))
            {
                logoTexture = Resources.Load<Texture2D>(logoPath);
            }

            // Fallback to generic NWH logo
            if (logoTexture == null)
            {
                logoPath = "Editor/NWHLogoSquare";
                logoTexture = Resources.Load<Texture2D>(logoPath);
            }
        }


        /// <summary>
        /// Draws welcome message GUI with package info, documentation links, and support resources.
        /// </summary>
        /// <param name="assetInfo">AssetInfo containing package metadata</param>
        /// <param name="width">Window width in pixels</param>
        public static void DrawWelcomeMessage(AssetInfo assetInfo, float width = 300f)
        {
            if (assetInfo == null)
            {
                Debug.LogWarning("AssetInfo is null");
                return;
            }

            GUIStyle style = new(EditorStyles.helpBox);
            style.margin  = new RectOffset(10, 10, 10, 12);
            style.padding = new RectOffset(10, 10, 10, 12);

            GUILayout.BeginVertical(style, GUILayout.Width(width - 35f));
            GUILayout.Space(8);
            GUILayout.Label($"Welcome to {assetInfo.assetName}", EditorStyles.boldLabel);
            GUILayout.Space(15);
            GUILayout.Label($"Thank you for purchasing {assetInfo.assetName}.\n" +
                            "Check out the following links:");
            GUILayout.Space(10);
            GUILayout.Label("Existing customer?", EditorStyles.centeredGreyMiniLabel);
            if (GUILayout.Button("Upgrade Notes"))
            {
                Application.OpenURL(assetInfo.upgradeNotesURL);
            }

            if (GUILayout.Button("Changelog"))
            {
                Application.OpenURL(assetInfo.changelogURL);
            }

            GUILayout.Space(5);
            GUILayout.Label("New to the asset?", EditorStyles.centeredGreyMiniLabel);
            if (GUILayout.Button("Quick Start"))
            {
                Application.OpenURL(assetInfo.quickStartURL);
            }

            if (GUILayout.Button("Documentation"))
            {
                Application.OpenURL(assetInfo.documentationURL);
            }

            GUILayout.Space(15);
            GUILayout.Label("Also, don't forget to join us at Discord:", EditorStyles.centeredGreyMiniLabel);
            if (GUILayout.Button("Discord Server"))
            {
                Application.OpenURL(assetInfo.discordURL);
            }

            GUILayout.Space(15);
            GUILayout.Label("Don't have Discord? You can also contact us through:", EditorStyles.centeredGreyMiniLabel);

            if (GUILayout.Button("Email"))
            {
                Application.OpenURL(assetInfo.emailURL);
            }

            if (GUILayout.Button("Forum"))
            {
                Application.OpenURL(assetInfo.forumURL);
            }

            GUILayout.Space(15);
            GUILayout.Label("Enjoying the asset? Please consider leaving a review, \n" +
                            "it means a lot to us developers. Thank you.", EditorStyles.centeredGreyMiniLabel);
            if (GUILayout.Button("Leave a Review"))
            {
                Application.OpenURL(assetInfo.assetURL);
            }

            GUILayout.EndVertical();
        }


        /// <summary>
        /// Unity callback to draw window GUI.
        /// </summary>
        private void OnGUI()
        {
            if (assetInfo == null)
            {
                return;
            }

            // lazy logo load on first draw
            if (logoTexture == null)
            {
                LoadLogoTexture();
            }

            minSize = new Vector2(650f, 450f);

            DrawLogoSection();

            EditorGUILayout.BeginHorizontal();
            DrawSidebar();
            DrawContent();
            EditorGUILayout.EndHorizontal();
        }


        /// <summary>
        /// Draws logo section at top of window with background and padding.
        /// </summary>
        private void DrawLogoSection()
        {
            // NWH brand color for the logo background box
            Color originalColor = GUI.backgroundColor;
            GUI.backgroundColor = NUISettings.editorHeaderColor;

            GUIStyle logoBackgroundStyle = new GUIStyle(EditorStyles.helpBox)
            {
                padding = new RectOffset(20, 20, 15, 15)
            };

            EditorGUILayout.BeginVertical(logoBackgroundStyle, GUILayout.Height(120));
            GUILayout.FlexibleSpace();

            if (logoTexture != null)
            {
                Rect logoRect = GUILayoutUtility.GetRect(100, 90, GUILayout.ExpandWidth(true));
                GUI.DrawTexture(logoRect, logoTexture, ScaleMode.ScaleToFit);
            }
            else
            {
                // Fallback: show asset name if logo fails to load
                GUIStyle titleStyle = new GUIStyle(EditorStyles.boldLabel)
                {
                    fontSize = 18,
                    alignment = TextAnchor.MiddleCenter
                };
                GUILayout.Label(assetInfo.assetName, titleStyle);
            }

            GUILayout.FlexibleSpace();
            EditorGUILayout.EndVertical();

            GUI.backgroundColor = originalColor;
            GUILayout.Space(5);
        }


        /// <summary>
        /// Draws sidebar with category selection buttons.
        /// </summary>
        private void DrawSidebar()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.Width(200));

            GUILayout.Space(10);
            GUILayout.Label("Categories", EditorStyles.boldLabel);
            GUILayout.Space(15);

            string[] categories = { "Getting Started", "Samples", "What's New", "Documentation", "Support & Community", "Other Assets" };

            for (int i = 0; i < categories.Length; i++)
            {
                GUIStyle buttonStyle = new GUIStyle(GUI.skin.button)
                {
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(10, 10, 8, 8),
                    fontStyle = selectedSidebarIndex == i ? FontStyle.Bold : FontStyle.Normal
                };

                // NWH brand color for selected item
                if (selectedSidebarIndex == i)
                {
                    Color originalColor = GUI.backgroundColor;
                    GUI.backgroundColor = NUISettings.lightBlueColor;
                    if (GUILayout.Button(categories[i], buttonStyle, GUILayout.Height(32)))
                    {
                        selectedSidebarIndex = i;
                    }
                    GUI.backgroundColor = originalColor;
                }
                else
                {
                    if (GUILayout.Button(categories[i], buttonStyle, GUILayout.Height(32)))
                    {
                        selectedSidebarIndex = i;
                    }
                }

                GUILayout.Space(5);
            }

            GUILayout.FlexibleSpace();
            EditorGUILayout.EndVertical();
        }


        /// <summary>
        /// Draws content area based on selected sidebar category.
        /// </summary>
        private void DrawContent()
        {
            scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition);
            EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true));

            GUILayout.Space(10);

            switch (selectedSidebarIndex)
            {
                case 0: // Getting Started
                    DrawGettingStartedContent();
                    break;
                case 1: // Samples
                    DrawSamplesContent();
                    break;
                case 2: // What's New
                    DrawWhatsNewContent();
                    break;
                case 3: // Documentation
                    DrawDocumentationContent();
                    break;
                case 4: // Support & Community
                    DrawSupportContent();
                    break;
                case 5: // Other Assets
                    DrawOtherAssetsContent();
                    break;
            }

            EditorGUILayout.EndVertical();
            EditorGUILayout.EndScrollView();
        }


        /// <summary>
        /// Draws Getting Started category content.
        /// </summary>
        private void DrawGettingStartedContent()
        {
            GUIStyle headerStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 14 };
            GUILayout.Label($"Welcome to {assetInfo.assetName}!", headerStyle);
            GUILayout.Space(8);

            GUILayout.Label($"Thank you for purchasing {assetInfo.assetName}. " +
                          "We're excited to have you on board!", EditorStyles.wordWrappedLabel);
            GUILayout.Space(20);

            DrawSectionHeader("Quick Start");
            GUILayout.Label("Get up and running quickly with our comprehensive Quick Start guide.",
                          EditorStyles.wordWrappedLabel);
            GUILayout.Space(8);
            if (GUILayout.Button("Open Quick Start Guide", GUILayout.Height(35)))
            {
                Application.OpenURL(assetInfo.quickStartURL);
            }

            GUILayout.Space(25);

            DrawSectionHeader("Existing Customer?");
            GUILayout.Label("Already familiar with the asset? Check what's new in this version.",
                          EditorStyles.wordWrappedLabel);
            GUILayout.Space(8);
            if (GUILayout.Button("View Upgrade Notes", GUILayout.Height(35)))
            {
                Application.OpenURL(assetInfo.upgradeNotesURL);
            }
        }


        /// <summary>
        /// Draws Documentation category content.
        /// </summary>
        private void DrawDocumentationContent()
        {
            GUIStyle headerStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 14 };
            GUILayout.Label("Documentation & Resources", headerStyle);
            GUILayout.Space(15);

            DrawSectionHeader("Full Documentation");
            GUILayout.Label("Complete reference for all features, components, and API documentation.",
                          EditorStyles.wordWrappedLabel);
            GUILayout.Space(8);
            if (GUILayout.Button("Open Documentation", GUILayout.Height(35)))
            {
                Application.OpenURL(assetInfo.documentationURL);
            }

            GUILayout.Space(25);

            DrawSectionHeader("Changelog");
            GUILayout.Label("View complete history of changes, fixes, and improvements across all versions.",
                          EditorStyles.wordWrappedLabel);
            GUILayout.Space(8);
            if (GUILayout.Button("View Changelog", GUILayout.Height(35)))
            {
                Application.OpenURL(assetInfo.changelogURL);
            }
        }


        /// <summary>
        /// Draws Support & Community category content.
        /// </summary>
        private void DrawSupportContent()
        {
            GUIStyle headerStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 14 };
            GUILayout.Label("Support & Community", headerStyle);
            GUILayout.Space(15);

            DrawSectionHeader("Discord Community");
            GUILayout.Label("Join our Discord server for quick help, discussions, and community support.",
                          EditorStyles.wordWrappedLabel);
            GUILayout.Space(8);
            if (GUILayout.Button("Join Discord Server", GUILayout.Height(35)))
            {
                Application.OpenURL(assetInfo.discordURL);
            }

            GUILayout.Space(25);

            DrawSectionHeader("Direct Support");
            GUILayout.Label("Contact us directly for technical support and assistance.",
                          EditorStyles.wordWrappedLabel);
            GUILayout.Space(8);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Email Support", GUILayout.Height(35)))
            {
                Application.OpenURL(assetInfo.emailURL);
            }
            GUILayout.Space(10);
            if (GUILayout.Button("Forum", GUILayout.Height(35)))
            {
                Application.OpenURL(assetInfo.forumURL);
            }
            EditorGUILayout.EndHorizontal();

            GUILayout.Space(25);

            DrawSectionHeader("Enjoying the Asset?");
            GUILayout.Label("Please consider leaving a review. It means a lot to us developers and helps others discover our work!",
                          EditorStyles.wordWrappedLabel);
            GUILayout.Space(8);
            if (GUILayout.Button("Leave a Review on Asset Store", GUILayout.Height(35)))
            {
                Application.OpenURL(assetInfo.assetURL);
            }
        }


        /// <summary>
        /// Draws What's New category content showing recent updates.
        /// </summary>
        private void DrawWhatsNewContent()
        {
            GUIStyle headerStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 14 };
            GUILayout.Label($"What's New in {assetInfo.assetName}", headerStyle);
            GUILayout.Space(8);

            GUIStyle versionStyle = new GUIStyle(EditorStyles.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Italic
            };
            GUILayout.Label($"Version {assetInfo.version}", versionStyle);
            GUILayout.Space(15);

            if (assetInfo.recentUpdates != null && assetInfo.recentUpdates.Length > 0)
            {
                DrawSectionHeader("Recent Updates");
                GUILayout.Space(5);

                foreach (string update in assetInfo.recentUpdates)
                {
                    if (!string.IsNullOrEmpty(update))
                    {
                        EditorGUILayout.BeginHorizontal();
                        GUILayout.Label("•", GUILayout.Width(15));
                        GUILayout.Label(update, EditorStyles.wordWrappedLabel);
                        EditorGUILayout.EndHorizontal();
                        GUILayout.Space(5);
                    }
                }

                GUILayout.Space(20);

                GUILayout.Label("For complete version history and detailed changes:",
                              EditorStyles.wordWrappedLabel);
                GUILayout.Space(8);
                if (GUILayout.Button("View Full Changelog", GUILayout.Height(35)))
                {
                    Application.OpenURL(assetInfo.changelogURL);
                }
            }
            else
            {
                GUILayout.Label("No recent updates information available.",
                              EditorStyles.centeredGreyMiniLabel);
                GUILayout.Space(15);
                if (GUILayout.Button("View Full Changelog", GUILayout.Height(35)))
                {
                    Application.OpenURL(assetInfo.changelogURL);
                }
            }
        }


        /// <summary>
        /// Draws Other Assets category content showing other NWH products.
        /// </summary>
        private void DrawOtherAssetsContent()
        {
            GUIStyle headerStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 14 };
            GUILayout.Label("Other NWH Assets", headerStyle);
            GUILayout.Space(15);

            GUILayout.Label("Explore our other high-quality Unity assets:",
                          EditorStyles.wordWrappedLabel);
            GUILayout.Space(20);

            // list other assets, skipping the current one
            string currentAsset = assetInfo.assetName;

            if (!currentAsset.Contains("Vehicle Physics"))
            {
                DrawAssetCard("NWH Vehicle Physics 2",
                            "Complete vehicle physics solution with realistic wheel physics, sound, damage, and more.",
                            "https://assetstore.unity.com/packages/tools/physics/nwh-vehicle-physics-2-166252?aid=1011ljhgE");
            }

            if (!currentAsset.Contains("Dynamic Water Physics"))
            {
                DrawAssetCard("Dynamic Water Physics 2",
                            "Advanced water simulation with buoyancy, ship controllers, and realistic water interactions.",
                            "https://assetstore.unity.com/packages/tools/physics/dynamic-water-physics-2-147990?aid=1011ljhgE");
            }

            if (!currentAsset.Contains("Wheel Controller"))
            {
                DrawAssetCard("Wheel Controller 3D",
                            "Standalone wheel physics controller with advanced tire friction and suspension simulation.",
                            "https://assetstore.unity.com/packages/tools/physics/wheel-controller-3d-74512?aid=1011ljhgE");
            }

            if (!currentAsset.Contains("Aerodynamics"))
            {
                DrawAssetCard("NWH Aerodynamics",
                            "Realistic aerodynamics simulation for aircraft and vehicles with customizable airfoils.",
                            "https://assetstore.unity.com/packages/tools/physics/nwh-aerodynamics-193240?aid=1011ljhgE");
            }

            GUILayout.Space(15);

            DrawSectionHeader("View All Assets");
            if (GUILayout.Button("Visit NWH Publisher Page", GUILayout.Height(35)))
            {
                Application.OpenURL(assetInfo.publisherURL);
            }
        }




        /// <summary>
        /// Draws Samples category content: every sample of this package in import order.
        /// </summary>
        private void DrawSamplesContent()
        {
            GUIStyle headerStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 14 };
            GUILayout.Label("Samples", headerStyle);
            GUILayout.Space(8);

            if (sampleEntries == null)
            {
                BuildSampleList();
            }

            if (sampleEntries.Count == 0)
            {
                GUILayout.Label(ownerPackage == null
                                    ? "Samples are only available when the asset is installed as a package. This copy is not in the project's package list."
                                    : "This package does not ship any samples.",
                                EditorStyles.wordWrappedLabel);
                GUILayout.Space(10);
                if (GUILayout.Button("Open Package Manager", GUILayout.Height(30)))
                {
                    EditorApplication.ExecuteMenuItem("Window/Package Manager");
                }

                return;
            }

            GUILayout.Label("Samples are copied into Assets/Samples. Importing one also imports the samples above it that it depends on.",
                            EditorStyles.wordWrappedLabel);
            GUILayout.Space(15);

            for (int i = 0; i < sampleEntries.Count; i++)
            {
                DrawSampleCard(sampleEntries[i], i);
            }
        }


        /// <summary>
        /// Draws one sample row with size, destination path and import state.
        /// </summary>
        private void DrawSampleCard(SampleEntry entry, int index)
        {
            GUIStyle cardStyle = new GUIStyle(EditorStyles.helpBox)
            {
                padding = new RectOffset(12, 12, 10, 10)
            };

            EditorGUILayout.BeginVertical(cardStyle);

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label($"{index + 1}. {entry.sample.displayName}", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            GUILayout.Label(FormatSize(entry.sizeBytes), EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(entry.sample.description))
            {
                GUILayout.Label(entry.sample.description, EditorStyles.wordWrappedLabel);
            }

            string importFolder = ToProjectPath(entry.sample.importPath);

            // A .unitypackage sample has no import folder of its own, Unity unpacks it where it was authored
            if (!entry.isInteractive)
            {
                GUILayout.Label(importFolder, EditorStyles.centeredGreyMiniLabel);
            }

            GUILayout.Space(8);

            bool imported = entry.sample.isImported;
            bool outdated = !imported && entry.existingImports.Length > 0;

            EditorGUILayout.BeginHorizontal();

            string importLabel = entry.isInteractive
                                     ? "Import Package"
                                     : imported
                                         ? "Reimport"
                                         : outdated
                                             ? "Update"
                                             : "Import";

            if (GUILayout.Button(importLabel, GUILayout.Height(30)))
            {
                int target = index;
                EditorApplication.delayCall += () => ImportThrough(target);
            }

            if (entry.hasScene)
            {
                using (new EditorGUI.DisabledScope(!imported))
                {
                    if (GUILayout.Button("Open Demo Scene", GUILayout.Height(30)))
                    {
                        OpenDemoScene(importFolder);
                    }
                }
            }

            EditorGUILayout.EndHorizontal();

            if (outdated)
            {
                GUILayout.Space(4);
                GUILayout.Label($"A copy from an earlier version is still in the project ({ToProjectPath(entry.existingImports[0])}). " +
                                "Updating deletes it, along with any edits made to it.",
                                EditorStyles.wordWrappedLabel);
            }

            EditorGUILayout.EndVertical();
            GUILayout.Space(12);
        }


        /// <summary>
        /// Collects the samples to show: the shared NWH Common sample plus this package's own.
        /// </summary>
        private void BuildSampleList()
        {
            sampleEntries = new List<SampleEntry>();
            ownerPackage  = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(AssetDatabase.GetAssetPath(assetInfo));

            UnityEditor.PackageManager.PackageInfo commonPackage =
                UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(WelcomeMessageWindow).Assembly);

            List<Sample> samples = new List<Sample>();

            // NWH Common is a dependency of every NWH package, so its shared sample is always available
            if (commonPackage != null && (ownerPackage == null || commonPackage.name != ownerPackage.name))
            {
                samples.AddRange(Sample.FindByPackage(commonPackage.name, commonPackage.version));
            }

            if (ownerPackage != null)
            {
                samples.AddRange(Sample.FindByPackage(ownerPackage.name, ownerPackage.version));
            }

            List<SampleEntry> entries = new List<SampleEntry>();

            foreach (Sample sample in samples)
            {
                entries.Add(new SampleEntry
                {
                    sample          = sample,
                    sizeBytes       = GetDirectorySize(sample.resolvedPath),
                    isPrerequisite  = IsRequiredByAnother(sample, samples),
                    isInteractive   = sample.interactiveImport,
                    hasScene        = ContainsScene(sample.resolvedPath),
                    existingImports = FindExistingImports(sample),
                });
            }

            // a sample another one names as a requirement has to come first; OrderByDescending keeps the rest in package order
            sampleEntries.AddRange(entries.OrderByDescending(e => e.isPrerequisite));
        }


        /// <summary>
        /// True when another sample's description names this one as a requirement.
        /// </summary>
        private static bool IsRequiredByAnother(Sample sample, List<Sample> samples)
        {
            if (string.IsNullOrEmpty(sample.displayName))
            {
                return false;
            }

            foreach (Sample other in samples)
            {
                if (other.displayName == sample.displayName || string.IsNullOrEmpty(other.description))
                {
                    continue;
                }

                if (other.description.Contains(sample.displayName))
                {
                    return true;
                }
            }

            return false;
        }


        /// <summary>
        /// Imports the sample at index along with every prerequisite listed before it that is missing.
        /// </summary>
        private void ImportThrough(int index)
        {
            if (sampleEntries == null || index < 0 || index >= sampleEntries.Count)
            {
                return;
            }

            List<SampleEntry> queue = new List<SampleEntry>();
            for (int i = 0; i < index; i++)
            {
                if (sampleEntries[i].isPrerequisite && !sampleEntries[i].sample.isImported)
                {
                    queue.Add(sampleEntries[i]);
                }
            }

            queue.Add(sampleEntries[index]);

            long   total   = queue.Sum(e => e.sizeBytes);
            string list    = string.Join("\n", queue.Select(e => $"{e.sample.displayName}  ({FormatSize(e.sizeBytes)})").ToArray());
            string message = $"{FormatSize(total)} will be copied into the project:\n\n{list}";

            if (queue.Any(e => e.existingImports.Length > 0))
            {
                message += "\n\nFolders already present for these samples are deleted first, along with any edits made to them.";
            }

            if (!EditorUtility.DisplayDialog("Import Samples", message, "Import", "Cancel"))
            {
                return;
            }

            foreach (SampleEntry entry in queue)
            {
                // Import refuses to run while a folder for the sample exists, whatever version it came from
                if (!entry.sample.Import(Sample.ImportOptions.OverridePreviousImports))
                {
                    Debug.LogWarning($"Could not import sample '{entry.sample.displayName}'.");
                    break;
                }
            }

            sampleEntries = null;
            Repaint();
        }


        /// <summary>
        /// Finds and opens the demo scene of an imported sample.
        /// </summary>
        private static void OpenDemoScene(string sampleFolder)
        {
            if (!AssetDatabase.IsValidFolder(sampleFolder))
            {
                Debug.LogWarning($"'{sampleFolder}' is not a folder in this project.");
                return;
            }

            string[] searchFolders = { sampleFolder };
            string[] guids         = AssetDatabase.FindAssets("Main Demo t:Scene", searchFolders);

            if (guids.Length == 0)
            {
                guids = AssetDatabase.FindAssets("t:Scene", searchFolders);
            }

            string[] paths = guids.Select(AssetDatabase.GUIDToAssetPath).Distinct().OrderBy(p => p).ToArray();

            if (paths.Length == 0)
            {
                Debug.LogWarning($"No scene under '{sampleFolder}'.");
                Object folder = AssetDatabase.LoadAssetAtPath<Object>(sampleFolder);
                if (folder != null)
                {
                    EditorGUIUtility.PingObject(folder);
                }

                return;
            }

            if (paths.Length == 1)
            {
                OpenScene(paths[0]);
                return;
            }

            GenericMenu menu = new GenericMenu();
            foreach (string path in paths)
            {
                string scenePath = path;
                menu.AddItem(new GUIContent(Path.GetFileNameWithoutExtension(scenePath)), false, () => OpenScene(scenePath));
            }

            menu.ShowAsContext();
        }


        /// <summary>
        /// Opens a scene after the current GUI pass, offering to save the open one first.
        /// </summary>
        private static void OpenScene(string path)
        {
            EditorApplication.delayCall += () =>
            {
                if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                {
                    EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                }
            };
        }


        /// <summary>
        /// Sample folders already under Assets/Samples for this sample, from any package version.
        /// </summary>
        private static string[] FindExistingImports(Sample sample)
        {
            string importPath = sample.importPath;
            if (string.IsNullOrEmpty(importPath))
            {
                return new string[0];
            }

            try
            {
                string sampleFolder = Path.GetFileName(importPath);
                string packageRoot  = Path.GetDirectoryName(Path.GetDirectoryName(importPath));

                if (string.IsNullOrEmpty(packageRoot) || !Directory.Exists(packageRoot))
                {
                    return new string[0];
                }

                return Directory.GetDirectories(packageRoot)
                                .Select(versionFolder => Path.Combine(versionFolder, sampleFolder))
                                .Where(Directory.Exists)
                                .ToArray();
            }
            catch (System.Exception)
            {
                return new string[0];
            }
        }


        /// <summary>
        /// True when the sample ships at least one scene.
        /// </summary>
        private static bool ContainsScene(string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
            {
                return false;
            }

            try
            {
                return Directory.EnumerateFiles(path, "*.unity", SearchOption.AllDirectories).Any();
            }
            catch (System.Exception)
            {
                return false;
            }
        }


        /// <summary>
        /// Total size of every file under a directory. Runs during layout, so failures return 0 instead of throwing.
        /// </summary>
        private static long GetDirectorySize(string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
            {
                return 0L;
            }

            try
            {
                return new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
            }
            catch (System.Exception)
            {
                return 0L;
            }
        }


        /// <summary>
        /// Turns an absolute path under the project's Assets folder into an AssetDatabase path.
        /// </summary>
        private static string ToProjectPath(string absolutePath)
        {
            if (string.IsNullOrEmpty(absolutePath))
            {
                return string.Empty;
            }

            string normalized = absolutePath.Replace('\\', '/');
            string dataPath   = Application.dataPath.Replace('\\', '/');

            return normalized.StartsWith(dataPath, System.StringComparison.Ordinal)
                       ? "Assets" + normalized.Substring(dataPath.Length)
                       : normalized;
        }


        /// <summary>
        /// Size in megabytes with one decimal.
        /// </summary>
        private static string FormatSize(long bytes)
        {
            return $"{bytes / (1024f * 1024f):0.#} MB";
        }

        /// <summary>
        /// Draws a section header with consistent styling.
        /// </summary>
        private void DrawSectionHeader(string title)
        {
            GUIStyle sectionStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 12
            };

            Color originalColor = GUI.contentColor;
            GUI.contentColor = NUISettings.propertyHeaderColor;
            GUILayout.Label(title, sectionStyle);
            GUI.contentColor = originalColor;
        }


        /// <summary>
        /// Draws an asset card with name, description, and link.
        /// </summary>
        private void DrawAssetCard(string assetName, string description, string url)
        {
            GUIStyle cardStyle = new GUIStyle(EditorStyles.helpBox)
            {
                padding = new RectOffset(12, 12, 10, 10)
            };

            EditorGUILayout.BeginVertical(cardStyle);

            GUILayout.Label(assetName, EditorStyles.boldLabel);
            GUILayout.Space(5);
            GUILayout.Label(description, EditorStyles.wordWrappedLabel);
            GUILayout.Space(8);

            if (GUILayout.Button("View on Asset Store", GUILayout.Height(30)))
            {
                Application.OpenURL(url);
            }

            EditorGUILayout.EndVertical();
            GUILayout.Space(12);
        }


        /// <summary>
        /// Unity callback when window is destroyed. Triggers next window in queue.
        /// </summary>
        private void OnDestroy()
        {
            onCloseCallback?.Invoke();
        }
    }
}
#endif