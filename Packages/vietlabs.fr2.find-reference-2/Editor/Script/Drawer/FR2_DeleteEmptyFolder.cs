using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static vietlabs.fr2.FR2_Scope;
using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    internal class FR2_DeleteEmptyFolder : IRefDraw
    {
        private readonly IWindow _window;
        private bool _isProcessing;
        private float _progress;
        private List<string> _foldersToDelete = new List<string>();
        private List<string> _deletedFolders = new List<string>();
        private string _reportTitle;
        private int _currentIndex;
        private const int ChunkSize = 50;

        internal FR2_DeleteEmptyFolder(IWindow window, Func<FR2_RefDrawer.Sort> getSort, Func<FR2_RefDrawer.GroupMode> getGroup)
        {
            _window = window;
        }

        public IWindow window => _window;
        public int ElementCount() => _deletedFolders.Count;

        public bool Draw(Rect rect)
        {
            return GUI2.DrawClipped(rect, DrawLayout);
        }

        public bool DrawLayout()
        {
            using (VtLayout())
            {
                if (_isProcessing)
                {
                    DrawProgressBar();
                }
                else
                {
                    if (GUILayout.Button("Delete All Empty Folders", FR2_Theme.Current.ActionButtonHeight))
                    {
                        StartProcessing();
                    }
                    if (!string.IsNullOrEmpty(_reportTitle))
                    {
                        EditorGUILayout.HelpBox(_reportTitle, MessageType.Info);
                    }
                    if (_deletedFolders.Count > 0)
                    {
                        GUILayout.Space(10);
                        EditorGUILayout.LabelField("Deleted Folders:", EditorStyles.boldLabel);
                        using (VtLayout(EditorStyles.helpBox))
                        {
                            foreach (var folder in _deletedFolders.OrderBy(f => f))
                            {
                                EditorGUILayout.LabelField(folder, EditorStyles.miniLabel);
                            }
                        }
                    }
                }
            }
            GUILayout.FlexibleSpace();
            return true;
        }

        private void DrawProgressBar()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Deleting empty folders...", EditorStyles.boldLabel);
            Rect rect = FR2_Theme.Current.GetProgressBarRect();
            EditorGUI.ProgressBar(rect, _progress, _currentIndex < _foldersToDelete.Count ? _foldersToDelete[_currentIndex] : "Done");
            EditorGUILayout.Space();
            if (GUILayout.Button("Cancel", FR2_Theme.Current.CancelButtonHeight))
            {
                CancelProcessing();
            }
        }

        private void StartProcessing()
        {
            _isProcessing = true;
            _progress = 0f;
            _foldersToDelete.Clear();
            _deletedFolders.Clear();
            _reportTitle = null;
            _currentIndex = 0;
            FindAllEmptyFolders("Assets");
            _foldersToDelete = _foldersToDelete.Distinct().OrderByDescending(f => f.Length).ToList();

            // Every DeleteAsset fires the asset postprocessor; without this FR2 would schedule one full
            // incremental refresh per folder. Deletions are still recorded, FR2 refreshes once at the end.
            FR2_Cache.suppressRefresh = true;
            EditorApplication.update -= ProcessNextFolder;
            EditorApplication.update += ProcessNextFolder;
        }

        private void CancelProcessing()
        {
            FinishProcessing();
            _window.Repaint();
        }

        private void FinishProcessing()
        {
            EditorApplication.update -= ProcessNextFolder;
            _isProcessing = false;
            FR2_Cache.suppressRefresh = false;
            if (_deletedFolders.Count > 0) FR2_Cache.IncrementalRefresh();
        }

        private void ProcessNextFolder()
        {
            if (!_isProcessing || _currentIndex >= _foldersToDelete.Count)
            {
                bool completed = _isProcessing;
                FinishProcessing();
                if (completed) GenerateReport();
                _window.Repaint();
                return;
            }

            // Delete a chunk per tick inside one asset-editing block: Unity refreshes once per chunk
            // instead of once per folder (one DeleteAsset per frame took ~0.15s per folder).
            int end = Math.Min(_currentIndex + ChunkSize, _foldersToDelete.Count);
            AssetDatabase.StartAssetEditing();
            try
            {
                while (_currentIndex < end)
                {
                    // Advance first: a folder that fails is skipped instead of retried every tick.
                    string folder = _foldersToDelete[_currentIndex++];
                    if (!AssetDatabase.IsValidFolder(folder) || !IsEmptyFolder(folder)) continue;
                    if (AssetDatabase.DeleteAsset(folder)) _deletedFolders.Add(folder);
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            _progress = _currentIndex / (float)_foldersToDelete.Count;
            _window.Repaint();
        }

        private void FindAllEmptyFolders(string root)
        {
            foreach (var dir in Directory.GetDirectories(root))
            {
                if (IsHiddenFolder(dir)) continue;
                var normalized = dir.Replace("\\", "/");
                FindAllEmptyFolders(normalized);
                if (IsEmptyFolder(normalized))
                {
                    _foldersToDelete.Add(normalized);
                }
            }
        }

        // Unity does not import dot-folders or folders ending in ~, so what they hold is invisible to FR2:
        // such a folder is never deleted and makes every ancestor non-empty.
        private static bool IsHiddenFolder(string folder)
        {
            var name = Path.GetFileName(folder);
            return name.StartsWith(".") || name.EndsWith("~");
        }

        // Empty = nothing but .meta files, .DS_Store and empty sub-folders. Any other dot-file
        // (.gitkeep, .gitignore) is an explicit marker and counts as content.
        private static bool IsEmptyFolder(string folder)
        {
            foreach (var file in Directory.GetFiles(folder))
            {
                var fileName = Path.GetFileName(file);
                if (fileName == ".DS_Store") continue;
                if (!fileName.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) return false;
            }

            foreach (var dir in Directory.GetDirectories(folder))
            {
                if (IsHiddenFolder(dir)) return false;
                if (!IsEmptyFolder(dir.Replace("\\", "/"))) return false;
            }

            return true;
        }

        private void GenerateReport()
        {
            if (_deletedFolders.Count > 0)
            {
                _reportTitle = $"Deleted {_deletedFolders.Count} empty folder(s).";
            }
            else
            {
                _reportTitle = "No empty folders found.";
            }
        }

        // Public static method to delete all empty folders recursively from a root
        public static void DeleteAllEmptyFoldersRecursive(string root)
        {
            foreach (var dir in Directory.GetDirectories(root))
            {
                if (IsHiddenFolder(dir)) continue;
                DeleteAllEmptyFoldersRecursive(dir.Replace("\\", "/"));
                if (IsEmptyFolder(dir.Replace("\\", "/")))
                {
                    string relPath = dir.Replace("\\", "/");
                    if (relPath.StartsWith(Application.dataPath))
                    {
                        relPath = "Assets" + relPath.Substring(Application.dataPath.Length);
                    }
                    // Remove any double 'Assets' prefix
                    while (relPath.StartsWith("AssetsAssets/"))
                    {
                        relPath = relPath.Substring("Assets".Length);
                    }
                    // Ensure single 'Assets/' at the start
                    if (!relPath.StartsWith("Assets/"))
                    {
                        relPath = "Assets/" + relPath.TrimStart('/');
                    }
                    // File IO delete: delete folder and .meta file
                    string absPath = Path.Combine(Application.dataPath.Substring(0, Application.dataPath.Length - 6), relPath); // Remove 'Assets' from Application.dataPath
                    if (Directory.Exists(absPath))
                    {
                        Directory.Delete(absPath, true);
                    }
                    string metaPath = absPath + ".meta";
                    if (File.Exists(metaPath))
                    {
                        File.Delete(metaPath);
                    }
                }
            }
        }
    }
}