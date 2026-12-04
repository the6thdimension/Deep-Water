using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static vietlabs.fr2.FR2_Scope;
using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    internal class FR2_IgnoreDrawer
    {
        private readonly FR2_TreeUI2.GroupDrawer groupIgnore;
        private readonly RowDrawData _ignoreRowData = new RowDrawData();
        private bool dirty;

        private static GUIContent _detectContent;
        private static GUIContent detectContent
        {
            get
            {
                if (_detectContent != null) return _detectContent;
                var searchIcon = EditorGUIUtility.IconContent("d_Search Icon");
                _detectContent = searchIcon?.image != null
                    ? new GUIContent(" Auto Detect", searchIcon.image, "Scan for third-party packages and add to ignore list")
                    : new GUIContent("Auto Detect", "Scan for third-party packages and add to ignore list");
                return _detectContent;
            }
        }

        private Dictionary<string, FR2_Ref> refs;

        public FR2_IgnoreDrawer()
        {
            groupIgnore = new FR2_TreeUI2.GroupDrawer(DrawGroup, DrawItem)
            {
                hideGroupIfPossible = true
            };

            ApplyFiter();
        }

        private void DrawItem(Rect r, string guid)
        {
            FR2_Ref rf;
            if (!refs.TryGetValue(guid, out rf)) return;

            if (rf.depth == 1) //mode != Mode.Dependency && 
            {
                using (FR2_Scope.GUIColor(Color.blue))
                {
                    GUI.DrawTexture(new Rect(r.x - 4f, r.y + 2f, 2f, 2f), EditorGUIUtility.whiteTexture);
                }
            }

            rf.asset.PopulateRowData(_ignoreRowData, true, null, null, rf);
            _ignoreRowData.ClearColumns();
            _ignoreRowData.ClearHoverActions();
            if (FR2_ThirdPartyDetector.IsRecentlyAdded(rf.asset.assetPath))
                _ignoreRowData.state = RowState.Active;
            FR2_RowDrawer.Draw(r, _ignoreRowData);

            Rect drawR = r;
            drawR.x = drawR.x + drawR.width - 50f; // (groupDrawer.TreeNoScroll() ? 60f : 70f) ;
            drawR.width = 30;
            drawR.y += 1;
            drawR.height -= 2;

            if (GUI.Button(drawR, "X", EditorStyles.miniButton)) FR2_Setting.RemoveIgnore(rf.asset.assetPath);
        }

        private void DrawGroup(Rect r, string id, int childCound)
        {
            GUI.Label(r, FR2_GUIContent.FromString(id), EditorStyles.boldLabel);
            if (childCound <= 1) return;

            Rect drawR = r;
            drawR.x = drawR.x + drawR.width - 50f; // (groupDrawer.TreeNoScroll() ? 60f : 70f) ;
            drawR.width = 30;
            drawR.y += 1;
            drawR.height -= 2;
        }

        public void SetDirty()
        {
            dirty = true;
        }

        //private float sizeRatio {
        //    get{
        //        if(FR2_Window.window != null)
        //            return FR2_Window.window.sizeRatio;
        //        return .3f;
        //    }
        //}

        public void Draw()
        {
            if (dirty) ApplyFiter();

            using (HzLayout())
            {
                GUILayout.Space(4f);
                UnityObject[] drops = GUI2.DropZone("Drag & Drop folders here to exclude", 100, 95);
                if ((drops != null) && (drops.Length > 0))
                {
                    for (var i = 0; i < drops.Length; i++)
                    {
                        string path = AssetDatabase.GetAssetPath(drops[i]);
                        if (path.Equals(FR2_Cache.DEFAULT_CACHE_PATH)) continue;
                        FR2_Setting.AddIgnore(path);
                    }
                }

                if (FR2_Cache.isReady && GUILayout.Button(detectContent, EditorStyles.miniButton, GUILayout.Width(100f)))
                {
                    int added = FR2_ThirdPartyDetector.ScanAndExclude();
                    if (added > 0) SetDirty();
                }

                groupIgnore.DrawLayout();
            }
        }


        private void ApplyFiter()
        {
            dirty = false;
            refs = new Dictionary<string, FR2_Ref>();

            //foreach (KeyValuePair<string, List<string>> item in FR2_Setting.IgnoreFiltered)
            foreach (string item2 in FR2_SettingExt.listIgnore)
            {
                string guid = FR2_Cache.AssetPathToGUID(item2);
                if (string.IsNullOrEmpty(guid)) continue;

                FR2_Asset asset = FR2_Cache.GetAsset(guid, true);
                var r = new FR2_Ref(0, 0, asset, null, "Ignore");
                refs.Add(guid, r);
            }

            groupIgnore.Reset
            (
                refs.Values.ToList(),
                rf => rf.asset != null ? rf.asset.guid : "",
                GetGroup,
                SortGroup
            );
        }

        private string GetGroup(FR2_Ref rf)
        {
            return "Ignore";
        }

        private void SortGroup(List<string> groups)
        { }
    }
}
