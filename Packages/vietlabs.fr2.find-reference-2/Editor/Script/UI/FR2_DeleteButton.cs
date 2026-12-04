using System;
using UnityEditor;
using UnityEngine;
using static vietlabs.fr2.FR2_Scope;

namespace vietlabs.fr2
{
    internal class FR2_DeleteButton
    {
        public string confirmMessage;
        public GUIContent deleteLabel;
        public bool hasConfirm;
        public string warningMessage;

        public bool Draw(Action onConfirmDelete)
        {
            var confirmed = false;
            using (HzLayout())
            {
                EditorGUILayout.HelpBox(warningMessage, MessageType.Warning);
                using (VtLayout())
                {
                    GUILayout.Space(2f);
                    hasConfirm = GUILayout.Toggle(hasConfirm, confirmMessage);
                    using (GUIEnable(hasConfirm))
                    {
                        using (FR2_Scope.BGColor(GUI2.darkRed.Alpha(0.8f)))
                        {
                            if (GUILayout.Button(deleteLabel, EditorStyles.miniButton))
                            {
                                hasConfirm = false;
                                confirmed = true;
                            }
                        }
                    }
                }
            }

            // Run the delete after this GUI pass. Calling it (and GUIUtility.ExitGUI) from inside the nested layout scopes
            // unwinds them in a corrupted state and logs "EndLayoutGroup: BeginLayoutGroup must be called first."
            if (confirmed) FR2_Defer.Once(onConfirmDelete);
            return false;
        }
    }
}
