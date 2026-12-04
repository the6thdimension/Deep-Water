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
    /// MonoBehaviour wrapper for the TrailerHitchModule.
    /// </summary>
    /// <remarks>
    /// Goes on a GameObject with a VehicleController. Awake builds the SphereCollider trigger that
    /// finds nearby trailers on a dedicated child of the attachment point.
    /// </remarks>
    [Serializable]
    [DisallowMultipleComponent]
    public partial class TrailerHitchModuleWrapper : ModuleWrapper
    {
        private const string ATTACHMENT_TRIGGER_NAME = "[NWH] Trailer Hitch Trigger";

        /// <summary>
        /// The wrapped TrailerHitchModule instance.
        /// </summary>
        public TrailerHitchModule module = new();

        private VehicleController _vehicleController;
        private TrailerHitchTriggerRelay _triggerRelay;
        private SphereCollider _triggerCollider;


        /// <summary>
        /// Initializes the trailer hitch module and creates the attachment trigger.
        /// </summary>
        /// <remarks>
        /// Runs in Awake so the trigger exists even when the VehicleController starts disabled.
        /// </remarks>
        private void Awake()
        {
            // Run some of the trailer initialization here since the trailer VehicleController
            // might be disabled and un-initialized at the time of attachment.
            _vehicleController = GetComponentInParent<VehicleController>();
            if (_vehicleController == null)
            {
                Debug.LogError($"No VehicleController attached to the TrailerHitchModule {name}");
                return;
            }

            if (module == null || module.attachmentPoint == null)
            {
                Debug.LogError($"{name}: TrailerHitchModule attachmentPoint is null.");
                return;
            }

            module.vehicleController = _vehicleController;
            EnsureAttachmentTrigger();
        }


        private void OnEnable()
        {
            if (module != null)
            {
                if (_vehicleController == null)
                {
                    _vehicleController = GetComponentInParent<VehicleController>();
                    module.vehicleController = _vehicleController;
                }

                EnsureAttachmentTrigger();
                module.SetAttachmentTriggerOwnerEnabled(true);
            }
        }


        private void OnDisable()
        {
            if (module != null)
            {
                module.SetAttachmentTriggerOwnerEnabled(false);
            }
        }


        private void OnDestroy()
        {
            if (module != null)
            {
                module.UnbindAttachmentTrigger(_triggerCollider);
            }

            ReleaseAttachmentTrigger();
        }


        private void ReleaseAttachmentTrigger()
        {
            if (_triggerCollider != null)
            {
                _triggerCollider.enabled = false;
            }

            if (_triggerRelay != null)
            {
                _triggerRelay.Bind(null);

                GameObject triggerObject = _triggerRelay.gameObject;
                if (Application.isPlaying)
                {
                    Destroy(triggerObject);
                }
                else
                {
                    DestroyImmediate(triggerObject);
                }
            }

            _triggerRelay    = null;
            _triggerCollider = null;
        }


        /// <summary>
        /// Creates and configures the package-owned hitch detector.
        /// </summary>
        /// <remarks>
        /// The detector is kept on a dedicated child so Unity does not route every trigger contact
        /// from the vehicle's compound Rigidbody through the hitch module. Existing colliders on the
        /// user-authored attachment point are deliberately left untouched.
        /// </remarks>
        private void EnsureAttachmentTrigger()
        {
            if (module == null || module.attachmentPoint == null)
            {
                if (module != null)
                {
                    module.UnbindAttachmentTrigger(_triggerCollider);
                }

                return;
            }

            if (module.attachmentLayer < 0 || module.attachmentLayer > 31)
            {
                Debug.LogError($"{name}: TrailerHitchModule attachmentLayer must be between 0 and 31.");
                module.UnbindAttachmentTrigger(_triggerCollider);
                return;
            }

            if (module.attachmentTriggerRadius <= 0f)
            {
                Debug.LogError($"{name}: TrailerHitchModule attachmentTriggerRadius must be greater than zero.");
                module.UnbindAttachmentTrigger(_triggerCollider);
                return;
            }

            if (_triggerRelay != null && _triggerRelay.transform.parent != module.attachmentPoint)
            {
                ReleaseAttachmentTrigger();
            }

            if (_triggerRelay == null)
            {
                _triggerRelay = FindOwnedTrigger(module.attachmentPoint);
            }

            if (_triggerRelay == null)
            {
                GameObject triggerObject = new GameObject(ATTACHMENT_TRIGGER_NAME);
                triggerObject.transform.SetParent(module.attachmentPoint, false);
                _triggerRelay = triggerObject.AddComponent<TrailerHitchTriggerRelay>();
            }

            Transform triggerTransform = _triggerRelay.transform;
            triggerTransform.SetParent(module.attachmentPoint, false);
            triggerTransform.localPosition = Vector3.zero;
            triggerTransform.localRotation = Quaternion.identity;
            triggerTransform.localScale    = Vector3.one;
            triggerTransform.gameObject.layer = module.attachmentLayer;
            _triggerRelay.Bind(this);

            _triggerCollider = _triggerRelay.GetComponent<SphereCollider>();
            if (_triggerCollider == null)
            {
                _triggerCollider = _triggerRelay.gameObject.AddComponent<SphereCollider>();
            }

            // Configure every time. The collider belongs to this wrapper, so no customer-authored
            // collider is repurposed or has its layer changed.
            _triggerCollider.enabled               = false;
            _triggerCollider.center                = Vector3.zero;
            _triggerCollider.radius                = module.attachmentTriggerRadius;
            _triggerCollider.isTrigger             = true;
            _triggerCollider.layerOverridePriority = 0;
            _triggerCollider.includeLayers         = 0;
            _triggerCollider.excludeLayers         = 0;

            module.BindAttachmentTrigger(_triggerCollider, isActiveAndEnabled);
        }


        private TrailerHitchTriggerRelay FindOwnedTrigger(Transform attachmentPoint)
        {
            TrailerHitchTriggerRelay[] relays =
                attachmentPoint.GetComponentsInChildren<TrailerHitchTriggerRelay>(true);

            for (int i = 0; i < relays.Length; i++)
            {
                TrailerHitchTriggerRelay relay = relays[i];
                if (relay.Owner == this)
                {
                    return relay;
                }
            }

            return null;
        }


        /// <summary>
        /// Draws visual indicators for the hitch attachment point in the Scene view.
        /// </summary>
        private void OnDrawGizmos()
        {
            if (module == null || module.attachmentPoint == null) return;

            Gizmos.DrawSphere(module.attachmentPoint.position, 0.1f);

            #if UNITY_EDITOR
            Handles.Label(module.attachmentPoint.position, "Trailer Hitch");
            #endif
        }


        /// <summary>
        /// Gets the wrapped module as a VehicleComponent.
        /// </summary>
        /// <returns>The TrailerHitchModule instance cast to VehicleComponent</returns>
        public override VehicleComponent GetModule()
        {
            return module;
        }


        /// <summary>
        /// Handles an enter event from the package-owned attachment-point relay.
        /// </summary>
        /// <param name="other">The collider that entered the trigger</param>
        /// <remarks>
        /// This method intentionally is not named OnTriggerEnter. Keeping Unity's trigger callback
        /// off the Rigidbody root prevents unrelated compound-collider contacts from reaching it.
        /// </remarks>
        internal void HandleTriggerEnter(Collider other)
        {
            if (isActiveAndEnabled && module != null && module.IsActive)
            {
                module.OnTriggerEnter(other);
            }
        }


        /// <summary>
        /// Handles an exit event from the package-owned attachment-point relay.
        /// </summary>
        /// <param name="other">The collider that exited the trigger</param>
        internal void HandleTriggerExit(Collider other)
        {
            if (isActiveAndEnabled && module != null && module.IsActive)
            {
                module.OnTriggerExit(other);
            }
        }


        /// <summary>
        /// Binary-compatibility callback retained for integrations compiled against earlier releases.
        /// </summary>
        /// <remarks>
        /// This is intentionally a no-op. Runtime contacts are handled only by the package-owned
        /// child relay, preventing unrelated compound-collider contacts from reaching the hitch.
        /// </remarks>
        [Obsolete("Trailer trigger contacts are forwarded by the package-owned hitch relay. Remove manual OnTriggerEnter calls.")]
        public void OnTriggerEnter(Collider other)
        {
        }


        /// <summary>
        /// Binary-compatibility callback retained for integrations compiled against earlier releases.
        /// </summary>
        /// <remarks>
        /// This is intentionally a no-op. The child relay uses Enter/Exit only and therefore avoids
        /// recurring per-fixed-step managed trigger work.
        /// </remarks>
        [Obsolete("Trailer trigger contacts are forwarded by the package-owned hitch relay. Remove manual OnTriggerStay calls.")]
        public void OnTriggerStay(Collider other)
        {
        }


        /// <summary>
        /// Binary-compatibility callback retained for integrations compiled against earlier releases.
        /// </summary>
        /// <remarks>
        /// This is intentionally a no-op. Runtime contacts are handled only by the package-owned
        /// child relay, preventing unrelated compound-collider contacts from reaching the hitch.
        /// </remarks>
        [Obsolete("Trailer trigger contacts are forwarded by the package-owned hitch relay. Remove manual OnTriggerExit calls.")]
        public void OnTriggerExit(Collider other)
        {
        }


        /// <summary>
        /// Handles joint break events when the connection force exceeds the break threshold.
        /// </summary>
        /// <param name="breakForce">The force that caused the joint to break</param>
        private void OnJointBreak(float breakForce)
        {
            if (Debug.isDebugBuild)
            {
                Debug.Log("TrailerHitch: Joint broke with force: " + breakForce);
            }

            // The message fires for every joint on this GameObject and does not say which one went.
            // A surviving hitch joint means the break was not ours; a real break leaves it destroyed,
            // and anything missed here is picked up by the module poll on the next step.
            if (module == null || module.HasJoint)
            {
                return;
            }

            module.DetachTrailer(_vehicleController);
        }


        /// <summary>
        /// Sets the wrapped module from a VehicleComponent reference.
        /// </summary>
        /// <param name="module">The VehicleComponent to wrap, must be a TrailerHitchModule instance</param>
        /// <remarks>
        /// Rebinds the attachment trigger to the new module. Only touches the trigger in play mode.
        /// </remarks>
        public override void SetModule(VehicleComponent module)
        {
            if (this.module != null)
            {
                this.module.UnbindAttachmentTrigger(_triggerCollider);
            }

            this.module = module as TrailerHitchModule;

            if (!Application.isPlaying)
            {
                return;
            }

            if (this.module == null)
            {
                ReleaseAttachmentTrigger();
                return;
            }

            if (this.module.attachmentPoint == null)
            {
                ReleaseAttachmentTrigger();
                return;
            }

            if (_vehicleController == null)
            {
                _vehicleController = GetComponentInParent<VehicleController>();
            }

            this.module.vehicleController = _vehicleController;
            EnsureAttachmentTrigger();
        }
    }
}
