using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    internal partial class FR2_WindowAll
    {
        internal FR2_RefDrawer[] _allDrawersCache;

        private void ExportPanelCSV(FR2_RefDrawer drawer)
        {
            FR2_Export.ExportCSV(drawer?.source);
        }

        private void ExportToolPanelCSV()
        {
            FR2_Ref[] csvSource = null;
            if (isFocusingUnused) csvSource = RefUnUse?.source;
            else if (isFocusingUsedInBuild) csvSource = FR2_Ref.FromDict(UsedInBuild?.refs);
            else if (isFocusingDuplicate) csvSource = FR2_Ref.FromList(Duplicated?.list);
            else if (isFocusingSplitBundle) csvSource = FR2_Ref.FromDict(SplitBundle?.refs);
            FR2_Export.ExportCSV(csvSource);
        }

        private void ExportBookmarkCSV()
        {
            FR2_Export.ExportCSV(FR2_Ref.FromDict(bookmark?.refs));
        }

        private void RefreshPanelVisible()
        {
            if (sp2 == null) InitIfNeeded();
            if (sp2 == null) return;

            sp2.SetSplitVisible(0, isScenePanelVisible);
            sp2.SetSplitVisible(1, isAssetPanelVisible);
            sp2.SetSplitVisible(2, isFocusingAddressable);
        }

        private void MarkDirty()
        {
            if (UsesDrawer == null) return;

            if (_allDrawersCache != null)
                foreach (var drawer in _allDrawersCache) drawer?.SetDirty();

            Duplicated?.SetDirty();
            UsedInBuild?.SetDirty();
            SplitBundle?.SetDirty();
            AddressableDrawer?.SetDirty();
            AddressableDrawer?.RefreshSort();
            WillRepaint = true;
        }

        private void MarkAssetPanelDrawersDirty()
        {
            assetDrawers?.SetDirty();
            toolDrawers?.SetDirty();
            Duplicated?.SetDirty();
            UsedInBuild?.SetDirty();
            SplitBundle?.SetDirty();
            WillRepaint = true;
        }

        private void RefreshSort()
        {
            if (_allDrawersCache != null)
                foreach (var drawer in _allDrawersCache) drawer?.RefreshSort();

            AddressableDrawer.RefreshSort();
            Duplicated.RefreshSort();
            UsedInBuild.RefreshSort();
            SplitBundle?.RefreshSort();
            bookmark?.RefreshSort();
            if (settings.toolMode) RefUnUse?.RefreshSort();
            Repaint();
        }

        private FR2_RefDrawer GetAssetDrawer()
        {
            if (isFocusingUses) return IsSelectingAssets ? UsesDrawer : SceneToAssetDrawer;
            if (isFocusingUsedBy) return IsSelectingAssets ? UsedByDrawer : null;
            if (isFocusingAddressable) return AddressableDrawer.drawer;
            return null;
        }

        private FR2_RefDrawer GetSceneDrawer()
        {
            if (isFocusingUses) return IsSelectingAssets ? null : SceneUsesDrawer;
            if (isFocusingUsedBy) return IsSelectingAssets ? RefInScene : RefSceneInScene;
            return null;
        }
    }
}
