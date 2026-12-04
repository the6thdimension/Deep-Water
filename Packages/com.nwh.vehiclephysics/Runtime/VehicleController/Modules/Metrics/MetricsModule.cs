// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using NWH.VehiclePhysics2.Powertrain;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules.Metrics
{
    /// <summary>
    /// Vehicle telemetry and statistics tracking module.
    /// </summary>
    /// <remarks>
    /// Tracks odometer, top and average speed, and drift time/distance. Drift detection keys off
    /// lateral wheel slip with a 0.75 s grace window so brief grip does not break a chain.
    /// Metrics accumulate while the module updates and are never cleared automatically.
    /// Disabling and re-enabling, including LOD and state changes, preserves the values;
    /// call Reset() on a metric to start a new session.
    /// </remarks>
    /// <seealso cref="ModuleManager"/>
    /// <seealso cref="VehicleController"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.WheelComponent"/>
    [Serializable]
    public partial class MetricsModule : VehicleComponent
    {
        /// <summary>
        /// Average speed over the time this module has been updating (m/s).
        /// </summary>
        /// <remarks>
        /// Odometer divided by the time this module has been updating.
        /// </remarks>
        public Metric averageSpeed           = new();
        
        /// <summary>
        /// Distance covered during the current continuous drift (meters).
        /// </summary>
        /// <remarks>
        /// Accumulates while any wheel slips laterally and zeroes once the grace window expires.
        /// Name is misspelled ("continous"); renaming it would break serialization.
        /// </remarks>
        public Metric continousDriftDistance = new();
        
        /// <summary>
        /// Duration of the current continuous drift (seconds).
        /// </summary>
        /// <remarks>
        /// Accumulates while any wheel slips laterally. A 0.75 s grace window covers brief grip
        /// without breaking the chain. Name is misspelled ("continous"); renaming it would break
        /// serialization.
        /// </remarks>
        public Metric continousDriftTime     = new();
        
        /// <summary>
        /// Total distance traveled by the vehicle (meters).
        /// </summary>
        /// <remarks>
        /// Increments while the vehicle moves and persists until Reset() is called.
        /// </remarks>
        public Metric odometer               = new();
        
        /// <summary>
        /// Highest speed recorded so far (m/s).
        /// </summary>
        /// <remarks>
        /// Only written when the current speed exceeds the stored value.
        /// </remarks>
        public Metric topSpeed               = new();
        
        /// <summary>
        /// Total accumulated drift distance across all drifts (meters).
        /// </summary>
        /// <remarks>
        /// Unlike continousDriftDistance this never resets during gameplay.
        /// </remarks>
        public Metric totalDriftDistance     = new();
        
        /// <summary>
        /// Total accumulated drift time across all drifts (seconds).
        /// </summary>
        /// <remarks>
        /// Unlike continousDriftTime this never resets during gameplay.
        /// </remarks>
        public Metric totalDriftTime         = new();

        /// <summary>
        /// Simulated time since the last drift activity (seconds).
        /// </summary>
        /// <remarks>
        /// Compared against _driftTimeout to decide when a drift chain ends. Accumulated from the update
        /// delta time so slow motion and pauses do not shorten the grace window.
        /// </remarks>
        private float _timeSinceDrift = float.PositiveInfinity;

        /// <summary>
        /// Time the metrics have been running for (seconds).
        /// </summary>
        /// <remarks>
        /// Denominator for the average speed. Accumulated from the update delta time so that it is
        /// independent of when the vehicle was spawned.
        /// </remarks>
        private float _elapsedTime;

        /// <summary>
        /// Grace period before a drift is considered ended (seconds).
        /// </summary>
        /// <remarks>
        /// Time allowed between drift segments before the continuous counters reset, so a moment of
        /// grip in a transition does not break the chain. Fixed at 0.75 s, not exposed.
        /// </remarks>
        private float _driftTimeout = 0.75f;


        /// <summary>
        /// Updates all tracked metrics based on current vehicle state.
        /// </summary>
        /// <param name="DeltaTime">Time since last update in seconds.</param>
        public override void VC_Update(float DeltaTime)
        {
            base.VC_Update(DeltaTime);

            // Odometer
            odometer.Update(vehicleController.Speed * vehicleController.deltaTime, true);

            // Top speed - explicit compare, not Mathf.Max, so a NaN speed cannot overwrite the record.
            topSpeed.Update(vehicleController.Speed > topSpeed.value ? vehicleController.Speed : topSpeed.value, false);

            // Average speed
            _elapsedTime += DeltaTime;
            averageSpeed.Update(_elapsedTime > 0f ? odometer.value / _elapsedTime : 0f, false);

            bool hasWheelSkid = false;
            foreach (WheelComponent w in vehicleController.powertrain.wheels)
            {
                if (w != null && w.wheelController != null && w.wheelController.isSkiddingLaterally)
                {
                    hasWheelSkid = true;
                    break;
                }
            }

            if (hasWheelSkid)
            {
                _timeSinceDrift = 0f;
            }
            else
            {
                _timeSinceDrift += DeltaTime;
            }

            // Planar path speed, not the forward projection, so a large slip angle does not shorten the distance.
            Vector3 lv        = vehicleController.localVelocity;
            float   pathSpeed = Mathf.Sqrt(lv.x * lv.x + lv.z * lv.z);

            float driftTime     = hasWheelSkid ? DeltaTime : 0f;
            float driftDistance = driftTime * pathSpeed;

            totalDriftTime.Update(driftTime, true);
            totalDriftDistance.Update(driftDistance, true);

            // Grace window keeps the chain alive without counting grip time or distance.
            bool chainAlive = _timeSinceDrift < _driftTimeout;
            continousDriftTime.Update(chainAlive ? driftTime : -continousDriftTime.value, true);
            continousDriftDistance.Update(chainAlive ? driftDistance : -continousDriftDistance.value, true);
        }


        /// <summary>
        /// Container class for individual metric values with update logic.
        /// </summary>
        /// <remarks>
        /// Update takes an increment flag: true accumulates, false overwrites.
        /// </remarks>
        [Serializable]
        public partial class Metric
        {
            /// <summary>
            /// Delegate for metric update calculations.
            /// </summary>
            /// <returns>The value to apply to the metric.</returns>
            public delegate float UpdateDelegate();

            /// <summary>
            /// Current value of the metric.
            /// </summary>
            /// <remarks>
            /// Unit depends on the metric: meters, seconds or m/s.
            /// </remarks>
            public float value;

            /// <summary>
            /// Updates the metric value using the provided delegate.
            /// </summary>
            /// <param name="del">Delegate that calculates the update value.</param>
            /// <param name="increment">If true, adds to current value. If false, replaces value.</param>
            /// <remarks>
            /// increment=true for cumulative metrics (distance, time), false for instantaneous ones.
            /// </remarks>
            public void Update(UpdateDelegate del, bool increment)
            {
                if (increment)
                {
                    value += del();
                }
                else
                {
                    value = del();
                }
            }

            /// <summary>
            /// Updates the metric with an already calculated value.
            /// </summary>
            /// <param name="v">The value to apply to the metric.</param>
            /// <param name="increment">If true, adds to current value. If false, replaces value.</param>
            public void Update(float v, bool increment)
            {
                if (increment)
                {
                    value += v;
                }
                else
                {
                    value = v;
                }
            }

            /// <summary>
            /// Resets the metric value to zero.
            /// </summary>
            public void Reset()
            {
                value = 0;
            }
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Modules.Metrics
{
    [CustomPropertyDrawer(typeof(MetricsModule))]
    public partial class MetricsModuleDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            MetricsModule metrics = SerializedPropertyHelper.GetTargetObjectOfProperty(property) as MetricsModule;
            if (metrics == null)
            {
                drawer.EndProperty();
                return false;
            }

            drawer.Label($"Top Speed: {metrics.topSpeed.value}");
            drawer.Label($"Average Speed: {metrics.averageSpeed.value}");
            drawer.Label($"Odometer: {metrics.odometer.value}");
            drawer.Label($"Cont. Drift Distance: {metrics.continousDriftDistance.value}");
            drawer.Label($"Cont. Drift Time: {metrics.continousDriftTime.value}");
            drawer.Label($"Total Drift Distance: {metrics.totalDriftDistance.value}");
            drawer.Label($"Total Drift Time: {metrics.totalDriftTime.value}");

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
