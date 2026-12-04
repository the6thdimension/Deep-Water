// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#if UNITY_EDITOR

using NWH.NUI;

namespace NWH.WheelController3D
{
    /// <summary>
    /// Base NUI property drawer for Wheel Controller 3D package.
    /// Sets correct documentation URL for Wheel Controller components.
    /// </summary>
    public class WheelController3DNUIPropertyDrawer : NUIPropertyDrawer
    {
        public override string GetDocumentationBaseURL()
        {
            return "https://nwhcoding.com/WheelController3D/";
        }
    }
}

#endif
