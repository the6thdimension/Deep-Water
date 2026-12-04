// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using NWH.Common.Vehicles;
using UnityEngine;
using UnityEngine.Events;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.Powertrain
{
    public partial class EngineComponent
    {
        /// <summary>
        /// Simulates forced induction systems (turbocharger or supercharger) that increase engine power output.
        /// </summary>
        /// <remarks>
        /// Behavioural model, not a thermodynamic one: air flow, intercooler efficiency, compressor
        /// maps and backpressure are all folded into the boost parameters. A turbocharger is exhaust
        /// driven and spools with lag; a supercharger tracks RPM instantly.
        /// </remarks>
        [Serializable]
        public partial class ForcedInduction
        {
            /// <summary>
            /// Forced induction type, which controls boost behavior and response.
            /// </summary>
            /// <remarks>
            /// - Turbocharger: Exhaust-driven with RPM/throttle-dependent spool time and wastegate
            /// - Supercharger: Belt/gear-driven with instant response tied directly to engine RPM
            /// </remarks>
            public enum ForcedInductionType
            {
                /// <summary>Exhaust-driven turbocharger with spool lag and wastegate behavior</summary>
                Turbocharger,
                /// <summary>Mechanically-driven supercharger with instant RPM-based boost</summary>
                Supercharger,
            }

            /// <summary>
            /// Current boost pressure as a normalized value in the range [0, 1], suitable for gauge display.
            /// </summary>
            /// <remarks>
            /// Turbocharger: builds over spoolUpTime, peaks at high RPM and full throttle, drops fast
            /// on lift. Supercharger: rises with RPM, gated by throttle, no lag.
            /// Power gain is interpolated between 1.0x here and powerGainMultiplier at boost = 1.
            /// </remarks>
            [Range(0, 1)]
            [ShowInTelemetry(min: 0f, max: 1f, format: "0.00")]
            [Tooltip("Boost value as percentage in 0 to 1 range. Unitless.\r\nCan be used for boost gauges.")]
            public float boost;

            /// <summary>
            /// Forced induction type, which determines boost behavior.
            /// </summary>
            [Tooltip("Type of forced induction.")]
            public ForcedInductionType forcedInductionType = ForcedInductionType.Turbocharger;

            /// <summary>
            /// Fires the blow-off event when the throttle closes at high boost on a turbocharger.
            /// </summary>
            /// <remarks>
            /// Vents manifold boost on lift and fires onWastegateRelease for the flutter sound. Boost
            /// is zeroed for that substep only and _turbineSpeed is untouched, so getting back on
            /// throttle restores boost without re-spooling.
            /// Throttle gates boost either way, so disabling this only stops the event. Superchargers
            /// ignore it.
            /// </remarks>
            [Tooltip(
                "Imitates the blow-off valve in a turbo setup.\r\nDrives the flutter / blow-off event on lift. Boost follows throttle with or without it and the turbine keeps spinning either way.\r\nNot used with superchargers.")]
            [ShowInSettings("Has Wastegate")]
            public bool hasWastegate = true;

            /// <summary>
            /// Event triggered when the wastegate opens and releases boost pressure.
            /// </summary>
            /// <remarks>
            /// Fires when throttle drops below 0.3 while boost is above 0.7 and hasWastegate is on.
            /// The parameter is the boost at the moment of release, for scaling flutter volume or pitch.
            /// </remarks>
            [Tooltip("Flag for sound effects.\r\nParameter is the boost value at the time of release.")]
            public UnityEvent<float> onWastegateRelease = new();

            /// <summary>
            /// Maximum power multiplier applied at full boost, ranging from 1.0 (no boost) to 3.0 (3x power).
            /// </summary>
            /// <remarks>
            /// Multiplies base engine power, so a 200 kW engine at 1.5 makes 300 kW at full boost.
            /// The live multiplier lerps from 1.0 at boost 0 to this value at boost 1.
            /// 1.2-1.3 daily driver, 1.3-1.5 performance car, 1.5-1.8 sports or race, 1.8-2.5 drag.
            /// </remarks>
            [Range(1, 3)]
            [Tooltip(
                "Additional power that will be added to the engine's power.\r\nThis is the maximum value possible and depends on spool percent.")]
            [ShowInSettings("Power Gain Mp.", 1f, 2f)]
            public float powerGainMultiplier = 1.4f;

            /// <summary>
            /// Time in seconds for a turbocharger to spool from zero to full boost under ideal conditions.
            /// </summary>
            /// <remarks>
            /// The floor, reached only at high RPM and full throttle; real spool time scales with RPM
            /// and throttle. Coast-down takes SpoolDownRatio times this.
            /// 0.2-0.4 s small turbo, 0.4-0.8 s medium, 0.8-1.5 s large, 1.5-3.0 s very large.
            /// Superchargers ignore it.
            /// </remarks>
            [Range(0.1f, 4)]
            [Tooltip(
                "Shortest time possible needed for turbo to spool up to its maximum RPM.\r\nUse larger values for larger turbos and vice versa.\r\nForced to 0 for superchargers.")]
            [ShowInSettings("Spool Up Time", 0f, 2f, 0.05f)]
            public float spoolUpTime = 0.3f;

            /// <summary>
            /// Enables or disables the forced induction system.
            /// </summary>
            /// <remarks>
            /// False leaves the engine naturally aspirated on its base power curve, and Update clears
            /// boost and turbine state.
            /// </remarks>
            [ShowInTelemetry]
            [ShowInSettings("Enabled")]
            [Tooltip("Should forced induction be used?")]
            public bool useForcedInduction = false;

            /// <summary>
            /// Coast-down time is this multiple of spoolUpTime: the turbine keeps spinning on its
            /// own inertia when exhaust energy drops instead of stopping instantly.
            /// </summary>
            private const float SpoolDownRatio = 3f;

            /// <summary>
            /// Fraction of the rev range below which exhaust flow is too low to meaningfully spin the
            /// turbine, so no positive boost is produced (turbo boost threshold).
            /// </summary>
            private const float BoostThreshold = 0.15f;

            /// <summary>
            /// Normalized turbine/shaft speed [0, 1] holding the turbo's stored angular momentum.
            /// Spools up and coasts down with inertia; not reset by throttle lift, so re-applying
            /// throttle restores boost without re-spooling from zero.
            /// </summary>
            private float _turbineSpeed;

            /// <summary>
            /// Internal velocity value used by SmoothDamp for turbine spin transitions.
            /// </summary>
            private float _turbineVelocity;

            /// <summary>
            /// Gets the current power multiplier based on boost level, ranging from 1.0 to powerGainMultiplier.
            /// </summary>
            /// <remarks>
            /// Returns 1.0 flat when forced induction is off. Applied by the engine during torque
            /// calculation, so callers do not need to apply it themselves.
            /// </remarks>
            public float PowerGainMultiplier
            {
                get
                {
                    if (!useForcedInduction)
                    {
                        return 1f;
                    }

                    float multiplier = Mathf.Lerp(1f, powerGainMultiplier, boost);
                    return multiplier;
                }
            }


            /// <summary>
            /// Updates the forced induction state and current boost level from engine RPM
            /// and throttle input each physics frame.
            /// </summary>
            /// <param name="engine">The parent engine component providing RPM and throttle data.</param>
            /// <param name="dt">Per-substep delta time in seconds. Used as the explicit SmoothDamp
            /// timestep so spool is independent of render framerate and substep count.</param>
            public void Update(EngineComponent engine, float dt)
            {
                if (!useForcedInduction)
                {
                    boost            = 0f;
                    _turbineSpeed    = 0f;
                    _turbineVelocity = 0f;
                    return;
                }

                if (forcedInductionType == ForcedInductionType.Supercharger)
                {
                    // belt-driven: blower speed tracks RPM instantly, throttle gates boost
                    float blowerDrive = Mathf.Clamp01(engine.rpmPercent * 2f);
                    boost = engine.isRunning ? Mathf.Clamp01(blowerDrive * engine.throttlePosition) : 0f;
                }
                else
                {
                    bool isShifting = engine.vehicleController.powertrain.transmission.isShifting;

                    // exhaust drive: ramps in above BoostThreshold, scaled by throttle
                    float drive = Mathf.Clamp01((engine.rpmPercent - BoostThreshold) / (1f - BoostThreshold)) *
                                  engine.throttlePosition;

                    // no combustion, no exhaust flow: a back-driven engine coasts the turbine down
                    if (!engine.isRunning)
                    {
                        drive = 0f;
                    }

                    // spool: spoolUpTime up, slower down; pass substep dt (implicit overload uses Time.deltaTime)
                    float responseTime = drive > _turbineSpeed ? spoolUpTime : spoolUpTime * SpoolDownRatio;
                    _turbineSpeed = Mathf.Clamp01(Mathf.SmoothDamp(_turbineSpeed, drive, ref _turbineVelocity, responseTime, Mathf.Infinity, dt));

                    if (hasWastegate && !isShifting && engine.throttlePosition < 0.3f && boost > 0.7f)
                    {
                        // blow-off: dump boost on lift, turbine keeps spinning
                        onWastegateRelease.Invoke(boost);
                        boost = 0f;
                    }
                    else
                    {
                        // boost = turbine speed gated by throttle; zero while shifting
                        boost = isShifting ? 0f : Mathf.Clamp01(_turbineSpeed * engine.throttlePosition);
                    }
                }
            }
        }
    }
}

#if UNITY_EDITOR

namespace NWH.VehiclePhysics2.Powertrain
{
    [CustomPropertyDrawer(typeof(EngineComponent.ForcedInduction))]
    public partial class ForcedInductionDrawer : NUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            if (drawer.Field("useForcedInduction").boolValue)
            {
                bool isTurbo = drawer.Field("forcedInductionType").enumValueIndex ==
                               (int)EngineComponent.ForcedInduction.ForcedInductionType.Turbocharger;
                drawer.Field("powerGainMultiplier");
                if (isTurbo)
                {
                    drawer.Field("spoolUpTime", true, "s");
                    drawer.Field("hasWastegate");
                    drawer.Field("onWastegateRelease");
                }
                drawer.Field("boost", false);
            }

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
