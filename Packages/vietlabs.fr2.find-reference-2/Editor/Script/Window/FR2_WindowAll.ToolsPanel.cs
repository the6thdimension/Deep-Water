using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static vietlabs.fr2.FR2_Scope;
using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    internal partial class FR2_WindowAll
    {
        private const int OthersTabSplitBundle = 3;
        private static readonly string[] OthersTabLabels =
        {
            "Missing Scripts",
            "Organize Assets",
            "Delete Empty Folders",
            "Split Dependencies"
        };

        private FR2_DeleteButton deleteUnused;

        private void DrawTools()
        {
            if (isFocusingDuplicate)
            {
                Duplicated.DrawLayout();
                return;
            }

            if (isFocusingUnused)
            {
                DrawUnusedAssetsPanel();
                return;
            }

            if (isFocusingUsedInBuild)
            {
                UsedInBuild.DrawLayout();
                return;
            }

            if (isFocusingOthers)
            {
                DrawOthersPanel();
                return;
            }

            if (isFocusingGUIDs)
            {
                DrawGUIDs();
            }
        }

        private void DrawUnusedAssetsPanel()
        {
            if ((RefUnUse.refs != null) && (RefUnUse.refs.Count == 0))
            {
                EditorGUILayout.HelpBox("Clean! Your project has no unused assets.", MessageType.Info);
                GUILayout.FlexibleSpace();
                EditorGUILayout.HelpBox("Deleted assets are backed up in Library/FR2/ as a .unitypackage, so you can always import them back.", MessageType.Info);
            } 
            else
            {
                if (!FR2_SettingExt.hideUnusedInfo)
                {
                    using (HzLayout())
                    {
                        EditorGUILayout.HelpBox("These assets are not referenced by anything in the project", MessageType.Info);
                        if (GUILayout.Button("  x", EditorStyles.label, theme.CloseButtonWidth, theme.WarningCloseButtonHeight))
                            FR2_SettingExt.hideUnusedInfo = true;
                    }
                }

                GUILayout.Label(RefUnUse.unusedSummary, EditorStyles.boldLabel);
                RefUnUse.DrawLayout();

                if (deleteUnused == null)
                {
                    deleteUnused = new FR2_DeleteButton
                    {
                        warningMessage = "A backup (.unitypackage) will be created so you can reimport the deleted assets later!",
                        deleteLabel = FR2_GUIContent.From("DELETE ASSETS", FR2_Icon.Delete.image),
                        confirmMessage = "Create backup at Library/FR2/"
                    };
                }

                using (HzLayout())
                {
                    if (GUILayout.Button("Select all", EditorStyles.miniButton)) RefUnUse.SelectRows(1);
                    if (GUILayout.Button("None", EditorStyles.miniButton)) RefUnUse.SelectRows(0);
                    if (GUILayout.Button("Invert", EditorStyles.miniButton)) RefUnUse.SelectRows(2);
                }

                using (HzLayout())
                {
                    deleteUnused.Draw(() => { FR2_Unity.BackupAndDeleteAssets(RefUnUse.source); });
                }
            }
        }

        private void RefreshSplitBundleFromSelection()
        {
            if (SplitBundle == null) return;
            if (selection == null || !selection.isSelectingAsset)
            {
                SplitBundle.Reset(Array.Empty<string>());
                return;
            }

            SplitBundle.Reset(selection.guidSet.ToArray());
        }

        private void DrawSplitBundleBottomBar()
        {
            using (HzLayout(EditorStyles.toolbar))
            {
                using (GUIEnable(settings.separateNotShared))
                {
                    settings.moveSplitSources = GUILayout.Toggle(settings.moveSplitSources,
                        new GUIContent("Move source assets", "Also move each source asset into the folder of its own dependencies (needs Separate)"),
                        EditorStyles.toolbarButton);
                    SplitBundle.moveSources = settings.moveSplitSources;
                }

                settings.organizeSplit = GUILayout.Toggle(settings.organizeSplit,
                    new GUIContent("Organize", "Sort the moved assets into type folders (Prefabs, Materials, ...) inside each group folder"),
                    EditorStyles.toolbarButton);
                SplitBundle.organize = settings.organizeSplit;

                GUILayout.FlexibleSpace();
                using (GUIEnable(!AssetOrganizer.isProcessing && FR2_AssetOrganizer.UndoRunCount > 0))
                {
                    var undoContent = new GUIContent($"Undo ({FR2_AssetOrganizer.UndoRunCount})", "Move the assets of the last split or organize run back to where they were");
                    if (GUILayout.Button(undoContent, EditorStyles.toolbarButton, GUILayout.Width(80f)))
                        AssetOrganizer.UndoLastRun();
                }

                using (GUIEnable(!AssetOrganizer.isProcessing && SplitBundle.hasVisibleAssets))
                {
                    if (GUILayout.Button("Split", EditorStyles.toolbarButton, GUILayout.Width(80f)))
                        SplitBundle.SplitIntoFolders(AssetOrganizer);
                }
            }
        }

        private void DrawOthersPanel()
        {
            using (FR2_Scope.HzLayout())
            {
                using (FR2_Scope.VtLayout(FR2_Theme.Current.TabPanelWidth))
                {
                    var tabStyle = new GUIStyle(EditorStyles.toolbarButton)
                    {
                        alignment = TextAnchor.MiddleLeft,
                        fixedHeight = 32f,
                        fontStyle = FontStyle.Normal
                    };
                    for (var i = 0; i < OthersTabLabels.Length; i++)
                    {
                        string label = OthersTabLabels[i];
                        Color bgColor = (settings.othersTabIndex == i) ? new Color(0.7f, 0.9f, 1f, 1f) : GUI.backgroundColor;
                        using (FR2_Scope.BGColor(bgColor))
                        {
                            if (GUILayout.Toggle(settings.othersTabIndex == i, label, tabStyle))
                            {
                                if (settings.othersTabIndex != i)
                                {
                                    settings.othersTabIndex = i;
                                    if (i == OthersTabSplitBundle)
                                        RefreshSplitBundleFromSelection();
                                    WillRepaint = true;
                                }
                            }
                        }
                    }
                    GUILayout.FlexibleSpace();
                }

                using (FR2_Scope.VtLayout())
                {
                    if (settings.othersTabIndex == 0)
                        MissingReference.DrawLayout();
                    else if (settings.othersTabIndex == 1)
                        AssetOrganizer.DrawLayout();
                    else if (settings.othersTabIndex == OthersTabSplitBundle && checkDrawImportNoCache)
                        DrawToolNeedsCache("Split Dependencies needs the FR2 cache. Run the one-time project scan above.");
                    else if (settings.othersTabIndex == OthersTabSplitBundle)
                    {
                        DrawSplitBundleViewBar();
                        SplitBundle.DrawLayout();
                        GUILayout.FlexibleSpace();
                        DrawSplitBundleBottomBar();
                    }
                    else
                        DeleteEmptyFolder.DrawLayout();
                }
            }
        }
    }
}
