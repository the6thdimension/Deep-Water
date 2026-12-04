// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules
{
    /// <summary>
    /// Abstract MonoBehaviour wrapper for module serialization and Unity Inspector editing.
    /// Modules are serialized classes that cannot be attached directly to GameObjects.
    /// Each module type has a concrete wrapper that attaches to a GameObject and stores
    /// and manages the module instance.
    /// </summary>
    /// <remarks>
    /// To create a custom module:
    /// 1. Create a class deriving from VehicleComponent (your module logic)
    /// 2. Create a wrapper class deriving from ModuleWrapper
    /// 3. Implement GetModule() and SetModule(); the serialized module field must be named "module" - the shared inspector resolves it by that name
    /// 4. Add the wrapper component to a VehicleController GameObject
    /// </remarks>
    [RequireComponent(typeof(VehicleController))]
    [Serializable]
    [DefaultExecutionOrder(200)]
    public abstract class ModuleWrapper : MonoBehaviour
    {
        /// <summary>
        /// Returns the module instance managed by this wrapper.
        /// </summary>
        /// <returns>The VehicleComponent module instance.</returns>
        public abstract VehicleComponent GetModule();


        /// <summary>
        /// Sets the module instance to be managed by this wrapper.
        /// </summary>
        /// <param name="vehicleComponent">The VehicleComponent module to assign.</param>
        public abstract void SetModule(VehicleComponent vehicleComponent);


        /// <summary>
        /// Called when the component is added or reset in the editor.
        /// Initializes the module and applies default values.
        /// </summary>
        private void Reset()
        {
            InitModule();
            GetModule().VC_SetDefaults();
        }


        /// <summary>
        /// Initializes the wrapped module by linking it to the VehicleController
        /// and loading its state from the vehicle's StateSettings.
        /// </summary>
        private void InitModule()
        {
            VehicleController vc = GetComponent<VehicleController>();
            Debug.Assert(vc, $"VehicleController not found on {name}");
            VehicleComponent module = GetModule();
            module.VC_Initialize(vc);
            module.VC_LoadStateFromStateSettings();
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Modules
{
    [CustomEditor(typeof(ModuleWrapper), true)]
    [CanEditMultipleObjects]
    public partial class ModuleWrapperEditor : VehiclePhysicsNUIEditor
    {
        public override void OnInspectorGUI()
        {
            OnInspectorNUI();
        }


        public override bool OnInspectorNUI()
        {
            drawer.BeginEditor(serializedObject);
            drawer.Property(drawer.serializedObject.FindProperty("module"));
            drawer.EndEditor(this);
            return true;
        }


        public override bool UseDefaultMargins()
        {
            return false;
        }
    }
}

#endif