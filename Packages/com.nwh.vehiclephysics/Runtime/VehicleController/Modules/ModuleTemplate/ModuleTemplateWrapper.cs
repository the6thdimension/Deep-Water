// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;

#endregion

namespace NWH.VehiclePhysics2.Modules.ModuleTemplate
{
    /// <summary>
    /// MonoBehaviour wrapper for the ModuleTemplate module.
    /// </summary>
    /// <remarks>
    /// Writing a wrapper: give it a public field literally named "module" of your module type, since
    /// the shared wrapper inspector looks it up by name, then implement GetModule and SetModule.
    /// Name the class {ModuleName}Wrapper and put it on a GameObject with a VehicleController.
    /// </remarks>
    [Serializable]
    public partial class ModuleTemplateWrapper : ModuleWrapper
    {
        /// <summary>
        /// The ModuleTemplate instance.
        /// </summary>
        public ModuleTemplate module = new();


        /// <summary>
        /// Gets the wrapped module as a VehicleComponent.
        /// </summary>
        /// <returns>The ModuleTemplate instance cast to VehicleComponent</returns>
        public override VehicleComponent GetModule()
        {
            return module;
        }


        /// <summary>
        /// Sets the wrapped module from a VehicleComponent reference.
        /// </summary>
        /// <param name="module">The VehicleComponent to wrap, must be a ModuleTemplate instance</param>
        public override void SetModule(VehicleComponent module)
        {
            this.module = module as ModuleTemplate;
        }
    }
}