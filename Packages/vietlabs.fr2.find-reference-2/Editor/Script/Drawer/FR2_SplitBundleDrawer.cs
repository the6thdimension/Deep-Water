using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    internal class FR2_SplitBundleDrawer : IRefDraw
    {
        private const string COMMONLY_SHARED = "Commonly shared";
        private const string PARTIALLY_SHARED = "Partially shared (2+)";
        private const string NOT_SHARED = "(not shared)";

        private readonly FR2_RefDrawer _drawer;
        private readonly IWindow _window;
        internal Dictionary<string, FR2_Ref> refs;
        private readonly Dictionary<string, GUIContent> _sourceContents = new Dictionary<string, GUIContent>();
        private readonly Dictionary<string, FR2_Asset> _sourceAssetByName = new Dictionary<string, FR2_Asset>();

        private string[] _sourceGuids = Array.Empty<string>();

        internal bool separateNotShared;
        internal bool moveSources = true;
        internal bool organize = true;

        internal FR2_SplitBundleDrawer(IWindow window, Func<FR2_RefDrawer.Sort> getSortMode, Func<FR2_RefDrawer.GroupMode> getGroupMode)
        {
            _window = window;
            var w = window as FR2_WindowAll;
            var vs = w?.settings.toolView;

            _drawer = new FR2_RefDrawer(new FR2_RefDrawer.AssetDrawingConfig
            {
                window = window,
                getSortMode = getSortMode,
                getGroupMode = getGroupMode,
                showFullPath = vs?.showFullPath ?? true,
                showFileSize = vs?.showFileSize ?? false,
                showExtension = vs?.showExtension ?? false,
                showAddressable = vs?.showAddressable ?? false,
                showAssetBundleName = vs?.showBundleName ?? false,
                showUsageType = false,
                showToggle = true,
                applyAssetPanelFilters = true,
                selectionPadLeft = w != null ? FR2_WindowAll.TOOL_SELECTION_PAD_LEFT : 0f,
                shouldShowExtension = () => vs?.showExtension ?? false
            })
            {
                messageNoRefs = "No shared dependencies found!",
                messageEmpty = "Select at least 2 assets to inspect common dependencies",
                customGetGroup = GetGroup,
                customSort = SortBySourceName,
                customDrawGroupLabel = DrawGroupLabel,
                customSortGroup = SortGroups
            };

            _drawer.optionalRightColumnContent = GetSourceColumnContent;

            _drawer.SetDirty();
        }

        public IWindow window => _window;
        public FR2_RefDrawer Drawer => _drawer;
        public int ElementCount() => refs?.Count ?? 0;

        public bool Draw(Rect rect) => _drawer.Draw(rect);

        public bool DrawLayout() => _drawer.DrawLayout();

        public void SetDirty() => _drawer.SetDirty();

        public void RefreshSort() => _drawer.RefreshSort();

        internal void Reset(string[] guids)
        {
            _sourceGuids = guids ?? Array.Empty<string>();
            refs = FindSharedUsage(guids);
            _drawer.SetRefs(refs, guids != null && guids.Length >= 2);
            _drawer.SetDirty();
        }

        internal bool hasVisibleAssets => _drawer.list != null && _drawer.list.Count > 0;

        internal void SplitIntoFolders(FR2_AssetOrganizer organizer)
        {
            var movesByGroup = new Dictionary<string, List<string>>();
            var folderSegments = new List<string[]>();
            var visible = _drawer.list;
            var total = 0;

            for (var i = 0; i < visible.Count; i++)
            {
                var asset = visible[i].asset;
                if (!visible[i].isSelected()) continue;
                if (asset == null || asset.IsFolder || asset.IsMissing || !IsMovable(asset.assetPath)) continue;

                string group = GetGroup(visible[i]);
                if (!movesByGroup.TryGetValue(group, out var paths))
                {
                    paths = new List<string>();
                    movesByGroup[group] = paths;
                }

                paths.Add(asset.assetPath);
                folderSegments.Add(asset.assetPath.Substring(0, asset.assetPath.LastIndexOf('/')).Split('/'));
                total++;
            }

            for (var i = 0; separateNotShared && moveSources && i < _sourceGuids.Length; i++)
            {
                var source = FR2_Cache.GetAsset(_sourceGuids[i]);
                if (source == null || source.IsFolder || source.IsMissing || !IsMovable(source.assetPath)) continue;
                if (!movesByGroup.TryGetValue(source.assetName, out var sourcePaths)) continue;

                sourcePaths.Add(source.assetPath);
                folderSegments.Add(source.assetPath.Substring(0, source.assetPath.LastIndexOf('/')).Split('/'));
                total++;
            }

            if (total == 0) return;

            string root = CommonFolder(folderSegments);
            string organizeNote = organize ? " and organize them by type" : string.Empty;
            if (!EditorUtility.DisplayDialog("Split Dependencies",
                    $"Move {total} assets into {movesByGroup.Count} folders under {root}{organizeNote}?",
                    "Split", "Cancel")) return;

            var assetsByFolder = new Dictionary<string, List<string>>();
            foreach (var kvp in movesByGroup)
            {
                string folderName = string.Join("_", kvp.Key.Split(Path.GetInvalidFileNameChars())).Trim();
                assetsByFolder[root + "/" + folderName] = kvp.Value;
            }

            FR2_LOG.Log($"[FR2] Split Dependencies moving {total} assets into {assetsByFolder.Count} folders under {root}");
            organizer.MoveAssets(assetsByFolder, organize, $"Split Dependencies ({total} assets)");
        }

        // Only project assets under Assets/ move: built-in and package assets are not ours, Unity special folders
        // are load-by-path or by convention, ignored folders are third-party, and moving a .cs file would trigger a recompile.
        private static bool IsMovable(string path)
        {
            if (!path.StartsWith("Assets/", StringComparison.Ordinal)) return false;
            if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) return false;
            if (path.IsInSpecialFolder()) return false;
            return !FR2_Setting.IsAssetPathIgnored(path);
        }

        private static string CommonFolder(List<string[]> folderSegments)
        {
            string[] common = folderSegments[0];
            var length = common.Length;
            for (var i = 1; i < folderSegments.Count; i++)
            {
                string[] other = folderSegments[i];
                var n = 0;
                while (n < length && n < other.Length && common[n] == other[n]) n++;
                length = n;
            }

            return string.Join("/", common, 0, length);
        }

        private GUIContent GetSourceColumnContent(FR2_Ref rf)
        {
            if (rf.asset == null) return null;
            if (rf.group == COMMONLY_SHARED) return null;
            _sourceContents.TryGetValue(rf.asset.guid, out var content);
            return content;
        }

        private string GetGroup(FR2_Ref rf)
        {
            string g = rf.group ?? "(unknown)";
            if (!separateNotShared) return g;
            if (g != NOT_SHARED) return g;
            return rf.addBy?.assetName ?? NOT_SHARED;
        }

        private Dictionary<string, FR2_Ref> FindSharedUsage(string[] guids)
        {
            var result = new Dictionary<string, FR2_Ref>();
            _sourceContents.Clear();
            _sourceAssetByName.Clear();
            if (guids == null || guids.Length < 2) return result;

            var depToSources = new Dictionary<string, List<int>>();
            var temp = new string[1];

            for (var i = 0; i < guids.Length; i++)
            {
                string guid = guids[i];
                var asset = FR2_Cache.GetAsset(guid);
                if (asset == null || asset.inPackages || asset.IsFolder) continue;

                temp[0] = guid;
                var usageGUIDs = FR2_Cache.FindUsage(temp);
                if (usageGUIDs == null) continue;

                for (var j = 0; j < usageGUIDs.Count; j++)
                {
                    string depGuid = usageGUIDs[j];
                    if (depGuid == guid) continue;

                    if (!depToSources.TryGetValue(depGuid, out var indices))
                    {
                        indices = new List<int>();
                        depToSources[depGuid] = indices;
                    }

                    if (!indices.Contains(i)) indices.Add(i);
                }
            }

            for (var i = 0; i < guids.Length; i++)
                depToSources.Remove(guids[i]);

            int totalSources = guids.Length;
            foreach (var kvp in depToSources)
            {
                var depAsset = FR2_Cache.GetAsset(kvp.Key);
                if (depAsset == null || depAsset.IsMissing) continue;

                int count = kvp.Value.Count;
                string group;
                if (count >= totalSources) group = COMMONLY_SHARED;
                else if (count >= 2) group = PARTIALLY_SHARED;
                else group = NOT_SHARED;

                int firstIdx = kvp.Value[0];
                var addByAsset = FR2_Cache.GetAsset(guids[firstIdx]);

                result[kvp.Key] = new FR2_Ref(0, 1, depAsset, addByAsset) { group = group };

                if (addByAsset != null && !_sourceAssetByName.ContainsKey(addByAsset.assetName))
                    _sourceAssetByName[addByAsset.assetName] = addByAsset;

                if (group != COMMONLY_SHARED)
                    _sourceContents[kvp.Key] = BuildSourceContent(kvp.Value, guids);
            }

            return result;
        }

        private void DrawGroupLabel(Rect r, string label, int childCount)
        {
            if (!separateNotShared || !_sourceAssetByName.TryGetValue(label, out var asset))
            {
                GUI.Label(r, FR2_GUIContent.FromString(label), EditorStyles.label);
                return;
            }

            Texture tex = AssetDatabase.GetCachedIcon(asset.assetPath);
            if (tex != null)
            {
                GUI.DrawTexture(new Rect(r.x, r.y, 16f, 16f), tex);
                r.xMin += 18f;
            }

            GUI.Label(r, FR2_GUIContent.FromString(label), EditorStyles.label);
        }

        private void SortGroups(List<string> groups)
        {
            groups.Sort((a, b) =>
            {
                bool aStandard = a == COMMONLY_SHARED || a == PARTIALLY_SHARED || a == NOT_SHARED;
                bool bStandard = b == COMMONLY_SHARED || b == PARTIALLY_SHARED || b == NOT_SHARED;
                if (aStandard && !bStandard) return -1;
                if (!aStandard && bStandard) return 1;
                if (aStandard && bStandard)
                {
                    int ao = a == COMMONLY_SHARED ? 0 : a == PARTIALLY_SHARED ? 1 : 2;
                    int bo = b == COMMONLY_SHARED ? 0 : b == PARTIALLY_SHARED ? 1 : 2;
                    return ao.CompareTo(bo);
                }
                return string.Compare(a, b, StringComparison.Ordinal);
            });
        }

        private static int SortBySourceName(FR2_Ref r1, FR2_Ref r2)
        {
            string s1 = r1.addBy?.assetName ?? "";
            string s2 = r2.addBy?.assetName ?? "";
            int c = string.Compare(s1, s2, StringComparison.Ordinal);
            if (c != 0) return c;

            string p1 = r1.asset?.assetPath ?? "";
            string p2 = r2.asset?.assetPath ?? "";
            return string.Compare(p1, p2, StringComparison.Ordinal);
        }

        private static GUIContent BuildSourceContent(List<int> indices, string[] guids)
        {
            var idxLabels = new string[indices.Count];
            for (int i = 0; i < indices.Count; i++)
                idxLabels[i] = (indices[i] + 1).ToString();
            string text = string.Join("|", idxLabels);

            var nameLines = new string[indices.Count];
            for (int i = 0; i < indices.Count; i++)
            {
                var a = FR2_Cache.GetAsset(guids[indices[i]]);
                nameLines[i] = (indices[i] + 1) + ": " + (a?.assetName ?? "?");
            }
            string tooltip = string.Join("\n", nameLines);

            return new GUIContent(text, tooltip);
        }
    }
}
