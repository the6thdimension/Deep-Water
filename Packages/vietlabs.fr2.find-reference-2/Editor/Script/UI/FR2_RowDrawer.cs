using System;
using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    internal static class FR2_RowDrawer
    {
        private const float ICON_SIZE = 16f;
        private const float ICON_GAP = 2f;
        private const float MIN_GAP = 20f;
        private const float MAX_RIGHT_COL_RATIO = 0.3f;
        private static GUIContent _missingContent;
        private static GUIContent MissingContent => _missingContent ??= new GUIContent("(missing)");
        private const float HOVER_BTN_W = 20f;

        public static void DrawSimple(Rect r, Texture icon, string name, string ext, bool highlight, Action onPing, Action onSelect)
        {
            Event evt = Event.current;
            bool isRepaint = evt.type == EventType.Repaint;

            if (highlight && isRepaint)
            {
                Rect selRect = new Rect(0f, r.y, r.xMax, r.height);
                EditorGUI.DrawRect(selRect, RowSelection.Blue.color);
            }

            if (icon != null)
            {
                Rect iconRect = new Rect(r.x, r.y, ICON_SIZE, ICON_SIZE);
                GUI.DrawTexture(iconRect, icon);
                if (evt.type == EventType.MouseDown && evt.button == 0 && iconRect.Contains(evt.mousePosition))
                {
                    onPing?.Invoke();
                    evt.Use();
                    return;
                }
                r.xMin += ICON_SIZE + ICON_GAP;
            }

            GUIContent nameContent = FR2_GUIContent.FromString(name);
            float nameW = EditorStyles.label.CalcSize(nameContent).x;
            GUIContent extContent = null;
            float extW = 0f;
            if (!string.IsNullOrEmpty(ext))
            {
                extContent = FR2_GUIContent.FromString(ext);
                extW = EditorStyles.miniLabel.CalcSize(extContent).x;
            }

            if (isRepaint)
            {
                Rect nameRect = r;
                nameRect.width = Mathf.Min(nameW, r.width - extW);
                GUI.Label(nameRect, nameContent, EditorStyles.label);
                if (extContent != null && nameRect.width + extW <= r.width)
                {
                    Rect extRect = r;
                    extRect.xMin = nameRect.xMin + nameW - 2f;
                    extRect.y += 1f;
                    GUI.Label(extRect, extContent, FR2_Theme.Current.AssetPathNormal);
                }
            }

            if (evt.type == EventType.MouseDown && evt.button == 0 && r.Contains(evt.mousePosition))
            {
                if (evt.clickCount == 2) onPing?.Invoke();
                else onSelect?.Invoke();
                evt.Use();
            }
        }


        public static float Draw(Rect r, RowDrawData data, MetadataColumn[] leftColumns = null, MetadataColumn[] rightColumns = null)
        {
            if (data == null) return 0f;

            Event evt = Event.current;
            bool isRepaint = evt.type == EventType.Repaint;
            bool isMouse = evt.isMouse;
            if (!isRepaint && !isMouse) return FR2_Theme.Current.TreeItemHeight;

            bool isHover = r.Contains(evt.mousePosition);
            r.height = FR2_Theme.Current.TreeItemHeight;

            if (isRepaint && data.selection.selected)
            {
                var theme = FR2_Theme.Current;
                float selH = theme.TreeItemHeight + theme.TreeItemSpacing;
                float selX = r.x - data.selectionPadLeft;
                Rect selRect = new Rect(selX, r.y, r.x + r.width - selX + theme.ScrollBarWidth, selH);
                EditorGUI.DrawRect(selRect, data.selection.color);
            }

            if (data.isMissing)
            {
                if (isRepaint) GUI.Label(r, data.nameContent ?? MissingContent, EditorStyles.whiteBoldLabel);
                return FR2_Theme.Current.TreeItemHeight;
            }

            if (data.showCheckbox) DrawCheckbox(ref r, data);
            DrawColumnsLeft(ref r, data, leftColumns, isRepaint);
            float mouseStartX = r.x;
            DrawIcon(ref r, data, isRepaint);
            r.xMax -= 8f;

            float rightColW = CalculateBestRightColumnsWidth(rightColumns, data, r.width * MAX_RIGHT_COL_RATIO);
            float hoverW = data.hoverActionCount * (HOVER_BTN_W + 2f);
            float btnStartX = r.xMax - rightColW - hoverW;

            float mouseW = r.xMax - mouseStartX - rightColW - (isHover ? hoverW : 0f);
            Rect mouseRect = new Rect(mouseStartX, r.y, mouseW, r.height);
            HandleMouse(mouseRect, data, evt);

            Rect rightRect = r;
            Rect rightArea = new Rect(rightRect.xMax - rightColW, rightRect.y, rightColW, rightRect.height);
            bool layoutRightColumns = isRepaint || (isMouse && evt.type == EventType.MouseDown);
            if (layoutRightColumns && rightColW > 0f)
                DrawColumnsRight(rightArea, data, rightColumns, isRepaint);

            if (isMouse && evt.type == EventType.MouseDown && rightColW > 0f)
            {
                for (int i = 0; i < data.rightColumnDrawers.Length; i++)
                {
                    var drawer = data.rightColumnDrawers[i];
                    if (drawer == null) continue;
                    Rect hitRect = data.rightColumnHitRects[i];
                    if (hitRect.width <= 0f) continue;
                    if (evt.button == 0 && hitRect.Contains(evt.mousePosition))
                    {
                        drawer.OnClick(hitRect, evt.mousePosition);
                        evt.Use();
                        return FR2_Theme.Current.TreeItemHeight;
                    }
                }

                if (data.onRightColumnClick != null)
                {
                    Rect rightClickRect = new Rect(r.xMax - rightColW, r.y, rightColW, r.height);
                    if (evt.button == 0 && rightClickRect.Contains(evt.mousePosition))
                    {
                        data.onRightColumnClick.Invoke();
                        evt.Use();
                        return FR2_Theme.Current.TreeItemHeight;
                    }
                }

                for (int i = 0; i < data.rightColumnDrawers.Length; i++)
                {
                    if (data.rightColumnDrawers[i] != null) continue;
                    string copyText = data.rightColumnValues[i]?.tooltip;
                    if (string.IsNullOrEmpty(copyText)) continue;
                    Rect hitRect = data.rightColumnHitRects[i];
                    if (hitRect.width <= 0f) continue;
                    if (evt.button == 0 && hitRect.Contains(evt.mousePosition))
                    {
                        EditorGUIUtility.systemCopyBuffer = copyText;
                        evt.Use();
                        return FR2_Theme.Current.TreeItemHeight;
                    }
                }
            }

            if (isRepaint)
            {
                Rect leftRect = r;
                leftRect.xMax = rightRect.xMax - rightColW - (isHover ? hoverW : 0f) - MIN_GAP;
                DrawLabels(leftRect, data);
            }

            if (isHover && data.hoverActionCount > 0)
            {
                Rect btnArea = new Rect(btnStartX, r.y, hoverW, r.height);
                for (int i = 0; i < data.hoverActionCount; i++)
                {
                    Rect btnRect = new Rect(btnArea.x + i * (HOVER_BTN_W + 2f), btnArea.y, HOVER_BTN_W, btnArea.height);
                    if (isRepaint)
                        GUI.Button(btnRect, data.hoverLabels[i], EditorStyles.miniButton);
                    else if (evt.type == EventType.MouseDown && evt.button == 0 && btnRect.Contains(evt.mousePosition))
                    {
                        data.hoverActions[i]?.Invoke();
                        evt.Use();
                        return FR2_Theme.Current.TreeItemHeight;
                    }
                }
            }

            return FR2_Theme.Current.TreeItemHeight;
        }

        private static float GetRightColumnPreferredWidth(MetadataColumn col, RowDrawData data, int index, float maxWidth)
        {
            if (data.rightColumnDrawers[index] != null)
                return Mathf.Min(data.rightColumnDrawers[index].GetWidth(maxWidth) + 4f, maxWidth);

            float fullW = col.width + 4f;
            if (fullW <= maxWidth) return fullW;

            if (data.rightColumnShortValues[index] != null)
                return Mathf.Min(data.rightColumnShortWidths[index] + 4f, maxWidth);

            return Mathf.Min(fullW, maxWidth);
        }

        private static bool HasRightColumnContent(RowDrawData data, int index)
        {
            return data.rightColumnDrawers[index] != null
                || (index < data.rightColumnValueCount && data.rightColumnValues[index] != null);
        }

        private static float CalculateBestRightColumnsWidth(MetadataColumn[] columns, RowDrawData data, float maxTotalWidth)
        {
            if (columns == null || columns.Length == 0) return 0f;

            float total = 0f;
            for (int i = 0; i < columns.Length; i++)
            {
                if (!columns[i].visible || columns[i].width <= 0f) continue;
                if (!HasRightColumnContent(data, i)) continue;
                total += GetRightColumnPreferredWidth(columns[i], data, i, maxTotalWidth);
            }
            return Mathf.Min(total, maxTotalWidth);
        }

        private static void DrawColumnsLeft(ref Rect r, RowDrawData data, MetadataColumn[] columns, bool isRepaint)
        {
            if (columns == null || columns.Length == 0) return;

            for (int i = 0; i < columns.Length; i++)
            {
                var col = columns[i];
                if (!col.visible || col.width <= 0f) continue;

                Rect colRect = GUI2.LeftRect(col.width + 4f, ref r);

                if (isRepaint && i < data.leftColumnValueCount && data.leftColumnValues[i] != null)
                {
                    using (FR2_Scope.GUIColor(FR2_Theme.Current.SecondaryTextColor))
                    {
                        var style = col.style ?? (col.align == ColumnAlign.Right ? GUI2.miniLabelAlignRight : EditorStyles.miniLabel);
                        GUI.Label(colRect, data.leftColumnValues[i], style);
                    }
                }
            }
        }

        private static void DrawColumnsRight(Rect area, RowDrawData data, MetadataColumn[] columns, bool isRepaint)
        {
            if (columns == null || columns.Length == 0) return;

            using (FR2_Scope.GUIColor(FR2_Theme.Current.SecondaryTextColor))
            {
                float currentX = area.xMax;
                for (int i = columns.Length - 1; i >= 0; i--)
                {
                    var col = columns[i];
                    data.rightColumnHitRects[i] = default;
                    if (!col.visible || col.width <= 0f) continue;
                    if (!HasRightColumnContent(data, i)) continue;

                    float available = currentX - area.x;
                    if (available <= 0f) break;

                    float drawW;
                    Rect colRect;

                    if (data.rightColumnDrawers[i] != null)
                    {
                        var drawer = data.rightColumnDrawers[i];
                        float drawerW = drawer.GetWidth(available) + 4f;
                        drawW = Mathf.Min(drawerW, available);
                        currentX -= drawW;
                        colRect = new Rect(currentX, area.y, drawW, area.height);
                        data.rightColumnHitRects[i] = colRect;

                        if (isRepaint)
                        {
                            drawer.Draw(colRect);
                            if (!string.IsNullOrEmpty(drawer.Tooltip))
                                GUI.Label(colRect, FR2_GUIContent.Tooltip(drawer.Tooltip), GUIStyle.none);
                        }
                        continue;
                    }

                    GUIContent content = data.rightColumnValues[i];
                    string tooltip = content?.tooltip;
                    float fullW = col.width + 4f;
                    float colW = fullW;

                    if (fullW > available)
                    {
                        if (data.rightColumnShortValues[i] != null)
                        {
                            content = data.rightColumnShortValues[i];
                            colW = Mathf.Min(data.rightColumnShortWidths[i] + 4f, available);
                            tooltip = content.tooltip;
                        }
                        else
                        {
                            colW = available;
                        }
                    }

                    drawW = Mathf.Min(colW, available);
                    currentX -= drawW;
                    colRect = new Rect(currentX, area.y, drawW, area.height);
                    data.rightColumnHitRects[i] = colRect;
                    var style = col.style ?? (col.align == ColumnAlign.Right ? GUI2.miniLabelAlignRight : EditorStyles.miniLabel);

                    if (isRepaint)
                    {
                        if (colW > available)
                        {
                            ClippedLabel.Draw(colRect, content.text, style, 20f);
                        }
                        else
                        {
                            GUI.Label(colRect, content, style);
                        }

                        if (!string.IsNullOrEmpty(tooltip))
                            GUI.Label(colRect, FR2_GUIContent.Tooltip(tooltip), GUIStyle.none);
                    }
                }
            }
        }


        private const float CHECKBOX_SIZE = 16f;

        private static void DrawCheckbox(ref Rect r, RowDrawData data)
        {
            Rect cbRect = GUI2.LeftRect(CHECKBOX_SIZE, ref r);
            GUI2.LeftRect(2f, ref r);
            
            if (data.checkboxDisabled) return;
            
            Event evt = Event.current;
            if (evt.type == EventType.MouseDown && evt.button == 0 && cbRect.Contains(evt.mousePosition))
            {
                bool ctrl = Application.platform == RuntimePlatform.OSXEditor ? evt.command : evt.control;
                if (evt.shift && data.onCheckboxShiftClick != null) { data.onCheckboxShiftClick(); evt.Use(); return; }
                if (evt.alt && data.onCheckboxAltClick != null) { data.onCheckboxAltClick(); evt.Use(); return; }
                if (ctrl && data.onCheckboxCtrlClick != null) { data.onCheckboxCtrlClick(); evt.Use(); return; }
            }
            
            bool newVal = GUI.Toggle(cbRect, data.checkboxValue, GUIContent.none);
            if (newVal != data.checkboxValue)
            {
                data.onCheckboxChanged?.Invoke(newVal);
                Event.current.Use();
            }
        }

        private static void DrawIcon(ref Rect r, RowDrawData data, bool isRepaint)
        {
            Rect iconRect = GUI2.LeftRect(ICON_SIZE, ref r);
            GUI2.LeftRect(ICON_GAP, ref r);
            if (isRepaint && data.icon != null)
                GUI.DrawTexture(iconRect, data.icon, ScaleMode.ScaleToFit);
        }

        private static void DrawLabels(Rect r, RowDrawData data)
        {
            float overlapW = 2f;
            var theme = FR2_Theme.Current;
            float currentX = r.x;

            bool hasSecondary = data.secondaryContent != null && data.secondaryWidth > 0f;
            float maxLeftWidth = data.pathWidth + data.nameWidth + (hasSecondary ? data.secondaryWidth : 0f);
            bool showSecondary = hasSecondary;
            if (hasSecondary && !data.secondaryHighPriority && r.width < maxLeftWidth)
                showSecondary = false;

            if (data.showPath && data.pathContent != null)
            {
                float pathW = r.width - data.nameWidth - (showSecondary ? data.secondaryWidth : 0f);
                if (pathW > 0f)
                {
                    var pathRect = new Rect(currentX, r.y, pathW, r.height);
                    float actualPathWidth = ClippedLabel.Draw(pathRect, data.pathContent.text, theme.AssetPathNormal);
                    currentX += actualPathWidth - overlapW;
                }
            }

            float secW = showSecondary ? data.secondaryWidth : 0f;
            float nameAvail = Mathf.Max(0f, r.xMax - currentX - secW);
            var nameRect = new Rect(currentX, r.y, Mathf.Min(data.nameWidth + 2f, nameAvail), r.height);

            bool isSelected = data.selection.selected;
            bool isActive = data.state == RowState.Active;

            GUIStyle nameStyle;
            if (isSelected) nameStyle = theme.AssetNameSelected;
            else nameStyle = theme.AssetNameNormal;

            if (data.nameContent != null && nameRect.width > 0f)
            {
                Color? effectiveColor = null;
                if (isActive) effectiveColor = new Color(0.4f, 0.7f, 1f, 1f);
                if (data.nameColor.HasValue) effectiveColor = data.nameColor.Value;

                using (FR2_Scope.ContentColor(effectiveColor))
                {
                    ClippedLabel.Draw(nameRect, data.nameContent.text, nameStyle);
                }
            }

            if (showSecondary)
            {
                var secStyle = isSelected ? theme.AssetPathSelected : theme.AssetPathNormal;
                float secX = nameRect.x + data.nameWidth - overlapW;
                float secMax = Mathf.Min(secX + data.secondaryWidth, r.xMax);
                var secRect = new Rect(secX, r.y + 1f, Mathf.Max(0f, secMax - secX), r.height);
                if (secRect.width > 0f) GUI.Label(secRect, data.secondaryContent, secStyle);
            }
        }

        private static void HandleMouse(Rect r, RowDrawData data, Event evt)
        {
            if (evt.type != EventType.MouseDown || !r.Contains(evt.mousePosition)) return;

            if (evt.button == 1)
            {
                data.onContextMenu?.Invoke();
                evt.Use();
                return;
            }

            if (evt.button == 0)
            {
                if (evt.clickCount == 2) { data.onOpen?.Invoke(); return; }
                data.onPing?.Invoke();
            }
        }
    }
}
