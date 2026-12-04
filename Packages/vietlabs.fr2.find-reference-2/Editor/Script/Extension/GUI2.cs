using System;
using UnityEditor;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace vietlabs.fr2
{
    internal static class GUI2
    {
        public static Color darkRed = new Color(0.5f, .0f, 0f, 1f);

        public static readonly GUILayoutOption[] GLW_20 = { GUILayout.Width(20f) };
        public static readonly GUILayoutOption[] GLW_24 = { GUILayout.Width(24f) };
        public static readonly GUILayoutOption[] GLW_50 = { GUILayout.Width(50f) };
        public static readonly GUILayoutOption[] GLW_70 = { GUILayout.Width(70f) };
        public static readonly GUILayoutOption[] GLW_80 = { GUILayout.Width(80f) };
        public static readonly GUILayoutOption[] GLW_100 = { GUILayout.Width(100f) };
        public static readonly GUILayoutOption[] GLW_120 = { GUILayout.Width(120f) };
        public static readonly GUILayoutOption[] GLW_140 = { GUILayout.Width(140f) };
        public static readonly GUILayoutOption[] GLW_150 = { GUILayout.Width(150f) };
        public static readonly GUILayoutOption[] GLW_160 = { GUILayout.Width(160f) };
        public static readonly GUILayoutOption[] GLW_320 = { GUILayout.Width(320f) };

        private static GUIStyle _miniLabelAlignRight;
        public static GUIStyle miniLabelAlignRight
        {
            get
            {
                if (_miniLabelAlignRight != null) return _miniLabelAlignRight;
                return _miniLabelAlignRight = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight };
            }
        }

        public static Color Theme(Color proColor, Color indieColor)
        {
            return EditorGUIUtility.isProSkin ? proColor : indieColor;
        }

        public static void Rect(Rect r, Color c, float? alpha = null)
        {
            if (alpha != null) c.a = alpha.Value;
            using (FR2_Scope.GUIColor(c))
            {
                GUI.DrawTexture(r, Texture2D.whiteTexture);
            }
        }

        public static UnityObject[] DropZone(string title, float w, float h)
        {
            Rect rect = GUILayoutUtility.GetRect(w, h);
            GUI.Box(rect, GUIContent.none, EditorStyles.textArea);

            float cx = rect.x + w / 2f;
            float cy = rect.y + h / 2f;
            float pz = w / 3f;

            var plusRect = new Rect(cx - pz / 2f, cy - pz / 2f, pz, pz);
            using (FR2_Scope.GUIColor(Color.white.Alpha(0.1f)))
            {
                GUI.DrawTexture(plusRect, FR2_Icon.Plus.image, ScaleMode.ScaleToFit);
            }

            GUI.Label(rect, title, EditorStyles.wordWrappedMiniLabel);

            EventType eventType = Event.current.type;
            if (eventType == EventType.DragUpdated || eventType == EventType.DragPerform)
            {
                DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                if (eventType == EventType.DragPerform)
                {
                    DragAndDrop.AcceptDrag();
                    Event.current.Use();
                    return DragAndDrop.objectReferences;
                }
                Event.current.Use();
            }

            return null;
        }

        public static bool Toggle(Rect rect, ref bool value)
        {
            bool vv = GUI.Toggle(rect, value, GUIContent.none);
            if (vv == value) return false;
            value = vv;
            Event.current.Use();
            return true;
        }

        private const float ToggleLeftSize = 14f;
        private const float ToggleLeftLabelPadding = 4f;

        public static bool ToggleLeft(string label, bool value, params GUILayoutOption[] options)
        {
            Rect rect = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight, options);
            return ToggleLeft(rect, label, value);
        }

        public static bool ToggleLeft(Rect rect, string label, bool value, float labelPadding = ToggleLeftLabelPadding)
        {
            float toggleY = rect.y + (rect.height - ToggleLeftSize) * 0.5f;
            var toggleRect = new Rect(rect.x, toggleY, ToggleLeftSize, ToggleLeftSize);
            var labelRect = new Rect(
                rect.x + ToggleLeftSize + labelPadding,
                rect.y,
                rect.width - ToggleLeftSize - labelPadding,
                rect.height);

            bool newValue = GUI.Toggle(toggleRect, value, GUIContent.none, EditorStyles.toggle);
            EditorGUI.LabelField(labelRect, label);

            if (Event.current.type == EventType.MouseDown
                && Event.current.button == 0
                && labelRect.Contains(Event.current.mousePosition))
            {
                newValue = !value;
                GUI.changed = true;
                Event.current.Use();
            }

            return newValue;
        }

        public static float ToggleLeftWidth(string label, float extraPadding = 4f)
        {
            return ToggleLeftSize + ToggleLeftLabelPadding
                + EditorStyles.label.CalcSize(FR2_GUIContent.FromString(label)).x + extraPadding;
        }

        private const float HelpBoxMinHeight = 32f;
        private const float ScrollBarWidth = 16f;
        private static Vector2 _helpBoxScroll;

        // Help box sized to its text at this width, so nothing is clipped. When even the whole rect is too
        // small, the box scrolls instead. Returns the height used.
        public static float HelpBoxFit(Rect rect, string text, MessageType type)
        {
            var content = FR2_GUIContent.FromString(text);
            float height = Mathf.Max(HelpBoxMinHeight, EditorStyles.helpBox.CalcHeight(content, rect.width));
            if (height <= rect.height)
            {
                rect.height = height;
                EditorGUI.HelpBox(rect, text, type);
                return height;
            }

            float width = rect.width - ScrollBarWidth;
            height = EditorStyles.helpBox.CalcHeight(content, width);
            _helpBoxScroll = GUI.BeginScrollView(rect, _helpBoxScroll, new Rect(0f, 0f, width, height));
            EditorGUI.HelpBox(new Rect(0f, 0f, width, height), text, type);
            GUI.EndScrollView();
            return rect.height;
        }

        public static Rect Padding(Rect rect, float x, float y)
        {
            return new Rect(rect.x + x, rect.y + y, rect.width - 2 * x, rect.height - 2 * y);
        }

        public static Rect LeftRect(float w, ref Rect rect)
        {
            rect.x += w;
            rect.width -= w;
            return new Rect(rect.x - w, rect.y, w, rect.height);
        }

        public static Rect RightRect(float w, ref Rect rect)
        {
            rect.width -= w;
            return new Rect(rect.x + rect.width, rect.y, w, rect.height);
        }

        public static bool DrawClipped(Rect rect, Func<bool> drawLayout)
        {
            GUI.BeginClip(rect);
            GUILayout.BeginArea(new Rect(0, 0, rect.width, rect.height));
            bool result = drawLayout();
            GUILayout.EndArea();
            GUI.EndClip();
            return result;
        }
    }
}
