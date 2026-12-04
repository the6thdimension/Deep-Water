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
    /// Editor initialization for WheelController3D. Adds scripting defines and shows welcome window on load.
    /// </summary>
    public class InitializationMethodsWC3D : CommonInitializationMethods
    {
        /// <summary>
        /// Adds NWH_WC3D scripting define symbol for conditional compilation.
        /// </summary>
        [InitializeOnLoadMethod]
        private static void AddWC3DDefines()
        {
            AddDefines("NWH_WC3D");
        }


        /// <summary>
        /// Shows welcome window for Wheel Controller 3D on first import or update.
        /// </summary>
        [InitializeOnLoadMethod]
        private static void ShowWC3DWelcomeWindow()
        {
            ShowWelcomeWindow("Wheel Controller 3D");
        }


        /// <summary>
        /// Opens the welcome window from the menu.
        /// </summary>
        [MenuItem("Tools/NWH/Wheel Controller 3D/Welcome Window")]
        private static void OpenWC3DWelcomeWindow()
        {
            OpenWelcomeWindow("Wheel Controller 3D");
        }
    }
}
#endif