// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System.Collections.Generic;
using NWH.Common.Vehicles;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Tests
{
    /// <summary>
    /// Test utility for stress testing VehicleController component state management and LOD system.
    /// Randomly enables and disables vehicle components.
    /// Use via the custom inspector buttons: "Run Tests" to start, "Stop Tests" to end.
    /// </summary>
    [RequireComponent(typeof(VehicleController))]
    public partial class VehicleControllerTest : MonoBehaviour
    {
        /// <summary>
        /// Reference to the VehicleController being tested.
        /// </summary>
        public  VehicleController      vehicleController;
        private List<VehicleComponent> components = new();


        private void Awake()
        {
            vehicleController = GetComponent<VehicleController>();
        }


        private void RandomlyEnableDisableComponent()
        {
            int              randomIndex = Random.Range(0, components.Count);
            bool             enable      = Random.Range(0f, 1f) > 0.5f;
            VehicleComponent component   = components[randomIndex];

            if (enable && !component.IsActive)
            {
                bool performed = component.VC_Enable(false);
                Debug.Log($"Enable {component.GetType().Name} -> {(performed ? "performed" : "refused")}");
            }
            else if (!enable && component.IsActive)
            {
                bool performed = component.VC_Disable(false);
                Debug.Log($"Disable {component.GetType().Name} -> {(performed ? "performed" : "refused")}");
            }
        }


        /// <summary>
        /// Runs component state test by repeatedly enabling/disabling random vehicle components.
        /// </summary>
        public void RunStateTest()
        {
            components = new List<VehicleComponent>();

            // Add main
            components.Add(vehicleController.steering);
            components.Add(vehicleController.powertrain);
            components.Add(vehicleController.brakes);
            components.Add(vehicleController.groundDetection);
            components.Add(vehicleController.moduleManager);

            // Add effects
            components.Add(vehicleController.effectsManager);
            components.AddRange(vehicleController.effectsManager.Components);

            // Add sound
            components.Add(vehicleController.soundManager);
            components.AddRange(vehicleController.soundManager.Components);

            InvokeRepeating("RandomlyEnableDisableComponent", 0.05f, 0.2f);
        }


        /// <summary>
        /// Starts all test routines. Currently runs the state test.
        /// </summary>
        public void RunTests()
        {
            RunStateTest();
        }


        /// <summary>
        /// Stops all running tests and cancels any pending invocations.
        /// </summary>
        public void StopTests()
        {
            CancelInvoke("RandomlyEnableDisableComponent");
        }
    }
}
#endif

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Tests
{
    [CustomEditor(typeof(VehicleControllerTest))]
    [CanEditMultipleObjects]
    public partial class VehicleControllerTestEditor : VehiclePhysicsNUIEditor
    {
        private FrictionPreset preset;


        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            VehicleControllerTest test = (VehicleControllerTest)target;
            test.vehicleController = test.GetComponent<VehicleController>();

            EditorGUI.BeginDisabledGroup(!Application.isPlaying);

            if (drawer.Button("Run Tests"))
            {
                test.RunTests();
            }

            if (drawer.Button("Stop Tests"))
            {
                test.StopTests();
            }

            EditorGUI.EndDisabledGroup();

            drawer.EndEditor(this);
            return true;
        }
    }
}

#endif
