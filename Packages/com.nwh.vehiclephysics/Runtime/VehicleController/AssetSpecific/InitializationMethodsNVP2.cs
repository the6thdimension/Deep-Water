// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#if UNITY_EDITOR

#region

using NWH.Common.AssetInfo;
using UnityEditor;

#endregion

namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// Editor initialization for NWH Vehicle Physics 2 package.
    /// Automatically adds scripting defines and displays welcome window on first import.
    /// </summary>
    public class InitializationMethodsNVP2 : CommonInitializationMethods
    {
        /// <summary>
        /// Adds NWH_NVP2 scripting define symbol on editor load.
        /// </summary>
        [InitializeOnLoadMethod]
        private static void AddNVP2Defines()
        {
            AddDefines("NWH_NVP2");
        }


        /// <summary>
        /// Shows welcome window for NWH Vehicle Physics 2 on first import or version update.
        /// </summary>
        [InitializeOnLoadMethod]
        private static void ShowNVP2WelcomeWindow()
        {
            ShowWelcomeWindow("NWH Vehicle Physics 2");
        }


        /// <summary>
        /// Opens the welcome window from the menu.
        /// </summary>
        [MenuItem("Tools/NWH/Vehicle Physics 2/Welcome Window")]
        private static void OpenNVP2WelcomeWindow()
        {
            OpenWelcomeWindow("NWH Vehicle Physics 2");
        }
    }
}
#endif