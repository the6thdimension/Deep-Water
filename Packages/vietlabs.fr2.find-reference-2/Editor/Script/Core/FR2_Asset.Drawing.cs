using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    internal partial class FR2_Asset
    {
        // ----------------------------- UI DRAWING & USER ACTIONS ---------------------------------------
        // PERFORMANCE OPTIMIZATIONS APPLIED:
        // 1. Per-asset GUI content caching using FR2_GUIContent shared cache
        // 2. Pre-calculated text widths to eliminate CalcSize() calls during drawing
        // 3. Cached icons, file sizes, and usage icons
        // 4. Extracted methods to reduce main Draw() complexity and branching
        // 5. Optimized color operations and removed duplicate GUI calls
        // 6. Early return for non-repaint events
        // 7. Proper cache invalidation when asset data changes

        internal void PopulateRowData(RowDrawData row, bool showPath, IWindow window,
            Action onShowDetails = null, FR2_Ref refContext = null, Color? nameColor = null, bool showExtension = true)
        {
            var cache = GetDrawCache();

            row.nameContent = cache.assetNameContent;
            row.secondaryContent = showExtension ? cache.extensionContent : null;
            row.icon = cache.cachedIcon;
            row.nameWidth = cache.assetNameWidthLabel;
            row.secondaryWidth = showExtension ? cache.extensionWidth : 0f;
            row.secondaryHighPriority = true;
            bool hasFolder = showPath && !string.IsNullOrEmpty(assetFolder);
            row.showPath = hasFolder;
            row.pathContent = hasFolder ? FR2_GUIContent.FromString(assetFolder) : null;
            row.pathWidth = hasFolder ? cache.assetFolderWidth : 0f;
            row.nameColor = nameColor;
            row.isMissing = IsMissing;

            row.state = RowState.Normal;
            row.selection = IsInUnitySelection() ? RowSelection.Blue 
                : !isBuiltIn && FR2_Bookmark.Contains(guid) ? RowSelection.Green 
                : RowSelection.None;

            row.onPing = Ping;
            row.onOpen = refContext?.addBy != null ? refContext.OpenAtReference : (Action)Open;
            row.onContextMenu = ShowContextMenu;

            row.ClearHoverActions();
            if (onShowDetails != null)
                row.AddHoverAction(FR2_GUIContent.FromString("...", "Show Details"), onShowDetails);
#if UNITY_2022_3_OR_NEWER
            row.AddHoverAction(FR2_GUIContent.FromString("P", "Open Properties"), OpenProperties);
#endif

            row.ClearColumns();
        }

        internal void SetColumnUsedByCount(RowDrawData row, int colIndex, MetadataColumn col)
        {
            int count = _usedByMap?.Count ?? 0;
            if (count <= 0) return;
            row.SetLeftColumnValue(colIndex, FR2_GUIContent.FromInt(count));
        }

        internal void SetColumnFileSize(RowDrawData row, int colIndex, MetadataColumn col)
        {
            if (!col.visible) return;
            if (m_fileSize <= 0 && !IsCriticalAsset()) FR2_FileSizeStore.Request(this);
            if (col.width <= 0f) return;
            if (fileSize <= 0) return;
            var cache = GetDrawCache();
            if (cache.fileSizeContent == null) return;
            row.SetRightColumnValue(colIndex, cache.fileSizeContent);
        }

        internal void MeasureColumnFileSize(MetadataColumn col)
        {
            if (fileSize <= 0) return;
            var cache = GetDrawCache();
            if (cache.fileSizeContent == null) return;
            col.UpdateWidth(cache.fileSizeWidth);
        }

        internal void SetColumnBundle(RowDrawData row, int colIndex, MetadataColumn col)
        {
            if (!col.visible || col.width <= 0f) return;
            var cache = GetDrawCache();
            if (cache.bundleContent == null) return;
            row.SetRightColumnValue(colIndex, cache.bundleContent);
        }

        internal void MeasureColumnBundle(MetadataColumn col)
        {
            var cache = GetDrawCache();
            if (cache.bundleContent == null) return;
            col.UpdateWidth(cache.bundleWidth);
        }

        internal void SetColumnAtlas(RowDrawData row, int colIndex, MetadataColumn col)
        {
            if (!col.visible || col.width <= 0f) return;
            var cache = GetDrawCache();
            if (cache.atlasContent == null) return;
            row.SetRightColumnValue(colIndex, cache.atlasContent);
        }

        internal void MeasureColumnAtlas(MetadataColumn col)
        {
            var cache = GetDrawCache();
            if (cache.atlasContent == null) return;
            col.UpdateWidth(cache.atlasWidth);
        }
        
        internal GenericMenu AddArray(
            GenericMenu menu, System.Collections.Generic.List<string> list, string prefix, string title,
            string emptyTitle, bool showAsset, int max = 10)
        {
            menu.AddItem(FR2_GUIContent.FromString(emptyTitle), true, null);
            return menu;
        }

        internal void CopyGUID()
        {
            EditorGUIUtility.systemCopyBuffer = guid;
            Debug.Log(guid);
        }

        internal void CopyName()
        {
            EditorGUIUtility.systemCopyBuffer = m_assetName;
            Debug.Log(m_assetName);
        }

        internal void CopyAssetPath()
        {
            EditorGUIUtility.systemCopyBuffer = m_assetPath;
            Debug.Log(m_assetPath);
        }

        internal void CopyAssetPathFull()
        {
            string fullName = new FileInfo(m_assetPath).FullName;
            EditorGUIUtility.systemCopyBuffer = fullName;
            Debug.Log(fullName);
        }

        internal void CopyAddressableAddress()
        {
            if (string.IsNullOrEmpty(m_addressable)) return;
            EditorGUIUtility.systemCopyBuffer = m_addressable;
            Debug.Log(m_addressable);
        }


        internal void RemoveFromSelection()
        {
            if (FR2_Bookmark.Contains(guid)) FR2_Bookmark.Remove(guid);
        }

        internal void AddToSelection()
        {
            if (!FR2_Bookmark.Contains(guid)) FR2_Bookmark.Add(guid);
        }

        private bool IsInUnitySelection()
        {
            if (!FR2_SelectionManager.TryGetActive(out var manager)) return false;
            return manager.AssetSelection.Contains(guid);
        }

        internal void Ping()
        {
            EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath(m_assetPath, typeof(UnityObject)));
        }

        internal void Open()
        {
            var path = m_assetPath;
            EditorApplication.delayCall += () =>
            {
                var obj = AssetDatabase.LoadAssetAtPath(path, typeof(UnityObject));
                if (obj != null) AssetDatabase.OpenAsset(obj);
            };
        }

        internal void OpenProperties()
        {
#if UNITY_2022_3_OR_NEWER
            var obj = AssetDatabase.LoadAssetAtPath(m_assetPath, typeof(UnityObject));
            if (obj != null)
            {
                EditorUtility.OpenPropertyEditor(obj);
            }
#endif
        }

        private void ShowContextMenu()
        {
            var menu = new GenericMenu();
            if (extension == ".prefab") menu.AddItem(FR2_GUIContent.FromString("Edit in Scene"), false, EditPrefab);

            menu.AddItem(FR2_GUIContent.FromString("Open"), false, Open);
            menu.AddItem(FR2_GUIContent.FromString("Ping"), false, Ping);
            #if UNITY_2022_3_OR_NEWER
            menu.AddItem(FR2_GUIContent.FromString("Properties..."), false, OpenProperties);
            #endif
            menu.AddItem(FR2_GUIContent.FromString(guid), false, CopyGUID);

            menu.AddSeparator(string.Empty);
            menu.AddItem(FR2_GUIContent.FromString("Copy path"), false, CopyAssetPath);
            menu.AddItem(FR2_GUIContent.FromString("Copy full path"), false, CopyAssetPathFull);
            if (!string.IsNullOrEmpty(m_addressable))
                menu.AddItem(FR2_GUIContent.FromString("Copy address"), false, CopyAddressableAddress);

            menu.ShowAsContext();
        }

        internal void EditPrefab()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(m_assetPath);
            if (prefab != null)
            {
                PrefabUtility.InstantiatePrefab(prefab);
            }
        }
    }
} 