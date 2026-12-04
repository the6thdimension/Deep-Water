using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    internal interface IRowColumnDrawer
    {
        float PreferredWidth { get; }
        float GetWidth(float maxWidth);
        void Draw(Rect rect);
        string Tooltip { get; }
        void OnClick(Rect columnRect, Vector2 mousePosition);
    }

    internal class FR2_ClassRefDrawer : IRowColumnDrawer
    {
        const int MaxVisible = 3;
        const float IconSize = 16f;
        const float ItemGap = 2f;

        enum Layout { Full, Compact, Minimal }

        static readonly Stack<FR2_ClassRefDrawer> _pool = new Stack<FR2_ClassRefDrawer>();
        static readonly GUIStyle _miniLabel = EditorStyles.miniLabel;

        readonly List<FR2_ClassRefUI> _items = new List<FR2_ClassRefUI>();
        readonly StringBuilder _tooltipSb = new StringBuilder(256);

        string _tooltip;
        string _minimalCountLabel;
        GUIContent _minimalCountContent;
        GUIContent _overflowContent;
        float _fullWidth;
        float _compactWidth;
        float _minimalWidth;
        float _minimalCountWidth;
        float _overflowWidth;
        int _overflowCount;
        bool _dirty = true;

        public string Tooltip => _tooltip;
        public float PreferredWidth => _fullWidth;

        public static FR2_ClassRefDrawer Rent() => _pool.Count > 0 ? _pool.Pop() : new FR2_ClassRefDrawer();

        public void Release()
        {
            FR2_ClassRefUI.ReleaseAll(_items);
            _tooltip = null;
            _minimalCountLabel = null;
            _minimalCountContent = null;
            _overflowContent = null;
            _overflowCount = 0;
            _dirty = true;
            _pool.Push(this);
        }

        public void Invalidate() => _dirty = true;

        public void SetRefs(IReadOnlyList<SceneRefInfo> refInfos)
        {
            if (!_dirty && _items.Count > 0) return;
            _dirty = false;

            FR2_ClassRefUI.BuildGrouped(refInfos, _items, _miniLabel);
            if (_items.Count == 0)
            {
                _tooltip = null;
                _fullWidth = _compactWidth = _minimalWidth = 0f;
                return;
            }

            _tooltipSb.Length = 0;
            for (int i = 0; i < _items.Count; i++)
            {
                var itemTooltip = _items[i].tooltip;
                if (string.IsNullOrEmpty(itemTooltip)) continue;
                if (_tooltipSb.Length > 0) _tooltipSb.Append('\n');
                _tooltipSb.Append(itemTooltip);
            }
            _tooltip = _tooltipSb.ToString();

            int total = SumCounts();
            if (total > 1)
            {
                _minimalCountLabel = "(" + total + ")";
                _minimalCountContent = FR2_GUIContent.FromString(_minimalCountLabel);
                _minimalCountWidth = ItemGap + _miniLabel.CalcSize(_minimalCountContent).x;
            }
            else
            {
                _minimalCountLabel = null;
                _minimalCountContent = null;
                _minimalCountWidth = 0f;
            }

            _overflowCount = _items.Count > MaxVisible ? _items.Count - MaxVisible : 0;
            if (_overflowCount > 0)
            {
                string overflow = "+" + _overflowCount;
                _overflowContent = FR2_GUIContent.FromString(overflow);
                _overflowWidth = ItemGap + _miniLabel.CalcSize(_overflowContent).x;
            }
            else
            {
                _overflowContent = null;
                _overflowWidth = 0f;
            }

            _fullWidth = CalcLayoutWidth(Layout.Full);
            _compactWidth = CalcLayoutWidth(Layout.Compact);
            _minimalWidth = CalcLayoutWidth(Layout.Minimal);
        }

        public float GetWidth(float maxWidth)
        {
            if (_fullWidth <= maxWidth) return _fullWidth;
            if (_compactWidth <= maxWidth) return _compactWidth;
            return Mathf.Min(_minimalWidth, maxWidth);
        }

        public void Draw(Rect rect)
        {
            if (Event.current.type != EventType.Repaint || _items.Count == 0) return;

            var layout = PickLayout(rect.width);
            float totalW = layout == Layout.Full ? _fullWidth : layout == Layout.Compact ? _compactWidth : _minimalWidth;
            float x = rect.xMax - totalW;

            if (layout == Layout.Minimal)
            {
                DrawIcon(ref x, rect, _items[0]);
                if (_minimalCountContent != null)
                {
                    x += ItemGap;
                    GUI.Label(new Rect(x, rect.y, _minimalCountWidth - ItemGap, rect.height), _minimalCountContent, _miniLabel);
                }
                return;
            }

            bool showName = layout == Layout.Full;
            int showCount = _overflowCount > 0 ? MaxVisible : _items.Count;
            if (showCount > _items.Count) showCount = _items.Count;

            for (int i = 0; i < showCount; i++)
            {
                if (i > 0) x += ItemGap;
                x = DrawItem(x, rect, _items[i], showName);
            }

            if (_overflowContent != null)
            {
                x += ItemGap;
                GUI.Label(new Rect(x, rect.y, _overflowWidth - ItemGap, rect.height), _overflowContent, _miniLabel);
            }
        }

        public void OnClick(Rect columnRect, Vector2 mousePosition)
        {
            if (_items.Count == 0) return;

            var layout = PickLayout(columnRect.width);
            float totalW = layout == Layout.Full ? _fullWidth : layout == Layout.Compact ? _compactWidth : _minimalWidth;
            float x = columnRect.xMax - totalW;

            if (layout == Layout.Minimal)
            {
                _items[0].CycleHighlight();
                return;
            }

            bool showName = layout == Layout.Full;
            int showCount = _overflowCount > 0 ? MaxVisible : _items.Count;
            if (showCount > _items.Count) showCount = _items.Count;

            for (int i = 0; i < showCount; i++)
            {
                if (i > 0) x += ItemGap;
                float itemW = showName ? _items[i].fullItemWidth : _items[i].compactItemWidth;
                var itemRect = new Rect(x, columnRect.y, itemW, columnRect.height);
                if (itemRect.Contains(mousePosition))
                {
                    _items[i].CycleHighlight();
                    return;
                }
                x += itemW;
            }

            _items[0].CycleHighlight();
        }

        Layout PickLayout(float availableWidth)
        {
            if (_fullWidth <= availableWidth) return Layout.Full;
            if (_compactWidth <= availableWidth) return Layout.Compact;
            return Layout.Minimal;
        }

        float CalcLayoutWidth(Layout layout)
        {
            if (_items.Count == 0) return 0f;

            if (layout == Layout.Minimal)
                return IconSize + _minimalCountWidth;

            bool showName = layout == Layout.Full;
            int showCount = _overflowCount > 0 ? MaxVisible : _items.Count;
            if (showCount > _items.Count) showCount = _items.Count;

            float width = 0f;
            for (int i = 0; i < showCount; i++)
            {
                if (i > 0) width += ItemGap;
                width += showName ? _items[i].fullItemWidth : _items[i].compactItemWidth;
            }

            if (_overflowCount > 0)
                width += _overflowWidth;

            return width;
        }

        int SumCounts()
        {
            int total = 0;
            for (int i = 0; i < _items.Count; i++) total += _items[i].count;
            return total;
        }

        static void DrawIcon(ref float x, Rect rowRect, FR2_ClassRefUI item)
        {
            float y = rowRect.y + (rowRect.height - IconSize) * 0.5f;
            var icon = item.iconContent?.image;
            if (icon != null)
                GUI.DrawTexture(new Rect(x, y, IconSize, IconSize), icon, ScaleMode.ScaleToFit);
            x += IconSize;
        }

        static float DrawItem(float x, Rect rowRect, FR2_ClassRefUI item, bool showName)
        {
            DrawIcon(ref x, rowRect, item);

            var label = showName ? item.fullLabelContent : item.compactLabelContent;
            if (label == null) return x;

            x += ItemGap;
            float tw = showName ? item.fullItemWidth - IconSize - ItemGap : item.compactItemWidth - IconSize - ItemGap;
            GUI.Label(new Rect(x, rowRect.y, tw, rowRect.height), label, _miniLabel);
            return x + tw;
        }
    }
}
