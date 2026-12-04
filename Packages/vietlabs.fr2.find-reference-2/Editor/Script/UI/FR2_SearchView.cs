using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using static vietlabs.fr2.FR2_Scope;

namespace vietlabs.fr2
{
    internal class FR2_SearchView
    {
        private static readonly GUIContent _caseContent = FR2_GUIContent.FromString("Aa", "Case sensitive search");
        private readonly SearchField _toolbarSearch = new SearchField();

        public bool DrawToolbar(ref string term, ref bool caseSens)
        {
            bool dirty = false;

            bool newCase = GUILayout.Toggle(caseSens, _caseContent, EditorStyles.toolbarButton, GUILayout.Width(22f));
            if (newCase != caseSens)
            {
                caseSens = newCase;
                dirty = true;
            }

            string value = _toolbarSearch.OnToolbarGUI(term, GUILayout.ExpandWidth(true));
            if (value != term)
            {
                term = value;
                dirty = true;
            }

            return dirty;
        }

        public bool DrawLayout()
        {
            using (HzLayout(EditorStyles.toolbar))
            {
                bool caseSens = false;
                string term = string.Empty;
                return DrawToolbar(ref term, ref caseSens);
            }
        }
    }
}
