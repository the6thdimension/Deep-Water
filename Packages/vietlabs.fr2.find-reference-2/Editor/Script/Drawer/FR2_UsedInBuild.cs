using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace vietlabs.fr2
{
    internal class FR2_UsedInBuild : IRefDraw
    {
        private readonly FR2_RefDrawer drawer;

        private bool dirty;
        private FR2_TimeSlice _refreshTimeSlice;
        internal Dictionary<string, FR2_Ref> refs;

        public FR2_UsedInBuild(IWindow window, Func<FR2_RefDrawer.Sort> getSortMode, Func<FR2_RefDrawer.GroupMode> getGroupMode)
        {
            this.window = window;
            var w = window as FR2_WindowAll;
            var vs = w?.settings.toolView;
            drawer = new FR2_RefDrawer(new FR2_RefDrawer.AssetDrawingConfig
            {
                window = window,
                getSortMode = getSortMode,
                getGroupMode = getGroupMode,
                showFullPath = vs?.showFullPath ?? true,
                showFileSize = vs?.showFileSize ?? false,
                showExtension = vs?.showExtension ?? false,
                showUsageType = false,
                showAssetBundleName = false,
                showAtlasName = false,
                showToggle = true,
                applyAssetPanelFilters = true,
                selectionPadLeft = w != null ? FR2_WindowAll.TOOL_SELECTION_PAD_LEFT : 0f,
                shouldShowExtension = () => vs?.showExtension ?? false
            })
            {
                messageNoRefs = "No scene enabled in Build Settings!"
            };

            dirty = true;
            drawer.SetDirty();
        }

        public IWindow window { get; set; }
        
        // Expose internal drawer for display property access
        public FR2_RefDrawer Drawer => drawer;


        public int ElementCount()
        {
            return refs?.Count ?? 0;
        }

        public bool Draw(Rect rect)
        {
            if (dirty) RefreshView();
            return drawer.Draw(rect);
        }

        public bool DrawLayout()
        {
            if (dirty) RefreshView();
            return drawer.DrawLayout();
        }

        public void SetDirty()
        {
            dirty = true;
            drawer.SetDirty();
        }

        public void RefreshView()
        {
            if (_refreshTimeSlice != null) return;

            var scenes = EnabledSceneGUIDs();
            refs = new Dictionary<string, FR2_Ref>();
            if (scenes.Length == 0)
            {
                drawer.SetRefs(refs);
                dirty = false;
                return;
            }

            _refreshTimeSlice = FR2_Ref.FindUsageAsync(scenes, 0, directRefs =>
            {
                AddDirectRefs(refs, scenes, directRefs);

                var assets = new List<FR2_Asset>(FR2_Cache._map.Values);
                _refreshTimeSlice = new FR2_TimeSlice(
                    () => assets.Count,
                    idx => TryAddBuiltInAsset(refs, assets[idx]),
                    () =>
                    {
                        _refreshTimeSlice = null;
                        drawer.SetRefs(refs);
                        dirty = false;
                        window?.Repaint();
                    });
                _refreshTimeSlice.jobName = "UsedInBuild/Scan";
                _refreshTimeSlice.Start();
            });
        }

        // Synchronous variant for the public API; the drawer path above is time-sliced
        internal static Dictionary<string, FR2_Ref> FindInBuild()
        {
            var result = new Dictionary<string, FR2_Ref>();
            var scenes = EnabledSceneGUIDs();
            if (scenes.Length == 0) return result;

            AddDirectRefs(result, scenes, FR2_Ref.FindUsage(scenes));
            foreach (var item in FR2_Cache._map.Values) TryAddBuiltInAsset(result, item);
            return result;
        }

        private static string[] EnabledSceneGUIDs()
        {
            var scenes = new HashSet<string>();
            foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
            {
                if (scene == null || !scene.enabled) continue;
                scenes.Add(FR2_Cache.AssetPathToGUID(scene.path));
            }

            return scenes.ToArray();
        }

        private static void AddDirectRefs(Dictionary<string, FR2_Ref> refs, string[] scenes, Dictionary<string, FR2_Ref> directRefs)
        {
            foreach (string scene in scenes)
            {
                if (!directRefs.TryGetValue(scene, out FR2_Ref asset)) continue;
                asset.depth = 1;
            }

            foreach (KeyValuePair<string, FR2_Ref> kvp in directRefs)
            {
                FR2_Asset item = kvp.Value.asset;
                if (item.inEditor || item.IsExcluded) continue;
                if (!item.assetPath.StartsWith("Assets/", StringComparison.Ordinal)) continue;
                if (refs.ContainsKey(item.guid)) continue;
                refs.Add(item.guid, new FR2_Ref(0, 1, item, null));
            }
        }

        private static void TryAddBuiltInAsset(Dictionary<string, FR2_Ref> refs, FR2_Asset item)
        {
            if (item == null || item.inEditor || item.IsExcluded || item.IsFolder) return;
            if (!item.assetPath.StartsWith("Assets/", StringComparison.Ordinal)) return;

            if (!item.inResources && !item.inStreamingAsset && !item.inPlugins && !item.forcedIncludedInBuild
                && string.IsNullOrEmpty(item.AssetBundleName)
                && string.IsNullOrEmpty(item.AtlasName))
                return;

            if (refs.ContainsKey(item.guid)) return;
            refs.Add(item.guid, new FR2_Ref(0, 1, item, null));
        }

        internal void RefreshSort()
        {
            drawer.RefreshSort();
        }
    }
}
