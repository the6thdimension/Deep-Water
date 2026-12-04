// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#if UNITY_EDITOR

#region

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using Object = UnityEngine.Object;

#endregion

namespace NWH.NUI
{
    /// <summary>
    /// A small Editor GUI library designed as a replacement for EditorGUILayout.
    /// </summary>
    public class NUIDrawer
    {
        public enum DrawerType
        {
            Property,
            Editor,
        }

        public string documentationBaseURL = "https://nwhcoding.com/VehiclePhysics/";

        public Rect               positionRect = new(-1, -1, -1, -1);

        /// <summary>
        /// Outer rect of the box this drawer fills, already inset for its nesting level. Anything drawn
        /// against the block edge rather than the content flow (state bars, badges) measures off this.
        /// </summary>
        public Rect               blockRect;

        public SerializedObject   serializedObject;
        public SerializedProperty serializedProperty;
        public float              totalHeight;

        private readonly float      sidePadding = 6f;
        private readonly GUIStyle   unitStyle   = new();
        private          string     _cachedKey;
        private          DrawerType _drawerType        = DrawerType.Property;
        private          GUIStyle   bgStyle            = new();
        private          Rect       customPositionRect = new(-1, -1, -1, -1);

        // Cached GUIStyles for performance
        private GUIStyle _cachedButtonStyle;
        private GUIStyle _cachedHeaderLabelStyle;
        private GUIStyle _cachedNestedHeaderLabelStyle;
        private GUIStyle _cachedInfoBoxStyle;
        private GUIStyle _cachedTitleStyle;
        private GUIStyle _cachedToolbarLeftStyle;
        private GUIStyle _cachedToolbarMidStyle;
        private GUIStyle _cachedToolbarRightStyle;
        private GUIStyle _cachedToolbarSingleStyle;

        // Resolved properties for the object currently being drawn, keyed by relative name.
        private Dictionary<string, SerializedProperty> _propertyCache;

        private bool _isProSkin;
        private bool _guiElementsInitialized;

        // Shared across drawers: values depend only on the input text, never on the target.
        private static readonly Dictionary<string, GUIContent> _contentCache     = new();
        private static readonly Dictionary<string, GUIContent> _paddedTitleCache = new();
        private static readonly Dictionary<string, string>     _spacedLabelCache = new();
        private static readonly Dictionary<string, string>     _titleLabelCache  = new();
        private static readonly Dictionary<string, float>      _unitWidthCache   = new();
        private static readonly Dictionary<string, float>      _labelWidthCache  = new();
        private static readonly Dictionary<string, float>      _boldLabelWidthCache = new();

        // Weak, so an inspected object is not kept alive by its key.
        private static readonly ConditionalWeakTable<Object, string> _instanceKeyCache = new();

        // Reused for text that differs every frame, which must never enter a memo.
        private static readonly GUIContent _transientContent = new();

        // Header documentation links. Icon names already carry the skin, so these are skin independent.
        private static readonly Dictionary<string, Texture>    _editorIconCache = new();
        private static readonly Dictionary<string, GUIContent> _tooltipCache    = new();

        // Memo caps. Labels and units are member-derived and bounded, but the public entry points
        // take arbitrary text and a caller may build it per frame.
        private const int contentCacheLimit = 512;
        private const int titleCacheLimit   = 512;

        // The width memos below key off the editor skin, which is global rather than per drawer.
        private static bool _sharedTextCachesProSkin;
        private static bool _sharedTextCachesValid;

        private static readonly ConditionalWeakTable<ReorderableList, ListConfig> _listConfigs = new();


        private void InitializeGUIElements()
        {
            bool proSkin = EditorGUIUtility.isProSkin;
            if (_guiElementsInitialized && proSkin == _isProSkin)
            {
                return;
            }

            _isProSkin              = proSkin;
            _guiElementsInitialized = true;

            bgStyle = EditorStyles.helpBox;

            unitStyle.font             = EditorStyles.miniLabel.font;
            unitStyle.fontSize         = EditorStyles.miniLabel.fontSize;
            unitStyle.alignment        = TextAnchor.MiddleRight;
            unitStyle.normal.textColor = EditorStyles.centeredGreyMiniLabel.normal.textColor;

            if (!_sharedTextCachesValid || proSkin != _sharedTextCachesProSkin)
            {
                _sharedTextCachesValid   = true;
                _sharedTextCachesProSkin = proSkin;
                _unitWidthCache.Clear();
                _labelWidthCache.Clear();
                _boldLabelWidthCache.Clear();
            }

            // Styles below embed skin colors, so drop them with the skin that produced them.
            _cachedButtonStyle        = null;
            _cachedHeaderLabelStyle   = null;
            _cachedNestedHeaderLabelStyle = null;
            _cachedInfoBoxStyle       = null;
            _cachedTitleStyle         = null;
            _cachedToolbarLeftStyle   = null;
            _cachedToolbarMidStyle    = null;
            _cachedToolbarRightStyle  = null;
            _cachedToolbarSingleStyle = null;
        }


        /// <summary>
        /// Returns a reusable GUIContent for a label, so repeated draws of the same text do not allocate.
        /// </summary>
        private static GUIContent Content(string text)
        {
            if (text == null)
            {
                text = string.Empty;
            }

            if (_contentCache.TryGetValue(text, out GUIContent content))
            {
                return content;
            }

            if (_contentCache.Count >= contentCacheLimit)
            {
                _contentCache.Clear();
            }

            content             = new GUIContent(text);
            _contentCache[text] = content;
            return content;
        }


        /// <summary>
        /// Drops the text memos shared by all drawers. Called from <see cref="EditorCache.ClearAll" />.
        /// </summary>
        public static void ClearTextCaches()
        {
            _contentCache.Clear();
            _paddedTitleCache.Clear();
            _spacedLabelCache.Clear();
            _titleLabelCache.Clear();
            _unitWidthCache.Clear();
            _labelWidthCache.Clear();
            _boldLabelWidthCache.Clear();
            _editorIconCache.Clear();
            _tooltipCache.Clear();
            _sharedTextCachesValid = false;
        }


        /// <summary>
        /// Built-in editor icon by name, null when the name does not resolve on this Unity version.
        /// </summary>
        private static Texture BuiltInIcon(string name)
        {
            if (_editorIconCache.TryGetValue(name, out Texture icon))
            {
                return icon;
            }

            try
            {
                icon = EditorGUIUtility.IconContent(name)?.image;
            }
            catch (Exception)
            {
                icon = null;
            }

            _editorIconCache[name] = icon;
            return icon;
        }


        /// <summary>
        /// Empty content carrying only a tooltip, for hovering over something drawn as a raw texture.
        /// </summary>
        private static GUIContent TooltipContent(string tooltip)
        {
            if (!_tooltipCache.TryGetValue(tooltip, out GUIContent content))
            {
                content                = new GUIContent(string.Empty, tooltip);
                _tooltipCache[tooltip] = content;
            }

            return content;
        }


        /// <summary>
        /// GUIContent for text that changes between frames. Valid only until the next call, so it
        /// suits the immediate-mode draw calls below and nothing that stores the result.
        /// </summary>
        private static GUIContent TransientContent(string text)
        {
            _transientContent.text = text ?? string.Empty;
            return _transientContent;
        }


        public void UpdateCachedKey()
        {
            _cachedKey = GenerateKey();
        }


        public static string GenerateKey(SerializedProperty property)
        {
            if (property == null || property.serializedObject == null)
            {
                return "null";
            }

            return GenerateKey(property.serializedObject) + property.propertyPath;
        }


        public static string GenerateKey(SerializedObject obj)
        {
            if (obj == null || obj.targetObject == null)
            {
                return "null";
            }

            return InstanceKey(obj.targetObject);
        }


        public static string GenerateKey(Object obj)
        {
            return InstanceKey(obj);
        }


        private static string InstanceKey(Object obj)
        {
            // Unity's == would fold every destroyed object onto one key, so test the reference.
            if (ReferenceEquals(obj, null))
            {
                return "null";
            }

            if (_instanceKeyCache.TryGetValue(obj, out string key))
            {
                return key;
            }

#if UNITY_6000_4_OR_NEWER
            key = obj.GetEntityId().ToString();
#else
            key = obj.GetInstanceID().ToString();
#endif
            _instanceKeyCache.Add(obj, key);
            return key;
        }


        public static int GetPropertyDepth(SerializedProperty property)
        {
            return property.propertyPath.Split('.').Length - 1;
        }


        /// <summary>
        /// Sets the stored tab index for a tab name.
        /// </summary>
        /// <remarks>
        /// Static, so it has no target type to scope the key with and writes the unscoped key.
        /// GetTabIndex reads that key only while the drawer has no per-type entry of its own, so this
        /// takes effect on a tab the user has not clicked since 14.0.
        /// </remarks>
        public static void SetTabIndex(string tabName, int value)
        {
            EditorPrefs.SetInt(LegacyTabPreferenceKey(tabName), value);
        }


        /// <summary>
        /// Moves the cursor down by <paramref name="height" />. A negative height advances one field row.
        /// </summary>
        public void AdvancePosition(float height = -1f)
        {
            float rowHeight = NUISettings.fieldHeight;
            if (height < 0f)
            {
                height = rowHeight;
            }

            positionRect =  new Rect(positionRect.x, positionRect.y + height, positionRect.width, rowHeight);
            totalHeight  += height;
        }


        public void BeginEditor(SerializedObject serializedObject)
        {
            _drawerType           = DrawerType.Editor;
            this.serializedObject = serializedObject;
            serializedProperty    = null;

            if (serializedObject == null)
            {
                Debug.LogError("Cannot draw editor for null serializedObject.");
                _propertyCache = null;
                return;
            }

            _cachedKey     = GenerateKey();
            _propertyCache = EditorCache.GetSerializedPropertyBucket(_cachedKey, serializedObject);

            serializedObject.Update();

            if (customPositionRect.x < 0 && customPositionRect.width < 0)
            {
                positionRect       = EditorGUILayout.GetControlRect();
                positionRect.x     = positionRect.x - 3;
                positionRect.width = positionRect.width + 6;
            }
            else
            {
                positionRect = customPositionRect;
            }

            totalHeight = 0;
            InitializeGUIElements();
            EditorGUI.BeginChangeCheck();

            // background uses cached height from previous frame, content measured once per frame
            blockRect = new Rect(positionRect.x, positionRect.y, positionRect.width, GetHeight());
            DrawBackgroundRect(blockRect);
        }


        public void BeginProperty(Rect position, SerializedProperty property, GUIContent label)
        {
            if (property == null)
            {
                Debug.LogError("Cannot draw property drawer for null property.");
                _propertyCache = null;
                return;
            }

            _drawerType        = DrawerType.Property;
            serializedProperty = property;
            serializedObject   = property.serializedObject;
            _cachedKey         = GenerateKey();
            _propertyCache     = EditorCache.GetSerializedPropertyBucket(_cachedKey, serializedObject);

            totalHeight = 0;

            // One step in per nesting level, so the box sits inside its parent. Skipped on a narrow
            // inspector, where the inset would eat the fields.
            float inset = position.width > NUISettings.nestedInset * 8f ? NUISettings.nestedInset : 0f;
            positionRect = new Rect(position.x + inset, position.y, position.width - inset * 2f, position.height);

            // cache GUI.enabled for restore in EndProperty
            EditorCache.SetGuiWasEnabledCacheValue(_cachedKey, GUI.enabled);

            InitializeGUIElements();

            // background uses cached height from previous frame, content measured once per frame
            blockRect = new Rect(positionRect.x, positionRect.y, positionRect.width, GetHeight());
            DrawBackgroundRect(blockRect);

            EditorGUI.BeginChangeCheck();
        }


        public void BeginSubsection(string label)
        {
            Title(label);
            IncreaseIndent();
        }


        public bool Button(string label, GUIStyle style = null)
        {
            Rect buttonRect = positionRect;
            buttonRect.y      += 2f;
            buttonRect.height =  NUISettings.fieldHeight - 4f;

            GUIStyle buttonStyle;
            if (style != null)
            {
                buttonStyle = new GUIStyle(style);
            }
            else
            {
                if (_cachedButtonStyle == null)
                {
                    _cachedButtonStyle = new GUIStyle(EditorStyles.miniButton);
                }

                buttonStyle = _cachedButtonStyle;
            }

            buttonStyle.fixedHeight = buttonRect.height;

            bool buttonState = GUI.Button(buttonRect, label, buttonStyle);

            AdvancePosition(buttonRect.height + NUISettings.fieldSpacing);
            return buttonState;
        }


        public void DecreaseIndent()
        {
            positionRect = new Rect(positionRect.x - 6, positionRect.y, positionRect.width + 6, positionRect.height);
        }


        public void DrawBackgroundRect(Rect rect)
        {
            if (rect.height < 2f)
            {
                return;
            }

            GUI.Box(rect, GUIContent.none, bgStyle);
            Color bgColor = _isProSkin
                                ? new Color(1, 1, 1, 0.015f)
                                : new Color(1, 1, 1, 0.1f);
            EditorGUI.DrawRect(rect, bgColor);
        }


        public void DrawEditorTexture(Rect rect, string path, ScaleMode scaleMode = ScaleMode.StretchToFill)
        {
            Texture2D tex = GetTexture(path);
            if (tex != null)
            {
                DrawEditorTexture(rect, tex, scaleMode);
            }
        }


        public void DrawEditorTexture(Rect rect, Texture2D texture, ScaleMode scaleMode = ScaleMode.StretchToFill)
        {
            if (texture != null)
            {
                GUI.DrawTexture(rect, texture, scaleMode);
            }
        }


        public void EmbeddedObjectEditor<T>(Object obj, Rect rect, float leftMargin = 0) where T : NUIEditor
        {
            if (obj == null)
            {
                return;
            }

            NUIEditor editor = null;
            string    key    = GenerateKey(obj);
            EditorCache.GetNUIEditorCacheValue(key, ref editor);
            T nuiEditor = editor as T;

            if (nuiEditor == null)
            {
                nuiEditor = Editor.CreateEditor(obj) as T;

                if (nuiEditor == null)
                {
                    Debug.LogError("Failed to create scriptable object editor.");
                    return;
                }

                EditorCache.SetNUIEditorCacheValue(key, nuiEditor);
            }

            rect.y += 8;

            if (nuiEditor != null)
            {
                Space();
                nuiEditor.drawer.customPositionRect = positionRect;
                nuiEditor.OnInspectorNUI();

                float editorHeight = GetHeight(key);
                GUILayout.Space(
                    -editorHeight); // Cancels the layout space the embedded editor already reserved.
                AdvancePosition(editorHeight);
            }

            UpdateCachedKey();
        }


        public void EndEditor(NUIEditor nuiEditor = null)
        {
            if (totalHeight > 32f)
            {
                totalHeight += 5; // Add padding if expanded
            }

            if (EditorGUI.EndChangeCheck())
            {
                if (serializedObject.targetObject != null)
                {
                    serializedObject.ApplyModifiedProperties();
                }
            }

            SetHeight(totalHeight);
            GUILayout.Space(totalHeight);
        }


        public virtual void EndProperty()
        {
            if (EditorGUI.EndChangeCheck())
            {
                serializedObject.ApplyModifiedProperties();
            }

            if (totalHeight > 30f)
            {
                Space(6); // Add padding if expanded
            }

            SetHeight(totalHeight);

            // restore GUI.enabled cached in BeginProperty
            bool originalGuiEnabled = true;
            if (EditorCache.GetGuiWasEnabledCValue(_cachedKey, ref originalGuiEnabled))
            {
                GUI.enabled = originalGuiEnabled;
            }
        }


        public void EndSubsection()
        {
            DecreaseIndent();
            Space();
        }


        public SerializedProperty FloatSlider(string propertyRelativeName, float min = 0, float max = 1,
            string                                   leftLabel  = "",
            string                                   rightLabel = "", bool showNumValue = true, string alternateLabel = null)
        {
            Debug.Assert(max > min);

            SerializedProperty property = FindProperty(propertyRelativeName);

            if (property == null)
            {
                Debug.LogWarning($"Could not find property '{propertyRelativeName}'");
                return null;
            }

            string displayLabel = string.IsNullOrEmpty(alternateLabel)
                                      ? TitleCaseLabel(propertyRelativeName)
                                      : alternateLabel;
            EditorGUI.LabelField(positionRect, Content(displayLabel));

            Rect  sliderRect = new(positionRect);
            float leftOffset = sliderRect.width * 0.4f;
            sliderRect.x     += leftOffset;
            sliderRect.width -= leftOffset;

            bool previousShowMixedValue = EditorGUI.showMixedValue;
            EditorGUI.showMixedValue = showNumValue && property.hasMultipleDifferentValues;

            EditorGUI.BeginChangeCheck();
            float newValue = showNumValue
                ? EditorGUI.Slider(sliderRect, property.floatValue, min, max)
                : GUI.HorizontalSlider(sliderRect, property.floatValue, min, max);
            if (EditorGUI.EndChangeCheck())
            {
                float midValue = (min + max) / 2f;
                float range = max - min;
                float snapZone = range / 90f;
                if (newValue > midValue - snapZone && newValue < midValue + snapZone)
                {
                    newValue = midValue;
                }

                property.floatValue = newValue;
            }

            EditorGUI.showMixedValue = previousShowMixedValue;

            Rect legendRect = new(sliderRect);
            legendRect.y += 4;

            if (showNumValue)
            {
                legendRect.width -= 53f;
            }

            EditorGUI.LabelField(legendRect, $"{leftLabel} <----> {rightLabel}", EditorStyles.centeredGreyMiniLabel);

            AdvancePosition(NUISettings.fieldHeight + NUISettings.fieldSpacing);

            return property;
        }


        /// <summary>
        /// Tints the row under the pointer so a label is easy to trace across to its value.
        /// </summary>
        private void DrawRowHighlight(Rect rowRect)
        {
            if (Event.current.type != EventType.Repaint)
            {
                return;
            }

            // Label row only. An expanded property spans many rows and would slab-fill its whole block.
            rowRect.height = Mathf.Min(rowRect.height, NUISettings.fieldHeight);

            if (!rowRect.Contains(Event.current.mousePosition))
            {
                return;
            }

            EditorGUI.DrawRect(rowRect, _isProSkin
                                            ? new Color(1f, 1f, 1f, 0.045f)
                                            : new Color(0f, 0f, 0f, 0.045f));
        }


        /// <summary>
        /// Widest rendering of a label in the standard editor font, measured once per distinct string.
        /// </summary>
        private static float GetLabelWidth(string label, bool bold = false)
        {
            if (string.IsNullOrEmpty(label))
            {
                return 0f;
            }

            Dictionary<string, float> cache = bold ? _boldLabelWidthCache : _labelWidthCache;
            if (!cache.TryGetValue(label, out float width))
            {
                if (cache.Count >= titleCacheLimit)
                {
                    cache.Clear();
                }

                GUIStyle style = bold ? EditorStyles.boldLabel : EditorStyles.label;
                style.CalcMinMaxWidth(Content(label), out float _, out width);
                cache[label] = width;
            }

            return width;
        }


        /// <summary>
        /// Width reserved for a unit suffix, measured once per distinct unit string.
        /// </summary>
        private float GetUnitWidth(string unit)
        {
            if (string.IsNullOrEmpty(unit))
            {
                return 0f;
            }

            if (!_unitWidthCache.TryGetValue(unit, out float width))
            {
                width                 = unitStyle.CalcSize(Content(unit)).x + 8f;
                _unitWidthCache[unit] = width;
            }

            return width;
        }


        public SerializedProperty Field(string propertyRelativeName, bool enabled = true, string unit = null,
            string alternateLabel = null, float fieldHeight = -1, bool includeChildren = false)
        {
            SerializedProperty property = FindProperty(propertyRelativeName);

            if (property == null)
            {
                Debug.LogWarning($"Could not find relative property '{propertyRelativeName}' on " +
                                 $"'{serializedObject?.targetObject?.name}' > '{serializedProperty?.name}'");
                return null;
            }

            if (!property.isExpanded)
            {
                property.isExpanded = true;
            }

            EditorGUI.BeginDisabledGroup(!enabled);

            if (fieldHeight < 0)
            {
                fieldHeight = (int)EditorGUI.GetPropertyHeight(property, includeChildren);
            }

            Rect rowRect   = positionRect;
            rowRect.height = fieldHeight;

            DrawRowHighlight(rowRect);

            Rect  fieldRect = rowRect;
            float unitWidth = unit != null ? GetUnitWidth(unit) : 0f;

            // Unit sits beside the value rather than over it, so long numbers stay readable.
            if (unitWidth > 0f && fieldRect.width - unitWidth > 40f)
            {
                fieldRect.width -= unitWidth;
            }

            if (string.IsNullOrEmpty(alternateLabel))
            {
                EditorGUI.PropertyField(fieldRect, property, includeChildren);
            }
            else
            {
                EditorGUI.PropertyField(fieldRect, property, Content(alternateLabel), includeChildren);
            }

            if (unitWidth > 0f)
            {
                Rect unitRect = new(rowRect.xMax - unitWidth, rowRect.y, unitWidth - 2f, NUISettings.fieldHeight);
                EditorGUI.LabelField(unitRect, Content(unit), unitStyle);
            }

            EditorGUI.EndDisabledGroup();

            AdvancePosition(fieldHeight + NUISettings.fieldSpacing);
            return property;
        }


        public void DrawDefaultEditor()
        {
            SerializedProperty prop = serializedObject.GetIterator();
            if (prop.NextVisible(true))
            {
                do
                {
                    if (prop.name == "m_Script")
                    {
                        continue;
                    }

                    Field(prop.name);
                } while (prop.NextVisible(false));
            }
        }


        /// <summary>
        /// Resolves a property by name, reusing the handle resolved on an earlier frame.
        /// </summary>
        /// <remarks>
        /// Unity resolves a property path natively on every call, and an inspector such as
        /// VehicleController issues hundreds of them per IMGUI event. The cache is scoped to the
        /// SerializedObject currently being drawn, so it drops when Unity hands the drawer a new one.
        /// Misses are not cached, which keeps a missing property reporting itself every frame.
        /// </remarks>
        public SerializedProperty FindProperty(string name)
        {
            if (_propertyCache != null && _propertyCache.TryGetValue(name, out SerializedProperty cached))
            {
                if (ReferenceEquals(cached.serializedObject, serializedObject))
                {
                    return cached;
                }

                _propertyCache.Remove(name);
            }

            SerializedProperty property = _drawerType == DrawerType.Property
                                              ? serializedProperty.FindPropertyRelative(name)
                                              : serializedObject.FindProperty(name);

            if (property != null && _propertyCache != null)
            {
                _propertyCache[name] = property;
            }

            return property;
        }


        public string GenerateKey()
        {
            return _drawerType == DrawerType.Property ? GenerateKey(serializedProperty) : GenerateKey(serializedObject);
        }


        public float GetHeight()
        {
            return GetHeight(_cachedKey);
        }


        public float GetHeight(string key)
        {
            float height = 0;
            EditorCache.GetHeightCacheValue(key, ref height);
            return height <= 0 ? 1 : height;
        }


        public T GetObject<T>() where T : class
        {
            if (_drawerType == DrawerType.Property)
            {
                return SerializedPropertyHelper.GetTargetObjectOfProperty(serializedProperty) as T;
            }

            return serializedObject.targetObject as T;
        }


        public int GetTabIndex(string tabName)
        {
            string scopedKey = GetScopedTabPreferenceKey(tabName);
            if (EditorPrefs.HasKey(scopedKey))
            {
                return EditorPrefs.GetInt(scopedKey, 0);
            }

            // Falls through to the unscoped key written by SetTabIndex and by pre-14.0 drawers.
            return EditorPrefs.GetInt(LegacyTabPreferenceKey(tabName), 0);
        }


        private string GetScopedTabPreferenceKey(string tabName)
        {
            string targetType = serializedObject?.targetObject?.GetType().FullName ?? "UnknownTarget";
            return $"NWH.{targetType}.{tabName}";
        }


        private static string LegacyTabPreferenceKey(string tabName)
        {
            return "NWH" + tabName;
        }


        private void SetScopedTabIndex(string tabName, int value)
        {
            EditorPrefs.SetInt(GetScopedTabPreferenceKey(tabName), value);
        }


        public Texture2D GetTexture(string resourcesPath)
        {
            Texture2D tex = null;
            EditorCache.GetTexture2DCacheValue(resourcesPath, ref tex);
            if (tex == null)
            {
                tex = Resources.Load(resourcesPath) as Texture2D;
                if (tex == null)
                {
                    Debug.LogError($"{resourcesPath} not found or not Texture2D.");
                }
                else
                {
                    EditorCache.SetTexture2DCacheValue(resourcesPath, tex);
                }
            }

            return tex;
        }


        public bool Header(string label, bool drawFoldoutButton = true)
        {
            label = SpacedLabel(label);

            float rowHeight    = NUISettings.fieldHeight;
            float headerHeight = rowHeight + NUISettings.fieldSpacing * 2f;

            Rect backgroundRect = new(positionRect.x, positionRect.y, positionRect.width, headerHeight);

            bool isScriptableObject = false;
            if (_drawerType == DrawerType.Editor)
            {
                isScriptableObject = serializedObject.targetObject is ScriptableObject;
            }

            bool  nested = _drawerType == DrawerType.Property;
            Color color  = nested             ? NUISettings.propertyHeaderColor :
                           isScriptableObject ? NUISettings.scriptableObjectHeaderColor :
                                                NUISettings.editorHeaderColor;

            GUIContent content       = Content(label);
            float      maxLabelWidth = GetLabelWidth(label, true);
            Rect       labelRect     = new(positionRect.x + NUISettings.textMargin + (nested ? 10f : 15f),
                                           positionRect.y + (headerHeight - rowHeight) * 0.5f,
                                           maxLabelWidth, rowHeight);

            if (nested)
            {
                // Opaque slab tinted towards the accent, so the label holds against the box behind it.
                // The stripe keeps it reading as subordinate to the component header above.
                Color slabColor = Color.Lerp(_isProSkin
                                                 ? NUISettings.nestedHeaderBaseDark
                                                 : NUISettings.nestedHeaderBaseLight,
                                             color,
                                             _isProSkin
                                                 ? NUISettings.nestedHeaderAccentMixDark
                                                 : NUISettings.nestedHeaderAccentMixLight);
                EditorGUI.DrawRect(backgroundRect, slabColor);
                EditorGUI.DrawRect(new Rect(backgroundRect.x, backgroundRect.y,
                                            NUISettings.headerStripeWidth, backgroundRect.height), color);
                EditorGUI.DrawRect(new Rect(backgroundRect.x, backgroundRect.yMax - 1f, backgroundRect.width, 1f),
                                   new Color(color.r, color.g, color.b, 0.5f));
            }
            else
            {
                EditorGUI.DrawRect(backgroundRect, color);
            }

            if (_cachedHeaderLabelStyle == null)
            {
                _cachedHeaderLabelStyle                  = new GUIStyle(EditorStyles.boldLabel);
                _cachedHeaderLabelStyle.normal.textColor = Color.white;

                _cachedNestedHeaderLabelStyle                  = new GUIStyle(EditorStyles.boldLabel);
                _cachedNestedHeaderLabelStyle.normal.textColor = _isProSkin
                                                                     ? new Color(0.96f, 0.96f, 0.96f)
                                                                     : new Color(0.08f, 0.08f, 0.08f);
            }

            EditorGUI.LabelField(labelRect, content,
                                 nested ? _cachedNestedHeaderLabelStyle : _cachedHeaderLabelStyle);

            // Documentation links: manual page first, API reference second.
            const float iconSize    = 16f;
            const float iconSpacing = 3f;

            // the API glyph sits behind the manual one, muted so it reads as the secondary link
            const float apiIconAlpha = 0.75f;

            // the help glyph sits low in its texture, so it is nudged up to line up with the label
            const float manualIconYOffset = -2f;

            float iconY      = positionRect.y + (headerHeight - iconSize) * 0.5f;
            Rect  manualRect = new(labelRect.x + labelRect.width + 5f, iconY + manualIconYOffset,
                                   iconSize, iconSize);
            Rect  apiRect    = new(manualRect.xMax + iconSpacing, iconY, iconSize, iconSize);

            // A solid header is a mid-tone fill, so it always takes the light icon art.
            bool    lightArt   = !nested || _isProSkin;
            Texture manualIcon = BuiltInIcon(lightArt ? "d__Help" : "_Help");
            Texture apiIcon    = BuiltInIcon(lightArt ? "d_Search Icon" : "Search Icon");

            Color previousGUIColor = GUI.color;
            if (manualIcon == null || apiIcon == null)
            {
                // packaged art is white, which only carries over the solid fill of a component header
                manualIcon = apiIcon = GetTexture("NUI/help");
                if (nested)
                {
                    GUI.color = _isProSkin ? Color.Lerp(color, Color.white, 0.6f) : Color.Lerp(color, Color.black, 0.2f);
                }
            }

            bool manualClicked = DocumentationLink(manualRect, manualIcon, "Open the manual page");
            bool apiClicked    = DocumentationLink(apiRect,    apiIcon,    "Open the API reference",
                                                   apiIconAlpha);
            GUI.color = previousGUIColor;

            if (manualClicked || apiClicked)
            {
                Type documentedType = _drawerType == DrawerType.Property
                                          ? SerializedPropertyHelper.GetTargetObjectOfProperty(serializedProperty)
                                                                    ?.GetType()
                                          : serializedObject.targetObject.GetType();
                Application.OpenURL(manualClicked
                                        ? NUIDocumentation.GetManualURL(documentedType, documentationBaseURL)
                                        : NUIDocumentation.GetURL(documentedType, documentationBaseURL));
                Event.current.Use();
            }

            AdvancePosition(headerHeight);

            positionRect = new Rect(
                positionRect.x + sidePadding,
                positionRect.y,
                positionRect.width - sidePadding * 2f,
                positionRect.height);

            if (_drawerType == DrawerType.Editor)
            {
                if (serializedObject.targetObject is ScriptableObject)
                {
                    Info("This is a ScriptableObject. All changes are global.");
                }
            }

            SetHeight(totalHeight);
            return true;
        }


        /// <summary>
        /// Draws one header documentation icon and reports whether it was clicked this event.
        /// </summary>
        private bool DocumentationLink(Rect rect, Texture icon, string tooltip, float alpha = 1f)
        {
            if (icon != null)
            {
                Color previous = GUI.color;
                GUI.color = new Color(previous.r, previous.g, previous.b, previous.a * alpha);
                GUI.DrawTexture(rect, icon, ScaleMode.ScaleToFit);
                GUI.color = previous;
            }

            // the texture is drawn directly, so an empty control carries the tooltip
            GUI.Label(rect, TooltipContent(tooltip), GUIStyle.none);
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);

            return Event.current.type == EventType.MouseUp && Event.current.button == 0 &&
                   rect.Contains(Event.current.mousePosition);
        }


        public void HorizontalRuler(float thickness = 1f)
        {
            EditorGUI.DrawRect(new Rect(positionRect.x, positionRect.y + 2, positionRect.width, thickness),
                               _isProSkin
                                   ? new Color(0.1f, 0.1f, 0.1f, 1f)
                                   : new Color(0.5f, 0.5f, 0.5f, 1f));
            AdvancePosition(thickness + 4);
        }


        public int HorizontalToolbar(string name, string[] texts, bool fillWidth = true, bool singleLine = false,
            float                           targetButtonWidth = 80f, float buttonHeight = 18f)
        {
            if (texts == null || texts.Length == 0)
            {
                AdvancePosition(2f);
                return 0;
            }

            float toolbarHeight = 0;
            int   storedTabIndex = GetTabIndex(name);
            int   tabIndex       = Mathf.Clamp(storedTabIndex, 0, texts.Length - 1);
            bool  tabChanged     = tabIndex != storedTabIndex;

            if (positionRect.width > 20f)
            {
                Rect initRect = positionRect;
                initRect.x += 2f;
                float rowHeight   = buttonHeight;
                int   buttonCount = texts.Length;
                float rowWidth    = positionRect.width - 2f;

                // Row count follows from how many buttons fit, so a very narrow inspector packs one
                // button per row instead of reserving a row per notional 80px slot.
                int maxButtonsPerRow = singleLine
                                           ? buttonCount
                                           : Mathf.Max(1, Mathf.FloorToInt(rowWidth / targetButtonWidth));
                int rowCount       = Mathf.CeilToInt(buttonCount / (float)maxButtonsPerRow);
                int lastRowButtons = buttonCount - maxButtonsPerRow * (rowCount - 1);
                toolbarHeight = rowCount * rowHeight;

                Rect bottomLine = new(initRect.x - 2f, initRect.y + toolbarHeight, initRect.width, 1f);
                EditorGUI.DrawRect(bottomLine, new Color(0.4f, 0.4f, 0.5f, 1f));

                int counter = 0;
                for (int x = 0; x < rowCount; x++)
                {
                    int   buttonsInRow = x == rowCount - 1 ? lastRowButtons : maxButtonsPerRow;
                    float buttonWidth  = fillWidth ? rowWidth / buttonsInRow : targetButtonWidth;

                    for (int y = 0; y < buttonsInRow; y++)
                    {
                        Color initColor = GUI.color;

                        Rect buttonRect = new(initRect.x + y * buttonWidth, initRect.y, buttonWidth,
                                              rowHeight + 1);

                        GUI.color = tabIndex == counter
                                        ? new Color(1f,   1f,   1f,   1f)
                                        : new Color(0.9f, 0.9f, 0.9f, 1f);

                        if (GUI.Button(buttonRect, Content(texts[counter]),
                                       ToolbarButtonStyle(y, buttonsInRow, buttonHeight)))
                        {
                            if (tabIndex != counter)
                            {
                                tabIndex   = counter;
                                tabChanged = true;
                            }
                        }

                        if (tabIndex == counter)
                        {
                            Rect highlightRect = new(buttonRect.x - 2f, buttonRect.y + buttonRect.height - 2,
                                                     buttonRect.width,
                                                     2);
                            EditorGUI.DrawRect(highlightRect, NUISettings.lightBlueColor);
                        }

                        GUI.color = initColor;
                        counter++;
                    }

                    initRect.y += rowHeight;
                }

                if (tabChanged)
                {
                    SetScopedTabIndex(name, tabIndex);
                }

                EditorCache.SetSubHeightCacheValue(_cachedKey, name, toolbarHeight);
            }
            else
            {
                EditorCache.GetSubHeightCacheValue(_cachedKey, name, ref toolbarHeight);
            }

            AdvancePosition(toolbarHeight + 2);
            return tabIndex;
        }


        /// <summary>
        /// Toolbar buttons use end caps on the first and last button of a row so the row reads as one strip.
        /// </summary>
        private GUIStyle ToolbarButtonStyle(int indexInRow, int buttonsInRow, float buttonHeight)
        {
            GUIStyle style;

            if (buttonsInRow == 1)
            {
                style = _cachedToolbarSingleStyle ??= new GUIStyle(EditorStyles.miniButton);
            }
            else if (indexInRow == 0)
            {
                style = _cachedToolbarLeftStyle ??= new GUIStyle(EditorStyles.miniButtonLeft);
            }
            else if (indexInRow == buttonsInRow - 1)
            {
                style = _cachedToolbarRightStyle ??= new GUIStyle(EditorStyles.miniButtonRight);
            }
            else
            {
                style = _cachedToolbarMidStyle ??= new GUIStyle(EditorStyles.miniButtonMid);
            }

            style.fixedHeight = buttonHeight;
            return style;
        }


        public void IncreaseIndent()
        {
            positionRect = new Rect(positionRect.x + 6, positionRect.y, positionRect.width - 6, positionRect.height);
        }


        public void Indent(int indent, float step = 10f)
        {
            positionRect = new Rect(positionRect.x + indent * step, positionRect.y, positionRect.width - indent * step,
                                    positionRect.height);
        }


        public void Info(string text, MessageType messageType = MessageType.Info)
        {
            text ??= string.Empty;

            if (_cachedInfoBoxStyle == null)
            {
                // helpBox style for matching multiline height
                _cachedInfoBoxStyle = new GUIStyle(EditorStyles.helpBox);
                _cachedInfoBoxStyle.wordWrap = true;
            }

            float height = 0;
            if (positionRect.width > 20f)
            {
                height = _cachedInfoBoxStyle.CalcHeight(TransientContent(text), positionRect.width);

                // Two text lines plus padding clears the message icon without the old fixed 40px slab.
                float minHeight = _cachedInfoBoxStyle.lineHeight * 2f + _cachedInfoBoxStyle.padding.vertical;
                height = Mathf.Max(height, minHeight);

                Rect infoRect = new(positionRect.x, positionRect.y, positionRect.width, height);
                EditorGUI.HelpBox(infoRect, text, messageType);

                EditorCache.SetSubHeightCacheValue(_cachedKey, text, height);
            }
            else
            {
                EditorCache.GetSubHeightCacheValue(_cachedKey, text, ref height);
            }

            AdvancePosition(height + NUISettings.fieldSpacing);
        }


        public void Label(string label, bool bold = false, bool active = true)
        {
            EditorGUI.BeginDisabledGroup(!active);
            GUIStyle style = bold ? EditorStyles.boldLabel : EditorStyles.label;
            EditorGUI.LabelField(new Rect(positionRect.x, positionRect.y, positionRect.width, NUISettings.fieldHeight),
                                 TransientContent(label), style);
            EditorGUI.EndDisabledGroup();

            AdvancePosition();
        }


        public void Property(string propertyName, bool drawChildren = true, bool expanded = true)
        {
            Property(FindProperty(propertyName), drawChildren, expanded);
        }


        public void Property(SerializedProperty p, bool includeChildren = true, bool expanded = true,
            bool                                disabled = false)
        {
            if (p == null)
            {
                Debug.LogWarning("Property could not be found.");
                return;
            }

            EditorGUI.BeginDisabledGroup(disabled);

            if (expanded && !p.isExpanded)
            {
                p.isExpanded = true;
            }

            float propertyHeight = EditorGUI.GetPropertyHeight(p);

            Rect rowRect   = positionRect;
            rowRect.height = propertyHeight;
            DrawRowHighlight(rowRect);

            EditorGUI.PropertyField(positionRect, p, includeChildren);

            AdvancePosition(propertyHeight + NUISettings.fieldSpacing);

            EditorGUI.EndDisabledGroup();

            UpdateCachedKey();
        }


        /// <summary>
        /// Per-frame inputs a ReorderableList's callbacks read, kept out of the callbacks themselves.
        /// </summary>
        private sealed class ListConfig
        {
            public float  elementSpacing;
            public string headerLabel;
        }


        private static SerializedProperty GetListElement(ReorderableList list, int index)
        {
            SerializedProperty arrayProperty = list.serializedProperty;
            if (arrayProperty == null || index < 0 || index >= arrayProperty.arraySize)
            {
                return null;
            }

            return arrayProperty.GetArrayElementAtIndex(index);
        }


        public void ReorderableList(string propertyName, string label = null, bool draggable = true,
            bool                           showAddRemoveButtons = true,
            Type                           baseType             = null, float elementSpacing = 0)
        {
            SerializedProperty listProperty = FindProperty(propertyName);
            if (listProperty == null)
            {
                Debug.LogError("Property or SerializedObject is null.");
                return;
            }

            string          listKey         = GenerateKey(listProperty);
            ReorderableList reorderableList = null;
            EditorCache.GetReorderableListCacheValue(listKey, ref reorderableList);

            // Unity 2021.1: assigning a disposed SerializedObject crashes the editor, and a null check
            // does not catch it. A disposed SerializedObject throws NullReferenceException on
            // targetObject instead of returning null.
            bool needsNewList = reorderableList == null;
            if (reorderableList != null && reorderableList.serializedProperty != null)
            {
                try
                {
                    // throws if the serializedObject is disposed
                    if (reorderableList.serializedProperty.serializedObject == null ||
                        reorderableList.serializedProperty.serializedObject.targetObject == null)
                    {
                        needsNewList = true;
                    }
                }
                catch (NullReferenceException)
                {
                    needsNewList = true;
                }
            }

            if (needsNewList)
            {
                reorderableList = new ReorderableList(listProperty.serializedObject, listProperty, draggable,
                                                      true, true, true);
            }

            if (reorderableList == null)
            {
                return;
            }

            reorderableList.serializedProperty = listProperty;
            reorderableList.displayAdd         = showAddRemoveButtons;
            reorderableList.displayRemove      = showAddRemoveButtons;

            if (reorderableList.serializedProperty == null)
            {
                return;
            }

            // Callbacks are bound once per list and read their per-frame inputs from the config, so a
            // repaint does not allocate three delegates and a closure per list.
            bool needsBinding = needsNewList;
            if (!_listConfigs.TryGetValue(reorderableList, out ListConfig config))
            {
                config       = new ListConfig();
                needsBinding = true;
                _listConfigs.Add(reorderableList, config);
            }

            config.headerLabel    = string.IsNullOrEmpty(label) ? listProperty.displayName : label;
            config.elementSpacing = elementSpacing;

            if (needsBinding)
            {
                ReorderableList boundList = reorderableList;

                boundList.drawHeaderCallback = rect => { EditorGUI.LabelField(rect, Content(config.headerLabel)); };

                boundList.drawElementCallback = (rect, index, active, focused) =>
                                                {
                                                    SerializedProperty element = GetListElement(boundList, index);
                                                    if (element == null)
                                                    {
                                                        return;
                                                    }

                                                    EditorGUI.PropertyField(rect, element, true);
                                                };

                boundList.elementHeightCallback = index =>
                                                  {
                                                      SerializedProperty element = GetListElement(boundList, index);
                                                      if (element == null)
                                                      {
                                                          return 0;
                                                      }

                                                      return EditorGUI.GetPropertyHeight(element, true) +
                                                             config.elementSpacing + 1;
                                                  };
            }

            float listHeight = reorderableList.GetHeight() + 1;
            Rect  listRect   = new(positionRect.x, positionRect.y + 3f, positionRect.width, listHeight);
            reorderableList.DoList(listRect);

            AdvancePosition(listHeight + NUISettings.fieldSpacing);

            EditorCache.SetReorderableListCacheValue(listKey, reorderableList);
        }


        public void SetHeight(float height)
        {
            SetHeight(_cachedKey, height);
        }


        public void SetHeight(string key, float height)
        {
            EditorCache.SetHeightCacheValue(key, height);
        }


        public void Space(float spaceSize = 5f)
        {
            AdvancePosition(spaceSize);
        }


        public void SplitRectVertically(Rect inRect, float splitPoint, out Rect rectA, out Rect rectB,
            float                            centerMargin = 4f)
        {
            float rectAWidth = inRect.width * splitPoint;
            rectA = new Rect(inRect.x, inRect.y, rectAWidth, inRect.height);
            rectB = new Rect(inRect.x + rectAWidth + centerMargin, inRect.y,
                             inRect.width - rectAWidth - centerMargin, inRect.height);
        }


        public void Title(string label)
        {
            label ??= string.Empty;

            if (_cachedTitleStyle == null)
            {
                _cachedTitleStyle                  = new GUIStyle(EditorStyles.label);
                _cachedTitleStyle.fontStyle        = FontStyle.Bold;
                _cachedTitleStyle.normal.textColor = _isProSkin ? Color.white : Color.black;
            }

            EditorGUI.DrawRect(new Rect(new Vector2(positionRect.position.x, positionRect.position.y + 2),
                                        new Vector2(positionRect.size.x,     positionRect.size.y - 4f)),
                               _isProSkin
                                   ? new Color(0.21f, 0.21f, 0.21f)
                                   : NUISettings.lightGreyColor);

            if (!_paddedTitleCache.TryGetValue(label, out GUIContent titleContent))
            {
                if (_paddedTitleCache.Count >= titleCacheLimit)
                {
                    _paddedTitleCache.Clear();
                }

                titleContent             = new GUIContent(" " + label);
                _paddedTitleCache[label] = titleContent;
            }

            EditorGUI.LabelField(positionRect, titleContent, _cachedTitleStyle);

            AdvancePosition();
        }


        /// <summary>
        /// "maxSteerAngle" as "max Steer Angle", memoised because member names never change.
        /// </summary>
        private static string SpacedLabel(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            if (!_spacedLabelCache.TryGetValue(text, out string spaced))
            {
                if (_spacedLabelCache.Count >= titleCacheLimit)
                {
                    _spacedLabelCache.Clear();
                }

                spaced                  = AddSpacesToSentence(text, true);
                _spacedLabelCache[text] = spaced;
            }

            return spaced;
        }


        /// <summary>
        /// "maxSteerAngle" as "Max Steer Angle". ToTitleCase is culture-aware and costly, so memoise it.
        /// </summary>
        private static string TitleCaseLabel(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            if (!_titleLabelCache.TryGetValue(text, out string title))
            {
                if (_titleLabelCache.Count >= titleCacheLimit)
                {
                    _titleLabelCache.Clear();
                }

                title                  = CultureInfo.CurrentCulture.TextInfo.ToTitleCase(SpacedLabel(text));
                _titleLabelCache[text] = title;
            }

            return title;
        }


        private static string AddSpacesToSentence(string text, bool preserveAcronyms)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            StringBuilder newText = new(text.Length * 2);
            newText.Append(text[0]);
            for (int i = 1; i < text.Length; i++)
            {
                if (char.IsUpper(text[i]))
                {
                    if ((text[i - 1] != ' ' && !char.IsUpper(text[i - 1])) ||
                        (preserveAcronyms && char.IsUpper(text[i - 1]) &&
                         i < text.Length - 1 && !char.IsUpper(text[i + 1])))
                    {
                        newText.Append(' ');
                    }
                }

                newText.Append(text[i]);
            }

            return newText.ToString();
        }
    }
}

#endif
