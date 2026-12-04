using System;
using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    internal delegate bool TitleBarLeftDraw(Rect rect);

    internal struct FR2_TitleBarBuilder
    {
        private const float BTN_W = 24f;
        private const float BADGE_W = 18f;
        private const float GAP = 0f;
        private const float SPACE = 2f;
        private const float DROP_W = 80f;
        private const float H = 18f;

        private float _x;
        private float _leftX;
        private readonly float _y;
        private bool _changed;

        public bool Changed => _changed;
        public float X => _x;

        public FR2_TitleBarBuilder(Rect titleRect, float rightEdge, float leftStartX = -1f)
        {
            _x = rightEdge;
            _leftX = leftStartX < 0f ? titleRect.x + 4f : leftStartX;
            _y = titleRect.y;
            _changed = false;
        }

        public FR2_TitleBarBuilder(Rect barRect, float rightEdge, bool reserveLeft)
        {
            _x = rightEdge;
            _leftX = barRect.x + 4f;
            _y = barRect.y;
            _changed = false;
        }

        public static FR2_TitleBarBuilder ForBar(Rect barRect, float rightPadding = 3f)
        {
            return new FR2_TitleBarBuilder(barRect, barRect.xMax - rightPadding, true);
        }

        private bool CanFit(float width) => _x - width >= _leftX;
        private bool CanFitLeft(float width) => _leftX + width <= _x;

        public FR2_TitleBarBuilder AddButton(GUIContent icon, Action onClick)
        {
            if (!CanFit(BTN_W)) return this;
            _x -= BTN_W;
            if (FR2_ToolbarButton.Button(new Rect(_x, _y, BTN_W, H), icon))
            {
                onClick?.Invoke();
            }
            _x -= GAP;
            return this;
        }

        public FR2_TitleBarBuilder AddCsvButton(Action onClick)
        {
            return AddButton(FR2_Icon.Copy, onClick);
        }

        public FR2_TitleBarBuilder AddToggle(ref bool value, GUIContent content, Action<bool> onChange = null, int badge = 0)
        {
            float w = content.image != null ? BTN_W : EditorStyles.toolbarButton.CalcSize(content).x + 4f;
            if (badge > 0) w += BADGE_W;
            if (!CanFit(w)) return this;
            _x -= w;
            var rect = new Rect(_x, _y, w, H);
            if (FR2_ToolbarButton.Toggle(rect, ref value, content, badge > 0 ? ToolbarButtonState.Danger : ToolbarButtonState.Normal))
            {
                _changed = true;
                onChange?.Invoke(value);
            }
            if (badge > 0) GUI.Label(rect, FR2_GUIContent.FromInt(badge), GUI2.miniLabelAlignRight);
            _x -= GAP;
            return this;
        }

        public FR2_TitleBarBuilder AddDropdown<T>(FR2_EnumDrawer drawer, ref T value, Action<T> onChange = null, float width = DROP_W)
        {
            float fitW = DropdownWidth(drawer, value, width);
            if (!CanFit(fitW)) return this;
            _x -= fitW;
            T v = value;
            if (drawer.Draw(new Rect(_x, _y, fitW, H), ref v))
            {
                value = v;
                _changed = true;
                onChange?.Invoke(v);
            }
            _x -= GAP;
            return this;
        }

        private static float DropdownWidth<T>(FR2_EnumDrawer drawer, T value, float maxWidth)
        {
            if (drawer == null) return maxWidth;
            if (drawer.fr2_enum == null)
            {
                drawer.fr2_enum = FR2_EnumDrawer.EnumInfo.Get(value.GetType());
                drawer.index = drawer.fr2_enum.IndexOf(value);
            }

            int idx = drawer.fr2_enum.IndexOf(value);
            if (idx < 0 || idx >= drawer.fr2_enum.contents.Length) return maxWidth;
            GUIContent content = drawer.fr2_enum.contents[idx];
            if (content == null) return maxWidth;
            return Mathf.Min(maxWidth, EditorStyles.toolbarPopup.CalcSize(content).x + 4f);
        }
    }
}
