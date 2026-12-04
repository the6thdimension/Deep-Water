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
using NWH.Common.Vehicles;
using NWH.VehiclePhysics2.Input;
using NWH.WheelController3D;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Serialization;
using Object = UnityEngine.Object;

#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules.Trailer
{
    /// <summary>
    /// Determines which trailer to disconnect when multiple trailers are attached in a chain.
    /// </summary>
    public enum TrailerDisconnectMode
    {
        /// <summary>Disconnect the trailer directly attached to this hitch.</summary>
        Closest,
        /// <summary>Walk the chain and disconnect the last non-dolly trailer.</summary>
        Furthest
    }

    /// <summary>
    /// Tow hitch for vehicles pulling a TrailerModule. Builds the physics joint between the two
    /// vehicles at their attachment points and syncs the trailer's input and lights.
    /// </summary>
    /// <remarks>
    /// A SphereCollider trigger is created at the attachment point on initialization. Once a
    /// TrailerModule coupler is inside it, the attach/detach input (default 'T') connects the
    /// trailer and both attachment points are aligned. One-shot overlap queries run on enable and
    /// on attach input, so couplers already overlapping or spawned at runtime are picked up
    /// without a public rescan call.
    /// </remarks>
    /// <seealso cref="TrailerModule"/>
    /// <seealso cref="ModuleManager"/>
    /// <seealso cref="VehicleController"/>
    [Serializable]
    public partial class TrailerHitchModule : VehicleComponent
    {
        /// <summary>
        /// True while the physics joint is connected. Also true on a trailer that has a tractor
        /// attached to it.
        /// </summary>
        [Tooltip(
            "True if object is trailer and is attached to a towing vehicle and also true if towing vehicle and has trailer\r\nattached.")]
        public bool attached;

        /// <summary>
        /// TrailerModule of the attached trailer, null when nothing is attached. Its
        /// vehicleController is the way through to the trailer itself.
        /// </summary>
        [NonSerialized]
        [Tooltip("A trailer that is attached to this trailer hitch")]
        public TrailerModule attachedTrailerModule;

        /// <summary>
        /// Layer the attachment trigger scans. TrailerModule attachment points have to be on the
        /// same layer, and a layer of its own keeps unrelated colliders out.
        /// </summary>
        [Tooltip("The physics layer of the SphereCollider used to detect if the trailer module is in range.")]
        public int attachmentLayer;

        /// <summary>
        /// Coupling point on the vehicle, at the ball hitch. The trailer's attachment point is
        /// moved onto it and the joint is created there. Must be a child of the GameObject that
        /// carries this module.
        /// </summary>
        [Tooltip(
            "If the vehicle is a trailer, this is the object placed at the point at which it will connect to the towing vehicle." +
            " If the vehicle is towing, this is the object placed at point at which trailer will be coneected.")]
        public Transform attachmentPoint;

        /// <summary>
        /// Radius of the detection trigger at the attachment point. Larger is easier to hitch but
        /// starts accepting badly aligned trailers. 0.2 to 0.3 is tight, 0.4 to 0.5 normal,
        /// 0.6 to 1.0 very forgiving.
        /// </summary>
        [Tooltip("The radius of the SphereCollider used to detect if the trailer module is in range.")]
        public float attachmentTriggerRadius = 0.4f;

        /// <summary>
        /// Connects a trailer that is already inside the trigger radius when the module enables,
        /// with no input needed. For scenes that start with the rig hitched up.
        /// </summary>
        [FormerlySerializedAs("attachOnPlay")]
        [Tooltip("If a trailer is in range when the scene is started it will be attached.")]
        public bool attachOnEnable;

        /// <summary>
        /// Force at which the joint breaks and the trailer detaches. Mathf.Infinity never breaks.
        /// 10000 to 50000 is light duty, 50000 to 200000 standard, 200000 to 500000 heavy duty.
        /// </summary>
        [Tooltip("Breaking force of the generated joint.")]
        public float breakForce = Mathf.Infinity;

        /// <summary>
        /// Moment at which the joint breaks, in Nm. Only reachable through locked angular DOFs, so
        /// it does nothing on a ball coupling where all three angular axes are free.
        /// Mathf.Infinity never breaks.
        /// </summary>
        [Tooltip("Breaking torque of the generated joint, in Nm. Only reachable through locked angular DOFs.")]
        public float breakTorque = Mathf.Infinity;

        /// <summary>
        /// Allows the trailer to be detached again. False makes the coupling permanent, though
        /// exceeding breakForce still breaks it.
        /// </summary>
        [Tooltip("Can the trailer be detached once it is attached?")]
        public bool detachable = true;

        /// <summary>
        /// Engine power multiplier while running solo. A truck geared for a full load spins its
        /// wheels on binary throttle without one. 1.0 is full power, 0.7 to 0.9 a mild cut,
        /// 0.5 to 0.7 a heavy one.
        /// </summary>
        [Tooltip(
            "Power reduction that will be applied when vehicle has no trailer to avoid wheel spin when controlled with a binary controller.")]
        public float noTrailerPowerCoefficient = 1f;

        /// <summary>
        /// Fired once a trailer is attached.
        /// </summary>
        public UnityEvent onTrailerAttach = new();

        /// <summary>
        /// Fired once a trailer is detached.
        /// </summary>
        public UnityEvent onTrailerDetach = new();

        /// <summary>
        /// True while an available TrailerModule attachment point sits inside the trigger zone, for
        /// showing an attach prompt. Recomputed from the in-range candidates every FixedUpdate.
        /// </summary>
        [Tooltip("Is trailer's attachment point close enough to be attached to the towing vehicle?")]
        public bool trailerInRange;

        /// <summary>
        /// Restricts the coupling to yaw only, for articulated buses and logging rigs where the
        /// trailer must not roll relative to the tractor. False gives a ball joint free on all
        /// three angular axes.
        /// </summary>
        [Tooltip("Use for articulated buses and equipment where roll rotation should be prevented.")]
        public bool useHingeJoint;

        /// <summary>
        /// Determines disconnect behavior for multi-trailer chains.
        /// </summary>
        [Tooltip("Closest: Disconnect trailer attached to this hitch. Furthest: Disconnect last trailer in chain.")]
        public TrailerDisconnectMode disconnectMode = TrailerDisconnectMode.Closest;

        [NonSerialized]
        private ConfigurableJoint _configurableJoint;

        // Unity's OnJointBreak carries only the force, so the wrapper needs this to tell the hitch
        // joint's break apart from any other joint breaking on the same GameObject.
        internal bool HasJoint
        {
            get { return _configurableJoint != null; }
        }

        private bool _attachOnEnablePending;

        private bool _refreshCandidatesPending;

        private WheelControllerGroup _rigidbodyGroup;

        [NonSerialized]
        private List<Collider> _trailersInRange = new List<Collider>();

        [NonSerialized]
        private SphereCollider _attachmentTriggerCollider;

        [NonSerialized]
        private bool _attachmentTriggerOwnerEnabled;


        protected override void VC_Initialize()
        {
            base.VC_Initialize();

            attachedTrailerModule = null;
            attached              = false;
            ClearDetectionState();
        }


        public override void VC_FixedUpdate(float DeltaTime)
        {
            base.VC_FixedUpdate(DeltaTime);

            if (IsAttachmentTriggerActive)
            {
                PruneTrailersInRange();

                if (_refreshCandidatesPending)
                {
                    _refreshCandidatesPending = false;
                    RefreshTrailersInRange();
                }

                trailerInRange = HasAvailableTrailerInRange();

                if (_attachOnEnablePending)
                {
                    _attachOnEnablePending = false;
                    AttachTrailerInRangeOnEnable();
                }
            }
            else
            {
                ClearDetectionState();
            }

            if (vehicleController.input.TrailerAttachDetach && !attached)
            {
                if (IsAttachmentTriggerActive)
                {
                    // A bounded query on the attach command guarantees nearest selection even if an
                    // Enter event was missed. It replaces per-step OnTriggerStay without steady work.
                    RefreshTrailersInRange();
                }

                // Attach trailer - always connect the nearest one.
                TrailerModuleWrapper trailerModuleWrapper = GetNearestTrailer();
                if (trailerModuleWrapper != null)
                {
                    AttachTrailer(trailerModuleWrapper);
                }

                vehicleController.input.TrailerAttachDetach = false;
            }
            // Detach trailer - based on disconnectMode
            else if (attached && vehicleController.input.TrailerAttachDetach)
            {
                if (disconnectMode == TrailerDisconnectMode.Closest)
                {
                    DetachTrailer(vehicleController);
                }
                else
                {
                    DetachFurthestTrailer();
                }

                vehicleController.input.TrailerAttachDetach = false;
            }

            PropagateInputStates();

            // The joint lives on this GameObject and survives the trailer, so a trailer destroyed
            // while hitched leaves it constraining against a dead body. A broken joint is destroyed
            // by Unity but OnJointBreak sometimes does not fire:
            // https://forum.unity.com/threads/hinge-joints-not-destroying.973767/
            if (attached && (_configurableJoint == null
                             || _configurableJoint.connectedBody == null
                             || attachedTrailerModule == null
                             || attachedTrailerModule.vehicleController == null))
            {
                DetachTrailerInternal(vehicleController);
            }

            if (!trailerInRange)
            {
                vehicleController.input.TrailerAttachDetach = false;
            }
        }


        /// <summary>
        /// Attaches the nearest candidate found by the enable-time overlap refresh.
        /// </summary>
        /// <remarks>
        /// The candidate refresh runs first in the same FixedUpdate, so attach-on-enable does not
        /// depend on Unity delivering an Enter callback for an already-overlapping coupler.
        /// </remarks>
        private void AttachTrailerInRangeOnEnable()
        {
            if (attached || attachmentPoint == null)
            {
                return;
            }

            TrailerModuleWrapper nearest = GetNearestTrailer();
            if (nearest != null)
            {
                AttachTrailer(nearest);
            }
        }


        /// <summary>
        /// Refreshes nearby trailer candidates without relying on continuous trigger callbacks.
        /// </summary>
        private void RefreshTrailersInRange()
        {
            _trailersInRange.Clear();

            if (!IsAttachmentTriggerActive
                || attachmentPoint == null
                || attachmentLayer < 0
                || attachmentLayer > 31
                || attachmentTriggerRadius <= 0f)
            {
                trailerInRange = false;
                return;
            }

            float worldRadius = GetWorldSphereRadius(attachmentPoint, attachmentTriggerRadius);
            Collider[] overlaps = Physics.OverlapSphere(attachmentPoint.position, worldRadius,
                                                        1 << attachmentLayer, QueryTriggerInteraction.Collide);
            for (int i = 0; i < overlaps.Length; i++)
            {
                Collider overlap = overlaps[i];
                if (IsTrailerCoupler(overlap) && !_trailersInRange.Contains(overlap))
                {
                    _trailersInRange.Add(overlap);
                }
            }

            trailerInRange = HasAvailableTrailerInRange();
        }


        /// <summary>
        /// True when the collider is the package-owned coupler for another TrailerModule.
        /// </summary>
        private bool IsTrailerCoupler(Collider other)
        {
            TrailerModuleWrapper wrapper = GetTrailerWrapper(other);
            return wrapper != null && CouplersAreInRange(wrapper);
        }


        private TrailerModuleWrapper GetTrailerWrapper(Collider other)
        {
            if (other == null || other.gameObject.layer != attachmentLayer)
            {
                return null;
            }

            if (!other.TryGetComponent(out TrailerCouplerMarker marker))
            {
                return null;
            }

            TrailerModuleWrapper wrapper = marker.Owner;
            if (wrapper == null
                || wrapper.module == null
                || wrapper.module.attachmentPoint == null
                || marker.transform.parent != wrapper.module.attachmentPoint)
            {
                return null;
            }

            if (wrapper.module.vehicleController == vehicleController)
            {
                return null;
            }

            return wrapper;
        }


        private void PruneTrailersInRange()
        {
            for (int i = _trailersInRange.Count - 1; i >= 0; i--)
            {
                Collider candidate = _trailersInRange[i];
                TrailerModuleWrapper wrapper = GetTrailerWrapper(candidate);
                if (candidate == null
                    || !candidate.enabled
                    || !candidate.gameObject.activeInHierarchy
                    || wrapper == null
                    || !CouplersAreInRange(wrapper))
                {
                    _trailersInRange.RemoveAt(i);
                }
            }
        }


        private bool CouplersAreInRange(TrailerModuleWrapper wrapper)
        {
            if (wrapper == null
                || wrapper.module == null
                || wrapper.module.attachmentPoint == null
                || attachmentPoint == null
                || attachmentTriggerRadius <= 0f
                || wrapper.module.attachmentTriggerRadius <= 0f)
            {
                return false;
            }

            float range = GetWorldSphereRadius(attachmentPoint, attachmentTriggerRadius)
                          + GetWorldSphereRadius(wrapper.module.attachmentPoint,
                                                 wrapper.module.attachmentTriggerRadius);
            return (attachmentPoint.position - wrapper.module.attachmentPoint.position).sqrMagnitude <= range * range;
        }


        private bool HasAvailableTrailerInRange()
        {
            for (int i = 0; i < _trailersInRange.Count; i++)
            {
                TrailerModuleWrapper wrapper = GetTrailerWrapper(_trailersInRange[i]);
                if (wrapper != null && !wrapper.module.attached && CouplersAreInRange(wrapper))
                {
                    return true;
                }
            }

            return false;
        }


        private static float GetWorldSphereRadius(Transform sphereTransform, float localRadius)
        {
            Vector3 scale = sphereTransform.lossyScale;
            float maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            return localRadius * maxScale;
        }


        /// <summary>
        /// Called when a collider enters the attachment trigger zone.
        /// </summary>
        /// <param name="other">The collider that entered the trigger</param>
        public virtual void OnTriggerEnter(Collider other)
        {
            if (IsAttachmentTriggerActive && IsTrailerCoupler(other) && !_trailersInRange.Contains(other))
            {
                _trailersInRange.Add(other);
            }
        }


        /// <summary>
        /// Called while a collider remains in the attachment trigger zone.
        /// </summary>
        /// <param name="other">The collider within the trigger</param>
        /// <remarks>
        /// Retained for source compatibility with subclasses. The package-owned relay deliberately
        /// does not forward OnTriggerStay; missed enters are recovered with one-shot overlap queries.
        /// </remarks>
        public virtual void OnTriggerStay(Collider other)
        {
            if (IsAttachmentTriggerActive && IsTrailerCoupler(other) && !_trailersInRange.Contains(other))
            {
                _trailersInRange.Add(other);
            }
        }


        /// <summary>
        /// Called when a collider exits the attachment trigger zone.
        /// </summary>
        /// <param name="other">The collider that exited the trigger</param>
        public virtual void OnTriggerExit(Collider other)
        {
            if (IsAttachmentTriggerActive && other != null)
            {
                _trailersInRange.Remove(other);
            }
        }


        private bool IsAttachmentTriggerActive
        {
            get
            {
                return _attachmentTriggerOwnerEnabled
                       && IsActive
                       && _attachmentTriggerCollider != null
                       && _attachmentTriggerCollider.enabled;
            }
        }


        /// <summary>
        /// Binds the runtime detector created by TrailerHitchModuleWrapper.
        /// </summary>
        internal void BindAttachmentTrigger(SphereCollider triggerCollider, bool ownerEnabled)
        {
            if (_attachmentTriggerCollider != null && _attachmentTriggerCollider != triggerCollider)
            {
                _attachmentTriggerCollider.enabled = false;
            }

            _attachmentTriggerCollider    = triggerCollider;
            _attachmentTriggerOwnerEnabled = ownerEnabled;
            ApplyAttachmentTriggerState();
        }


        internal void UnbindAttachmentTrigger(SphereCollider triggerCollider)
        {
            if (_attachmentTriggerCollider != triggerCollider)
            {
                return;
            }

            if (_attachmentTriggerCollider != null)
            {
                _attachmentTriggerCollider.enabled = false;
            }

            _attachmentTriggerCollider     = null;
            _attachmentTriggerOwnerEnabled = false;
            ClearDetectionState();
        }


        /// <summary>
        /// Tracks whether the MonoBehaviour wrapper that owns the detector is active.
        /// </summary>
        /// <remarks>
        /// Disabling a MonoBehaviour alone does not stop Unity trigger dispatch. The actual collider
        /// is disabled here so an inactive hitch creates no physics pairs or managed callbacks.
        /// </remarks>
        internal void SetAttachmentTriggerOwnerEnabled(bool ownerEnabled)
        {
            _attachmentTriggerOwnerEnabled = ownerEnabled;
            ApplyAttachmentTriggerState();
        }


        private void ApplyAttachmentTriggerState()
        {
            bool shouldEnable = _attachmentTriggerOwnerEnabled && IsActive && _attachmentTriggerCollider != null;
            bool wasEnabled   = _attachmentTriggerCollider != null && _attachmentTriggerCollider.enabled;

            if (_attachmentTriggerCollider != null)
            {
                _attachmentTriggerCollider.enabled = shouldEnable;
            }

            if (!shouldEnable)
            {
                ClearDetectionState();
                return;
            }

            if (!wasEnabled)
            {
                _refreshCandidatesPending = true;
                _attachOnEnablePending     = attachOnEnable;
            }
        }


        internal void ClearDetectionState()
        {
            if (_trailersInRange == null)
            {
                _trailersInRange = new List<Collider>();
            }
            else
            {
                _trailersInRange.Clear();
            }

            trailerInRange           = false;
            _refreshCandidatesPending = false;
            _attachOnEnablePending     = false;
        }


        public override void VC_Update(float DeltaTime)
        {
            base.VC_Update(DeltaTime);

            if (attachedTrailerModule != null && attachedTrailerModule.vehicleController != null)
            {
                PropagateInputStates();
                attachedTrailerModule.vehicleController.effectsManager.lightsManager.SetStateFromInt(
                    vehicleController.effectsManager.lightsManager.GetIntState()
                );
            }
        }


        /// <summary>
        /// Pushes the driver inputs a towed unit consumes onto the attached trailer.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Field-wise rather than a whole-struct copy: the momentary command flags (attach/detach,
        /// shift, engine start/stop, cruise, flip over) would otherwise re-fire on every unit of a
        /// road train, which defeats disconnectMode and leaks shifts past synchronizeGearShifts.
        /// Light toggles are left alone too - lightsManager mirrors the resolved state directly.
        /// </para>
        /// <para>
        /// Runs from both VC_Update and VC_FixedUpdate. The two VehicleControllers share
        /// DefaultExecutionOrder(90) with no tie-break, so the physics consumers must not depend on
        /// which one's Update ran last.
        /// </para>
        /// </remarks>
        private void PropagateInputStates()
        {
            if (attachedTrailerModule == null || attachedTrailerModule.vehicleController == null)
            {
                return;
            }

            VehicleInputHandler trailerInput = attachedTrailerModule.vehicleController.input;

            // The towed side re-derives inputSwapped* from its own flag and gear in its VC_Update,
            // so mirroring the tractor's resolved swap is what keeps the two from disagreeing about
            // which pedal is the brake while reversing. IsInputSwapped already folds in the tractor's
            // gear, so the trailer stays unswapped whenever the tractor is, whatever gear it holds.
            trailerInput.swapInputInReverse = vehicleController.input.IsInputSwapped;

            VehicleInputStates src = vehicleController.input.states;
            VehicleInputStates dst = trailerInput.states;

            dst.steering                = src.steering;
            dst.steeringRaw             = src.steeringRaw;
            dst.throttle                = src.throttle;
            dst.throttleRaw             = src.throttleRaw;
            dst.inputSwappedThrottle    = src.inputSwappedThrottle;
            dst.inputSwappedThrottleRaw = src.inputSwappedThrottleRaw;
            dst.brakes                  = src.brakes;
            dst.brakesRaw               = src.brakesRaw;
            dst.inputSwappedBrakes      = src.inputSwappedBrakes;
            dst.inputSwappedBrakesRaw   = src.inputSwappedBrakesRaw;
            dst.clutch                  = src.clutch;
            dst.clutchRaw               = src.clutchRaw;
            dst.handbrake               = src.handbrake;
            dst.handbrakeRaw            = src.handbrakeRaw;
            dst.horn                    = src.horn;
            dst.boost                   = src.boost;

            dst.trailerAttachDetach = false;
            dst.shiftUp             = false;
            dst.shiftDown           = false;
            dst.shiftInto           = VehicleInputStates.NO_SHIFT;
            dst.engineStartStop     = false;
            dst.cruiseControl       = false;
            dst.flipOver            = false;

            trailerInput.states = dst;
        }


        public override bool VC_Enable(bool calledByParent)
        {
            bool enabled = base.VC_Enable(calledByParent);
            ApplyAttachmentTriggerState();

            if (enabled)
            {
                vehicleController.powertrain.engine.powerModifiers.Add(NoTrailerPowerModifier);

                // Forward static friction breaks to the attached trailer
                _rigidbodyGroup = WheelControllerManager.Instance?.GetGroup(vehicleController.vehicleRigidbody);
                if (_rigidbodyGroup != null)
                {
                    _rigidbodyGroup.OnStaticFrictionBroke += PropagateStaticFrictionBreak;
                }

                return true;
            }

            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            bool disabled = base.VC_Disable(calledByParent);
            ApplyAttachmentTriggerState();

            if (disabled)
            {
                vehicleController.powertrain.engine.powerModifiers.Remove(NoTrailerPowerModifier);

                // Unsubscribe from static friction break event
                if (_rigidbodyGroup != null)
                {
                    _rigidbodyGroup.OnStaticFrictionBroke -= PropagateStaticFrictionBreak;
                    _rigidbodyGroup = null;
                }

                return true;
            }

            return false;
        }


        /// <summary>
        /// Power modifier function that reduces power when no trailer is attached.
        /// </summary>
        /// <param name="DeltaTime">Physics time step in seconds</param>
        /// <returns>Power coefficient to apply to engine output</returns>
        public float NoTrailerPowerModifier(float DeltaTime)
        {
            if (attached)
            {
                return 1f;
            }

            return noTrailerPowerCoefficient;
        }


        /// <summary>
        /// Propagates static friction break from the towing vehicle to the attached trailer.
        /// Called automatically when the towing vehicle's wheels break static friction.
        /// </summary>
        private void PropagateStaticFrictionBreak()
        {
            if (attached && attachedTrailerModule != null && attachedTrailerModule.vehicleController != null)
            {
                attachedTrailerModule.vehicleController.BreakStaticFriction();
            }
        }


        /// <summary>
        /// Finds the nearest unattached trailer whose coupler is within coupling range.
        /// </summary>
        /// <remarks>
        /// Ranking alone accepts a candidate metres away when it is the only one, so the two coupler
        /// spheres are required to overlap. A vehicle carrying both modules is skipped so a road
        /// train unit cannot hitch to itself.
        /// </remarks>
        private TrailerModuleWrapper GetNearestTrailer()
        {
            if (_trailersInRange.Count == 0 || attachmentPoint == null)
            {
                return null;
            }

            PruneTrailersInRange();

            TrailerModuleWrapper nearest = null;
            float nearestDistance = float.MaxValue;
            Vector3 hitchPos = attachmentPoint.position;

            for (int i = 0; i < _trailersInRange.Count; i++)
            {
                Collider collider = _trailersInRange[i];
                if (collider == null) continue;

                TrailerModuleWrapper wrapper = GetTrailerWrapper(collider);
                if (wrapper == null || wrapper.module == null || wrapper.module.attached) continue;

                if (wrapper.module.vehicleController == vehicleController) continue;

                Transform trailerAttachPoint = wrapper.module.attachmentPoint;
                if (trailerAttachPoint == null) continue;

                float distance = Vector3.Distance(hitchPos, trailerAttachPoint.position);
                if (!CouplersAreInRange(wrapper)) continue;

                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearest = wrapper;
                }
            }

            return nearest;
        }


        /// <summary>
        /// Attaches a trailer to this hitch.
        /// </summary>
        /// <param name="trailerWrapper">The wrapper component of the trailer to attach</param>
        /// <remarks>
        /// Repositions the trailer so the attachment points align, then builds a ConfigurableJoint
        /// configured from useHingeJoint. Input states and lighting are synced and onTrailerAttach
        /// is fired afterwards.
        /// </remarks>
        public void AttachTrailer(TrailerModuleWrapper trailerWrapper)
        {
            if (trailerWrapper == null || attachmentPoint == null)
            {
                Debug.LogWarning("Trying to attach a trailer without a trailer wrapper or a hitch attachment point.");
                return;
            }

            TrailerModule targetTrailerModule = trailerWrapper.module;
            if (targetTrailerModule == null || targetTrailerModule.attachmentPoint == null)
            {
                Debug.LogWarning("Trying to attach a null trailer.");
                return;
            }

            VehicleController trailerVC = trailerWrapper.GetComponentInParent<VehicleController>();
            if (trailerVC == null)
            {
                Debug.LogWarning("Trailer has no VehicleController on it or its parents.");
                return;
            }

            if (trailerVC == vehicleController)
            {
                Debug.LogWarning("A vehicle cannot attach its own TrailerModule.");
                return;
            }

            if (attached || _configurableJoint != null || attachedTrailerModule != null)
            {
                Debug.LogWarning("This hitch already has a trailer attached. Detach it before attaching another one.");
                return;
            }

            if (targetTrailerModule.attached || targetTrailerModule.trailerHitch != null)
            {
                Debug.LogWarning("The requested trailer is already attached to another hitch.");
                return;
            }

            // Wake up the trailer. Runs Awake on the trailer VehicleController if it shipped disabled,
            // so vehicleTransform and vehicleRigidbody are only valid from here on.
            trailerVC.enabled = true;

            Rigidbody trailerRb = trailerVC.vehicleRigidbody;
            Rigidbody tractorRb = vehicleController.vehicleRigidbody;
            if (trailerRb == null || tractorRb == null)
            {
                Debug.LogWarning("Trailer or towing vehicle has no Rigidbody.");
                return;
            }

            // A locked angular DOF holds whatever relative rotation exists when connectedBody is
            // assigned, so level the trailer to the hitch first and keep only its heading. Rotating
            // moves the coupler, hence before the translation below.
            if (useHingeJoint)
            {
                Vector3 hitchUp = vehicleController.vehicleTransform.up;
                Vector3 trailerForward = Vector3.ProjectOnPlane(trailerVC.vehicleTransform.forward, hitchUp);
                if (trailerForward.sqrMagnitude > Vehicle.SMALL_NUMBER)
                {
                    trailerVC.vehicleTransform.rotation = Quaternion.LookRotation(trailerForward, hitchUp);
                }
            }

            // Bring the couplers together, then push the pose into the physics scene. autoSyncTransforms
            // is off, so without the sync the joint would be built against the pre-teleport pose.
            Vector3 couplingOffset = attachmentPoint.position - targetTrailerModule.attachmentPoint.position;
            trailerVC.vehicleTransform.position += couplingOffset;
            trailerRb.position = trailerVC.vehicleTransform.position;
            trailerRb.rotation = trailerVC.vehicleTransform.rotation;
            Physics.SyncTransforms();

            // Match the trailer to the tractor's rigid motion at the coupling point, otherwise the
            // three locked linear DOFs have to kill the whole relative velocity in one step. The
            // cross term converts the coupling-point velocity to a centre-of-mass velocity; dropping
            // it leaves a residual of |w| * |coupling - CoM| m/s, ~1.5 m/s on the shipped semi at a
            // 0.5 rad/s yaw rate.
            Vector3 couplingPosition = attachmentPoint.position;
            Vector3 tractorAngularVelocity = tractorRb.angularVelocity;
            trailerRb.angularVelocity = tractorAngularVelocity;
            trailerRb.linearVelocity = tractorRb.GetPointVelocity(couplingPosition)
                                       - Vector3.Cross(tractorAngularVelocity,
                                                       couplingPosition - trailerRb.worldCenterOfMass);

            // Add new joint
            _configurableJoint = vehicleController.gameObject.AddComponent<ConfigurableJoint>();

            // Configure the joint
            _configurableJoint.anchor =
                vehicleController.transform.InverseTransformPoint(targetTrailerModule.attachmentPoint.position);
            _configurableJoint.xMotion = ConfigurableJointMotion.Locked;
            _configurableJoint.yMotion = ConfigurableJointMotion.Locked;
            _configurableJoint.zMotion = ConfigurableJointMotion.Locked;
            _configurableJoint.angularXMotion = useHingeJoint ? ConfigurableJointMotion.Locked : ConfigurableJointMotion.Free;
            _configurableJoint.angularYMotion = ConfigurableJointMotion.Free;
            _configurableJoint.angularZMotion = useHingeJoint ? ConfigurableJointMotion.Locked : ConfigurableJointMotion.Free;
            _configurableJoint.enableCollision = true;
            _configurableJoint.breakForce      = breakForce;
            _configurableJoint.breakTorque     = breakTorque;
            _configurableJoint.connectedBody   = trailerRb;

            // Coupling state is complete before anything observes it: a listener reading
            // attachedTrailerModule or tuning the fresh joint sees both.
            attachedTrailerModule                       = targetTrailerModule;
            attached                                    = true;
            vehicleController.input.TrailerAttachDetach = false;
            targetTrailerModule.OnAttach(this);
            onTrailerAttach.Invoke();
        }


        /// <summary>
        /// Detaches the currently attached trailer.
        /// </summary>
        /// <param name="vc">The vehicle controller of the towing vehicle</param>
        /// <remarks>
        /// Destroys the joint and cleans up both the hitch and the trailer module, then fires
        /// onTrailerDetach. Refused unless detachable is set.
        /// </remarks>
        public void DetachTrailer(VehicleController vc)
        {
            if (!detachable)
            {
                return;
            }

            DetachTrailerInternal(vc);
        }


        /// <summary>
        /// Detach cleanup that ignores the detachable policy.
        /// Used when the joint is already gone and the state has to be restored regardless.
        /// </summary>
        /// <param name="vc">The vehicle controller of the towing vehicle</param>
        /// <remarks>
        /// The joint sits on the towing vehicle and outlives the trailer, so the teardown runs
        /// before any check on the trailer side. TrailerModule is a plain managed object and never
        /// compares equal to null once the trailer is destroyed - only its vehicleController does,
        /// through Unity's operator - which is why the towed-side call is guarded separately.
        /// </remarks>
        private void DetachTrailerInternal(VehicleController vc)
        {
            if (!attached && _configurableJoint == null && attachedTrailerModule == null)
            {
                return;
            }

            attached = false;

            if (_configurableJoint != null)
            {
                Object.Destroy(_configurableJoint);
            }
            _configurableJoint = null;

            TrailerModule detachedModule = attachedTrailerModule;
            attachedTrailerModule = null;

            if (detachedModule != null)
            {
                // Removing these listeners does not touch the possibly destroyed trailer GameObject.
                // Do it even when the trailer controller is already Unity-null.
                detachedModule.UnsubscribeFromTractor();
                if (detachedModule.vehicleController != null)
                {
                    detachedModule.OnDetach();
                }
            }

            if (vc != null)
            {
                vc.input.TrailerAttachDetach = false;
            }

            if (IsAttachmentTriggerActive)
            {
                // The couplers can still overlap after detaching, so no new Enter event is guaranteed.
                _refreshCandidatesPending = true;
            }

            onTrailerDetach.Invoke();
        }


        /// <summary>
        /// Gets all trailers in the chain, optionally excluding dollies.
        /// </summary>
        /// <param name="includeDollies">If false, trailers with non-detachable hitches (connectors) are excluded</param>
        /// <returns>List of TrailerModules in order from nearest to furthest</returns>
        public List<TrailerModule> GetTrailerChain(bool includeDollies = true)
        {
            List<TrailerModule> chain = new List<TrailerModule>();
            HashSet<TrailerModule> visited = new HashSet<TrailerModule>();
            TrailerModule current = attachedTrailerModule;

            // Add() returns false on a repeat, which stops traversal if the rig references itself
            while (current != null && visited.Add(current))
            {
                VehicleController currentVehicleController = current.vehicleController;
                if (currentVehicleController == null)
                {
                    break;
                }

                TrailerHitchModuleWrapper hitchWrapper =
                    currentVehicleController.GetComponent<TrailerHitchModuleWrapper>();

                // Non-detachable hitch = connector (dolly)
                bool isConnector = hitchWrapper != null && !hitchWrapper.module.detachable;
                if (includeDollies || !isConnector)
                {
                    chain.Add(current);
                }

                if (hitchWrapper != null && hitchWrapper.module.attached)
                {
                    current = hitchWrapper.module.attachedTrailerModule;
                }
                else
                {
                    current = null;
                }
            }

            return chain;
        }


        /// <summary>
        /// Gets the last non-connector trailer in the chain (excludes trailers with non-detachable hitches).
        /// </summary>
        public TrailerModule GetLastTrailerInChain()
        {
            List<TrailerModule> chain = GetTrailerChain(includeDollies: false);
            return chain.Count > 0 ? chain[chain.Count - 1] : null;
        }


        /// <summary>
        /// Gets count of actual trailers (excludes connectors with non-detachable hitches).
        /// </summary>
        public int GetTrailerCount()
        {
            return GetTrailerChain(includeDollies: false).Count;
        }


        /// <summary>
        /// Detaches the furthest non-connector trailer in the chain.
        /// </summary>
        public void DetachFurthestTrailer()
        {
            TrailerModule lastTrailer = GetLastTrailerInChain();
            if (lastTrailer?.trailerHitch != null)
            {
                TrailerHitchModule towingHitch = lastTrailer.trailerHitch;
                towingHitch.DetachTrailerInternal(towingHitch.vehicleController);
            }
        }
    }
}

#if UNITY_EDITOR

namespace NWH.VehiclePhysics2.Modules.Trailer
{
    [CustomPropertyDrawer(typeof(TrailerHitchModule))]
    public partial class TrailerHitchModuleDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.BeginSubsection("Attachment");
            drawer.Field("attachmentPoint");
            drawer.Field("attachmentTriggerRadius");
            drawer.Field("attachmentLayer");
            drawer.Field("attachOnEnable");
            drawer.Field("detachable");
            drawer.Field("disconnectMode");
            drawer.Field("trailerInRange", false);
            drawer.EndSubsection();

            drawer.BeginSubsection("Joint");
            drawer.Field("breakForce", true, "N");
            drawer.Field("breakTorque", true, "Nm");
            drawer.Field("useHingeJoint");
            drawer.EndSubsection();

            drawer.BeginSubsection("Powertrain");
            drawer.Field("noTrailerPowerCoefficient");
            drawer.EndSubsection();

            drawer.BeginSubsection("Events");
            drawer.Field("onTrailerAttach");
            drawer.Field("onTrailerDetach");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
