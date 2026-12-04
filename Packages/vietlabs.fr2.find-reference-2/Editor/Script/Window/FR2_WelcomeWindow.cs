using UnityEditor;
using UnityEngine;

namespace vietlabs.fr2
{
    /// <summary>
    /// Welcome guide. Opens once on first import (no FR2 cache in the project yet);
    /// afterwards it is reachable from the FR2 window menu > Welcome Guide...
    /// </summary>
    internal class FR2_WelcomeWindow : EditorWindow
    {
        private const float WindowWidth = 560f;
        private const float PreferredHeight = 850f; // fits all sections; scrolls on smaller screens
        private const float HeaderHeight = 112f;
        private const float Pad = 24f;

        // Kept out of the settings file on purpose: Library/FR2/fr2.cfg is FR2's opt-in switch, and writing it
        // here would enable asset tracking before the user has ever opened FR2.
        private const string ShownPrefKey = "FR2.WelcomeShown";

        private static readonly Color Accent = new Color32(245, 184, 46, 255);
        private static readonly Color AccentText = new Color32(27, 36, 45, 255);

        private Vector2 _scroll;
        private Styles _styles;
        private Texture2D _headerGradient;

        // ---------------------------------------------------------------- open / auto-open

        /// <summary>Opens the welcome window. Strictly single-instance: an existing one is focused, never duplicated.</summary>
        public static void Open()
        {
            var existing = Resources.FindObjectsOfTypeAll<FR2_WelcomeWindow>();
            for (var i = 1; i < existing.Length; i++)
            {
                if (existing[i] != null) existing[i].Close();
            }

            if (existing.Length > 0 && existing[0] != null)
            {
                existing[0].Show();
                existing[0].Focus();
                return;
            }

            var window = CreateInstance<FR2_WelcomeWindow>();
            window.titleContent = new GUIContent("Welcome to Find Reference 2");
            window.minSize = new Vector2(WindowWidth, 520f);
            window.maxSize = new Vector2(WindowWidth, 900f);

            var main = EditorGUIUtility.GetMainWindowPosition();
            float height = Mathf.Min(PreferredHeight, Mathf.Max(520f, main.height - 80f));
            window.position = new Rect(
                main.x + (main.width - WindowWidth) * 0.5f,
                main.y + Mathf.Max(40f, (main.height - height) * 0.5f),
                WindowWidth,
                height);
            window.ShowUtility();
            window.Focus();
        }

        [InitializeOnLoadMethod]
        private static void ScheduleAutoOpen()
        {
            if (Application.isBatchMode || FR2_EditorGate.BatchModeBlocked) return;
            FR2_Defer.Once(TryAutoOpen);
        }

        private static void TryAutoOpen()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                FR2_Defer.Once(TryAutoOpen);
                return;
            }

            if (EditorPrefs.GetBool(ShownPrefKey)) return;

            EditorPrefs.SetBool(ShownPrefKey, true);
            Open();
        }

        // ---------------------------------------------------------------- GUI

        private void OnDestroy()
        {
            if (_headerGradient != null) DestroyImmediate(_headerGradient);
        }

        private void OnGUI()
        {
            if (_styles == null) _styles = new Styles();
            _styles.Refresh();

            DrawHeader();

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            GUILayout.Space(Pad - 6f);

            float contentWidth = position.width - Pad * 2f - 4f;

            DrawSection(1, "Scan your project once", contentWidth);
            DrawCard(contentWidth, FR2_WelcomeImages.Scan, "Build the reference map",
                "Click Scan project once. After that every lookup is instant and only changed assets are updated.",
                "Open FR2 Window", () => FR2_WindowAll.OpenOrFocus());

            GUILayout.Space(10f);
            DrawSection(2, "Choose what you want to do", contentWidth);
            DrawCard(contentWidth, FR2_WelcomeImages.UsedBy, "Who uses this asset?",
                "Select any asset in the Project window. The Used By tab lists everything that depends on it, so you know what breaks if you change or delete it.",
                "Show Used By", FR2_WindowAll.OpenAtUsedBy);
            DrawCard(contentWidth, FR2_WelcomeImages.Unused, "What can I safely delete?",
                "Lists assets that nothing references. Before anything is deleted, FR2 saves a .unitypackage backup to Library/FR2 so you can restore it.",
                "Find Unused", FR2_WindowAll.OpenAtUnused);
            DrawCard(contentWidth, FR2_WelcomeImages.Duplicate, "Do I have duplicates?",
                "Finds identical files, even renamed or buried in subfolders, and merges them while keeping every reference intact.",
                "Find Duplicates", FR2_WindowAll.OpenAtDuplicate);

            GUILayout.Space(10f);
            DrawSection(3, "Power tip: use several panels at once", contentWidth);
            DrawCard(contentWidth, FR2_WelcomeImages.Panels, "Open as many panels as you like",
                "Each panel keeps its own tab and lock. Lock one on Used By while another shows Uses, Unused or Duplicates.",
                "New FR2 Panel", FR2_WindowAll.OpenAnotherPanel);

            GUILayout.Space(10f);
            DrawSection(4, "Learn more", contentWidth);
            DrawLinks(contentWidth);

            GUILayout.Space(8f);
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndScrollView();

            DrawFooter();
        }

        private void DrawHeader()
        {
            var rect = GUILayoutUtility.GetRect(position.width, HeaderHeight, GUILayout.ExpandWidth(true));

            if (Event.current.type == EventType.Repaint)
            {
                GUI.DrawTexture(rect, GetHeaderGradient(), ScaleMode.StretchToFill);
                EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 2f, rect.width, 2f), Accent);
            }

            var logo = new Rect(rect.x + Pad, rect.y + 16f, 80f, 80f);
            GUI.DrawTexture(logo, FR2_WelcomeImages.Logo, ScaleMode.ScaleToFit);

            float textX = logo.xMax + 18f;
            float textW = rect.xMax - textX - Pad;
            GUI.Label(new Rect(textX, rect.y + 22f, textW, 30f), "Find Reference 2", _styles.Title);
            GUI.Label(new Rect(textX, rect.y + 54f, textW, 40f),
                "See what every asset is connected to. Clean up your project with confidence.",
                _styles.Subtitle);

            GUI.Label(new Rect(rect.xMax - 90f - 12f, rect.y + 8f, 90f, 16f), "v" + FR2_Help.Version, _styles.Version);
        }

        private void DrawSection(int number, string title, float width)
        {
            var rect = GUILayoutUtility.GetRect(width, 24f, GUILayout.ExpandWidth(true));
            rect.x += Pad;
            rect.width = width;

            var badge = new Rect(rect.x, rect.y + 2f, 20f, 20f);
            if (Event.current.type == EventType.Repaint) EditorGUI.DrawRect(badge, Accent);
            GUI.Label(badge, number.ToString(), _styles.Badge);

            var label = new Rect(badge.xMax + 8f, rect.y, width - 28f, 24f);
            GUI.Label(label, title.ToUpperInvariant(), _styles.SectionHeader);

            float labelW = _styles.SectionHeader.CalcSize(new GUIContent(title.ToUpperInvariant())).x;
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(new Rect(label.x + labelW + 10f, rect.y + 12f, width - 28f - labelW - 10f, 1f), _styles.Border);
            }

            GUILayout.Space(4f);
        }

        private void DrawCard(float width, Texture2D icon, string title, string detail, string buttonLabel, System.Action onClick)
        {
            const float inner = 14f;
            const float iconSize = 48f;
            const float buttonW = 140f;
            const float buttonH = 30f;

            float leftInset = icon != null ? iconSize + inner : 0f;
            float textW = width - inner * 2f - leftInset - buttonW - inner;

            float titleH = _styles.CardTitle.CalcHeight(new GUIContent(title), textW);
            float detailH = _styles.Detail.CalcHeight(new GUIContent(detail), textW);
            float height = Mathf.Max(inner * 2f + titleH + 2f + detailH, 76f);

            var rect = GUILayoutUtility.GetRect(width, height, GUILayout.ExpandWidth(true));
            rect.x += Pad;
            rect.width = width;

            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, _styles.Border);
                EditorGUI.DrawRect(new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f), _styles.Card);
            }

            float x = rect.x + inner;
            if (icon != null)
            {
                GUI.DrawTexture(new Rect(x, rect.y + (rect.height - iconSize) * 0.5f, iconSize, iconSize), icon, ScaleMode.ScaleToFit);
                x += iconSize + inner;
            }

            float textTop = rect.y + (rect.height - (titleH + 2f + detailH)) * 0.5f;
            GUI.Label(new Rect(x, textTop, textW, titleH), title, _styles.CardTitle);
            GUI.Label(new Rect(x, textTop + titleH + 2f, textW, detailH), detail, _styles.Detail);

            var button = new Rect(rect.xMax - inner - buttonW, rect.y + (rect.height - buttonH) * 0.5f, buttonW, buttonH);
            if (PrimaryButton(button, buttonLabel)) onClick();

            GUILayout.Space(6f);
        }

        private void DrawLinks(float width)
        {
            var rect = GUILayoutUtility.GetRect(width, 30f, GUILayout.ExpandWidth(true));
            rect.x += Pad;
            rect.width = width;

            string[] labels = { "Quick Start", "Video", "FAQ", "Docs", "Forum" };
            System.Action[] actions =
            {
                FR2_Help.OpenGettingStarted,
                () => FR2_Help.Open(FR2_Help.VideoUrl),
                FR2_Help.OpenFaq,
                () => FR2_Help.Open(FR2_Help.DocsUrl),
                () => FR2_Help.Open(FR2_Help.ForumUrl)
            };

            const float gap = 8f;
            float w = (width - gap * (labels.Length - 1)) / labels.Length;
            for (var i = 0; i < labels.Length; i++)
            {
                var r = new Rect(rect.x + i * (w + gap), rect.y, w, 30f);
                if (GUI.Button(r, labels[i], _styles.LinkButton)) actions[i]();
            }
        }

        private void DrawFooter()
        {
            var rect = GUILayoutUtility.GetRect(position.width, 34f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint) EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 1f), _styles.Border);

            GUI.Label(new Rect(rect.x + Pad, rect.y + 8f, 330f, 18f), "Reopen anytime: FR2 window menu > Welcome Guide", _styles.Footnote);

            var rate = new Rect(rect.xMax - Pad - 150f, rect.y + 6f, 150f, 22f);
            if (GUI.Button(rate, "Enjoying FR2? Leave a review", _styles.FooterLink)) FR2_Help.Open(FR2_Help.StoreUrl);
            EditorGUIUtility.AddCursorRect(rate, MouseCursor.Link);
        }

        private bool PrimaryButton(Rect rect, string label)
        {
            bool hover = rect.Contains(Event.current.mousePosition);
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, hover ? Color.Lerp(Accent, Color.white, 0.18f) : Accent);
            }

            GUI.Label(rect, label, _styles.PrimaryLabel);
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);
            return GUI.Button(rect, GUIContent.none, GUIStyle.none);
        }

        private Texture2D GetHeaderGradient()
        {
            if (_headerGradient != null) return _headerGradient;

            const int h = 64;
            _headerGradient = new Texture2D(1, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            Color top = new Color32(28, 37, 46, 255);
            Color bottom = new Color32(44, 58, 74, 255);
            for (var y = 0; y < h; y++)
            {
                _headerGradient.SetPixel(0, y, Color.Lerp(bottom, top, y / (h - 1f)));
            }

            _headerGradient.Apply();
            return _headerGradient;
        }

        // ---------------------------------------------------------------- styles

        private class Styles
        {
            public GUIStyle Title, Subtitle, Version, SectionHeader, Badge, CardTitle, Detail,
                PrimaryLabel, LinkButton, Footnote, FooterLink;

            public Color Card, Border;
            private bool _pro;
            private bool _built;

            public void Refresh()
            {
                if (_built && _pro == EditorGUIUtility.isProSkin) return;

                _pro = EditorGUIUtility.isProSkin;
                _built = true;

                Color primary = _pro ? new Color(0.90f, 0.91f, 0.92f) : new Color(0.10f, 0.11f, 0.13f);
                Color secondary = _pro ? new Color(0.64f, 0.67f, 0.70f) : new Color(0.33f, 0.36f, 0.40f);
                Card = _pro ? new Color(0.25f, 0.26f, 0.28f) : new Color(0.88f, 0.89f, 0.90f);
                Border = _pro ? new Color(0.34f, 0.35f, 0.37f) : new Color(0.72f, 0.73f, 0.75f);

                Title = Make(24, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft, false);
                Subtitle = Make(12, FontStyle.Normal, new Color(0.78f, 0.82f, 0.86f), TextAnchor.UpperLeft, true);
                Version = Make(10, FontStyle.Normal, new Color(0.62f, 0.68f, 0.74f), TextAnchor.MiddleRight, false);
                SectionHeader = Make(11, FontStyle.Bold, secondary, TextAnchor.MiddleLeft, false);
                Badge = Make(11, FontStyle.Bold, AccentText, TextAnchor.MiddleCenter, false);
                CardTitle = Make(14, FontStyle.Bold, primary, TextAnchor.UpperLeft, true);
                Detail = Make(11, FontStyle.Normal, secondary, TextAnchor.UpperLeft, true);
                PrimaryLabel = Make(12, FontStyle.Bold, AccentText, TextAnchor.MiddleCenter, false);
                Footnote = Make(10, FontStyle.Normal, secondary, TextAnchor.MiddleLeft, false);

                LinkButton = new GUIStyle(EditorStyles.miniButton) { fontSize = 11, fixedHeight = 30f };

                FooterLink = Make(10, FontStyle.Normal, new Color(0.35f, 0.62f, 0.90f), TextAnchor.MiddleRight, false);
            }

            private static GUIStyle Make(int size, FontStyle style, Color color, TextAnchor anchor, bool wrap)
            {
                var s = new GUIStyle(GUI.skin.label)
                {
                    fontSize = size,
                    fontStyle = style,
                    alignment = anchor,
                    wordWrap = wrap,
                    richText = false,
                    clipping = TextClipping.Clip
                };
                s.normal.textColor = color;
                s.hover.textColor = color;
                s.active.textColor = color;
                return s;
            }
        }
    }
}
