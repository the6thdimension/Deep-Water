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
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.Effects
{
    /// <summary>
    /// Represents a single vehicle light that can contain multiple LightSource implementations.
    /// </summary>
    /// <remarks>
    /// One headlight is usually several sources: a Spot Light for the beam plus an emissive mesh for
    /// the lens. Every source in a VehicleLight switches together.
    /// </remarks>
    [Serializable]
    public partial class VehicleLight
    {
        /// <summary>
        /// The sources making up this light, switched together as one unit.
        /// </summary>
        [Tooltip(
            "    All the light sources representing the vehicle light.\r\n    E.g. low beam can be represented by a directional light to represent light beam and\r\n    and emissive mesh to represent light optics.")]
        public List<LightSource> lightSources = new();

        protected bool isOn;

        /// <summary>
        /// Gets or sets whether this light is currently on.
        /// When set directly, bypasses the normal TurnOn/TurnOff logic. Use SetState(), TurnOn(), or TurnOff()
        /// for proper control with source management.
        /// </summary>
        public bool On
        {
            get { return isOn; }
            set { isOn = value; }
        }


        /// <summary>
        /// Sets the light state by calling TurnOn() or TurnOff() based on the state parameter.
        /// </summary>
        /// <param name="state">True to turn on, false to turn off.</param>
        public void SetState(bool state)
        {
            if (state)
            {
                TurnOn();
            }
            else
            {
                TurnOff();
            }
        }


        /// <summary>
        /// Toggles the light state. If currently on, turns it off. If currently off, turns it on.
        /// </summary>
        public void Toggle()
        {
            if (isOn)
            {
                TurnOff();
            }
            else
            {
                TurnOn();
            }
        }


        /// <summary>
        /// Turns off every source in lightSources.
        /// </summary>
        public void TurnOff()
        {
            for (int i = 0; i < lightSources.Count; i++)
            {
                LightSource source = lightSources[i];
                source.TurnOff();
            }

            isOn = false;
        }


        /// <summary>
        /// Turns on every source in lightSources.
        /// </summary>
        public void TurnOn()
        {
            for (int i = 0; i < lightSources.Count; i++)
            {
                LightSource source = lightSources[i];
                source.TurnOn();
            }

            isOn = true;
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Effects
{
    [CustomPropertyDrawer(typeof(VehicleLight))]
    public partial class VehicleLightDrawer : NUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.BeginSubsection(property.displayName);
            drawer.ReorderableList("lightSources");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif