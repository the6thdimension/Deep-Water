// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules.Trailer
{
    /// <summary>
    /// MonoBehaviour wrapper for the TrailerModule. Goes on a GameObject that has a
    /// VehicleController, and owns the SphereCollider trigger it builds at the attachment point
    /// in Awake(); TrailerHitchModule detects a coupling through that trigger.
    /// </summary>
    [Serializable]
    [DisallowMultipleComponent]
    public partial class TrailerModuleWrapper : ModuleWrapper
    {
        private const string ATTACHMENT_TRIGGER_NAME = "[NWH] Trailer Coupler Trigger";

        /// <summary>
        /// The wrapped TrailerModule instance. Holds the trailer config and attachment state.
        /// </summary>
        public TrailerModule module = new();

        private VehicleController _vehicleController;
        private TrailerCouplerMarker _couplerMarker;
        private SphereCollider _triggerCollider;


        /// <summary>
        /// Builds the coupler trigger at the attachment point, using the radius and layer from the
        /// module. That layer has to match what TrailerHitchModule scans for.
        /// </summary>
        private void Awake()
        {
            // Part of the trailer init happens here: the trailer VehicleController is often
            // disabled and un-initialized at the time of attachment.
            _vehicleController = GetComponentInParent<VehicleController>();
            if (_vehicleController == null)
            {
                Debug.LogError($"No VehicleController attached to the TrailerModule {name}");
                return;
            }

            if (module == null || module.attachmentPoint == null)
            {
                Debug.LogError($"{name}: TrailerModule attachmentPoint is null.");
                return;
            }

            module.vehicleController = _vehicleController;
            EnsureCouplerTrigger();
        }


        private void OnEnable()
        {
            if (module == null)
            {
                return;
            }

            if (_vehicleController == null)
            {
                _vehicleController = GetComponentInParent<VehicleController>();
                module.vehicleController = _vehicleController;
            }

            EnsureCouplerTrigger();
        }


        private void OnDisable()
        {
            if (_triggerCollider != null)
            {
                _triggerCollider.enabled = false;
            }
        }


        private void Update()
        {
            // The trailer VehicleController is disabled when its tractor is disabled, but this
            // wrapper keeps running. A destroyed tractor must release the trailer rather than
            // leave it permanently marked as attached to a dead owner.
            if (module != null && module.attached &&
                (module.trailerHitch == null || module.trailerHitch.vehicleController == null))
            {
                module.OnDetach();
            }
        }


        private void OnDestroy()
        {
            if (module != null)
            {
                module.UnsubscribeFromTractor();
            }

            ReleaseCouplerTrigger();
        }


        private void ReleaseCouplerTrigger()
        {
            if (_triggerCollider != null)
            {
                _triggerCollider.enabled = false;
            }

            if (_couplerMarker != null)
            {
                _couplerMarker.Bind(null);

                GameObject triggerObject = _couplerMarker.gameObject;
                if (Application.isPlaying)
                {
                    Destroy(triggerObject);
                }
                else
                {
                    DestroyImmediate(triggerObject);
                }
            }

            _couplerMarker   = null;
            _triggerCollider = null;
        }


        /// <summary>
        /// Creates and configures the package-owned trailer coupler trigger.
        /// </summary>
        /// <remarks>
        /// The coupler stays enabled when the trailer VehicleController is disabled so a parked,
        /// initially inactive trailer can still be discovered and attached. Existing colliders on
        /// the user-authored attachment point are left unchanged.
        /// </remarks>
        private void EnsureCouplerTrigger()
        {
            if (module == null || module.attachmentPoint == null)
            {
                if (_triggerCollider != null)
                {
                    _triggerCollider.enabled = false;
                }

                return;
            }

            if (module.attachmentLayer < 0 || module.attachmentLayer > 31)
            {
                Debug.LogError($"{name}: TrailerModule attachmentLayer must be between 0 and 31.");
                if (_triggerCollider != null)
                {
                    _triggerCollider.enabled = false;
                }
                return;
            }

            if (module.attachmentTriggerRadius <= 0f)
            {
                Debug.LogError($"{name}: TrailerModule attachmentTriggerRadius must be greater than zero.");
                if (_triggerCollider != null)
                {
                    _triggerCollider.enabled = false;
                }
                return;
            }

            if (_couplerMarker != null && _couplerMarker.transform.parent != module.attachmentPoint)
            {
                ReleaseCouplerTrigger();
            }

            if (_couplerMarker == null)
            {
                _couplerMarker = FindOwnedCoupler(module.attachmentPoint);
            }

            if (_couplerMarker == null)
            {
                GameObject triggerObject = new GameObject(ATTACHMENT_TRIGGER_NAME);
                triggerObject.transform.SetParent(module.attachmentPoint, false);
                _couplerMarker = triggerObject.AddComponent<TrailerCouplerMarker>();
            }

            Transform triggerTransform = _couplerMarker.transform;
            triggerTransform.SetParent(module.attachmentPoint, false);
            triggerTransform.localPosition = Vector3.zero;
            triggerTransform.localRotation = Quaternion.identity;
            triggerTransform.localScale    = Vector3.one;
            triggerTransform.gameObject.layer = module.attachmentLayer;
            _couplerMarker.Bind(this);

            _triggerCollider = _couplerMarker.GetComponent<SphereCollider>();
            if (_triggerCollider == null)
            {
                _triggerCollider = _couplerMarker.gameObject.AddComponent<SphereCollider>();
            }

            _triggerCollider.center                = Vector3.zero;
            _triggerCollider.radius                = module.attachmentTriggerRadius;
            _triggerCollider.isTrigger             = true;
            _triggerCollider.layerOverridePriority = 0;
            _triggerCollider.includeLayers         = 0;
            _triggerCollider.excludeLayers         = 0;
            _triggerCollider.enabled               = isActiveAndEnabled;
        }


        private TrailerCouplerMarker FindOwnedCoupler(Transform attachmentPoint)
        {
            TrailerCouplerMarker[] markers =
                attachmentPoint.GetComponentsInChildren<TrailerCouplerMarker>(true);

            for (int i = 0; i < markers.Length; i++)
            {
                TrailerCouplerMarker marker = markers[i];
                if (marker.Owner == this)
                {
                    return marker;
                }
            }

            return null;
        }


        /// <summary>
        /// Marks the trailer attachment point in the Scene view with a sphere and a label.
        /// </summary>
        public void OnDrawGizmos()
        {
            if (module == null || module.attachmentPoint == null) return;

            Gizmos.DrawSphere(module.attachmentPoint.position, 0.1f);

            #if UNITY_EDITOR
            Handles.Label(module.attachmentPoint.position, "Trailer Attachment Point");
            #endif
        }


        /// <summary>
        /// Gets the wrapped module as a VehicleComponent.
        /// </summary>
        /// <returns>The TrailerModule instance cast to VehicleComponent</returns>
        public override VehicleComponent GetModule()
        {
            return module;
        }


        /// <summary>
        /// Sets the wrapped module from a VehicleComponent reference.
        /// </summary>
        /// <param name="module">The VehicleComponent to wrap, must be a TrailerModule instance</param>
        /// <remarks>
        /// In play mode the old coupler trigger is torn down and rebuilt against the new module.
        /// </remarks>
        public override void SetModule(VehicleComponent module)
        {
            if (Application.isPlaying && _triggerCollider != null)
            {
                _triggerCollider.enabled = false;
            }

            this.module = module as TrailerModule;

            if (!Application.isPlaying)
            {
                return;
            }

            if (this.module == null)
            {
                ReleaseCouplerTrigger();
                return;
            }

            if (this.module.attachmentPoint == null)
            {
                ReleaseCouplerTrigger();
                return;
            }

            if (_vehicleController == null)
            {
                _vehicleController = GetComponentInParent<VehicleController>();
            }

            this.module.vehicleController = _vehicleController;
            EnsureCouplerTrigger();
        }
    }
}
