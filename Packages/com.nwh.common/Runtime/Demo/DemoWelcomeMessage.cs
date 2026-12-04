// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using UnityEngine;
using UnityEngine.UI;

#endregion

namespace NWH.Common.Demo
{
    /// <summary>
    /// Controls the display of a welcome message panel in demo scenes.
    /// Shows the message when running outside the editor.
    /// Can be placed directly on the welcome message GameObject as a standalone prefab.
    /// </summary>
    public class DemoWelcomeMessage : MonoBehaviour
    {
        /// <summary>
        /// Button used to close the welcome message panel.
        /// If not assigned, searches for a Button in children.
        /// </summary>
        public Button closeButton;


        private void Start()
        {
            if (closeButton == null)
            {
                closeButton = GetComponentInChildren<Button>();
            }

            gameObject.SetActive(!Application.isEditor);

            if (closeButton != null)
            {
                closeButton.onClick.AddListener(Close);
            }
        }


        private void Close()
        {
            gameObject.SetActive(false);
        }
    }
}
