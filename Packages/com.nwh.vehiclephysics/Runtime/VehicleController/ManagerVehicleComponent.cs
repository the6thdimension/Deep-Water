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

#endregion

namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// Base class for components that manage child VehicleComponents (EffectManager, SoundManager, ModuleManager).
    /// Propagates all VC_ lifecycle methods to children. Override FillComponentList() to define your child collection.
    /// </summary>
    [Serializable]
    public abstract class ManagerVehicleComponent : VehicleComponent
    {
        /// <summary>
        /// Child components managed by this manager. Populated by FillComponentList().
        /// </summary>
        [NonSerialized]
        protected List<VehicleComponent> _components = null;

        /// <summary>
        /// Child components - lazily initialized via FillComponentList() on first access.
        /// </summary>
        public virtual List<VehicleComponent> Components
        {
            get
            {
                if (_components == null)
                {
                    UpdateComponentList();
                }

                return _components;
            }
        }


        /// <summary>
        /// Initializes manager and all children with VehicleController reference.
        /// </summary>
        public override void VC_Initialize(VehicleController vc)
        {
            base.VC_Initialize(vc);

            for (int i = 0; i < Components.Count; i++)
            {
                Components[i].VC_Initialize(vc);
            }
        }


        /// <summary>
        /// Physics update for manager and all active children.
        /// </summary>
        public override void VC_FixedUpdate(float DeltaTime)
        {
            base.VC_FixedUpdate(DeltaTime);

            for (int i = 0; i < Components.Count; i++)
            {
                VehicleComponent component = Components[i];
                if (component.IsActive)
                {
                    component.VC_FixedUpdate(DeltaTime);
                }
            }
        }


        /// <summary>
        /// Resets manager and all children to defaults.
        /// </summary>
        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            for (int i = 0; i < Components.Count; i++)
            {
                Components[i].VC_SetDefaults();
            }
        }


        /// <summary>
        /// Override to populate _components with your child components.
        /// Called lazily on first Components access.
        /// </summary>
        protected abstract void FillComponentList();


        /// <summary>
        /// Triggers component list population.
        /// </summary>
        private void UpdateComponentList()
        {
            FillComponentList();
        }


        /// <summary>
        /// Adds component at runtime: adds to list, initializes, loads state, enables and updates LOD.
        /// </summary>
        public void AddAndOnboardNewComponent(VehicleComponent component)
        {
            if (component == null || Components.Contains(component))
            {
                return;
            }

            Components.Add(component);
            component.VC_Initialize(vehicleController);
            component.VC_LoadStateFromStateSettings();
            // Defer protected initialization until this manager is active and its shared resources exist. The next
            // manager enable pass adopts the child while preserving the state loaded above.
            if (IsActive)
            {
                component.VC_Enable(true);
            }
            component.UpdateLOD();
        }


        /// <summary>
        /// Loads state from StateSettings for manager and all children.
        /// </summary>
        public override void VC_LoadStateFromStateSettings()
        {
            base.VC_LoadStateFromStateSettings();

            for (int i = 0; i < Components.Count; i++)
            {
                VehicleComponent component = Components[i];
                component.VC_LoadStateFromStateSettings();
            }
        }


        /// <summary>
        /// Frame update for manager and all active children.
        /// </summary>
        public override void VC_Update(float DeltaTime)
        {
            base.VC_Update(DeltaTime);

            for (int i = 0; i < Components.Count; i++)
            {
                VehicleComponent component = Components[i];
                if (component.IsActive)
                {
                    component.VC_Update(DeltaTime);
                }
            }
        }


        /// <summary>
        /// Enables manager and all children (with calledByParent=true).
        /// </summary>
        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                for (int i = 0; i < Components.Count; i++)
                {
                    VehicleComponent component = Components[i];
                    if (component != null && !component.IsActive)
                    {
                        component.VC_Enable(true);
                    }
                }

                return true;
            }

            return false;
        }


        /// <summary>
        /// Disables manager and all children (with calledByParent=true).
        /// </summary>
        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                for (int i = 0; i < Components.Count; i++)
                {
                    VehicleComponent component = Components[i];
                    if (component != null && component.IsActive)
                    {
                        component.VC_Disable(true);
                    }
                }

                return true;
            }

            return false;
        }


        /// <summary>
        /// Draws gizmos for manager and all enabled children.
        /// </summary>
        public override void VC_DrawGizmos()
        {
            base.VC_DrawGizmos();

            for (int i = 0; i < Components.Count; i++)
            {
                VehicleComponent component = Components[i];
                if (component.state.isEnabled)
                {
                    component.VC_DrawGizmos();
                }
            }
        }


        /// <summary>
        /// Validates manager and all enabled children. Skips if manager is disabled.
        /// </summary>
        public override void VC_Validate(VehicleController vc)
        {
            base.VC_Validate(vc);

            if (!state.isEnabled)
            {
                return;
            }

            for (int i = 0; i < Components.Count; i++)
            {
                VehicleComponent component = Components[i];
                if (component.state.isEnabled)
                {
                    component.VC_Validate(vc);
                }
            }
        }


        /// <summary>
        /// Updates LOD for manager and all children.
        /// </summary>
        public override void UpdateLOD()
        {
            base.UpdateLOD();

            for (int i = 0; i < Components.Count; i++)
            {
                Components[i].UpdateLOD();
            }
        }
    }
}
