// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#if UNITY_EDITOR

using NWH.NUI;

namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// Base NUI editor for NWH Vehicle Physics 2 package.
    /// Sets correct documentation URL for Vehicle Physics components.
    /// </summary>
    public class VehiclePhysicsNUIEditor : NUIEditor
    {
        public override string GetDocumentationBaseURL()
        {
            return "https://nwhcoding.com/VehiclePhysics/";
        }
    }
}

#endif
