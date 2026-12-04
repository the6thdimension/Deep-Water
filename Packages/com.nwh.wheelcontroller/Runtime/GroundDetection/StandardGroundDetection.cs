// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using NWH.Common.Vehicles;
using NWH.NUI;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.WheelController3D
{
    /// <summary>
    /// Default ground detection, using synchronous sphere casts run inside the same physics frame.
    /// Sphere mode is one wide cast from the wheel center; Multicast sweeps the wheel circumference
    /// and is what player and off-road vehicles should use.
    /// </summary>
    /// <remarks>
    /// Casting in-frame avoids the temporal lag that compresses suspension at 200+ km/h.
    /// Wheels 0.02 m wide or narrower fall back to raycasts. Multicast runs 3-11 casts per wheel,
    /// sized so adjacent sweeps overlap up to a radius-to-width ratio of about 7, above which the
    /// 11-cast cap spaces them apart.
    /// </remarks>
    [RequireComponent(typeof(WheelController))]
    public class StandardGroundDetection : GroundDetectionBase
    {
        /// <summary>
        /// Ground detection cast types with different performance/accuracy trade-offs.
        /// </summary>
        public enum CastType
        {
            /// <summary>
            /// Single sphere cast from wheel center. Fast but less accurate on complex terrain.
            /// </summary>
            Sphere,

            /// <summary>
            /// Multiple sphere casts across wheel circumference. Most accurate, slightly slower.
            /// </summary>
            Multicast,
        }

        /// <summary>
        /// Determines the ground detection algorithm used for this wheel.
        /// </summary>
        public CastType castType = CastType.Multicast;

        // Cached components
        private WheelController _wheelController;

        // Performance optimizations - cached per substep
        private Matrix4x4 _cachedWorldToLocalMatrix;
        private Vector3   _cachedUp;
        private Vector3   _cachedForward;
        private Vector3   _cachedRight;
        private int       _lastFrameUpdated = -1;
        private int       _lastSubstepUpdated = -1;

        // Substep optimization - cache the substep-0 multicast result for the rest of the frame
        private float _firstSubstepHitAngle = 90f;   // Angle that found ground (45-135 range)
        private float _firstSubstepCacheTime = -1f;  // fixedTime when cache was populated
        private float _cachedAngleHitDistance = -1f; // Winning probe's sweep distance, -1 when it missed
        private bool  _multicastFoundGround;         // Whether the cached arc had ground at all

        // Re-run the arc once the cached angle's own hit has moved this share of a wheel radius,
        // since another probe may have become the nearest by then
        private const float BIASED_REARC_RADIUS_FRACTION = 0.05f;

        // Geometry cache - pre-computed values for multicast (supports runtime wheel changes)
        private float   _cachedWheelRadius;
        private float   _cachedWheelWidth;
        private int     _cachedZSteps;
        private float[] _cachedProbeAngles;
        private float[] _cachedSinHalfAngles;
        private float[] _cachedCosHalfAngles;

        private const int MIN_Z_STEPS = 3;
        private const int MAX_Z_STEPS = 11;

        // NonAlloc hit buffer, grown on saturation. Unity does not sort NonAlloc results and does not
        // define which hits survive truncation, so a full buffer can hide the ground hit behind
        // vehicle colliders.
        private RaycastHit[] _hitBuffer = new RaycastHit[4];
        private const int MAX_HIT_BUFFER_SIZE = 64;

        // Sweeps that start already overlapping a collider report distance 0 with a zero point/normal.
        private const float MIN_VALID_HIT_DISTANCE = 0.0001f;


        private void Awake()
        {
            _wheelController = GetComponent<WheelController>();
        }


        private void UpdateCachedData()
        {
            // Update per substep since wheel transform changes during substepping
            int currentFrame = WheelControllerManager.physicsFrameCount;
            int currentSubstep = WheelControllerManager.currentSubstep;
            if (_lastFrameUpdated != currentFrame || _lastSubstepUpdated != currentSubstep)
            {
                _lastFrameUpdated = currentFrame;
                _lastSubstepUpdated = currentSubstep;
                _cachedWorldToLocalMatrix = _wheelController.worldToLocalMatrix;
                // WheelController directions come from the integrated worldMatrix, not the Transform API
                _cachedUp = _wheelController.up;
                _cachedForward = _wheelController.forward;
                _cachedRight = _wheelController.right;
            }
        }


        private void UpdateGeometryCache(float wheelRadius, float wheelWidth)
        {
            // Skip if geometry unchanged (wheel geometry rarely changes at runtime)
            if (_cachedWheelRadius == wheelRadius && _cachedWheelWidth == wheelWidth)
            {
                return;
            }

            _cachedWheelRadius = wheelRadius;
            _cachedWheelWidth = wheelWidth;

            float castRadius = wheelWidth * 0.5f;
            bool useRaycast = castRadius <= Vehicle.KINDA_SMALL_NUMBER;

            if (useRaycast)
            {
                _cachedZSteps = 1;
            }
            else
            {
                // Origins lie on a 90 deg arc of radius (wheelRadius - castRadius), so the sampled
                // path is that arc's length, not wheelRadius. Adjacent sweeps overlap only while the
                // spacing stays within one sphere diameter.
                float arcLength = 0.5f * Mathf.PI * (wheelRadius - castRadius);
                _cachedZSteps = Mathf.CeilToInt(arcLength / (castRadius * 2f)) + 1;
                _cachedZSteps = Mathf.Clamp(_cachedZSteps, MIN_Z_STEPS, MAX_Z_STEPS);
                if ((_cachedZSteps & 1) == 0) _cachedZSteps++; // Ensure odd, keeps a probe at 90 deg
            }

            if (_cachedProbeAngles == null || _cachedProbeAngles.Length != _cachedZSteps)
            {
                _cachedProbeAngles   = new float[_cachedZSteps];
                _cachedSinHalfAngles = new float[_cachedZSteps];
                _cachedCosHalfAngles = new float[_cachedZSteps];
            }

            // 45° to 135° about the axle, or straight down when there is only one probe
            float stepAngle = _cachedZSteps > 1 ? 90f / (_cachedZSteps - 1) : 0f;

            for (int z = 0; z < _cachedZSteps; z++)
            {
                float angleDeg = _cachedZSteps > 1 ? 45f + z * stepAngle : 90f;
                float halfAngleRad = angleDeg * 0.5f * Mathf.Deg2Rad;
                _cachedProbeAngles[z]   = angleDeg;
                _cachedSinHalfAngles[z] = Mathf.Sin(halfAngleRad);
                _cachedCosHalfAngles[z] = Mathf.Cos(halfAngleRad);
            }
        }


        private int RunCast(Vector3 origin, Vector3 direction, float distance, float radius,
                            bool useRaycast, LayerMask layerMask)
        {
            return useRaycast
                ? Physics.RaycastNonAlloc(origin, direction, _hitBuffer, distance, layerMask, QueryTriggerInteraction.Ignore)
                : Physics.SphereCastNonAlloc(origin, radius, direction, _hitBuffer, distance, layerMask, QueryTriggerInteraction.Ignore);
        }


        /// <summary>
        /// Performs a sphere cast or raycast using NonAlloc and returns the closest non-vehicle hit.
        /// Iterates past vehicle colliders that may block the cast path.
        /// </summary>
        private bool CastAndFilter(Vector3 origin, Vector3 direction, float distance, float radius,
                                   bool useRaycast, LayerMask layerMask, out RaycastHit closestHit,
                                   out Collider overlappedCollider)
        {
            int hitCount = RunCast(origin, direction, distance, radius, useRaycast, layerMask);

            // A saturated buffer holds an arbitrary subset of the hits, so the ground hit may not be
            // in it. Grow and re-cast rather than reading a full buffer as "airborne".
            while (hitCount >= _hitBuffer.Length && _hitBuffer.Length < MAX_HIT_BUFFER_SIZE)
            {
                _hitBuffer = new RaycastHit[_hitBuffer.Length * 2];
                hitCount = RunCast(origin, direction, distance, radius, useRaycast, layerMask);
            }

            closestHit = default;
            overlappedCollider = null;
            float minDist = float.MaxValue;
            bool found = false;

            for (int i = 0; i < hitCount; i++)
            {
                ref RaycastHit hit = ref _hitBuffer[i];
                if (_wheelController.vehicleColliders.Contains(hit.collider))
                {
                    continue;
                }

                if (hit.distance <= MIN_VALID_HIT_DISTANCE)
                {
                    overlappedCollider = hit.collider;
                    continue;
                }

                if (hit.distance < minDist)
                {
                    minDist = hit.distance;
                    closestHit = hit;
                    found = true;
                }
            }

            return found;
        }


        private bool TryOverlapRecoveryHit(Vector3 origin, float wheelRadius, Collider overlappedCollider,
                                           ref WheelHit wheelHit)
        {
            if (overlappedCollider == null)
            {
                return false;
            }

            Vector3 contactPoint = origin - _cachedUp * wheelRadius;
            wheelHit.point       = contactPoint;
            wheelHit.localPoint  = _cachedWorldToLocalMatrix.MultiplyPoint3x4(contactPoint);
            wheelHit.normal      = _cachedUp;
            wheelHit.localNormal = _cachedWorldToLocalMatrix.MultiplyVector(_cachedUp);
            wheelHit.collider    = overlappedCollider;
            return true;
        }


        public override bool WheelCast(in Vector3 origin, in Vector3 direction, in float distance, in float wheelRadius,
            in float wheelWidth, ref WheelHit wheelHit, LayerMask layerMask)
        {
            UpdateCachedData();
            UpdateGeometryCache(wheelRadius, wheelWidth);

            if (castType == CastType.Sphere)
            {
                return PerformImmediateSingleCast(origin, direction, distance, wheelRadius, wheelWidth, ref wheelHit, layerMask);
            }

            // fixedTime for frame detection, valid even if Step() runs before WheelControllerManager
            float currentTime = Time.fixedTime;
            int currentSubstep = WheelControllerManager.currentSubstep;

            // Substep 0 of every FixedUpdate re-runs the arc, later substeps bias to its hit angle.
            // A wheel that has not moved is not evidence the ground under it has not: a rising
            // platform, a body sliding underneath or pure body pitch all change the arc's hits
            // without moving the mount.
            bool canUseBiasedCast = currentSubstep > 0 && currentTime == _firstSubstepCacheTime;

            if (!canUseBiasedCast)
            {
                return RunFullMulticast(origin, direction, distance, wheelRadius, wheelWidth, ref wheelHit,
                                        layerMask, currentTime);
            }

            // Subsequent substeps: single biased cast
            if (PerformBiasedSubstepCast(origin, direction, distance, wheelRadius, wheelWidth, ref wheelHit,
                                         layerMask, out float biasedDistance))
            {
                // The cached angle won substep 0 by being the nearest of the arc. Once its own hit has
                // moved, another probe may be nearer, so re-search instead of staying angle-locked.
                if (_cachedAngleHitDistance >= 0f &&
                    Mathf.Abs(biasedDistance - _cachedAngleHitDistance) > wheelRadius * BIASED_REARC_RADIUS_FRACTION)
                {
                    return RunFullMulticast(origin, direction, distance, wheelRadius, wheelWidth, ref wheelHit,
                                            layerMask, currentTime);
                }

                _cachedAngleHitDistance = biasedDistance;
                return true;
            }

            // A single-angle miss only means something while the arc had ground; otherwise the wheel is
            // airborne and the full arc would find nothing either.
            if (_multicastFoundGround)
            {
                return RunFullMulticast(origin, direction, distance, wheelRadius, wheelWidth, ref wheelHit,
                                        layerMask, currentTime);
            }

            return false;
        }


        private bool RunFullMulticast(Vector3 origin, Vector3 direction, float distance, float wheelRadius,
                                      float wheelWidth, ref WheelHit wheelHit, LayerMask layerMask,
                                      float currentTime)
        {
            bool hit = PerformImmediateMultiCast(origin, direction, distance, wheelRadius, wheelWidth,
                                                 ref wheelHit, layerMask, out float hitAngle, out float hitDistance);

            _firstSubstepCacheTime    = currentTime;
            _firstSubstepHitAngle     = hit ? hitAngle : 90f;
            _cachedAngleHitDistance   = hit ? hitDistance : -1f;
            _multicastFoundGround     = hit;

            return hit;
        }


        private bool PerformImmediateSingleCast(Vector3 origin, Vector3 direction, float distance,
                                                float wheelRadius, float wheelWidth, ref WheelHit wheelHit,
                                                LayerMask layerMask)
        {
            float radius = wheelWidth * 0.5f;
            bool useRaycast = radius <= Vehicle.KINDA_SMALL_NUMBER;

            // The sweep radius is half the wheel WIDTH, so dropping it from the suspension mount leaves
            // its envelope (wheelWidth/2) short of the contact patch (wheelRadius) below the mount.
            // Pre-offsetting to the bottom of the tyre gives the same envelope radius the multicast
            // arc has: (wheelRadius - radius) + radius = wheelRadius.
            Vector3 probeOrigin = origin - _cachedUp * (wheelRadius - radius);

            bool foundHit = CastAndFilter(probeOrigin, direction, distance, radius, useRaycast, layerMask,
                                          out RaycastHit hit, out Collider overlappedCollider);
            if (overlappedCollider != null)
            {
                return TryOverlapRecoveryHit(origin, wheelRadius, overlappedCollider, ref wheelHit);
            }

            if (foundHit)
            {
                Vector3 localOrigin = _cachedWorldToLocalMatrix.MultiplyPoint3x4(origin);
                Vector3 localHitPoint = _cachedWorldToLocalMatrix.MultiplyPoint3x4(hit.point);

                Vector3 localOffset = localHitPoint - localOrigin;
                float halfWidth = wheelWidth * 0.5f;

                // Reject hits outside wheel width/front-back, or above the mount.
                // No y lower bound: origin is the suspension mount, so hits reach -(spring.length + wheelRadius).
                if (localOffset.x >= -halfWidth && localOffset.x <= halfWidth &&
                    localOffset.z <= wheelRadius && localOffset.z >= -wheelRadius &&
                    localOffset.y <= 0f)
                {
                    wheelHit.point = hit.point;
                    wheelHit.localPoint = localHitPoint;
                    wheelHit.normal = hit.normal;
                    wheelHit.localNormal = _cachedWorldToLocalMatrix.MultiplyVector(hit.normal);
                    wheelHit.collider = hit.collider;
                    return true;
                }

                return false;
            }

            return false;
        }


        /// <summary>
        /// Casts multiple spheres across the wheel circumference within the same frame
        /// for accurate ground detection on complex terrain.
        /// </summary>
        private bool PerformImmediateMultiCast(Vector3 origin, Vector3 direction, float distance,
                                               float wheelRadius, float wheelWidth, ref WheelHit wheelHit,
                                               LayerMask layerMask, out float hitAngle, out float hitDistance)
        {
            float castRadius = wheelWidth * 0.5f;
            bool useRaycast = castRadius <= Vehicle.KINDA_SMALL_NUMBER;

            int zSteps = _cachedZSteps;

            // _cachedForward already includes steer rotation (worldMatrix = vehicleLocalToWorld * STEER * LOCAL).
            Vector3 forwardOffset = _cachedForward * (wheelRadius - castRadius);
            Vector3 right = _cachedRight;

            // Find closest hit across all casts
            float minDistance = float.MaxValue;
            RaycastHit closestHit = default;
            int closestStepIndex = zSteps / 2; // Default to center (90°)
            bool foundValidHit = false;
            Collider closestOverlap = null;
            int closestOverlapStepIndex = closestStepIndex;
            float closestOverlapAngleDelta = float.MaxValue;

            // Use cached matrix for consistency with single-cast mode
            Matrix4x4 worldToLocal = _cachedWorldToLocalMatrix;

            Quaternion xRotationQuaternion;
            for (int z = 0; z < zSteps; z++)
            {
                // Angle-axis quaternion from pre-computed half-angle sin/cos
                float sinHalf = _cachedSinHalfAngles[z];
                float cosHalf = _cachedCosHalfAngles[z];
                xRotationQuaternion.x = right.x * sinHalf;
                xRotationQuaternion.y = right.y * sinHalf;
                xRotationQuaternion.z = right.z * sinHalf;
                xRotationQuaternion.w = cosHalf;

                Vector3 castOrigin = origin + xRotationQuaternion * forwardOffset;

                bool foundHit = CastAndFilter(castOrigin, direction, distance, castRadius, useRaycast, layerMask,
                                              out RaycastHit hit, out Collider overlappedCollider);
                if (overlappedCollider != null)
                {
                    float angleDelta = Mathf.Abs(_cachedProbeAngles[z] - 90f);
                    if (angleDelta < closestOverlapAngleDelta)
                    {
                        closestOverlap = overlappedCollider;
                        closestOverlapStepIndex = z;
                        closestOverlapAngleDelta = angleDelta;
                    }
                }

                if (foundHit)
                {
                    if (hit.distance < minDistance)
                    {
                        minDistance = hit.distance;
                        closestHit = hit;
                        closestStepIndex = z;
                        foundValidHit = true;
                    }
                }
            }

            if (closestOverlap != null)
            {
                hitAngle = _cachedProbeAngles[closestOverlapStepIndex];
                hitDistance = 0f;
                return TryOverlapRecoveryHit(origin, wheelRadius, closestOverlap, ref wheelHit);
            }

            if (foundValidHit)
            {
                wheelHit.point       = closestHit.point;
                wheelHit.localPoint  = worldToLocal.MultiplyPoint3x4(closestHit.point);
                wheelHit.normal      = closestHit.normal;
                wheelHit.localNormal = worldToLocal.MultiplyVector(closestHit.normal);
                wheelHit.collider    = closestHit.collider;
                hitAngle             = _cachedProbeAngles[closestStepIndex];
                hitDistance          = minDistance;
                return true;
            }

            hitAngle = 90f;
            hitDistance = -1f;
            return false;
        }


        /// <summary>
        /// Performs a single sphere cast biased toward the first substep's hit location.
        /// Used for substeps 1-N to reduce cast count while maintaining accuracy.
        /// </summary>
        private bool PerformBiasedSubstepCast(Vector3 origin, Vector3 direction, float distance,
                                               float wheelRadius, float wheelWidth, ref WheelHit wheelHit,
                                               LayerMask layerMask, out float hitDistance)
        {
            float castRadius = wheelWidth * 0.5f;
            bool useRaycast = castRadius <= Vehicle.KINDA_SMALL_NUMBER;

            // _cachedForward already includes steer rotation.
            Vector3 right = _cachedRight;
            Vector3 forwardOffset = _cachedForward * (wheelRadius - castRadius);

            // Aim the single cast at the first substep's hit angle
            Quaternion xRotationQuaternion = default;
            WheelMathUtility.UpdateAngleAxisQuaternion(_firstSubstepHitAngle, ref right, ref xRotationQuaternion);
            Vector3 castOrigin = origin + xRotationQuaternion * forwardOffset;

            bool foundHit = CastAndFilter(castOrigin, direction, distance, castRadius, useRaycast, layerMask,
                                          out RaycastHit hit, out Collider overlappedCollider);
            if (overlappedCollider != null)
            {
                hitDistance = 0f;
                return TryOverlapRecoveryHit(origin, wheelRadius, overlappedCollider, ref wheelHit);
            }

            if (foundHit)
            {
                wheelHit.point       = hit.point;
                wheelHit.localPoint  = _cachedWorldToLocalMatrix.MultiplyPoint3x4(hit.point);
                wheelHit.normal      = hit.normal;
                wheelHit.localNormal = _cachedWorldToLocalMatrix.MultiplyVector(hit.normal);
                wheelHit.collider    = hit.collider;
                hitDistance          = hit.distance;
                return true;
            }

            hitDistance = -1f;
            return false;
        }
    }

    #if UNITY_EDITOR
    /// <summary>
    /// Editor for StandardGroundDetection.
    /// </summary>
    [CustomEditor(typeof(StandardGroundDetection))]
    [CanEditMultipleObjects]
    public class StandardGroundDetectionEditor : WheelController3DNUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            drawer.Field("castType");

            drawer.Info("Ground detection uses immediate synchronous sphere casts for maximum accuracy. " +
                        "Eliminates temporal lag at high speeds (200+ km/h) that can cause suspension compression issues.");

            drawer.EndEditor(this);
            return true;
        }
    }
    #endif
}
