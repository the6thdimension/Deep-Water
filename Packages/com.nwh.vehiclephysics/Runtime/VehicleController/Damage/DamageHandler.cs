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
using System.Linq;
using NWH.VehiclePhysics2.Powertrain;
using UnityEngine;
using Random = UnityEngine.Random;

#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.Damage
{
    /// <summary>
    /// Falloff curve type for mesh deformation.
    /// </summary>
    public enum FalloffType
    {
        /// <summary>Uniform linear falloff from center to edge.</summary>
        Linear,
        /// <summary>S-curve falloff, softest dent rim (recommended).</summary>
        Smoothstep,
        /// <summary>Exponential falloff, sharpest dent rim.</summary>
        Exponential
    }

    /// <summary>
    /// Detects collision damage, deforms meshes, and reduces vehicle performance
    /// based on impact forces and collision events.
    /// </summary>
    /// <remarks>
    /// On collision, deforms instanced copies of the vehicle's meshes near the impact and,
    /// unless <see cref="visualOnly"/> is set, accumulates wear on the wheels, engine and
    /// transmission from the impact impulse and proximity. Deformation is spread across frames
    /// via <see cref="deformationVerticesPerFrame"/>. Meshes need Read/Write enabled.
    /// </remarks>
    [RequireComponent(typeof(VehicleController))]
    [RequireComponent(typeof(Rigidbody))]
    public partial class DamageHandler : MonoBehaviour
    {
        /// <summary>
        /// Tags of objects whose collisions skip processing. Collision state still changes.
        /// </summary>
        [Tooltip(
            "Collisions with the objects that have a tag that is on this list will be ignored.\r\nCollision state will be changed but no processing will happen.")]
        public List<string> collisionIgnoreTags = new() { "Wheel", };

        /// <summary>
        /// Disable repeating collision until the 'collisionTimeout' time has passed. Used to prevent a single collision
        /// triggering multiple times from minor bumps.
        /// </summary>
        [Tooltip(
            "Disable repeating collision until the 'collisionTimeout' time has passed. Used to prevent single collision triggering multiple times from minor bumps.")]
        public float collisionTimeout = 0.8f;

        /// <summary>
        /// How much the new collisions add to the 'damage' value. Does not affect mesh deformation strength.
        /// </summary>
        [Tooltip("How much the new collisions add to the 'damage' value. Does not affect mesh deformation strength.")]
        public float damageIntensity = 1f;

        /// <summary>
        /// Impact threshold needed to trigger damage. Compared against relative velocity scaled by 100.
        /// </summary>
        [Tooltip("Impact threshold needed to trigger damage (relative velocity x100).")]
        public float decelerationThreshold = 200f;

        /// <summary>
        /// Objects with these tags do not have their meshes deformed on collision.
        /// </summary>
        [Tooltip("Objects that have a tag that is on this list will not have any meshes deformed on collision.")]
        public List<string> deformationIgnoreTags = new() { "Wheel", };

        /// <summary>
        /// Radius within which vertices will be deformed.
        /// </summary>
        [Range(0, 2)]
        [Tooltip("Radius is which vertices will be deformed.")]
        public float deformationRadius = 0.7f;

        /// <summary>
        /// Determines how much the vertices will be deformed for given collision strength.
        /// </summary>
        [Range(0.1f, 5f)]
        [Tooltip("Determines how much the vertices will be deformed for given collision strength.")]
        public float deformationStrength = 0.4f;

        /// <summary>
        /// Number of vertices checked for possible deformation per frame.
        /// </summary>
        [Tooltip(
            "Number of vertices that will be checked and eventually deformed per frame. Setting it to lower values will reduce or remove frame drops but will" +
            " induce lag into mesh deformation as vehicle will be deformed over longer time span.")]
        public int deformationVerticesPerFrame = 16000;

        /// <summary>
        /// Blend between impact velocity direction and contact surface normal (0 = use velocity only, 1 = use normal only).
        /// Higher values make deformation conform more to surface geometry.
        /// </summary>
        [Range(0f, 1f)]
        [Tooltip("Blend between impact velocity and contact normal (0=velocity only, 1=normal only). Higher = more surface conformance.")]
        public float surfaceConformance = 0.3f;

        /// <summary>
        /// Minimum facing toward the impact for a vertex to be deformed, measured as the dot of the
        /// vertex normal against the impact direction. -1 deforms any vertex in range, 0 only deforms
        /// vertices facing the impact; the back side of the mesh is left untouched.
        /// </summary>
        [Range(-1f, 0f)]
        [Tooltip("Min facing toward impact for vertex deformation (-1=any vertex in range, -0.2=struck + side faces, 0=struck face only).")]
        public float surfaceAngleThreshold = -0.2f;

        /// <summary>
        /// Maximum deformation distance as a ratio of the deformation radius to prevent extreme mesh distortion.
        /// </summary>
        [Range(0f, 1f)]
        [Tooltip("Max deformation as ratio of radius to prevent extreme distortion. Lower = more conservative.")]
        public float maxDeformationRatio = 0.8f;

        /// <summary>
        /// Falloff curve type for deformation.
        /// Linear = uniform falloff, Smoothstep = softest rim, Exponential = sharpest rim.
        /// </summary>
        [Tooltip("Falloff curve type. Linear=uniform, Smoothstep=softest rim, Exponential=sharpest rim.")]
        public FalloffType falloffType = FalloffType.Smoothstep;

        /// <summary>
        /// Perlin noise scale applied to vertex positions for sampling. Higher values produce finer detail.
        /// </summary>
        [Range(1f, 50f)]
        [Tooltip("Perlin noise scale. Higher = finer detail in deformation variation.")]
        public float noiseScale = 10f;

        /// <summary>
        /// Strength of Perlin noise contribution to deformation. 0 = no noise, 1 = full noise influence.
        /// </summary>
        [Range(0f, 1f)]
        [Tooltip("Perlin noise strength. 0=none, 1=full influence.")]
        public float noiseStrength = 0.3f;

        /// <summary>
        /// When enabled, processes each contact point individually with distance weighting.
        /// Creates elongated/shaped deformation matching the impact area.
        /// </summary>
        [Tooltip("Process contacts individually for shape-aware deformation instead of averaging.")]
        public bool multiContactProcessing = true;

        /// <summary>
        /// Collision data for the latest collision. Null if no collision yet happened.
        /// Only valid during the collision frame; deferred processing uses the snapshot fields instead.
        /// </summary>
        [NonSerialized]
        public Collision lastCollision;

        /// <summary>
        /// Simulation time (Time.fixedTime) of the latest collision that passed the timeout gate.
        /// </summary>
        [Tooltip("Simulation time of the latest collision.")]
        public float lastCollisionTime = -1;

        /// <summary>
        /// Should meshes be deformed upon collision?
        /// </summary>
        [Tooltip("Should meshes be deformed upon collision?")]
        public bool meshDeform = true;

        /// <summary>
        /// Should damage affect vehicle performance (steering, power, etc.)?
        /// </summary>
        [Tooltip("Should damage affect vehicle performance (steering, power, etc.)?")]
        public bool visualOnly;

        private Queue<VehicleCollision> _collisionEvents       = new();
        private List<MeshFilter>        _deformableMeshFilters = new();
        private List<Mesh>              _originalMeshes        = new();
        private List<Mesh>              _meshInstances         = new();
        private Rigidbody               _rigidbody;
        private VehicleController       _vehicleController;
        private bool                    _deformableMeshesInitialized;

        // Reused per deform to avoid per-call array allocations
        private readonly List<Vector3> _vertexBuffer      = new();
        private readonly List<Vector3> _normalBuffer      = new();
        private          Vector3[]     _accumulatedDeform = Array.Empty<Vector3>();
        private          float[]       _contactWeights    = Array.Empty<float>();

        /// <summary>
        /// Current vehicle (drivetrain) damage in range from 0 (no damage) to 1 (fully damaged).
        /// </summary>
        [NonSerialized] public float damage;

        /// <summary>Pre-14.0 name of <see cref="damage" />.</summary>
        [Obsolete("Renamed to damage.")]
        public float Damage => damage;


        private void Awake()
        {
            _rigidbody         = GetComponent<Rigidbody>();
            _vehicleController = GetComponent<VehicleController>();

            if (meshDeform)
            {
                EnsureDeformableMeshes();
            }
        }


        /// <summary>
        /// Clones the deformable child meshes so deformation writes to per-vehicle instances.
        /// Runs once, from Awake when meshDeform is on and otherwise on the first collision that needs it.
        /// </summary>
        private void EnsureDeformableMeshes()
        {
            if (_deformableMeshesInitialized)
            {
                return;
            }

            _deformableMeshesInitialized = true;

            // Find all mesh filters of the vehicle
            MeshFilter[] mfs = transform.GetComponentsInChildren<MeshFilter>()
                                        .Where(m => !HasIgnoredTag(m.gameObject, deformationIgnoreTags))
                                        .ToArray();
            for (int i = 0; i < mfs.Length; i++)
            {
                MeshFilter mf = mfs[i];
                if (_deformableMeshFilters.Contains(mf))
                {
                    continue;
                }

                Mesh originalMesh = mf.sharedMesh;
                if (originalMesh == null)
                {
                    continue;
                }

                if (!originalMesh.isReadable)
                {
                    Debug.LogWarning(
                        $"Mesh '{originalMesh.name}' on '{mf.gameObject.name}' does not have Read/Write enabled. " +
                        "Mesh deformation will not work. Enable Read/Write in the mesh import settings.", mf.gameObject);
                    continue;
                }

                // Deform a per-filter instance, not the shared asset
                Mesh instanceMesh = Instantiate(originalMesh);
                instanceMesh.name = originalMesh.name + " (Deformable Instance)";
                instanceMesh.MarkDynamic();

                mf.mesh = instanceMesh;

                _deformableMeshFilters.Add(mf);
                _originalMeshes.Add(originalMesh);
                _meshInstances.Add(instanceMesh);
            }
        }


        private void OnDestroy()
        {
            // Put the original meshes back on the filters, then destroy the instances we created
            for (int i = 0; i < _meshInstances.Count; i++)
            {
                if (i < _deformableMeshFilters.Count && i < _originalMeshes.Count &&
                    _deformableMeshFilters[i] != null && _originalMeshes[i] != null)
                {
                    _deformableMeshFilters[i].sharedMesh = _originalMeshes[i];
                }

                if (_meshInstances[i] != null)
                {
                    Destroy(_meshInstances[i]);
                }
            }

            _meshInstances.Clear();
            _deformableMeshFilters.Clear();
            _originalMeshes.Clear();
        }


        private void Update()
        {
            // Remove completed collision events
            while (_collisionEvents.Count > 0 && _collisionEvents.Peek().deformationQueue.Count == 0)
            {
                _collisionEvents.Dequeue();
            }

            if (_collisionEvents.Count > 0)
            {
                VehicleCollision ce = _collisionEvents.Peek();
                int vertexCount  = 0;
                int contactCount = Mathf.Max(1, ce.contactCount);
                int vertexBudget = Mathf.Max(1, deformationVerticesPerFrame);
                while (ce.deformationQueue.Count > 0)
                {
                    MeshFilter mf   = ce.deformationQueue.Peek();
                    Mesh       mesh = mf != null ? mf.sharedMesh : null;
                    if (mesh == null)
                    {
                        ce.deformationQueue.Dequeue();
                        continue;
                    }

                    // Charge contacts too: both deform paths loop per contact
                    int cost = mesh.vertexCount * contactCount;
                    // Cost is checked before the deform, but one mesh always goes through so a
                    // mesh larger than the budget cannot stall the queue.
                    if (vertexCount > 0 && vertexCount + cost > vertexBudget)
                    {
                        break;
                    }

                    ce.deformationQueue.Dequeue();
                    vertexCount += cost;
                    MeshDeform(ce, mf);
                }
            }
        }


        private void OnCollisionEnter(Collision collision)
        {
            HandleCollision(collision);
        }


        /// <summary>
        /// Processes a collision, queuing damage and deformation if it clears the timeout and threshold.
        /// </summary>
        /// <param name="collision">Collision reported by the physics engine.</param>
        public void HandleCollision(Collision collision)
        {
            if (!enabled)
            {
                return;
            }

            // Simulation time, so the gate does not open early under timeScale or while paused
            float simTime = Time.fixedTime;
            if (simTime < lastCollisionTime + collisionTimeout)
            {
                return;
            }

            // Scaled by 100 to match the legacy decelerationThreshold range; not a true acceleration
            float scaledImpactSpeed = collision.relativeVelocity.magnitude * 100f;
            if (!(scaledImpactSpeed > decelerationThreshold))
            {
                return;
            }

            bool valid = Enqueue(collision, scaledImpactSpeed);
            if (!valid)
            {
                return;
            }

            lastCollision     = collision;
            lastCollisionTime = simTime;
        }


        /// <summary>
        /// Calculates average collision point from a list of contact points.
        /// </summary>
        public static Vector3 AverageCollisionPoint(List<ContactPoint> contacts)
        {
            int n = contacts.Count;
            if (n == 0)
            {
                return Vector3.zero;
            }

            Vector3 sum = Vector3.zero;
            for (int i = 0; i < n; i++)
            {
                sum += contacts[i].point;
            }

            return sum / n;
        }


        /// <summary>
        /// Add collision to the queue of collisions waiting to be processed.
        /// </summary>
        public bool Enqueue(Collision collision, float scaledImpactSpeed)
        {
            if (HasIgnoredTag(collision.collider.gameObject, collisionIgnoreTags))
            {
                return false;
            }

            VehicleCollision vehicleCollision = new()
            {
                decelerationMagnitude = scaledImpactSpeed,
                collision             = collision,
            };

            // Snapshot collision data; the Collision object is only valid during this callback
            vehicleCollision.relativeVelocity = collision.relativeVelocity;
            collision.GetContacts(vehicleCollision.contacts);
            vehicleCollision.contactCount = vehicleCollision.contacts.Count;
            // Contacts and relative velocity are world-space at this instant; deformation runs
            // frames later, so keep the pose needed to pin them to the body.
            vehicleCollision.vehicleWorldToLocalAtImpact = transform.worldToLocalMatrix;

            Vector3 collisionPoint = AverageCollisionPoint(vehicleCollision.contacts);

            if (!visualOnly && damageIntensity > 0)
            {
                float mass = _rigidbody.mass > 0.001f ? _rigidbody.mass : 0.001f;
                // Collision.impulse is already time-integrated (N*s), so specific impulse is a
                // velocity change in m/s and carries no timestep dependence.
                float specificImpulse = collision.impulse.magnitude / mass;
                float damageAmount    = specificImpulse * damageIntensity * 1e-02f;

                damage += damageAmount;
                damage = damage < 0 ? 0 : damage > 1 ? 1 : damage;

                // Apply damage to the vehicle
                if (_vehicleController && _vehicleController.powertrain != null)
                {
                    for (int i = 0; i < _vehicleController.powertrain.wheelCount; i++)
                    {
                        WheelComponent wheelComponent = _vehicleController.powertrain.wheels[i];
                        if (wheelComponent == null || !wheelComponent.wheelController) continue;
                        if (Vector3.Distance(collisionPoint, wheelComponent.wheelController.wheelWorldPosition) <
                            wheelComponent.wheelController.wheel.radius * 2.5f)
                        {
                            var wc = wheelComponent.wheelController;
                            wc.damage = Mathf.Clamp01(wc.damage + damageAmount);
                        }
                    }

                    // Apply damage to powertrain components
                    float distanceThreshold = 1f;
                    if (Vector3.Distance(_vehicleController.WorldEnginePosition, collisionPoint) < distanceThreshold)
                    {
                        _vehicleController.powertrain.engine.Damage += damageAmount;
                    }

                    if (Vector3.Distance(_vehicleController.WorldTransmissionPosition, collisionPoint) <
                        distanceThreshold)
                    {
                        _vehicleController.powertrain.transmission.Damage += damageAmount;
                    }
                }
            }

            if (!meshDeform)
            {
                return true;
            }

            // Covers meshDeform being switched on after Awake
            EnsureDeformableMeshes();

            // Drop filters destroyed since initialization; the three caches stay index-aligned
            for (int i = _deformableMeshFilters.Count - 1; i >= 0; i--)
            {
                if (_deformableMeshFilters[i] != null)
                {
                    continue;
                }

                if (_meshInstances[i] != null)
                {
                    Destroy(_meshInstances[i]);
                }

                _deformableMeshFilters.RemoveAt(i);
                _originalMeshes.RemoveAt(i);
                _meshInstances.RemoveAt(i);
            }

            // Deform meshes
            foreach (MeshFilter deformableMeshFilter in _deformableMeshFilters)
            {
                if (!HasIgnoredTag(deformableMeshFilter.gameObject, deformationIgnoreTags))
                {
                    vehicleCollision.deformationQueue.Enqueue(deformableMeshFilter);
                }
            }

            _collisionEvents.Enqueue(vehicleCollision);

            return true;
        }


        private static bool HasIgnoredTag(GameObject target, List<string> ignoredTags)
        {
            if (target == null || ignoredTags == null)
            {
                return false;
            }

            // CompareTag throws when an inspector-authored string is not registered in TagManager. A direct
            // string comparison keeps a typo from aborting all collision processing.
            string targetTag = target.tag;
            for (int i = 0; i < ignoredTags.Count; i++)
            {
                string ignoredTag = ignoredTags[i];
                if (!string.IsNullOrEmpty(ignoredTag) && targetTag == ignoredTag)
                {
                    return true;
                }
            }

            return false;
        }


        /// <summary>
        /// Deforms a single mesh's vertices for the given collision event.
        /// </summary>
        /// <param name="collisionEvent">Queued collision driving the deformation.</param>
        /// <param name="deformableMeshFilter">Mesh filter whose instance mesh is deformed.</param>
        public void MeshDeform(VehicleCollision collisionEvent, MeshFilter deformableMeshFilter)
        {
            if (collisionEvent == null || collisionEvent.contacts == null || collisionEvent.contactCount == 0)
            {
                return;
            }

            Mesh mesh = deformableMeshFilter.mesh;
            if (mesh == null || !mesh.isReadable)
            {
                return;
            }

            // Read into reused buffers to avoid array allocations
            mesh.GetVertices(_vertexBuffer);
            mesh.GetNormals(_normalBuffer);
            int       vertexCount   = _vertexBuffer.Count;
            Transform meshTransform = deformableMeshFilter.transform;

            // Both deform paths index normals per vertex
            if (_normalBuffer.Count != vertexCount)
            {
                return;
            }

            bool meshModified = false;
            int  contactCount = collisionEvent.contactCount;

            float deceleration = collisionEvent.decelerationMagnitude * deformationStrength / 3000f;
            float threshold    = Mathf.Clamp(deceleration, 0.001f, deformationRadius);

            if (threshold <= 0.001f)
            {
                return;
            }

            Matrix4x4 worldToLocalMatrix = meshTransform.worldToLocalMatrix;
            float     sqrThreshold       = threshold * threshold;
            float     maxDeformation     = threshold * maxDeformationRatio;

            // The vehicle has moved since the impact. Impact-time world data is rigidly attached to
            // the body, so undo the pose it was captured in and re-apply the current one.
            Matrix4x4 impactToLocalMatrix = worldToLocalMatrix * transform.localToWorldMatrix *
                                            collisionEvent.vehicleWorldToLocalAtImpact;

            // Vehicle center in mesh-local space, the inward reference that is independent of mesh pivot
            Vector3 worldCenter = _rigidbody != null ? _rigidbody.worldCenterOfMass : transform.position;
            Vector3 localCenter = worldToLocalMatrix.MultiplyPoint3x4(worldCenter);

            // relativeVelocity points outward, negate for inward impact direction
            Vector3 worldImpactDirection = -collisionEvent.relativeVelocity.normalized;
            Vector3 baseLocalImpact      = impactToLocalMatrix.MultiplyVector(worldImpactDirection).normalized;

            // Weight each contact by proximity so the dent follows the contact shape
            if (multiContactProcessing && contactCount > 1)
            {
                if (_accumulatedDeform.Length < vertexCount)
                {
                    _accumulatedDeform = new Vector3[vertexCount];
                    _contactWeights    = new float[vertexCount];
                }
                else
                {
                    Array.Clear(_accumulatedDeform, 0, vertexCount);
                    Array.Clear(_contactWeights, 0, vertexCount);
                }

                for (int c = 0; c < contactCount; c++)
                {
                    ContactPoint contact             = collisionEvent.contacts[c];
                    Vector3      localCollisionPoint = impactToLocalMatrix.MultiplyPoint3x4(contact.point);

                    // Blend velocity direction with surface normal
                    Vector3 contactNormalLocal = impactToLocalMatrix.MultiplyVector(contact.normal).normalized;
                    Vector3 deformDirection = (baseLocalImpact * (1f - surfaceConformance) +
                                               contactNormalLocal * surfaceConformance).normalized;

                    // Force direction inward toward the vehicle center, independent of this mesh's pivot
                    Vector3 toCenter     = localCenter - localCollisionPoint;
                    Vector3 towardCenter = toCenter.sqrMagnitude > 1e-8f ? toCenter.normalized : baseLocalImpact;
                    if (Vector3.Dot(deformDirection, towardCenter) < 0f)
                    {
                        deformDirection = towardCenter;
                    }

                    for (int i = 0; i < vertexCount; i++)
                    {
                        Vector3 vertexPos = _vertexBuffer[i];
                        float   sqrDist   = (vertexPos - localCollisionPoint).sqrMagnitude;

                        if (sqrDist >= sqrThreshold)
                        {
                            continue;
                        }

                        Vector3 vertexNormal = _normalBuffer[i];
                        float   facing       = -Vector3.Dot(vertexNormal, deformDirection);

                        if (facing < surfaceAngleThreshold)
                        {
                            continue;
                        }

                        float distance       = Mathf.Sqrt(sqrDist);
                        float normalizedDist = distance / threshold;

                        // Non-linear falloff
                        float falloff         = CalculateFalloff(normalizedDist, falloffType) * threshold;
                        float alignmentFactor = Mathf.InverseLerp(surfaceAngleThreshold, 1f, facing);
                        if (alignmentFactor <= 0f)
                        {
                            continue;
                        }
                        float baseDeformation = falloff * alignmentFactor;

                        // Perlin noise breaks up uniform falloff; sampled in mesh space so a deferred
                        // deform lands on the same pattern wherever the vehicle has moved to
                        float noise = Mathf.PerlinNoise(
                            vertexPos.x * noiseScale + vertexPos.z * 0.5f,
                            vertexPos.y * noiseScale + vertexPos.x * 0.3f);
                        float noiseFactor = 1f + (noise * 2f - 1f) * noiseStrength;

                        float finalDeformation = Mathf.Min(baseDeformation * noiseFactor, maxDeformation);

                        // Weight by proximity to this contact
                        float weight = 1f / (1f + sqrDist);
                        _accumulatedDeform[i] += deformDirection * finalDeformation * weight;
                        _contactWeights[i]    += weight;
                    }
                }

                // Apply weighted deformations
                for (int i = 0; i < vertexCount; i++)
                {
                    if (_contactWeights[i] > 0.001f)
                    {
                        _vertexBuffer[i] += _accumulatedDeform[i] / _contactWeights[i];
                        meshModified = true;
                    }
                }
            }
            else
            {
                // Single contact or legacy mode. Accumulate from the unchanged source vertices and cap the
                // final per-vertex displacement once, rather than allowing every contact to consume the cap.
                if (_accumulatedDeform.Length < vertexCount)
                {
                    _accumulatedDeform = new Vector3[vertexCount];
                }
                else
                {
                    Array.Clear(_accumulatedDeform, 0, vertexCount);
                }

                for (int c = 0; c < contactCount; c++)
                {
                    ContactPoint contact             = collisionEvent.contacts[c];
                    Vector3      localCollisionPoint = impactToLocalMatrix.MultiplyPoint3x4(contact.point);

                    // Blend velocity direction with surface normal
                    Vector3 contactNormalLocal = impactToLocalMatrix.MultiplyVector(contact.normal).normalized;
                    Vector3 deformDirection = (baseLocalImpact * (1f - surfaceConformance) +
                                               contactNormalLocal * surfaceConformance).normalized;

                    // Force direction inward toward the vehicle center, independent of this mesh's pivot
                    Vector3 toCenter     = localCenter - localCollisionPoint;
                    Vector3 towardCenter = toCenter.sqrMagnitude > 1e-8f ? toCenter.normalized : baseLocalImpact;
                    if (Vector3.Dot(deformDirection, towardCenter) < 0f)
                    {
                        deformDirection = towardCenter;
                    }

                    for (int i = 0; i < vertexCount; i++)
                    {
                        Vector3 vertexPos = _vertexBuffer[i];
                        float   sqrDist   = (vertexPos - localCollisionPoint).sqrMagnitude;

                        if (sqrDist >= sqrThreshold)
                        {
                            continue;
                        }

                        Vector3 vertexNormal = _normalBuffer[i];
                        float   facing       = -Vector3.Dot(vertexNormal, deformDirection);

                        if (facing < surfaceAngleThreshold)
                        {
                            continue;
                        }

                        float distance       = Mathf.Sqrt(sqrDist);
                        float normalizedDist = distance / threshold;

                        // Non-linear falloff
                        float falloff         = CalculateFalloff(normalizedDist, falloffType) * threshold;
                        float alignmentFactor = Mathf.InverseLerp(surfaceAngleThreshold, 1f, facing);
                        if (alignmentFactor <= 0f)
                        {
                            continue;
                        }
                        float baseDeformation = falloff * alignmentFactor;

                        // Perlin noise breaks up uniform falloff; sampled in mesh space so a deferred
                        // deform lands on the same pattern wherever the vehicle has moved to
                        float noise = Mathf.PerlinNoise(
                            vertexPos.x * noiseScale + vertexPos.z * 0.5f,
                            vertexPos.y * noiseScale + vertexPos.x * 0.3f);
                        float noiseFactor = 1f + (noise * 2f - 1f) * noiseStrength;

                        float finalDeformation = Mathf.Min(baseDeformation * noiseFactor, maxDeformation);

                        _accumulatedDeform[i] += deformDirection * finalDeformation;
                    }
                }

                for (int i = 0; i < vertexCount; i++)
                {
                    Vector3 displacement = Vector3.ClampMagnitude(_accumulatedDeform[i], maxDeformation);
                    if (displacement.sqrMagnitude > 0f)
                    {
                        _vertexBuffer[i] += displacement;
                        meshModified = true;
                    }
                }
            }

            if (meshModified)
            {
                mesh.SetVertices(_vertexBuffer);
                mesh.RecalculateBounds();
                mesh.RecalculateNormals();
                mesh.RecalculateTangents();
            }
        }


        /// <summary>
        /// Returns meshes to their original states.
        /// </summary>
        public void Repair()
        {
            // Restore every owned instance; meshDeform only gates future collision work
            int n = _meshInstances.Count;
            for (int i = 0; i < n; i++)
            {
                if (_originalMeshes[i] != null && _meshInstances[i] != null)
                {
                    // Copy original geometry back into the instance
                    Mesh original = _originalMeshes[i];
                    Mesh instance = _meshInstances[i];

                    instance.vertices = original.vertices;
                    instance.normals  = original.normals;
                    instance.tangents = original.tangents;
                    instance.RecalculateBounds();
                }
            }

            if (_vehicleController != null)
            {
                // Raised by user code only, but Repair still owns clearing it
                _vehicleController.steering.damage = 0f;
                _vehicleController.brakes.damage   = 0f;
            }

            if (_vehicleController != null && _vehicleController.powertrain != null)
            {
                _vehicleController.powertrain.Repair();
                for (int i = 0; i < _vehicleController.powertrain.wheelCount; i++)
                {
                    WheelComponent wheel = _vehicleController.powertrain.wheels[i];
                    if (wheel != null && wheel.wheelController != null)
                    {
                        wheel.wheelController.damage = 0;
                    }
                }
            }

            damage = 0;

            // Drop in-flight deformation so repaired meshes are not re-dented
            _collisionEvents.Clear();
            lastCollision     = null;
            lastCollisionTime = -1f;
        }


        /// <summary>
        /// Calculates falloff value based on normalized distance using selected curve type.
        /// </summary>
        /// <param name="normalizedDistance">Distance from 0 (at contact) to 1 (at threshold edge)</param>
        /// <param name="type">Falloff curve type</param>
        /// <returns>Falloff multiplier from 0 to 1</returns>
        private float CalculateFalloff(float normalizedDistance, FalloffType type)
        {
            float t = 1f - normalizedDistance;
            return type switch
            {
                FalloffType.Linear => t,
                FalloffType.Smoothstep => t * t * (3f - 2f * t),
                FalloffType.Exponential => 1f - Mathf.Exp(-3f * t),
                _ => t
            };
        }


        /// <summary>
        /// Data from the most recent collision.
        /// </summary>
        public partial class VehicleCollision
        {
            /// <summary>
            /// Collision data for the collision event. Only valid during the collision frame;
            /// deferred deformation uses the snapshot fields below.
            /// </summary>
            public Collision collision;

            /// <summary>
            /// Contact points captured during the collision callback for deferred deformation.
            /// </summary>
            public List<ContactPoint> contacts = new();

            /// <summary>
            /// Number of captured contact points.
            /// </summary>
            public int contactCount;

            /// <summary>
            /// Relative velocity captured at the moment of impact.
            /// </summary>
            public Vector3 relativeVelocity;

            /// <summary>
            /// Vehicle world-to-local matrix at the moment of impact. Deferred deformation uses it to
            /// re-project the world-space contacts and relative velocity onto the vehicle's current pose.
            /// </summary>
            public Matrix4x4 vehicleWorldToLocalAtImpact = Matrix4x4.identity;

            /// <summary>
            /// Magnitude of the deceleration vector at the moment of impact.
            /// </summary>
            [Tooltip("Magnitude of the deceleration vector at the moment of impact.")]
            public float decelerationMagnitude;

            /// <summary>
            /// Queue of mesh filter components that are waiting for deformation.
            /// Some of the meshes might be queued for checking even if not deformed.
            /// </summary>
            [Tooltip(
                "Queue of mesh filter components that are waiting for deformation.\r\nSome of the meshes might be queued for checking even if not deformed.")]
            public Queue<MeshFilter> deformationQueue = new();
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Damage
{
    [CustomEditor(typeof(DamageHandler))]
    [CanEditMultipleObjects]
    public partial class DamageHandlerDrawer : VehiclePhysicsNUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            DamageHandler damageHandler = (DamageHandler)target;
            if (!damageHandler)
            {
                drawer.EndEditor();
                return false;
            }

            VehicleController vehicleController = damageHandler.GetComponent<VehicleController>();

            drawer.BeginSubsection("Collision");
            drawer.Field("decelerationThreshold");
            drawer.Field("collisionTimeout",      true, "s");
            drawer.ReorderableList("collisionIgnoreTags");
            drawer.EndSubsection();

            drawer.BeginSubsection("Damage");
            drawer.Field("damageIntensity");
            drawer.Field("visualOnly");
            if (Application.isPlaying && vehicleController)
            {
                drawer.Label($"Current Damage: {damageHandler.damage} ({damageHandler.damage * 100f}%)");
                drawer.Label($"Engine Damage: {vehicleController.powertrain.engine.Damage}");
                drawer.Label(
                    $"Transmission Damage: {vehicleController.powertrain.transmission.Damage}");

                for (int i = 0; i < vehicleController.powertrain.wheelCount; i++)
                {
                    WheelComponent wheelComponent = vehicleController.powertrain.wheels[i];
                    if (wheelComponent == null || !wheelComponent.wheelController)
                    {
                        drawer.Label($"Wheel {i}: No WheelController assigned");
                        continue;
                    }
                    drawer.Label(
                        $"Wheel {wheelComponent.wheelController.transform.name} Damage: {wheelComponent.wheelController.damage}");
                }
            }
            else
            {
                drawer.Info("Damage debug info available in play mode.");
            }

            drawer.EndSubsection();

            drawer.BeginSubsection("Mesh Deformation");
            if (drawer.Field("meshDeform").boolValue)
            {
                drawer.Field("deformationVerticesPerFrame");
                drawer.Field("deformationRadius", true, "m");
                drawer.Field("deformationStrength");
                drawer.Field("falloffType");
                drawer.Field("noiseScale");
                drawer.Field("noiseStrength");
                drawer.Field("multiContactProcessing");
                drawer.Field("surfaceConformance");
                drawer.Field("surfaceAngleThreshold");
                drawer.Field("maxDeformationRatio");
                drawer.ReorderableList("deformationIgnoreTags");
            }

            drawer.EndSubsection();

            drawer.BeginSubsection("Actions");
            if (drawer.Button("Repair"))
            {
                damageHandler.Repair();
            }

            drawer.EndSubsection();

            drawer.EndEditor(this);
            return true;
        }
    }
}

#endif
