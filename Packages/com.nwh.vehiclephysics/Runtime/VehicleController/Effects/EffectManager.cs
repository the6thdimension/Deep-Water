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
using UnityEngine.Serialization;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Effects
{
    /// <summary>
    /// Manages vehicle visual effects: exhaust particles, lights, skidmarks, and surface dust/smoke.
    /// </summary>
    /// <seealso cref="ManagerVehicleComponent"/>
    /// <seealso cref="VehicleController"/>
    /// <seealso cref="ExhaustFlash"/>
    /// <seealso cref="ExhaustSmoke"/>
    /// <seealso cref="LightsManager"/>
    /// <seealso cref="SkidmarkManager"/>
    /// <seealso cref="SurfaceParticleManager"/>
    [Serializable]
    public partial class EffectManager : ManagerVehicleComponent
    {
        /// <summary>
        /// Controls exhaust flash effects that create brief bright flashes from the exhaust pipe.
        /// Triggered by rev-limiter and gear-shift events, and by NOSModule.
        /// </summary>
        /// <remarks>
        /// flashChance is rolled once per triggering event; each flash picks a random texture and a
        /// random scale. Flashes are suppressed while the engine is off, cranking, or below 40% of
        /// the RPM range unless flashWhenEngineOff is enabled.
        /// </remarks>
        public ExhaustFlash exhaustFlash = new();

        /// <summary>
        /// Manages exhaust smoke particle systems that emit from exhaust pipe positions.
        /// Emission rate, particle size and start speed scale with engine RPM.
        /// </summary>
        /// <remarks>
        /// Engine load darkens the smoke toward sootColor; density follows RPM. Emission stops
        /// entirely while the engine is not running.
        /// </remarks>
        public ExhaustSmoke exhaustSmoke = new();

        /// <summary>
        /// Central controller for all vehicle lighting systems including headlights, brake lights,
        /// turn signals, reverse lights, and hazard warning systems.
        /// </summary>
        [FormerlySerializedAs("lights")]
        public LightsManager lightsManager = new();

        /// <summary>
        /// Handles real-time skidmark generation and rendering based on wheel slip conditions.
        /// Creates persistent tire marks on surfaces when lateral or longitudinal slip exceeds thresholds.
        /// </summary>
        /// <remarks>
        /// Marks fade over time; the mesh is combined and culled to keep the cost down.
        /// </remarks>
        [FormerlySerializedAs("skidmarks")]
        public SkidmarkManager skidmarkManager = new();

        /// <summary>
        /// Controls surface-specific particle effects such as dust, dirt, water splashes, and snow displacement.
        /// Effects are automatically selected based on the surface type detected by the ground detection system.
        /// </summary>
        /// <remarks>
        /// Intensity scales with wheel speed and slip.
        /// </remarks>
        public SurfaceParticleManager surfaceParticleManager = new();


        protected override void FillComponentList()
        {
            _components = new List<VehicleComponent>
            {
                exhaustFlash,
                exhaustSmoke,
                lightsManager,
                skidmarkManager,
                surfaceParticleManager,
            };
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Effects
{
    [CustomPropertyDrawer(typeof(EffectManager))]
    public partial class EffectManagerDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            int effectsTab = drawer.HorizontalToolbar("effectsTab",
                                                      new[]
                                                      {
                                                          "Skidmarks", "Lights", "Surf. Part.", "Ex. Smoke",
                                                          "Ex. Flash",
                                                      });

            switch (effectsTab)
            {
                case 0:
                    drawer.Property("skidmarkManager");
                    break;
                case 1:
                    drawer.Property("lightsManager");
                    break;
                case 2:
                    drawer.Property("surfaceParticleManager");
                    break;
                case 3:
                    drawer.Property("exhaustSmoke");
                    break;
                case 4:
                    drawer.Property("exhaustFlash");
                    break;
            }

            drawer.EndProperty();
            return true;
        }
    }
}

#endif