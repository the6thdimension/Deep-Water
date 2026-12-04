using System;

namespace vietlabs.fr2
{
    internal static class FR2_DrawerFactory
    {
        internal const string NoCacheMessage = "Not available until the first project scan. Click Scan project above to build the FR2 cache (one time only).";

        internal static FR2_RefDrawer CreateAssetDrawer(
            FR2_WindowAll w,
            string emptyMessage,
            Func<string> contextualMessage = null,
            Func<bool> shouldShowDetailButton = null,
            float padLeft = FR2_WindowAll.ASSET_SELECTION_PAD_LEFT)
        {
            var s = w.settings;
            var vs = s.assetView;
            
            return new FR2_RefDrawer(new FR2_RefDrawer.AssetDrawingConfig
            {
                window = w,
                getSortMode = () => vs.sortMode,
                getGroupMode = () => vs.groupMode,
                showFullPath = vs.showFullPath,
                showFileSize = vs.showFileSize,
                showExtension = vs.showExtension,
                showUsageType = vs.showUsageType,
                showAddressable = vs.showAddressable,
                showAssetBundleName = vs.showBundleName,
                showAtlasName = FR2_Setting.ShowAtlasName,
                showToggle = true,
                selectionPadLeft = padLeft,
                shouldShowExtension = () => vs.showExtension,
                shouldShowDetailButton = shouldShowDetailButton ?? (() => true),
                onCacheInvalidated = () => { },
                applyAssetPanelFilters = true
            })
            {
                messageEmpty = emptyMessage,
                messageNoCache = NoCacheMessage,
                GetContextualEmptyMessage = contextualMessage
            };
        }

        internal static FR2_RefDrawer CreateSceneDrawer(
            FR2_WindowAll w,
            FR2_WindowAll.DrawerViewSettings vs,
            string emptyMessage,
            Func<string> contextualMessage = null,
            Func<bool> shouldShowDetailButton = null)
        {
            return new FR2_RefDrawer(new FR2_RefDrawer.SceneDrawingConfig
            {
                window = w,
                getSortMode = () => vs.sortMode,
                getGroupMode = () => vs.groupMode,
                showFullPath = vs.showFullPath,
                showDetails = true,
                showToggle = true,
                selectionPadLeft = FR2_WindowAll.SCENE_SELECTION_PAD_LEFT,
                shouldShowExtension = () => false,
                shouldShowDetailButton = shouldShowDetailButton ?? (() => true),
                onCacheInvalidated = () => { }
            })
            {
                messageEmpty = emptyMessage,
                messageNoCache = NoCacheMessage,
                GetContextualEmptyMessage = contextualMessage
            };
        }

        internal static FR2_RefDrawer CreateToolDrawer(
            FR2_WindowAll w,
            string emptyMessage,
            Func<bool> shouldShowDetailButton = null)
        {
            var s = w.settings;
            var vs = s.toolView;
            
            return new FR2_RefDrawer(new FR2_RefDrawer.AssetDrawingConfig
            {
                window = w,
                getSortMode = () => vs.sortMode,
                getGroupMode = () => vs.groupMode,
                showFullPath = vs.showFullPath,
                showFileSize = vs.showFileSize,
                showExtension = vs.showExtension,
                showUsageType = vs.showUsageType,
                showAddressable = vs.showAddressable,
                showAssetBundleName = vs.showBundleName,
                showAtlasName = FR2_Setting.ShowAtlasName,
                showToggle = true,
                selectionPadLeft = FR2_WindowAll.TOOL_SELECTION_PAD_LEFT,
                shouldShowExtension = () => vs.showExtension,
                shouldShowDetailButton = shouldShowDetailButton ?? (() => true),
                onCacheInvalidated = () => { },
                applyAssetPanelFilters = true
            })
            {
                messageEmpty = emptyMessage
            };
        }
    }
}
