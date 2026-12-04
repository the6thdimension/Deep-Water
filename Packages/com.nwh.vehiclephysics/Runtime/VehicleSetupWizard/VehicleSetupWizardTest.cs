// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using NWH.VehiclePhysics2.SetupWizard;
using UnityEngine;

#endregion

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Tests
{
    /// <summary>
    /// Runs VehicleSetupWizard at runtime on Start to test setup in play mode
    /// or validate the wizard configuration. Destroys itself and VehicleSetupWizard afterwards.
    /// </summary>
    public partial class VehicleSetupWizardTest : MonoBehaviour
    {
        private void Start()
        {
            VehicleSetupWizard vsw = GetComponent<VehicleSetupWizard>();
            if (vsw != null)
            {
                VehicleController vc = VehicleSetupWizard.RunSetup(vsw.gameObject, vsw.wheelGameObjects,
                                                                   vsw.addCamera, vsw.addCharacterEnterExitPoints,
                                                                   vsw.width, vsw.height, vsw.length);
                if (vc != null)
                {
                    VehicleSetupWizard.RunConfiguration(vc, vsw.preset);
                }

                Destroy(this);
                Destroy(vsw);
            }
            else
            {
                Debug.LogWarning("VehicleSetupWizard does not exist.");
            }
        }
    }
}
#endif