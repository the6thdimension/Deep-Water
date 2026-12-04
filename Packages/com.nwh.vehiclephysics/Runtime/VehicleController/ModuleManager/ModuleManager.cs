// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules
{
    /// <summary>
    /// Manages the modules attached to a VehicleController. Automatically finds and keeps
    /// references to all ModuleWrapper components on the vehicle so their modules take part
    /// in the vehicle update lifecycle.
    /// </summary>
    /// <seealso cref="ManagerVehicleComponent"/>
    /// <seealso cref="ModuleWrapper"/>
    /// <seealso cref="VehicleController"/>
    [Serializable]
    public partial class ModuleManager : ManagerVehicleComponent
    {
        /// <summary>
        /// Populates the component list with all modules found on the vehicle.
        /// Searches for all ModuleWrapper components and extracts their underlying module instances.
        /// </summary>
        protected override void FillComponentList()
        {
            if (_components == null)
            {
                _components = new List<VehicleComponent>();
            }
            else
            {
                _components.Clear();
            }

            ModuleWrapper[] moduleWrappers = vehicleController.GetComponents<ModuleWrapper>();
            if (moduleWrappers == null || moduleWrappers.Length == 0)
            {
                return;
            }

            for (int i = 0; i < moduleWrappers.Length; i++)
            {
                VehicleComponent module = moduleWrappers[i].GetModule();
                if (module != null)
                {
                    _components.Add(module);
                }
            }
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Modules
{
    [CustomPropertyDrawer(typeof(ModuleManager))]
    public partial class ModuleManagerDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.EndProperty();
            return true;
        }
    }
}

#endif