// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using NWH.Common.Utility;
using NWH.Common.Vehicles;
using UnityEngine;
using Object = UnityEngine.Object;
#if UNITY_EDITOR
using NWH.NUI;
using UnityEditor;
#endif

#endregion

namespace NWH.Common.CoM
{
    /// <summary>
    /// Calculates center of mass and inertia from attached mass affectors and updates Rigidbody properties.
    /// Affectors include fuel tanks, cargo loads, and passengers.
    /// </summary>
    /// <seealso cref="IMassAffector"/>
    /// <seealso cref="MassAffector"/>
    /// <seealso cref="NWH.Common.Vehicles.Vehicle"/>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-1000)]
    [RequireComponent(typeof(Rigidbody))]
    public class VariableCenterOfMass : MonoBehaviour
    {
        /// <summary>
        /// Objects attached or part of the vehicle affecting its center of mass and inertia.
        /// </summary>
        [NonSerialized]
        public IMassAffector[] affectors;

        /// <summary>
        /// Base mass of the object, without IMassAffectors.
        /// </summary>
        [Tooltip("Base mass of the object, without IMassAffectors.")]
        public float baseMass = 1400f;

        /// <summary>
        /// Center of mass of the object. Auto calculated. To adjust center of mass use centerOfMassOffset.
        /// </summary>
        [Tooltip(
            "Center of mass of the rigidbody. Needs to be readjusted when new colliders are added.")]
        public Vector3 centerOfMass = Vector3.zero;

        /// <summary>
        /// Combined center of mass, including the Rigidbody and any IMassAffectors.
        /// </summary>
        public Vector3 combinedCenterOfMass = Vector3.zero;

        /// <summary>
        /// Total inertia tensor. Includes Rigidbody and IMassAffectors.
        /// </summary>
        public Vector3 combinedInertiaTensor;

        /// <summary>
        /// Total mass of the object with masses of IMassAffectors counted in.
        /// </summary>
        [Tooltip("Total mass of the object with masses of IMassAffectors counted in.")]
        public float combinedMass = 1400f;

        /// <summary>
        /// Object dimensions in [m]. X - width, Y - height, Z - length.
        /// Wrong dimensions give a wrong inertia.
        /// </summary>
        [Tooltip(
            "Object dimensions in [m]. X - width, Y - height, Z - length.\r\nIt is important to set the correct dimensions or otherwise inertia might be calculated incorrectly.")]
        public Vector3 dimensions = new(1.8f, 1.6f, 4.6f);

        /// <summary>
        /// Diagonal inertia tensor of the base body about its own center of mass, in body axes [kg m2].
        /// Due to the uniform density of the rigidbodies, versus the very non-uniform density of a vehicle, inertia can feel
        /// off.
        /// Use this to adjust inertia tensor values.
        /// </summary>
        /// <remarks>
        /// The tensor is treated as diagonal in body axes, so inertiaTensorRotation is written as identity.
        /// </remarks>
        [Tooltip(
            "    Diagonal inertia tensor of the base body about its own center of mass, in body axes [kg m2].\r\n    Due to the unform density of the rigidbodies, versus the very non-uniform density of a vehicle, inertia can feel\r\n    off.\r\n    Use this to adjust inertia tensor values.\r\n    Treated as diagonal in body axes, so inertiaTensorRotation is set to identity.")]
        public Vector3 inertiaTensor = new(1000f, 1000f, 1000f);

        /// <summary>
        /// When enabled the Unity-calculated center of mass will be used.
        /// </summary>
        [Tooltip(
            "When enabled the Unity-calculated center of mass will be used.")]
        public bool useDefaultCenterOfMass = true;

        /// <summary>
        /// When true inertia settings will be ignored and default Rigidbody inertia tensor will be used.
        /// </summary>
        [Tooltip("When true inertia settings will be ignored and default Rigidbody inertia tensor will be used.")]
        public bool useDefaultInertia = true;

        /// <summary>
        /// Should the default Rigidbody mass be used?
        /// </summary>
        public bool useDefaultMass = true;

        /// <summary>
        /// If true, the script will search for any IMassAffectors attached as a child (recursively)
        /// of this script and use them when calculating mass, center of mass and inertia tensor.
        /// </summary>
        public bool useMassAffectors;

        /// <summary>
        /// When true, properties will be recalculated in the next FixedUpdate.
        /// Call MarkDirty() when mass affectors change to trigger update.
        /// </summary>
        [Tooltip("When true, properties will be recalculated in the next FixedUpdate. Automatically managed.")]
        public bool isDirty = true;

        private Rigidbody _rigidbody;
        private float     _prevAffectorMass;
        private Vector3   _prevCenterOfMass;
        private Vector3   _prevInertiaTensor;
        private float     _prevBaseMass;
        private bool      _inertiaClampWarned;


        private void Initialize()
        {
            _rigidbody = GetComponent<Rigidbody>();

            if (useDefaultMass)
            {
                baseMass = _rigidbody.mass;
            }

            if (useDefaultInertia)
            {
                _rigidbody.ResetInertiaTensor();
                inertiaTensor = _rigidbody.inertiaTensor;
            }

            if (useDefaultCenterOfMass)
            {
                _rigidbody.ResetCenterOfMass();
                centerOfMass = _rigidbody.centerOfMass;
            }

            affectors = GetMassAffectors();

            if (useMassAffectors && useDefaultMass)
            {
                Debug.LogWarning(
                    $"{name}: useMassAffectors is on together with useDefaultMass, so affector mass never reaches the "
                  + "Rigidbody and any non-default center of mass or inertia is weighted over more mass than the "
                  + "Rigidbody carries. Turn useDefaultMass off.", this);
            }

            UpdateAllProperties();
            _prevAffectorMass = CalculateMass() - baseMass;
            CacheAuthoredValues();
        }


        private void CacheAuthoredValues()
        {
            _prevCenterOfMass  = centerOfMass;
            _prevInertiaTensor = inertiaTensor;
            _prevBaseMass      = baseMass;
        }


        private void Awake()
        {
            Initialize();
        }


        private void FixedUpdate()
        {
            if (useMassAffectors)
            {
                // Affectors vary their mass without notifying, so watch the sum as a fallback for a missing MarkDirty().
                float affectorMass = CalculateMass() - baseMass;
                if (Mathf.Abs(affectorMass - _prevAffectorMass) > Vehicle.KINDA_SMALL_NUMBER)
                {
                    _prevAffectorMass = affectorMass;
                    isDirty           = true;
                }
            }

            // Scripts write centerOfMass/inertiaTensor/baseMass directly and do not always call
            // MarkDirty(), so the authored values are watched the same way affector mass is.
            if (centerOfMass != _prevCenterOfMass || inertiaTensor != _prevInertiaTensor ||
                !Mathf.Approximately(baseMass, _prevBaseMass))
            {
                isDirty = true;
            }

            if (isDirty)
            {
                UpdateAllProperties();
                isDirty = false;
                CacheAuthoredValues();
            }
        }


        /// <summary>
        /// Mark properties as needing recalculation.
        /// Call this when mass affectors change (fuel consumption, cargo loading, etc.).
        /// </summary>
        public void MarkDirty()
        {
            isDirty = true;
        }


        private void OnDrawGizmos()
        {
            #if UNITY_EDITOR
            // Read-only; recalculation runs in OnValidate / the inspector, not on every gizmo redraw.
            Gizmos.color = Color.yellow;
            Rigidbody rb       = _rigidbody != null ? _rigidbody : GetComponent<Rigidbody>();
            Vector3   localCoM = useDefaultCenterOfMass && rb != null ? rb.centerOfMass : centerOfMass;
            Vector3   worldCoM = transform.TransformPoint(localCoM);
            Gizmos.DrawSphere(worldCoM, 0.03f);
            Handles.Label(worldCoM, "CoM");

            // Mass Affectors
            Gizmos.color = Color.cyan;

            if (affectors == null)
            {
                return;
            }

            for (int i = 0; i < affectors.Length; i++)
            {
                if (affectors[i] == null)
                {
                    continue;
                }

                Gizmos.DrawSphere(affectors[i].GetTransform().position, 0.05f);
            }

            // Dimensions
            if (!useDefaultInertia)
            {
                Transform t           = transform;
                Vector3   fwdOffset   = t.forward * dimensions.z * 0.5f;
                Vector3   rightOffset = t.right * dimensions.x * 0.5f;
                Vector3   upOffset    = t.up * dimensions.y * 0.5f;

                Gizmos.color = Color.blue;
                Gizmos.DrawLine(worldCoM + fwdOffset, worldCoM - fwdOffset);
                Gizmos.color = Color.red;
                Gizmos.DrawLine(worldCoM + rightOffset, worldCoM - rightOffset);
                Gizmos.color = Color.green;
                Gizmos.DrawLine(worldCoM + upOffset, worldCoM - upOffset);
            }
            #endif
        }


        private void OnValidate()
        {
            _rigidbody = GetComponent<Rigidbody>();
            affectors  = GetMassAffectors();
            isDirty    = true;
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                UpdateAllProperties();
            }
#endif
        }


        /// <summary>
        /// Recalculates all Rigidbody properties (mass, center of mass, and inertia) based on current settings and affectors.
        /// Called automatically when isDirty flag is set.
        /// </summary>
        public void UpdateAllProperties()
        {
            if (_rigidbody == null)
            {
                _rigidbody = GetComponent<Rigidbody>();
            }

            // The combined* fields always mirror what the Rigidbody carries, including on the useDefault branches.
            if (useDefaultMass)
            {
                combinedMass = _rigidbody.mass;
            }
            else
            {
                UpdateMass();
            }

            if (useDefaultCenterOfMass)
            {
                _rigidbody.ResetCenterOfMass();
                combinedCenterOfMass = _rigidbody.centerOfMass;
            }
            else
            {
                UpdateCoM();
            }

            // Must stay after the CoM block: UpdateInertia measures its parallel-axis distances from combinedCenterOfMass.
            if (useDefaultInertia)
            {
                _rigidbody.ResetInertiaTensor();
                combinedInertiaTensor = _rigidbody.inertiaTensor;
            }
            else
            {
                UpdateInertia();
            }
        }


        /// <summary>
        /// Calculates and applies the total mass to the Rigidbody.
        /// Includes mass from affectors if useMassAffectors is enabled.
        /// </summary>
        public void UpdateMass()
        {
            if (useMassAffectors)
            {
                combinedMass = CalculateMass();
            }
            else
            {
                combinedMass = baseMass;
            }

            _rigidbody.mass = combinedMass;
        }


        /// <summary>
        /// Calculates and applies the CoM to the Rigidbody.
        /// </summary>
        public void UpdateCoM()
        {
            if (useMassAffectors)
            {
                combinedCenterOfMass = centerOfMass + CalculateRelativeCenterOfMassOffset();
            }
            else
            {
                combinedCenterOfMass = centerOfMass;
            }

            // Never let a non-finite value reach PhysX; it corrupts the body pose for the rest of the session.
            if (!IsFinite(combinedCenterOfMass))
            {
                combinedCenterOfMass = centerOfMass;
            }

            _rigidbody.centerOfMass = combinedCenterOfMass;
        }


        /// <summary>
        /// Calculates and applies the inertia tensor to the Rigidbody.
        /// Expects combinedCenterOfMass to be current, which UpdateAllProperties() guarantees.
        /// </summary>
        public void UpdateInertia()
        {
            if (useMassAffectors)
            {
                combinedInertiaTensor = inertiaTensor + CalculateCompositeInertiaTensorOffset(combinedCenterOfMass);
            }
            else
            {
                combinedInertiaTensor = inertiaTensor;
            }

            // Rigidbody rejects non-positive components, so clamp instead of skipping the write - otherwise the
            // inspector value and the physics value diverge with nothing to connect them.
            bool clamped = false;
            for (int i = 0; i < 3; i++)
            {
                if (!(combinedInertiaTensor[i] > Vehicle.SMALL_NUMBER))
                {
                    combinedInertiaTensor[i] = Vehicle.SMALL_NUMBER;
                    clamped                  = true;
                }
            }

            if (clamped && !_inertiaClampWarned)
            {
                _inertiaClampWarned = true;
                Debug.LogWarning(
                    $"{name}: inertia tensor had a non-positive or non-finite component and was clamped to "
                  + $"{Vehicle.SMALL_NUMBER}. Check inertiaTensor and dimensions.", this);
            }

            _rigidbody.inertiaTensor         = combinedInertiaTensor;
            _rigidbody.inertiaTensorRotation = Quaternion.identity;
        }


        /// <summary>
        /// Compatibility overload for the pre-14.2 API. The argument was never used.
        /// </summary>
        /// <param name="applyUnchanged">Ignored. Retained only for source and binary upgrade compatibility.</param>
        [Obsolete("applyUnchanged was never used. Call UpdateInertia() instead.")]
        public void UpdateInertia(bool applyUnchanged)
        {
            UpdateInertia();
        }


        /// <summary>
        /// Updates list of IMassAffectors attached to this object.
        /// Call after IMassAffector has been added or removed from the object.
        /// </summary>
        public IMassAffector[] GetMassAffectors()
        {
            affectors = GetComponentsInChildren<IMassAffector>(true);
            return affectors;
        }


        /// <summary>
        /// Calculates the mass of the Rigidbody and attached mass affectors.
        /// </summary>
        public float CalculateMass()
        {
            float massSum = baseMass;

            if (affectors == null)
            {
                return massSum;
            }

            foreach (IMassAffector affector in affectors)
            {
                if (affector == null || affector.GetTransform() == null)
                {
                    continue;
                }

                if (affector.GetTransform().gameObject.activeInHierarchy)
                {
                    massSum += affector.GetMass();
                }
            }

            return massSum;
        }


        /// <summary>
        /// Offset from centerOfMass to the mass-weighted combined center of mass, in local coordinates.
        /// </summary>
        public Vector3 CalculateRelativeCenterOfMassOffset()
        {
            if (!useMassAffectors || affectors == null)
            {
                return Vector3.zero;
            }

            // Composite centroid (m_base*r_base + sum m_i*r_i) / (m_base + sum m_i), returned relative to r_base.
            Vector3 weightedSum = centerOfMass * baseMass;
            float   massSum     = baseMass;

            for (int i = 0; i < affectors.Length; i++)
            {
                if (affectors[i] == null || affectors[i].GetTransform() == null)
                {
                    continue;
                }

                if (!affectors[i].GetTransform().gameObject.activeInHierarchy)
                {
                    continue;
                }

                float mass = affectors[i].GetMass();
                weightedSum += transform.InverseTransformPoint(affectors[i].GetWorldCenterOfMass()) * mass;
                massSum     += mass;
            }

            if (massSum < Vehicle.SMALL_NUMBER)
            {
                return Vector3.zero;
            }

            return weightedSum / massSum - centerOfMass;
        }


        /// <summary>
        /// Parallel-axis inertia added by the mass affectors, plus the base body's own term once the affectors
        /// have moved the center of mass off centerOfMass.
        /// </summary>
        /// <param name="centerOfMassLocal">Combined center of mass in local coordinates. All distances are measured from it.</param>
        public Vector3 CalculateCompositeInertiaTensorOffset(Vector3 centerOfMassLocal)
        {
            // inertiaTensor is given about centerOfMass, so shifting the composite CoM adds m*d^2 for the base body too.
            Vector3 inertiaSum = PerpendicularSquares(centerOfMass - centerOfMassLocal) * baseMass;

            if (affectors == null)
            {
                return inertiaSum;
            }

            for (int i = 0; i < affectors.Length; i++)
            {
                IMassAffector affector = affectors[i];
                if (affector == null || affector.GetTransform() == null)
                {
                    continue;
                }

                if (affector.GetTransform().gameObject.activeInHierarchy)
                {
                    Vector3 d = transform.InverseTransformPoint(affector.GetWorldCenterOfMass()) - centerOfMassLocal;
                    inertiaSum += PerpendicularSquares(d) * affector.GetMass();
                }
            }

            return inertiaSum;
        }


        /// <summary>
        /// Returns the legacy pre-14.2 affector inertia value. The <paramref name="dimensions"/> argument was never
        /// used and the legacy calculation squares mass as well as distance; this method is retained so existing
        /// callers do not silently receive the new composite-inertia semantics.
        /// </summary>
        /// <param name="dimensions">Ignored, as in the legacy implementation.</param>
        /// <returns>The legacy mass-affector inertia offset.</returns>
        [Obsolete("This method preserves the legacy pre-14.2 calculation. Use " +
                  "CalculateCompositeInertiaTensorOffset(combinedCenterOfMassLocal) for the physically correct " +
                  "parallel-axis calculation.")]
        public Vector3 CalculateInertiaTensorOffset(Vector3 dimensions)
        {
            Vector3 affectorInertiaSum = Vector3.zero;

            if (affectors == null)
            {
                return affectorInertiaSum;
            }

            for (int i = 0; i < affectors.Length; i++)
            {
                IMassAffector affector = affectors[i];
                if (affector == null || affector.GetTransform() == null)
                {
                    continue;
                }

                if (affector.GetTransform().gameObject.activeInHierarchy)
                {
                    float   mass             = affector.GetMass();
                    Vector3 affectorLocalPos = transform.InverseTransformPoint(affector.GetTransform().position);
                    float   x = Vector3.ProjectOnPlane(affectorLocalPos, Vector3.right).magnitude * mass;
                    float   y = Vector3.ProjectOnPlane(affectorLocalPos, Vector3.up).magnitude * mass;
                    float   z = Vector3.ProjectOnPlane(affectorLocalPos, Vector3.forward).magnitude * mass;
                    affectorInertiaSum.x += x * x;
                    affectorInertiaSum.y += y * y;
                    affectorInertiaSum.z += z * z;
                }
            }

            return affectorInertiaSum;
        }


        // Squared perpendicular distances to the local X, Y and Z axes, in that order.
        private static Vector3 PerpendicularSquares(Vector3 d)
        {
            return new Vector3(d.y * d.y + d.z * d.z,
                               d.x * d.x + d.z * d.z,
                               d.x * d.x + d.y * d.y);
        }


        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
                && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        }


        /// <summary>
        /// Calculates inertia tensor for a cuboid with given dimensions and mass.
        /// Uses parallel axis theorem for rectangular prism approximation.
        /// </summary>
        /// <param name="dimensions">Object dimensions in meters (width, height, length)</param>
        /// <param name="mass">Total mass in kilograms</param>
        /// <returns>Inertia tensor components (Ix, Iy, Iz) in kg⋅m²</returns>
        public static Vector3 CalculateInertia(Vector3 dimensions, float mass)
        {
            float c  = 1f / 12f * mass;
            float Ix = c * (dimensions.y * dimensions.y + dimensions.z * dimensions.z);
            float Iy = c * (dimensions.x * dimensions.x + dimensions.z * dimensions.z);
            float Iz = c * (dimensions.y * dimensions.y + dimensions.x * dimensions.x);

            return new Vector3(Ix, Iy, Iz);
        }


        private void Reset()
        {
            _rigidbody = GetComponent<Rigidbody>();
            Bounds bounds = gameObject.FindBoundsIncludeChildren();
            dimensions = new Vector3(bounds.extents.x * 2f, bounds.extents.y * 2f, bounds.extents.z * 2f);
            if (dimensions.x < Vehicle.SMALL_NUMBER)
            {
                dimensions.x = Vehicle.SMALL_NUMBER;
            }

            if (dimensions.y < Vehicle.SMALL_NUMBER)
            {
                dimensions.y = Vehicle.SMALL_NUMBER;
            }

            if (dimensions.z < Vehicle.SMALL_NUMBER)
            {
                dimensions.z = Vehicle.SMALL_NUMBER;
            }

            centerOfMass  = _rigidbody.centerOfMass;
            baseMass      = _rigidbody.mass;
            combinedMass  = baseMass;
            inertiaTensor = _rigidbody.inertiaTensor;
        }


        /// <summary>
        /// Gets the combined center of mass position in world space coordinates.
        /// </summary>
        /// <returns>World space position of the center of mass</returns>
        public Vector3 GetWorldCenterOfMass()
        {
            return transform.TransformPoint(combinedCenterOfMass);
        }
    }
}

#if UNITY_EDITOR
namespace NWH.Common.CoM
{
    [CustomEditor(typeof(VariableCenterOfMass))]
    public class VariableCenterOfMassEditor : NUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            VariableCenterOfMass vcom = (VariableCenterOfMass)target;
            if (vcom == null)
            {
                drawer.EndEditor();
                return false;
            }

            Rigidbody parentRigidbody = vcom.gameObject.GetComponentInParent<Rigidbody>(true);
            if (parentRigidbody == null)
            {
                drawer.EndEditor();
                return false;
            }

            if (!Application.isPlaying)
            {
                foreach (Object o in targets)
                {
                    VariableCenterOfMass t = (VariableCenterOfMass)o;
                    t.affectors = t.GetMassAffectors();
                    t.UpdateAllProperties();
                }
            }

            drawer.BeginSubsection("Mass Affectors");
            if (drawer.Field("useMassAffectors").boolValue)
            {
                if (vcom.affectors != null)
                {
                    if (!Application.isPlaying)
                    {
                        vcom.affectors = vcom.GetMassAffectors();
                    }

                    for (int i = 0; i < vcom.affectors.Length; i++)
                    {
                        IMassAffector affector = vcom.affectors[i];
                        if (affector == null || affector.GetTransform() == null)
                        {
                            continue;
                        }

                        string positionStr = i == 0 ? "(this)" : $"Position = {affector.GetTransform().localPosition}";
                        drawer.Label(
                            $"{affector.GetTransform().name}  |  Mass = {affector.GetMass()}  |  {positionStr}");
                    }
                }
            }

            drawer.EndSubsection();

            drawer.BeginSubsection("Mass");
            if (!drawer.Field("useDefaultMass").boolValue)
            {
                drawer.Field("baseMass", true, "kg");

                if (vcom.useMassAffectors)
                {
                    drawer.Field("combinedMass", false, "kg");
                }
            }

            drawer.EndSubsection();

            drawer.BeginSubsection("Center Of Mass");
            if (!drawer.Field("useDefaultCenterOfMass").boolValue)
            {
                drawer.Field("centerOfMass");

                if (vcom.useMassAffectors)
                {
                    drawer.Field("combinedCenterOfMass", false);
                }
            }

            drawer.EndSubsection();

            drawer.BeginSubsection("Inertia");
            if (!drawer.Field("useDefaultInertia").boolValue)
            {
                drawer.Field("inertiaTensor", true, "kg m2");
                if (vcom.useMassAffectors)
                {
                    drawer.Field("combinedInertiaTensor", false, "kg m2");
                }

                drawer.BeginSubsection("Calculate Inertia From Dimensions");
                {
                    drawer.Field("dimensions", true, "m");
                    if (drawer.Button("Calculate"))
                    {
                        vcom.inertiaTensor =
                            VariableCenterOfMass.CalculateInertia(vcom.dimensions, parentRigidbody.mass);
                        EditorUtility.SetDirty(vcom);
                    }
                }
            }

            drawer.EndSubsection();

            drawer.EndEditor(this);
            return true;
        }
    }
}
#endif
