using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    internal partial class FR2_Asset
    {
        private static readonly GUIContent s_detailsButtonContent = new GUIContent("...", "Show Details");
        private static readonly GUIContent s_propertiesButtonContent = new GUIContent("P", "Open Properties");
        private static Texture s_defaultAssetIcon;
        
        internal static float s_maxFileSizeWidth = 20f;
        internal static float s_maxBundleWidth = 20f;
        internal static float s_maxAtlasNameWidth = 20f;
        private static bool s_maxWidthsChanged = false;
        
        internal class DrawCache
        {
            public GUIContent assetNameContent;
            public GUIContent extensionContent;
            public GUIContent fileSizeContent;
            public GUIContent bundleContent;
            public GUIContent atlasContent;
            public GUIContent usedByCountContent;
            public Dictionary<int, GUIContent> usageIconCache;
            
            public float assetNameWidthLabel;
            public float assetNameWidthBold;
            public float assetFolderWidth;
            public float extensionWidth;
            
            public float fileSizeWidth;
            public float bundleWidth;
            public float atlasWidth;
            
            public Texture cachedIcon;
            public int lastUsedByCount;
            public bool isValid;
            public Rect clickableRect;
            public float iconStartX;
            
            public float cachedRightPanelWidth;
        }

        [System.NonSerialized] private DrawCache m_drawCache;
        
        internal DrawCache GetDrawCache()
        {
            if (m_drawCache == null || !m_drawCache.isValid)
            {
                RefreshDrawCache();
            }
            return m_drawCache;
        }
        
        private void RefreshDrawCache()
        {
            if (m_drawCache == null) 
            {
                m_drawCache = new DrawCache
                {
                    usageIconCache = new Dictionary<int, GUIContent>()
                };
            }
            
            m_drawCache.assetNameContent = FR2_GUIContent.FromString(m_assetName ?? string.Empty);
            m_drawCache.extensionContent = string.IsNullOrEmpty(m_extension) ? null : FR2_GUIContent.FromString(m_extension);
            m_drawCache.fileSizeContent = FR2_GUIContent.FromString(FR2_Helper.GetfileSizeString(m_fileSize));

            string bundleLabel = !string.IsNullOrEmpty(m_assetbundle) ? m_assetbundle : m_addressableGroup;
            string bundleTooltip = !string.IsNullOrEmpty(m_addressable) ? m_addressable : bundleLabel;
            m_drawCache.bundleContent = string.IsNullOrEmpty(bundleLabel)
                ? null
                : new GUIContent(bundleLabel, null, bundleTooltip);

            m_drawCache.atlasContent = string.IsNullOrEmpty(m_atlas) ? null : FR2_GUIContent.FromString(m_atlas);
            
            m_drawCache.assetNameWidthLabel = EditorStyles.label.CalcSize(m_drawCache.assetNameContent).x;
            m_drawCache.assetNameWidthBold = EditorStyles.boldLabel.CalcSize(m_drawCache.assetNameContent).x;
            m_drawCache.extensionWidth = m_drawCache.extensionContent != null ? EditorStyles.miniLabel.CalcSize(m_drawCache.extensionContent).x : 0f;
            
            var folderContent = !string.IsNullOrEmpty(m_assetFolder) ? FR2_GUIContent.FromString(m_assetFolder) : null;
            m_drawCache.assetFolderWidth = folderContent != null ? EditorStyles.miniLabel.CalcSize(folderContent).x : 0f;
            
            CalculateRightPanelElementWidths();
            
            m_drawCache.cachedRightPanelWidth = 0f;
            
            if (m_drawCache.cachedIcon == null && !string.IsNullOrEmpty(m_assetPath))
            {
                m_drawCache.cachedIcon = AssetDatabase.GetCachedIcon(m_assetPath);
                if (m_drawCache.cachedIcon == null)
                    m_drawCache.cachedIcon = s_defaultAssetIcon ??= EditorGUIUtility.FindTexture("DefaultAsset Icon");
            }
            
            m_drawCache.isValid = true;
        }
        
        private void CalculateRightPanelElementWidths()
        {
            var style = GUI2.miniLabelAlignRight;
            bool widthsChanged = false;
            
            m_drawCache.fileSizeWidth = style.CalcSize(m_drawCache.fileSizeContent).x;
            if (m_drawCache.fileSizeWidth > s_maxFileSizeWidth)
            {
                s_maxFileSizeWidth = m_drawCache.fileSizeWidth;
                widthsChanged = true;
            }
            
            if (m_drawCache.bundleContent != null)
            {
                m_drawCache.bundleWidth = style.CalcSize(m_drawCache.bundleContent).x;
                if (m_drawCache.bundleWidth > s_maxBundleWidth)
                {
                    s_maxBundleWidth = m_drawCache.bundleWidth;
                    widthsChanged = true;
                }
            }
            
            if (m_drawCache.atlasContent != null)
            {
                m_drawCache.atlasWidth = style.CalcSize(m_drawCache.atlasContent).x;
                if (m_drawCache.atlasWidth > s_maxAtlasNameWidth)
                {
                    s_maxAtlasNameWidth = m_drawCache.atlasWidth;
                    widthsChanged = true;
                }
            }
            
            if (widthsChanged)
            {
                s_maxWidthsChanged = true;
            }
        }
        
        internal void InvalidateDrawCache()
        {
            if (m_drawCache != null) m_drawCache.isValid = false;
        }
        
        internal static void ClearAllDrawCaches()
        {
            FR2_GUIContent.Release();
            ResetMaxWidths();
        }
        
        internal static void ResetMaxWidths()
        {
            s_maxFileSizeWidth = 20f;
            s_maxBundleWidth = 20f;
            s_maxAtlasNameWidth = 20f;
            s_maxWidthsChanged = true;
        }
        
        internal static void ForceRecalculateWidths()
        {
            ResetMaxWidths();
        }
        
        private static void InvalidateAllDrawCaches()
        {
        }
        
        internal static bool ConsumeMaxWidthsChanged()
        {
            bool changed = s_maxWidthsChanged;
            s_maxWidthsChanged = false;
            return changed;
        }
        
        private static void InvalidateAllRightPanelWidths()
        {
        }
    }
}
