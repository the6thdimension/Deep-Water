// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

using System.Linq;
using NWH.WheelController3D;
using UnityEngine;

namespace NWH.VehiclePhysics2
{
    /// <summary>
    /// Static utility class for vehicle setup: CoM calculation, wheel dimension detection,
    /// suspension configuration, and inertia tensor calculation. All SI units.
    /// </summary>
    public static class VehicleUtility
    {
        /// <summary>
        /// Minimum CoM height above the contact plane, as a fraction of body height.
        /// </summary>
        private const float MIN_COM_HEIGHT_RATIO = 0.3f;


        // ReSharper disable Unity.PerformanceAnalysis
        /// <summary>
        /// Calculates an approximate center of mass based on wheel positions and weight distribution.
        /// Returns local coordinates suitable for direct assignment to Rigidbody.centerOfMass.
        /// </summary>
        /// <param name="vehicle">The vehicle controller to calculate COM for</param>
        /// <param name="heightOffset">Vertical offset from lowest wheel point in meters. Negative values lower the COM. Typical: -0.2 to -0.4 for cars</param>
        /// <param name="frontBias">Front weight distribution (0.5 = 50/50, 0.6 = 60% front, 0.4 = 40% front). Sports cars: 0.45-0.5, Sedans: 0.52-0.55, FWD: 0.6+</param>
        /// <returns>Center of mass position in vehicle local space</returns>
        /// <remarks>
        /// Front/rear axles are auto-detected from wheel positions. Height is set relative to
        /// the lowest wheel minus the offset. Multi-axle vehicles group axles by Z position.
        /// </remarks>
        public static Vector3 CalculateCenterOfMass(
            VehicleController vehicle, 
            float heightOffset = -0.2f, 
            float frontBias = 0.52f)
        {
            if (vehicle == null || vehicle.gameObject == null)
            {
                return Vector3.zero;
            }

            Transform vehicleTransform = vehicle.transform;
            WheelController[] wheels = vehicle.gameObject.GetComponentsInChildren<WheelController>();
            
            if (wheels == null || wheels.Length == 0)
            {
                Debug.LogWarning("No wheels found on vehicle");
                return Vector3.zero;
            }
            
            // Split front from rear at the mean local Z.
            float avgZ = 0f;
            foreach (var wheel in wheels)
            {
                if (wheel && wheel.transform)
                {
                    avgZ += vehicleTransform.InverseTransformPoint(wheel.transform.position).z;
                }
            }
            avgZ /= wheels.Length;
            
            Vector3 frontAxleCenter = Vector3.zero;
            Vector3 rearAxleCenter = Vector3.zero;
            int frontCount = 0, rearCount = 0;
            float minY = float.MaxValue;
            
            foreach (var wheel in wheels)
            {
                if (wheel == null || wheel.transform == null)
                {
                    continue;
                }

                Vector3 localPos = vehicleTransform.InverseTransformPoint(wheel.transform.position);
                minY = Mathf.Min(minY, localPos.y);
                
                if (localPos.z >= avgZ)
                {
                    frontAxleCenter += localPos;
                    frontCount++;
                }
                else
                {
                    rearAxleCenter += localPos;
                    rearCount++;
                }
            }
            
            if (frontCount > 0)
            {
                frontAxleCenter /= frontCount;
            }

            if (rearCount > 0)
            {
                rearAxleCenter /= rearCount;
            }

            Vector3 centerOfMass;
            if (frontCount > 0 && rearCount > 0)
            {
                centerOfMass = Vector3.Lerp(rearAxleCenter, frontAxleCenter, frontBias);
            }
            else if (frontCount > 0)
            {
                centerOfMass = frontAxleCenter;
            }
            else if (rearCount > 0)
            {
                centerOfMass = rearAxleCenter;
            }
            else
            {
                return Vector3.zero;
            }
            
            // Set vertical position. minY is the spring TOP mount, so this alone can land the CoM at or
            // below the wheel centres on vehicles with long travel relative to body height.
            centerOfMass.y = minY + heightOffset;

            // Floor it against the contact plane. Below this the vehicle cannot roll at all, which is
            // never what the caller wants and is the failure mode of the offset-from-mount convention.
            float groundY = CalculateGroundLocalY(vehicle, wheels);
            if (!float.IsNaN(groundY))
            {
                float bodyHeight = vehicle.dimensions.y > 0.01f ? vehicle.dimensions.y : 2f * (minY - groundY);
                float minComY    = groundY + MIN_COM_HEIGHT_RATIO * bodyHeight;
                if (centerOfMass.y < minComY)
                {
                    Debug.LogWarning(
                        $"Approximate CoM height {centerOfMass.y:F3} is below {MIN_COM_HEIGHT_RATIO:P0} of body " +
                        $"height above the contact plane ({groundY:F3}); raised to {minComY:F3}.");
                    centerOfMass.y = minComY;
                }
            }

            return centerOfMass;
        }


        /// <summary>
        /// Local Y of the tyre contact plane, averaged over the wheels. Returns NaN when it cannot be derived.
        /// Same convention as the roll-gradient tuner: mount minus rest spring length minus wheel radius.
        /// </summary>
        private static float CalculateGroundLocalY(VehicleController vehicle, WheelController[] wheels)
        {
            Rigidbody rb = vehicle.GetComponent<Rigidbody>();
            if (rb == null || wheels.Length == 0)
            {
                return float.NaN;
            }

            float totalMaxForce = 0f;
            for (int i = 0; i < wheels.Length; i++)
            {
                if (wheels[i] != null)
                {
                    totalMaxForce += wheels[i].spring.maxForce;
                }
            }

            // At rest the springs carry the weight, so sag fraction s = weight / sum(maxForce).
            float sag = totalMaxForce > 1e-3f
                            ? Mathf.Clamp(rb.mass * Physics.gravity.magnitude / totalMaxForce, 0.02f, 0.9f)
                            : 0.3f;

            Transform vehicleTransform = vehicle.transform;
            float     groundSum        = 0f;
            int       counted          = 0;
            for (int i = 0; i < wheels.Length; i++)
            {
                if (wheels[i] == null || wheels[i].transform == null)
                {
                    continue;
                }

                float mountY     = vehicleTransform.InverseTransformPoint(wheels[i].transform.position).y;
                float restLength = wheels[i].spring.maxLength * (1f - sag);
                groundSum += mountY - restLength - wheels[i].wheel.radius;
                counted++;
            }

            return counted > 0 ? groundSum / counted : float.NaN;
        }


        /// <summary>
        /// Automatically detects wheel dimensions (radius and width) from a wheel GameObject's mesh bounds.
        /// </summary>
        /// <param name="wheelObject">GameObject containing the wheel mesh (visual representation)</param>
        /// <returns>Tuple containing (radius, width) in meters</returns>
        /// <remarks>
        /// Combines bounds of all MeshRenderers in the wheel object. Radius = Y extent, width = smaller
        /// of the X/Z sizes. Assumes Y-up orientation. With no renderers it falls back to a 0.3 m box,
        /// which is radius 0.15 m and width 0.3 m.
        /// For non-standard orientations, set dimensions manually.
        /// </remarks>
        public static (float radius, float width) DetectWheelDimensions(GameObject wheelObject)
        {
            var bounds = GetCombinedBounds(wheelObject);

            // Y-up wheel assumed.
            float radius = bounds.extents.y;
            float width  = Mathf.Min(bounds.extents.x, bounds.extents.z) * 2f;

            return (radius, width);
        }

        private static Bounds GetCombinedBounds(GameObject obj)
        {
            var renderers = obj.GetComponentsInChildren<MeshRenderer>();
            if (renderers.Length == 0)
            {
                return new Bounds(obj.transform.position, Vector3.one * 0.3f);
            }

            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1))
                bounds.Encapsulate(renderer.bounds);
    
            return bounds;
        }
        
        /// <summary>
        /// Configures suspension springs to reach the target compression at rest
        /// and sets damping for the chosen ride characteristics.
        /// </summary>
        /// <param name="vehicleController">The vehicle to configure suspension for</param>
        /// <param name="targetCompressionRatio">Target spring compression when stationary (0.33 = 33% compressed at rest). Range: 0.2-0.4</param>
        /// <param name="damperRatio">Damping as ratio of critical damping (0.26 = slightly underdamped). Range: 0.2-0.4 for comfort, 0.5-0.8 for sport</param>
        /// <remarks>
        /// Spring force is sized so the per-corner static load compresses the spring by
        /// targetCompressionRatio under the wheel's own spring.progressiveness, and the damper is
        /// sized against the tangent rate at that compression.
        /// Call after mass, CoM, and wheel positions are set.
        /// </remarks>
        public static void ConfigureSuspension(
            VehicleController vehicleController, 
            float targetCompressionRatio = 0.33f,
            float damperRatio = 0.26f)
        {
            if (vehicleController == null)
            {
                Debug.LogError("VehicleController is null");
                return;
            }

            Rigidbody rb = vehicleController.GetComponent<Rigidbody>();
            if (rb == null)
            {
                Debug.LogError("No Rigidbody found on vehicle");
                return;
            }

            WheelController[] wheelControllers = vehicleController.GetComponentsInChildren<WheelController>();
            if (wheelControllers.Length == 0)
            {
                Debug.LogError("No wheel controllers found");
                return;
            }

            float gravityMagnitude = Physics.gravity.magnitude;
            if (gravityMagnitude <= Mathf.Epsilon)
            {
                Debug.LogError("Suspension cannot be configured with zero gravity");
                return;
            }

            float totalWeight = rb.mass * gravityMagnitude;
            
            // Per-wheel static load from the actual CoM position.
            Vector3 comWorld = rb.transform.TransformPoint(rb.centerOfMass);
            float[] wheelLoads = CalculateWheelLoadDistribution(vehicleController, comWorld, totalWeight);
            
            if (Debug.isDebugBuild)
            {
                Debug.Log($"Configuring springs for {targetCompressionRatio * 100}% compression at rest");
            }
            
            for (int i = 0; i < wheelControllers.Length && i < wheelLoads.Length; i++)
            {
                WheelController wc = wheelControllers[i];
                float weightOnWheel = wheelLoads[i];
                
                // Solver holds W at compression c when maxForce * c^p == W, so invert that for maxForce.
                float springLength      = Mathf.Max(wc.spring.maxLength, 0.01f);
                float progressiveness   = Mathf.Max(wc.spring.progressiveness, 0.01f);
                float targetCompression = Mathf.Clamp(targetCompressionRatio, 0.05f, 0.9f);
                float springForce       = weightOnWheel / Mathf.Pow(targetCompression, progressiveness);

                // Tangent rate at the target compression, the rate the corner oscillates about at rest.
                float springRate = springForce * progressiveness *
                                   Mathf.Pow(targetCompression, progressiveness - 1f) / springLength;

                // Critical damping c_crit = 2 * sqrt(k * m), against this corner's own sprung mass.
                float sprungMassPerWheel = weightOnWheel / gravityMagnitude;
                float criticalDamping = 2f * Mathf.Sqrt(springRate * sprungMassPerWheel);
                float damperForce = criticalDamping * damperRatio;

                wc.spring.progressiveness = progressiveness;
                wc.spring.maxForce = springForce;
                wc.damper.bumpRate = damperForce;
                wc.damper.reboundRate = damperForce;
                
                if (Debug.isDebugBuild)
                {
                    Debug.Log($"Wheel {i}: Load={weightOnWheel:F0}N, SpringForce={springForce:F0}N, Damper={damperForce:F0}N*s/m");
                }
            }
        }

        /// <summary>
        /// Calculates load distribution across wheels based on the center of mass position
        /// </summary>
        private static float[] CalculateWheelLoadDistribution(VehicleController vehicle, Vector3 comWorld, float totalWeight)
        {
            WheelController[] wheels = vehicle.GetComponentsInChildren<WheelController>();
            float[] loads = new float[wheels.Length];
            if (wheels.Length == 0)
            {
                return loads;
            }

            // Classify wheels by local position, not list order, so result matches CalculateCenterOfMass.
            Transform vehicleTransform = vehicle.transform;
            Vector3   comLocal         = vehicleTransform.InverseTransformPoint(comWorld);

            Vector3[] local = new Vector3[wheels.Length];
            float     meanZ = 0f, meanX = 0f;
            for (int i = 0; i < wheels.Length; i++)
            {
                local[i] =  vehicleTransform.InverseTransformPoint(wheels[i].transform.position);
                meanZ    += local[i].z;
                meanX    += local[i].x;
            }
            meanZ /= wheels.Length;
            meanX /= wheels.Length;

            if (wheels.Length == 2)
            {
                // Resolve the support line in the ground plane instead of assuming a front/rear motorcycle.
                // This also covers a left/right single-axle trailer. Coincident supports have no usable lever arm.
                float separationX = local[1].x - local[0].x;
                float separationZ = local[1].z - local[0].z;
                float separationSqr = separationX * separationX + separationZ * separationZ;
                const float MIN_SEPARATION_SQR = 0.0001f; // 1 cm squared
                if (separationSqr < MIN_SEPARATION_SQR)
                {
                    loads[0] = loads[1] = totalWeight * 0.5f;
                    return loads;
                }

                float comOffsetX = comLocal.x - local[0].x;
                float comOffsetZ = comLocal.z - local[0].z;
                float secondWheelRatio = Mathf.Clamp01(
                    (comOffsetX * separationX + comOffsetZ * separationZ) / separationSqr);
                loads[0] = totalWeight * (1f - secondWheelRatio);
                loads[1] = totalWeight * secondWheelRatio;
                return loads;
            }

            if (wheels.Length == 4) // Standard car: split front/rear and left/right by actual positions.
            {
                float frontZ = 0f, rearZ = 0f, leftX = 0f, rightX = 0f;
                int   frontN = 0, rearN = 0, leftN = 0, rightN = 0;
                for (int i = 0; i < 4; i++)
                {
                    if (local[i].z >= meanZ) { frontZ += local[i].z; frontN++; } else { rearZ  += local[i].z; rearN++; }
                    if (local[i].x >= meanX) { rightX += local[i].x; rightN++; } else { leftX  += local[i].x; leftN++; }
                }

                float rearZc = rearN > 0 ? rearZ / rearN : meanZ;
                float leftXc = leftN > 0 ? leftX / leftN : meanX;
                float wheelbase = frontN > 0 && rearN  > 0 ? Mathf.Max(Mathf.Abs(frontZ / frontN  - rearZc), 1e-3f) : 1e-3f;
                float track     = leftN  > 0 && rightN > 0 ? Mathf.Max(Mathf.Abs(rightX / rightN - leftXc), 1e-3f) : 1e-3f;

                float frontLoadRatio = frontN > 0 && rearN  > 0 ? Mathf.Clamp01((comLocal.z - rearZc) / wheelbase) : 0.5f;
                float rightLoadRatio = leftN  > 0 && rightN > 0 ? Mathf.Clamp01((comLocal.x - leftXc) / track)     : 0.5f;

                for (int i = 0; i < 4; i++)
                {
                    float longitudinal = local[i].z >= meanZ ? frontLoadRatio : 1f - frontLoadRatio;
                    float lateral      = local[i].x >= meanX ? rightLoadRatio : 1f - rightLoadRatio;
                    loads[i] = totalWeight * longitudinal * lateral;
                }
                return loads;
            }

            // Equal distribution for other configurations.
            float loadPerWheel = totalWeight / wheels.Length;
            for (int i = 0; i < loads.Length; i++)
            {
                loads[i] = loadPerWheel;
            }
            return loads;
        }
        
        /// <summary>
        /// Calculates realistic inertia tensor values for vehicle dynamics.
        /// Accounts for typical vehicle mass distribution patterns.
        /// </summary>
        /// <param name="mass">Vehicle mass in kilograms</param>
        /// <param name="dimensions">Vehicle dimensions (Width x Height x Length) in meters</param>
        /// <returns>Inertia tensor suitable for Rigidbody.inertiaTensor</returns>
        /// <remarks>
        /// Applies non-uniform multipliers: roll 0.8x (responsive cornering), pitch 1.2x (brake/accel
        /// stability), yaw 1.0x (balanced rotation). Adds 15% front-bias for typical engine placement.
        /// </remarks>
        public static Vector3 CalculateInertiaTensor(float mass, Vector3 dimensions)
        {
            const float rollInertiaMultiplier  = 0.8f;  
            const float pitchInertiaMultiplier = 1.2f;
            const float yawInertiaMultiplier   = 1.0f;
            
            // Solid-box inertia per axis: pitch about X, yaw about Y, roll about Z.
            float baseInertiaX = (mass / 12.0f) * (dimensions.z * dimensions.z + dimensions.y * dimensions.y);
        
            float baseInertiaY = (mass / 12.0f) * (dimensions.z * dimensions.z + dimensions.x * dimensions.x);
        
            float baseInertiaZ = (mass / 12.0f) * (dimensions.x * dimensions.x + dimensions.y * dimensions.y);
        
            // Vehicle mass is not uniformly distributed, so bias the box result per axis.
            float Ixx = baseInertiaX * pitchInertiaMultiplier; // Pitch inertia (around X-axis)
            float Iyy = baseInertiaY * yawInertiaMultiplier;   // Yaw inertia (around Y-axis)
            float Izz = baseInertiaZ * rollInertiaMultiplier;  // Roll inertia (around Z-axis)
        
            // Front-heavy layout raises pitch inertia further.
            float frontRearDistribution = 0.15f;
            Ixx *= (1.0f + frontRearDistribution);
        
            // Floor to keep a degenerate dimensions vector from producing a near-zero tensor.
            Ixx = Mathf.Max(Ixx, mass * 0.1f);
            Iyy = Mathf.Max(Iyy, mass * 0.1f);
            Izz = Mathf.Max(Izz, mass * 0.1f);
        
            return new Vector3(Ixx, Iyy, Izz);
        }
    }
}
