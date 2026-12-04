using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    [InitializeOnLoad]
    internal class FR2_CacheHelper : AssetPostprocessor
    {
        [NonSerialized] private static HashSet<string> scenes;
        [NonSerialized] private static HashSet<string> guidsIgnore;
        [NonSerialized] internal static bool inited = false; 
        
        static FR2_CacheHelper()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            FR2_Cache.onReady -= TryInitProjectOverlay;
            FR2_Cache.onReady += TryInitProjectOverlay;
        }

        internal static void TryInitProjectOverlay() => InitHelper();

        private static void OnPostprocessAllAssets(
            string[] importedAssets, string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            using (FR2_Scope.ProfileMethod(FR2_Profiler.Cache.AssetPostprocess))
            {
                if (FR2_EditorGate.BatchModeBlocked) return;
                if (!FR2_SettingExt.IsAvailable || FR2_SettingExt.userDisabled) return;
                if (EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    FR2_Cache.NoteAssetEventsDuringPlayMode(importedAssets, deletedAssets, movedAssets);
                    return;
                }

                if (FR2_SettingExt.disable) return;
                FR2_FileSizeStore.OnImported(importedAssets);
                FR2_Cache.RegisterImportedUnparsed(importedAssets);
                if (!FR2_OperationGate.Policy.allowAssetTracking) return;

                FR2_Cache.MarkAssetPathContentDirty(importedAssets);
                FR2_Cache.MarkAssetPathChanged(movedAssets);
                FR2_Cache.MarkAssetPathDeleted(deletedAssets);

                if (!FR2_Cache.suppressRefresh
                    && FR2_OperationPolicyResolver.PolicyAllowsImportScheduledAssetRefresh(FR2_OperationGate.Policy))
                    FR2_Cache.IncrementalRefresh();
            }
        }
        
        internal static void InitHelper()
        {
            using (FR2_Scope.ProfileMethod(FR2_Profiler.Cache.InitHelper))
            {
                if (!FR2_SettingExt.IsAvailable || FR2_SettingExt.disable) return;
                if (!FR2_OperationGate.Policy.allowAssetOverlay) return;
                if (FR2_EditorGate.ShouldDeferWork) return;
                if (!FR2_Cache.isReady) return;
                FR2_Cache.onReady -= TryInitProjectOverlay;

                inited = true;
                InitListScene();
                InitIgnore();
                _labelWidthCache.Clear();
                _extensionWidthCache.Clear();
                CheckGitStatus(false);

                EditorBuildSettings.sceneListChanged -= InitListScene;
                EditorBuildSettings.sceneListChanged += InitListScene;

                #if UNITY_6000_4_OR_NEWER
                EditorApplication.projectWindowItemByEntityIdOnGUI -= OnGUIProjectInstanceByEntityId;
                EditorApplication.projectWindowItemByEntityIdOnGUI += OnGUIProjectInstanceByEntityId;
                #elif UNITY_2022_1_OR_NEWER
                EditorApplication.projectWindowItemInstanceOnGUI -= OnGUIProjectInstance;
                EditorApplication.projectWindowItemInstanceOnGUI += OnGUIProjectInstance;
                #else
                EditorApplication.projectWindowItemOnGUI -= OnGUIProjectItem;
                EditorApplication.projectWindowItemOnGUI += OnGUIProjectItem;
                #endif

                InitIgnore();
                EditorApplication.RepaintProjectWindow();
            }
        }
        
        private static void CheckGitStatus(bool force)
        {
            if (FR2_SettingExt.gitIgnoreAdded && !force) return;
            FR2_SettingExt.isGitProject = FR2_GitUtil.IsGitProject();
            if (!FR2_SettingExt.isGitProject) return;
            FR2_SettingExt.gitIgnoreAdded = FR2_GitUtil.CheckGitIgnoreContainsFR2Cache();
        }
        
        public static void InitIgnore()
        {
            guidsIgnore = new HashSet<string>();
            foreach (string item in FR2_Setting.IgnoreAsset)
            {
                string guid = FR2_Cache.AssetPathToGUID(item);
                guidsIgnore.Add(guid);
            }
        }

        private static void InitListScene()
        {
            scenes = new HashSet<string>();
            foreach (var scene in EditorBuildSettings.scenes)
            {
                var sce = FR2_Cache.AssetPathToGUID(scene.path);
                if (!string.IsNullOrEmpty(sce)) scenes.Add(sce);
            }
        }

        private static string lastGUID;
        private static readonly Dictionary<string, float> _labelWidthCache = new Dictionary<string, float>(256);
        private static readonly Dictionary<string, float> _extensionWidthCache = new Dictionary<string, float>(64);
        private static GUIContent _plusContent;
        private const float ExtensionGap = 2f;
        private const float BadgeAlignLeft = 2f;
        private const float BadgeAlignDown = 1f;
        private const float ExtensionAlignDown = 1f;

        // Project list row: extension X = rect.x + labelWidth + ListViewIconIndent + ExtensionLabelOffset
        // Decrease ExtensionLabelOffset to move ".mat" closer to the filename (negative = left).
        private const float ListViewIconIndent = 24f;
        private const float ExtensionLabelOffset = -6f;

        private static void OnGUIProjectInstance(int instanceID, Rect selectionRect)
        {
            if (FR2_SettingExt.disable) return;
            try
            {
                OnGUIProjectInstanceInternal(instanceID, selectionRect);
            }
            catch (Exception ex)
            {
                FR2_LOG.LogWarning($"[FR2] OnGUIProjectInstance exception (suppressed): {ex.Message}");
            }
        }

#if UNITY_6000_4_OR_NEWER
        private static void OnGUIProjectInstanceByEntityId(EntityId entityId, Rect selectionRect)
        {
            if (FR2_SettingExt.disable) return;
            try
            {
                int instanceId = FR2_Unity.EntityIdToInstanceId(entityId);
                if (instanceId == 0) return;
                OnGUIProjectInstanceInternal(instanceId, selectionRect);
            }
            catch (Exception ex)
            {
                FR2_LOG.LogWarning($"[FR2] OnGUIProjectInstance exception (suppressed): {ex.Message}");
            }
        }
#endif

        private static void OnGUIProjectInstanceInternal(int instanceID, Rect selectionRect)
        {
            string guid = FR2_Cache.GetGuidByInstanceId(instanceID);
            if (string.IsNullOrEmpty(guid)) return;

            bool isMainAsset = guid != lastGUID;
            lastGUID = guid;

            if (isMainAsset)
            {
                DrawProjectItem(guid, selectionRect);
                return;
            }

            if (!FR2_Setting.ShowSubAssetFileId) return;
            DrawSubAssetFileId(instanceID, selectionRect);
        }

        private static void DrawSubAssetFileId(int instanceID, Rect selectionRect)
        {
            var obj = FR2_Unity.InstanceIdToObject(instanceID);
            if (obj == null) return;
            if (!FR2_Cache.TryGetGUIDAndLocalFileIdentifier(obj, out _, out long localId)) return;

            var label = FR2_GUIContent.FromInt((int)localId);

            var rect2 = selectionRect;
            rect2.xMin = rect2.xMax - EditorStyles.miniLabel.CalcSize(label).x;

            using (FR2_Scope.GUIColor(new Color(.5f, .5f, .5f, 0.5f)))
            {
                GUI.Label(rect2, label, EditorStyles.miniLabel);
            }
        }

        private static void OnGUIProjectItem(string guid, Rect rect)
        {
            if (FR2_SettingExt.disable) return;
            bool isMainAsset = guid != lastGUID;
            lastGUID = guid;
            if (isMainAsset) DrawProjectItem(guid, rect);
        }

        private static void DrawProjectItem(string guid, Rect rect)
        {
            FR2_UnusedHighlight.Draw(guid, rect);
            var r = new Rect(rect.x, rect.y, 1f, 16f);
            if (scenes.Contains(guid))
            {
                EditorGUI.DrawRect(r, GUI2.Theme(new Color32(72, 150, 191, 255), Color.blue));
            }
            else if (guidsIgnore.Contains(guid))
            {
                var ignoreRect = new Rect(rect.x + 3f, rect.y + 6f, 2f, 2f);
                EditorGUI.DrawRect(ignoreRect, GUI2.darkRed);
            }

            DrawProjectExtension(guid, rect);
            
            if (!FR2_OperationGate.Policy.allowAssetOverlay) return;
            if (!FR2_Cache.isReady) return;
            if (!FR2_Setting.ShowReferenceCount) return;

            using (FR2_Scope.ProfileMethod(FR2_Profiler.UI.ProjectBadge))
            {
            // Don't show counts while building the map
            if (FR2_Cache.status == FR2_Status.BuildUsedByMap) return;
            if (FR2_Cache._map == null) return;
            if (!FR2_Cache._map.TryGetValue(guid, out FR2_Asset item)) return;

            if (item == null) return;
            if (item.UsedByMap.Count > 0)
            {
                int count = item.UsedByMap.Count;
                var content = FR2_GUIContent.FromInt(count);
                var offset = FR2_SettingExt.projectReferenceCountOffsetDraw;
                
                if (FR2_SettingExt.projectCountStyle == FR2_ProjectCountStyle.Classic)
                {
                    // Small grey number in the left margin, aligned for every row (the style before the badge).
                    r.width = 0f;
                    r.xMin -= 100f;
                    r.x += FR2_SettingExt.projectReferenceCountOffset;
                    GUI.Label(r, content, GUI2.miniLabelAlignRight);
                }
                else
                {
                    var badgeY = rect.y + BadgeAlignDown;
                    if (TryGetListRowTextLayout(guid, rect, out string badgeAssetPath, out float nameEndX, out float extensionX, out bool isRow))
                    {
                        var badgeX = GetBadgeXAfterExtension(badgeAssetPath, nameEndX, extensionX);
                        badgeX += offset - BadgeAlignLeft;
                        FR2_Badge.Draw(new Vector2(badgeX, badgeY), count, isRow);
                    }
                    else
                    {
                        var badgeX = rect.x + offset - BadgeAlignLeft;
                        FR2_Badge.Draw(new Vector2(badgeX, badgeY), count, false);
                    }
                }
            }
            else if (item.forcedIncludedInBuild)
            {
                using (FR2_Scope.GUIColor(GUI.color.Alpha(0.2f)))
                {
                    if (_plusContent == null) _plusContent = FR2_GUIContent.FromString("+");
                    
                    r.width = 0f;
                    r.xMin -= 100f;
                    GUI.Label(r, _plusContent, GUI2.miniLabelAlignRight);
                }
            }
            }
        }

        private static void DrawProjectExtension(string guid, Rect rect)
        {
            if (FR2_SettingExt.projectExtensionDisplay == FR2_ProjectExtensionDisplayMode.None) return;
            if (!TryGetListRowTextLayout(guid, rect, out string assetPath, out _, out float extensionX, out _)) return;

            DrawExtensionLabel(assetPath, rect, extensionX);
        }

        private static bool TryGetListRowTextLayout(
            string guid, Rect rect,
            out string assetPath, out float nameEndX, out float extensionX, out bool isRow)
        {
            assetPath = FR2_Cache.GUIDToAssetPath(guid);
            nameEndX = 0f;
            extensionX = 0f;
            isRow = rect.height < 20f;
            if (!isRow || string.IsNullOrEmpty(assetPath)) return false;

            string assetName = System.IO.Path.GetFileNameWithoutExtension(assetPath);
            if (string.IsNullOrEmpty(assetName)) return false;

            if (!_labelWidthCache.TryGetValue(assetName, out float labelWidth))
            {
                var labelContent = FR2_GUIContent.FromString(assetName);
                labelWidth = EditorStyles.label.CalcSize(labelContent).x;
                _labelWidthCache[assetName] = labelWidth;
            }

            nameEndX = rect.x + labelWidth + ListViewIconIndent;
            extensionX = nameEndX + ExtensionLabelOffset;
            return true;
        }

        private static void DrawExtensionLabel(string assetPath, Rect rect, float extensionX)
        {
            if (FR2_SettingExt.projectExtensionDisplay != FR2_ProjectExtensionDisplayMode.Show) return;
            if (!TryGetFileExtension(assetPath, out string extension)) return;

            float extensionWidth = GetExtensionWidth(extension);
            var extensionRect = new Rect(extensionX, rect.y + ExtensionAlignDown, extensionWidth, rect.height);
            GUI.Label(extensionRect, FR2_GUIContent.FromString(extension), FR2_Theme.Current.AssetPathNormal);
        }

        private static float GetBadgeXAfterExtension(string assetPath, float badgeBaseX, float extensionX)
        {
            if (FR2_SettingExt.projectExtensionDisplay == FR2_ProjectExtensionDisplayMode.None) return badgeBaseX;
            if (!TryGetFileExtension(assetPath, out string extension)) return badgeBaseX;

            return extensionX + GetExtensionWidth(extension) + ExtensionGap;
        }

        private static bool TryGetFileExtension(string assetPath, out string extension)
        {
            extension = null;
            if (string.IsNullOrEmpty(assetPath) || AssetDatabase.IsValidFolder(assetPath)) return false;

            extension = System.IO.Path.GetExtension(assetPath);
            return !string.IsNullOrEmpty(extension);
        }

        private static float GetExtensionWidth(string extension)
        {
            if (_extensionWidthCache.TryGetValue(extension, out float width)) return width;

            width = FR2_Theme.Current.AssetPathNormal.CalcSize(FR2_GUIContent.FromString(extension)).x;
            _extensionWidthCache[extension] = width;
            return width;
        }
}
}
