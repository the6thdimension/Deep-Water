// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

namespace NWH.VehiclePhysics2.Effects
{
    /// <summary>
    /// Abstract base class for all vehicle visual effect components in NWH Vehicle Physics 2.
    /// </summary>
    /// <remarks>
    /// Covers exhaust particles, lighting, skidmarks and surface interaction. EffectManager owns
    /// them, and each is enabled or disabled on its own through state settings. Standard
    /// VehicleComponent lifecycle, including LOD.
    /// </remarks>
    [System.Serializable]
    public abstract class Effect : VehicleComponent
    {
    }
}
