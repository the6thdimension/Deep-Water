using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static vietlabs.fr2.FR2_Addressable;

namespace vietlabs.fr2
{
    internal class FR2_AddressableDrawer : IRefDraw
    {
        internal const string AutoDependTitle = "(Auto dependency)";

        private readonly Dictionary<ASMStatus, string> AsmMessage = new Dictionary<ASMStatus, string>
        {
            { ASMStatus.None, "-" },
            { ASMStatus.AsmNotFound, "Addressable Package not imported!" },
            { ASMStatus.TypeNotFound, "Addressable Classes not found (addressable library code changed?)!" },
            { ASMStatus.FieldNotFound, "Addressable Fields not found (addressable library code changed?)!" },
            { ASMStatus.AsmOK, "-" }
        };

        internal readonly FR2_RefDrawer drawer;
        internal readonly Dictionary<string, AddressInfo> map = new Dictionary<string, AddressInfo>();

        private readonly Dictionary<ProjectStatus, string> ProjectStatusMessage = new Dictionary<ProjectStatus, string>
        {
            { ProjectStatus.None, "-" },
            { ProjectStatus.NoSettings, "No Addressables Settings found!\nOpen [Window/Asset Management/Addressables/Groups] to create new Addressables Settings!\n \n" },
            { ProjectStatus.NoGroup, "No AssetBundle Group created!" },
            { ProjectStatus.Ok, "-" }
        };
        private bool dirty;
        private FR2_TimeSlice _refreshTimeSlice;
        internal Dictionary<string, FR2_Ref> refs;

        public FR2_AddressableDrawer(IWindow window, Func<FR2_RefDrawer.Sort> getSortMode, Func<FR2_RefDrawer.GroupMode> getGroupMode)
        {
            this.window = window;
            var w = window as FR2_WindowAll;
            var vs = w?.settings.assetView;
            drawer = new FR2_RefDrawer(new FR2_RefDrawer.AssetDrawingConfig
            {
                window = window,
                getSortMode = getSortMode,
                getGroupMode = getGroupMode,
                showFullPath = vs?.showFullPath ?? true,
                showFileSize = vs?.showFileSize ?? false,
                showExtension = vs?.showExtension ?? false,
                showUsageType = false,
                showAssetBundleName = true,
                showAtlasName = false,
                showAddressable = false,
                shouldShowExtension = () => vs?.showExtension ?? false,
                shouldShowDetailButton = () => false
            })
            {
                messageNoRefs = "No Addressable Asset",
                messageEmpty = "No Addressable Asset",
                customDrawGroupLabel = DrawGroupLabel
            };

            dirty = true;
            drawer.SetDirty();
        }

        public IWindow window { get; set; }


        public int ElementCount()
        {
            return refs?.Count ?? 0;
        }

        public bool Draw(Rect rect)
        {
            if (dirty) RefreshView();
            if (refs == null) return false;
            return drawer.Draw(rect);
        }

        public bool DrawLayout()
        {
            if (dirty) RefreshView();
            return drawer.DrawLayout();
        }

        private void DrawGroupLabel(Rect r, string label, int childCount)
        {
            GUI.Label(r, FR2_GUIContent.FromString(label), EditorStyles.boldLabel);
        }

        public void SetDirty()
        {
            dirty = true;
            drawer.SetDirty();
        }



        public void RefreshView()
        {
            if (_refreshTimeSlice != null) return;

            if (refs == null) refs = new Dictionary<string, FR2_Ref>();
            foreach (KeyValuePair<string, FR2_Ref> kvp in refs)
                kvp.Value?.asset?.SetAddressableName(null);
            refs.Clear();

            Dictionary<string, AddressInfo> addresses = FR2_Addressable.GetAddresses();
            if (FR2_Addressable.asmStatus != ASMStatus.AsmOK)
                drawer.messageNoRefs = AsmMessage[FR2_Addressable.asmStatus];
            else if (FR2_Addressable.projectStatus != ProjectStatus.Ok)
                drawer.messageNoRefs = ProjectStatusMessage[FR2_Addressable.projectStatus];
            drawer.messageEmpty = drawer.messageNoRefs;

            if (addresses == null) addresses = new Dictionary<string, AddressInfo>();
            map.Clear();

            if (addresses.Count == 0)
            {
                dirty = false;
                drawer.SetRefs(refs);
                return;
            }

            foreach (KeyValuePair<string, AddressInfo> kvp in addresses)
            {
                foreach (string guid in kvp.Value.assetGUIDs)
                {
                    if (refs.ContainsKey(guid)) continue;

                    FR2_Asset asset = FR2_Cache.GetAsset(guid);
                    asset?.SetAddressableName(kvp.Value.address);
                    refs.Add(guid, new FR2_Ref(0, 1, asset, null, null)
                    {
                        isSceneRef = false,
                        group = kvp.Value.bundleGroup
                    });
                    map.Add(guid, kvp.Value);
                }

                foreach (string guid in kvp.Value.childGUIDs)
                {
                    if (refs.ContainsKey(guid)) continue;

                    FR2_Asset asset = FR2_Cache.GetAsset(guid, true);
                    asset?.SetAddressableName(null);
                    refs.Add(guid, new FR2_Ref(0, 1, asset, null, null)
                    {
                        isSceneRef = false,
                        group = kvp.Value.bundleGroup
                    });
                    map.Add(guid, kvp.Value);
                }
            }

            var refKeys = new string[map.Count];
            map.Keys.CopyTo(refKeys, 0);
            if (refKeys.Length == 0)
            {
                dirty = false;
                drawer.SetRefs(refs);
                return;
            }

            _refreshTimeSlice = FR2_Ref.FindUsageAsync(refKeys, 0, usages =>
            {
                _refreshTimeSlice = null;
                foreach (KeyValuePair<string, FR2_Ref> kvp in usages)
                {
                    if (refs.ContainsKey(kvp.Key)) continue;
                    FR2_Ref v = kvp.Value;
                    if (v.asset.IsScript) continue;
                    if (v.asset.IsExcluded) continue;

                    refs.Add(kvp.Key, kvp.Value);
                    kvp.Value.depth = 1;
                    kvp.Value.group = AutoDependTitle;
                }

                dirty = false;
                drawer.SetRefs(refs);
                window?.Repaint();
            });
        }

        internal void RefreshSort()
        {
            drawer.RefreshSort();
        }
    }
}
