using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
namespace vietlabs.fr2
{
    [Serializable] internal class FR2_SettingExt
    {
        internal const int ReferenceCountOffsetMin = 0;
        internal const int ReferenceCountOffsetMax = 200;
        internal const float ProjectReferenceCountOffsetBaseline = 4f;

        public static bool IsAvailable => _isAvailable;

        internal const int DirtyTrackingLimitMin = 100;
        internal const int DirtyTrackingLimitMax = 100000;
        internal const int DirtyTrackingLimitDefault = 100;

        public static FR2_AssetRefreshMode assetRefreshMode
        {
            get => inst._refreshMode;
            set
            {
                if (inst._refreshMode == value) return;
                inst._refreshMode = value;
                inst.SyncAssetTrackingFromRefreshMode();
                ScheduleSave();
                FR2_OperationGate.Invalidate();
                FR2_Setting.NotifyChanged(SettingKeys.AssetRefreshMode);
            }
        }

        internal static bool IsAssetChangeTrackingEnabled =>
            FR2_OperationPolicyResolver.IsAssetChangeTrackingEnabled(inst._refreshMode, FR2_EditorGate.IsRuntimeManualOnly);

        public static FR2_AssetTracking assetTracking
        {
            get => inst._assetTracking;
            set
            {
                if (inst._assetTracking == value) return;
                inst._assetTracking = value;
                if (value == FR2_AssetTracking.None)
                    inst._refreshMode = FR2_AssetRefreshMode.Manual;
                else if (inst._refreshMode == FR2_AssetRefreshMode.Manual)
                    inst._refreshMode = FR2_AssetRefreshMode.Auto;
                ScheduleSave();
                FR2_OperationGate.Invalidate();
                FR2_Setting.NotifyChanged(SettingKeys.AssetTracking);
            }
        }

        public static int dirtyTrackingLimit
        {
            get => inst._dirtyTrackingLimit;
            set
            {
                value = Mathf.Clamp(value, DirtyTrackingLimitMin, DirtyTrackingLimitMax);
                if (inst._dirtyTrackingLimit == value) return;
                inst._dirtyTrackingLimit = value;
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.DirtyTrackingLimit);
            }
        }

        public static FR2_SceneRefreshMode sceneRefreshMode
        {
            get => inst._sceneRefreshMode;
            set
            {
                if (inst._sceneRefreshMode == value) return;
                inst._sceneRefreshMode = value;
                ScheduleSave();
                FR2_OperationGate.Invalidate();
                if (value == FR2_SceneRefreshMode.Off)
                    FR2_SceneCache.PauseScans();
                FR2_Setting.NotifyChanged(SettingKeys.SceneRefreshMode);
            }
        }

        public static bool isAutoRefreshEnabled
        {
            get
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return false;
                if (!IsAvailable || disable || userDisabled) return false;
                if (!FR2_WindowRegistry.IsOpen) return false;
                if (!IsAssetChangeTrackingEnabled) return false;
                return assetRefreshMode == FR2_AssetRefreshMode.Always;
            }
        }

        public static bool isSceneAutoRefreshEnabled
        {
            get
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return false;
                if (!IsAvailable || disable || userDisabled) return false;
                if (!FR2_WindowRegistry.IsOpen) return false;
                return sceneRefreshMode == FR2_SceneRefreshMode.Always;
            }
        }

        public static bool isSceneFocusRefreshEnabled
        {
            get
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return false;
                if (!IsAvailable || disable || userDisabled) return false;
                return sceneRefreshMode == FR2_SceneRefreshMode.Auto;
            }
        }

        public static bool isSceneTrackingEnabled
        {
            get
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return false;
                if (!IsAvailable || disable || userDisabled) return false;
                if (!FR2_WindowRegistry.IsOpen) return false;
                return sceneRefreshMode == FR2_SceneRefreshMode.Always
                    || sceneRefreshMode == FR2_SceneRefreshMode.Auto;
            }
        }
        
        public static bool disable
        {
            get => inst.internalDisabled;
            set => inst.internalDisabled = value;
        }
        
        internal static bool userDisabled => inst._disabled;
        
        /// <summary>All persisted settings as readable JSON (used by the error report).</summary>
        internal static string ToDiagnosticJson()
        {
            EnsureLoadedFromDisk();
            return JsonUtility.ToJson(inst, true);
        }

        public static bool hideToolsWarning
        {
            get => inst._hideToolsWarning;
            set
            {
                if (inst._hideToolsWarning == value) return;
                inst._hideToolsWarning = value;
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.ProjectSettings);
            }
        }

        public static bool aggressiveUnusedCheck
        {
            get => inst._aggressiveUnusedCheck;
            set
            {
                if (inst._aggressiveUnusedCheck == value) return;
                inst._aggressiveUnusedCheck = value;
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.ProjectSettings);
            }
        }

        public static bool hideUnusedInfo
        {
            get => inst._hideUnusedInfo;
            set
            {
                if (inst._hideUnusedInfo == value) return;
                inst._hideUnusedInfo = value;
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.ProjectSettings);
            }
        }

        public static bool isGitProject
        {
            get => inst._isGitProject;
            set
            {
                if (inst._isGitProject == value) return;
                inst._isGitProject = value;
                ScheduleSave();
            }
        }

        public static bool gitIgnoreAdded
        {
            get => inst._gitIgnoreAdded;
            set
            {
                if (inst._gitIgnoreAdded == value) return;
                inst._gitIgnoreAdded = value;
                
                ScheduleSave();
            }
        }
        
        public static bool hideGitIgnoreWarning
        {
            get => inst._hideGitIgnoreWarning;
            set
            {
                if (inst._hideGitIgnoreWarning == value) return;
                inst._hideGitIgnoreWarning = value;
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.ProjectSettings);
            }
        }
        
        public static bool showHierarchyReferenceCount
        {
            get => inst._showHierarchyReferenceCount;
            set
            {
                if (inst._showHierarchyReferenceCount == value) return;
                inst._showHierarchyReferenceCount = value;
                
                FR2_HierarchyReferenceIndicator.SetEnabled(value);
                EditorApplication.RepaintHierarchyWindow();
                
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.ShowHierarchyReferenceCount);
            }
        }
        
        public static float hierarchyReferenceCountOffset
        {
            get => inst._hierarchyReferenceCountOffset;
            set
            {
                value = Mathf.Clamp(value, ReferenceCountOffsetMin, ReferenceCountOffsetMax);
                if (Mathf.Approximately(inst._hierarchyReferenceCountOffset, value)) return;
                inst._hierarchyReferenceCountOffset = value;
                
                EditorApplication.RepaintHierarchyWindow();
                
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.HierarchyReferenceCountOffset);
            }
        }
        
        public static float projectReferenceCountOffset
        {
            get => inst._projectReferenceCountOffset;
            set
            {
                value = Mathf.Clamp(value, ReferenceCountOffsetMin, ReferenceCountOffsetMax);
                if (Mathf.Approximately(inst._projectReferenceCountOffset, value)) return;
                inst._projectReferenceCountOffset = value;
                
                EditorApplication.RepaintProjectWindow();
                
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.ProjectReferenceCountOffset);
            }
        }

        internal static float projectReferenceCountOffsetDraw =>
            inst._projectReferenceCountOffset + ProjectReferenceCountOffsetBaseline;

        public static FR2_ProjectExtensionDisplayMode projectExtensionDisplay
        {
            get => inst._projectExtensionDisplay;
            set
            {
                if (inst._projectExtensionDisplay == value) return;
                inst._projectExtensionDisplay = value;

                EditorApplication.RepaintProjectWindow();
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.ProjectExtensionDisplay);
            }
        }
        
        public static FR2_ProjectCountStyle projectCountStyle
        {
            get => inst._projectCountStyle;
            set
            {
                if (inst._projectCountStyle == value) return;
                inst._projectCountStyle = value;

                EditorApplication.RepaintProjectWindow();
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.ProjectCountStyle);
            }
        }

        public static bool dbValidation
        {
            get => inst._dbValidation;
            set
            {
                if (inst._dbValidation == value) return;
                inst._dbValidation = value;
                
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.DbValidation);
            }
        }
        
        /// <summary>
        /// When true, log parser fallback warnings (e.g. "Missed GUID") for debugging.
        /// When false (default), suppress these - refs are still found via ExtractGuid fallback.
        /// </summary>
        public static bool parserVerbose
        {
            get => inst._parserVerbose;
            set
            {
                if (inst._parserVerbose == value) return;
                inst._parserVerbose = value;
                
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.ParserVerbose);
            }
        }
        
        public static bool showPackagesAndBuiltIn
        {
            get => showPackageAssets && showBuiltinAssets;
            set
            {
                if (showPackageAssets == value && showBuiltinAssets == value) return;
                showPackageAssets = value;
                showBuiltinAssets = value;
            }
        }

        public static bool showPackageAssets
        {
            get => inst._showPackageAssets;
            set
            {
                if (inst._showPackageAssets == value) return;
                inst._showPackageAssets = value;
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.HidePackagesAndBuiltIn);
            }
        }

        public static bool showBuiltinAssets
        {
            get => inst._showBuiltinAssets;
            set
            {
                if (inst._showBuiltinAssets == value) return;
                inst._showBuiltinAssets = value;
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.HidePackagesAndBuiltIn);
            }
        }

        internal static bool IsAssetSourceVisible(FR2_Asset asset)
        {
            if (asset == null) return true;
            if (asset.isBuiltIn) return showBuiltinAssets;
            if (asset.inPackages) return showPackageAssets;
            return true;
        }
        
        public static int maxSelectionCount
        {
            get => inst._maxSelectionCount;
            set
            {
                if (inst._maxSelectionCount == value) return;
                inst._maxSelectionCount = Mathf.Max(1, value);
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.ProjectSettings);
            }
        }
        
        public static int bfsFrontierCap
        {
            get => inst._bfsFrontierCap;
            set
            {
                if (inst._bfsFrontierCap == value) return;
                inst._bfsFrontierCap = Mathf.Clamp(value, 1000, 500000);
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.ProjectSettings);
            }
        }

        public static bool referenceCount
        {
            get => inst._referenceCount;
            set
            {
                if (inst._referenceCount == value) return;
                inst._referenceCount = value;
                EditorApplication.RepaintProjectWindow();
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.ShowReferenceCount);
            }
        }

        public static bool alternateRowColor
        {
            get => inst._alternateRowColor;
            set
            {
                if (inst._alternateRowColor == value) return;
                inst._alternateRowColor = value;
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.AlternateRowColor);
            }
        }

        public static Color32 rowColor
        {
            get => inst._rowColor;
            set
            {
                if (inst._rowColor.Equals(value)) return;
                inst._rowColor = value;
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.RowColor);
            }
        }

        public static int treeIndent
        {
            get => inst._treeIndent;
            set
            {
                if (inst._treeIndent == value) return;
                inst._treeIndent = value;
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.TreeIndent);
            }
        }

        public static bool manualRefreshSelection
        {
            get => inst._manualRefreshSelection;
            set
            {
                if (inst._manualRefreshSelection == value) return;
                inst._manualRefreshSelection = value;
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.ManualRefreshSelection);
            }
        }

        public static bool showSubAssetFileId
        {
            get => inst._showSubAssetFileId;
            set
            {
                if (inst._showSubAssetFileId == value) return;
                inst._showSubAssetFileId = value;
                EditorApplication.RepaintProjectWindow();
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.ProjectSettings);
            }
        }

        public static bool showFileSize
        {
            get => inst._showFileSize;
            set
            {
                if (inst._showFileSize == value) return;
                inst._showFileSize = value;
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.ProjectSettings);
            }
        }

        public static bool displayFileSize
        {
            get => inst._displayFileSize;
            set
            {
                if (inst._displayFileSize == value) return;
                inst._displayFileSize = value;
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.ProjectSettings);
            }
        }

        public static bool displayAtlasName
        {
            get => inst._displayAtlasName;
            set
            {
                if (inst._displayAtlasName == value) return;
                inst._displayAtlasName = value;
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.ProjectSettings);
            }
        }

        public static bool displayAssetBundleName
        {
            get => inst._displayAssetBundleName;
            set
            {
                if (inst._displayAssetBundleName == value) return;
                inst._displayAssetBundleName = value;
                ScheduleSave();
                FR2_Setting.NotifyChanged(SettingKeys.ProjectSettings);
            }
        }

        public static int excludeTypes => inst._excludeTypes;

        public static bool HasTypeExcluded => inst._excludeTypes != 0;

        public static IReadOnlyList<string> listIgnore => inst._ignore;

        internal static void InvalidateIgnoreCache() => inst._ignoreCache = null;

        internal static HashSet<string> IgnoreAsset
        {
            get
            {
                if (inst._ignoreCache != null) return inst._ignoreCache;
                inst._ignoreCache = new HashSet<string>(inst._ignore);
                return inst._ignoreCache;
            }
        }

        internal static bool IsAssetPathIgnored(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return false;
            var h = IgnoreAsset;
            if (h.Count == 0) return false;
            foreach (string item in h)
            {
                if (assetPath.StartsWith(item, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        internal static void AddIgnore(string path)
        {
            if (string.IsNullOrEmpty(path) || IgnoreAsset.Contains(path) || path == "Assets") return;
            inst._ignore.Add(path);
            ScheduleSave();
            NotifyIgnoreChanged();
        }

        internal static void RemoveIgnore(string path)
        {
            if (!IgnoreAsset.Contains(path)) return;
            inst._ignore.Remove(path);
            ScheduleSave();
            NotifyIgnoreChanged();
        }

        internal static void NotifyIgnoreChanged()
        {
            InvalidateIgnoreCache();
            FR2_AssetGroupDrawer.SetDirtyIgnore();
            FR2_CacheHelper.InitIgnore();
            FR2_Asset.ignoreTS = Time.realtimeSinceStartup;
            FR2_Event.DispatchGlobal<IgnoreChangedEvent>();
        }

        internal static bool IsTypeExcluded(int type) => ((inst._excludeTypes >> type) & 1) != 0;

        internal static void ToggleTypeExclude(int type)
        {
            bool excluded = IsTypeExcluded(type);
            if (excluded) inst._excludeTypes &= ~(1 << type);
            else inst._excludeTypes |= 1 << type;
            FR2_Event.DispatchGlobal(new SettingChangedEvent(SettingKeys.TypeFilter));
            FR2_Unity.RepaintFR2Windows();
        }

        internal static bool IsIncludeAllType() =>
            inst._excludeTypes == 0
            || Mathf.Abs(inst._excludeTypes) == Mathf.Pow(2, FR2_AssetGroupDrawer.FILTERS.Length);

        internal static void ExcludeAllType()
        {
            if (inst._excludeTypes == -1) return;
            inst._excludeTypes = -1;
            FR2_Event.DispatchGlobal(new SettingChangedEvent(SettingKeys.TypeFilter));
        }

        internal static void IncludeAllType()
        {
            if (inst._excludeTypes == 0) return;
            inst._excludeTypes = 0;
            FR2_Event.DispatchGlobal(new SettingChangedEvent(SettingKeys.TypeFilter));
        }

        public static IReadOnlyList<string> scopeFolderPaths => inst._scopeFolderPaths;

        public static bool AddScopeFolder(string path)
        {
            string normalized = NormalizeScopePath(path);
            if (string.IsNullOrEmpty(normalized)) return false;
            if (inst._scopeFolderPaths.Contains(normalized)) return false;
            inst._scopeFolderPaths.Add(normalized);
            FR2_Setting.NotifyChanged(SettingKeys.ScopeFolder);
            return true;
        }

        public static bool RemoveScopeFolder(string path)
        {
            string normalized = NormalizeScopePath(path);
            if (!inst._scopeFolderPaths.Remove(normalized)) return false;
            inst._disabledScopeFolderPaths.Remove(normalized);
            FR2_Setting.NotifyChanged(SettingKeys.ScopeFolder);
            return true;
        }

        public static bool IsScopeFolderEnabled(string path) => !inst._disabledScopeFolderPaths.Contains(path);

        // Whole project is in scope whenever no folder chip is enabled
        public static int enabledScopeFolderCount => inst._scopeFolderPaths.Count - inst._disabledScopeFolderPaths.Count;

        public static string firstEnabledScopeFolder
        {
            get
            {
                foreach (string scope in inst._scopeFolderPaths)
                    if (IsScopeFolderEnabled(scope)) return scope;
                return null;
            }
        }

        public static void ToggleScopeFolder(string path)
        {
            if (!inst._scopeFolderPaths.Contains(path)) return;
            if (!inst._disabledScopeFolderPaths.Remove(path)) inst._disabledScopeFolderPaths.Add(path);
            FR2_Setting.NotifyChanged(SettingKeys.ScopeFolder);
        }

        public static void DisableAllScopeFolders()
        {
            if (enabledScopeFolderCount == 0) return;
            inst._disabledScopeFolderPaths.Clear();
            inst._disabledScopeFolderPaths.AddRange(inst._scopeFolderPaths);
            FR2_Setting.NotifyChanged(SettingKeys.ScopeFolder);
        }

        internal static bool IsPathInScope(string assetPath)
        {
            if (enabledScopeFolderCount == 0) return true;
            if (string.IsNullOrEmpty(assetPath)) return false;

            for (int i = 0; i < inst._scopeFolderPaths.Count; i++)
            {
                string scope = inst._scopeFolderPaths[i];
                if (!IsScopeFolderEnabled(scope)) continue;
                if (PathMatchesScope(assetPath, scope)) return true;
            }

            return false;
        }

        private static bool PathMatchesScope(string assetPath, string scope)
        {
            return assetPath.Equals(scope, StringComparison.Ordinal)
                || (assetPath.StartsWith(scope, StringComparison.Ordinal)
                    && assetPath.Length > scope.Length
                    && assetPath[scope.Length] == '/');
        }

        private static string NormalizeScopePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;
            path = path.Trim().TrimEnd('/');
            if (!path.StartsWith("Assets/", StringComparison.Ordinal)) return string.Empty;
            return path;
        }
        
        private const string SettingsPath = "Library/FR2/fr2.cfg";
        private const string TeamDefaultsPath = "ProjectSettings/fr2-settings.asset";
        private static FR2_SettingExt inst;
        private static bool _isAvailable;
        private static bool _loadedFromDisk;

        static FR2_SettingExt()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            inst = new FR2_SettingExt();
            RefreshAvailability();
        }

        internal static void EnsureLoadedFromDisk()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            if (_loadedFromDisk) return;
            _loadedFromDisk = true;
            RefreshAvailability();
            if (!_isAvailable) return;

            try
            {
                string content = File.ReadAllText(SettingsPath);
                JsonUtility.FromJsonOverwrite(content, inst);
                ClampReferenceCountOffsets();
                ClampDirtyTrackingLimit();
                inst.SyncAssetTrackingFromRefreshMode();
            }
            catch (Exception e)
            {
                FR2_LOG.LogWarning(e);
            }
        }

        // The exported file only seeds machines that have no Library/FR2/fr2.cfg yet; it never overrides local settings.
        internal static void ExportTeamDefaults()
        {
            EnsureLoadedFromDisk();
            File.WriteAllText(TeamDefaultsPath, JsonUtility.ToJson(inst, true));
            FR2_LOG.Log($"FR2 settings exported to {TeamDefaultsPath}");
        }

        internal static void EnsureSettingsFile()
        {
            if (FR2_EditorGate.BatchModeBlocked) return;
            if (_isAvailable) return;

            Directory.CreateDirectory("Library/FR2/");
            inst = new FR2_SettingExt();
            inst._refreshMode = FR2_AssetRefreshMode.Auto;
            inst._dirtyTrackingLimit = DirtyTrackingLimitDefault;
            inst._sceneRefreshMode = FR2_SceneRefreshMode.Auto;
            if (File.Exists(TeamDefaultsPath)) JsonUtility.FromJsonOverwrite(File.ReadAllText(TeamDefaultsPath), inst);
            ClampReferenceCountOffsets();
            ClampDirtyTrackingLimit();
            inst.SyncAssetTrackingFromRefreshMode();
            File.WriteAllText(SettingsPath, JsonUtility.ToJson(inst));
            RefreshAvailability();
            _loadedFromDisk = true;
            FR2_OperationGate.Invalidate();
        }

        private static void RefreshAvailability()
        {
            _isAvailable = File.Exists(SettingsPath);
        }

        private static void ClampReferenceCountOffsets()
        {
            inst._hierarchyReferenceCountOffset = Mathf.Clamp(
                inst._hierarchyReferenceCountOffset, ReferenceCountOffsetMin, ReferenceCountOffsetMax);
            inst._projectReferenceCountOffset = Mathf.Clamp(
                inst._projectReferenceCountOffset, ReferenceCountOffsetMin, ReferenceCountOffsetMax);
        }

        private static void ClampDirtyTrackingLimit()
        {
            inst._dirtyTrackingLimit = Mathf.Clamp(
                inst._dirtyTrackingLimit, DirtyTrackingLimitMin, DirtyTrackingLimitMax);
        }

        static void DelaySave()
        {
            EditorApplication.update -= DelaySave;
            if (FR2_EditorGate.BatchModeBlocked) return;

            try
            {
                Directory.CreateDirectory("Library/FR2/");
                File.WriteAllText(SettingsPath, JsonUtility.ToJson(inst));
                RefreshAvailability();
            }
            catch (Exception e)
            {
                FR2_LOG.LogWarning(e);
            }
        }

        private static void ScheduleSave()
        {
            EditorApplication.update -= DelaySave;
            EditorApplication.update += DelaySave;
        }
        
        [SerializeField] private bool _disableInPlayMode = true;
        [SerializeField] private bool _disabled;
        [SerializeField] private FR2_AssetRefreshMode _refreshMode = FR2_AssetRefreshMode.Auto;
        [SerializeField] private FR2_AssetTracking _assetTracking = FR2_AssetTracking.Auto;
        [SerializeField] private int _dirtyTrackingLimit = DirtyTrackingLimitDefault;
        [SerializeField] private FR2_SceneRefreshMode _sceneRefreshMode = FR2_SceneRefreshMode.Auto;
        [SerializeField] private bool _hideToolsWarning;
        [SerializeField] private bool _hideUnusedInfo;
        [SerializeField] private bool _aggressiveUnusedCheck;
        [SerializeField] private bool _isGitProject;
        [SerializeField] private bool _gitIgnoreAdded;
        [SerializeField] private bool _hideGitIgnoreWarning;
        [SerializeField] private bool _showHierarchyReferenceCount = true;
        [SerializeField] private float _hierarchyReferenceCountOffset = 0f;
        [SerializeField] private float _projectReferenceCountOffset = 0f;
        [SerializeField] private FR2_ProjectExtensionDisplayMode _projectExtensionDisplay;
        [SerializeField] private FR2_ProjectCountStyle _projectCountStyle;
        [SerializeField] private bool _dbValidation = false;
        [SerializeField] private bool _parserVerbose = false;
        [SerializeField] private bool _showPackageAssets = true;
        [SerializeField] private bool _showBuiltinAssets = true;
        [SerializeField] private int _maxSelectionCount = 100;
        [SerializeField] private int _bfsFrontierCap = 50000;
        [NonSerialized] private List<string> _scopeFolderPaths = new List<string>();
        [NonSerialized] private List<string> _disabledScopeFolderPaths = new List<string>();
        [SerializeField] private List<string> _ignore = new List<string>();
        [SerializeField] private bool _alternateRowColor = true;
        [NonSerialized] private int _excludeTypes;
        [SerializeField] private bool _referenceCount = true;
        [SerializeField] private bool _showSubAssetFileId;
        [SerializeField] private bool _showFileSize;
        [SerializeField] private bool _displayFileSize = true;
        [SerializeField] private bool _displayAtlasName;
        [SerializeField] private bool _displayAssetBundleName;
        [SerializeField] private int _treeIndent = 8;
        [SerializeField] private bool _manualRefreshSelection;
        [SerializeField] private Color32 _rowColor = new Color32(0, 0, 0, 12);

        [NonSerialized] private HashSet<string> _ignoreCache;

        private void SyncAssetTrackingFromRefreshMode()
        {
            _assetTracking = _refreshMode == FR2_AssetRefreshMode.Manual
                ? FR2_AssetTracking.None
                : FR2_AssetTracking.Auto;
        }

        private bool internalDisabled
        {
            get => _disabled || (_disableInPlayMode && EditorApplication.isPlayingOrWillChangePlaymode);
            set
            {
                ref bool disableRef = ref _disabled;
                if (EditorApplication.isPlayingOrWillChangePlaymode) disableRef = ref _disableInPlayMode;
                
                if (disableRef == value) return;
                disableRef = value;
                
                // disable at runtime: only disable `disableInPlayMode`
                // enable at runtime: enable all
                if (!value) _disabled = false;
                ScheduleSave();
                FR2_OperationGate.Invalidate();
                FR2_Setting.NotifyChanged(SettingKeys.Disable);
            }
        }
    }
}
