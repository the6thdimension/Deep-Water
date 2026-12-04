using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    [Serializable]
    internal class FR2_Setting
    {
        public bool alternateColor = true;
        public int excludeTypes;
        public List<string> listIgnore = new List<string>();
        public bool referenceCount = true;
        public bool badgeReferenceCount = true;
        public bool showSubAssetFileId;
        public bool showFileSize;
        public bool displayFileSize = true;
        public bool displayAtlasName;
        public bool displayAssetBundleName;
        public int treeIndent = 8;
        public bool manualRefreshSelection;
        public Color32 rowColor = new Color32(0, 0, 0, 12);
        public Color SelectedColor = new Color(0, 0f, 1f, 0.25f);

        internal static void NotifyChanged(string key)
        {
            FR2_Event.DispatchGlobal(new SettingChangedEvent(key));
            FR2_WindowRegistry.RepaintAll();
        }

        public static bool ShowFileSize => FR2_SettingExt.showFileSize;

        public static int TreeIndent
        {
            get => FR2_SettingExt.treeIndent;
            set => FR2_SettingExt.treeIndent = value;
        }

        public static bool ShowReferenceCount
        {
            get => FR2_SettingExt.referenceCount;
            set => FR2_SettingExt.referenceCount = value;
        }

        public static bool BadgeReferenceCount => true;

        public static bool AlternateRowColor
        {
            get => FR2_SettingExt.alternateRowColor;
            set => FR2_SettingExt.alternateRowColor = value;
        }

        public static Color32 RowColor
        {
            get => FR2_SettingExt.rowColor;
            set => FR2_SettingExt.rowColor = value;
        }

        public static bool ManualRefreshSelection
        {
            get => FR2_SettingExt.manualRefreshSelection;
            set => FR2_SettingExt.manualRefreshSelection = value;
        }

        public static HashSet<string> IgnoreAsset => FR2_SettingExt.IgnoreAsset;

        public static bool IsAssetPathIgnored(string assetPath) => FR2_SettingExt.IsAssetPathIgnored(assetPath);

        public static bool HasTypeExcluded => FR2_SettingExt.HasTypeExcluded;

        public static void AddIgnore(string path) => FR2_SettingExt.AddIgnore(path);

        public static void RemoveIgnore(string path) => FR2_SettingExt.RemoveIgnore(path);

        public static bool IsTypeExcluded(int type) => FR2_SettingExt.IsTypeExcluded(type);

        public static void ToggleTypeExclude(int type) => FR2_SettingExt.ToggleTypeExclude(type);

        public static int GetExcludeType() => FR2_SettingExt.excludeTypes;

        public static bool IsIncludeAllType() => FR2_SettingExt.IsIncludeAllType();

        public static void ExcludeAllType() => FR2_SettingExt.ExcludeAllType();

        public static void IncludeAllType() => FR2_SettingExt.IncludeAllType();

        internal static bool ShowAtlasName => FR2_SettingExt.displayAtlasName;

        internal static bool ShowAssetBundleName => FR2_SettingExt.displayAssetBundleName;

        internal static bool ShowSubAssetFileId => FR2_SettingExt.showSubAssetFileId;

        public void DrawSettings()
        {
            EditorGUI.BeginChangeCheck();
            {
                bool alternateColor = GUI2.ToggleLeft("Alternate Row Color", AlternateRowColor);
                if (alternateColor != AlternateRowColor)
                    AlternateRowColor = alternateColor;

                DrawUsageCountRow(
                    "Asset usage count",
                    ShowReferenceCount,
                    v => ShowReferenceCount = v,
                    FR2_SettingExt.projectReferenceCountOffset,
                    v => FR2_SettingExt.projectReferenceCountOffset = v,
                    extensionMode: FR2_SettingExt.projectExtensionDisplay,
                    setExtensionMode: v => FR2_SettingExt.projectExtensionDisplay = v,
                    countStyle: FR2_SettingExt.projectCountStyle,
                    setCountStyle: v => FR2_SettingExt.projectCountStyle = v);
            }
            if (EditorGUI.EndChangeCheck())
                NotifyChanged(SettingKeys.ProjectSettings);
        }

        internal static void DrawUsageCountRow(
            string label,
            bool enabled,
            Action<bool> setEnabled,
            float offset,
            Action<float> setOffset,
            float toggleWidth = 0f,
            FR2_ProjectExtensionDisplayMode extensionMode = FR2_ProjectExtensionDisplayMode.None,
            Action<FR2_ProjectExtensionDisplayMode> setExtensionMode = null,
            FR2_ProjectCountStyle countStyle = FR2_ProjectCountStyle.Badge,
            Action<FR2_ProjectCountStyle> setCountStyle = null)
        {
            const float indent = 18f;
            const float offsetLabelWidth = 42f;
            const float pxWidth = 20f;
            const float pxGap = 8f;
            const float extensionLabelWidth = 84f;
            const float styleLabelWidth = 42f;

            Rect toggleRow = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
            float toggleW = toggleWidth > 0f ? toggleWidth : toggleRow.width;
            bool newEnabled = GUI2.ToggleLeft(
                new Rect(toggleRow.x, toggleRow.y, toggleW, toggleRow.height),
                label,
                enabled);
            if (newEnabled != enabled)
                setEnabled(newEnabled);

            EditorGUI.BeginDisabledGroup(!newEnabled);
            Rect offsetRow = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
            float x = offsetRow.x + indent;
            EditorGUI.LabelField(new Rect(x, offsetRow.y, offsetLabelWidth, offsetRow.height), "offset");
            x += offsetLabelWidth;

            float sliderWidth = offsetRow.xMax - x - pxWidth - pxGap;
            int intOffset = Mathf.RoundToInt(offset);
            int newIntOffset = EditorGUI.IntSlider(
                new Rect(x, offsetRow.y, sliderWidth, offsetRow.height),
                intOffset,
                FR2_SettingExt.ReferenceCountOffsetMin,
                FR2_SettingExt.ReferenceCountOffsetMax);
            if (newIntOffset != intOffset)
                setOffset(newIntOffset);

            x += sliderWidth + pxGap;
            EditorGUI.LabelField(new Rect(x, offsetRow.y, pxWidth, offsetRow.height), "px");
            EditorGUI.EndDisabledGroup();

            if (setCountStyle != null)
            {
                Rect styleRow = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
                float styleX = styleRow.x + indent;
                EditorGUI.LabelField(new Rect(styleX, styleRow.y, styleLabelWidth, styleRow.height), "style");
                styleX += styleLabelWidth;
                var newCountStyle = (FR2_ProjectCountStyle)EditorGUI.EnumPopup(
                    new Rect(styleX, styleRow.y, styleRow.xMax - styleX, styleRow.height),
                    countStyle);
                if (newCountStyle != countStyle)
                    setCountStyle(newCountStyle);
            }

            if (setExtensionMode != null)
            {
                Rect extensionRow = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
                float extensionX = extensionRow.x + indent;
                EditorGUI.LabelField(
                    new Rect(extensionX, extensionRow.y, extensionLabelWidth, extensionRow.height),
                    "file extension");
                extensionX += extensionLabelWidth;
                var newExtensionMode = (FR2_ProjectExtensionDisplayMode)EditorGUI.EnumPopup(
                    new Rect(extensionX, extensionRow.y, extensionRow.xMax - extensionX, extensionRow.height),
                    extensionMode);
                if (newExtensionMode != extensionMode)
                    setExtensionMode(newExtensionMode);
            }
        }
    }
}
