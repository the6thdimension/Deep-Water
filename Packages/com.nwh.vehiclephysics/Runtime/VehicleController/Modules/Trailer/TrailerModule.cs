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
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules.Trailer
{
    /// <summary>
    /// How a towed trailer releases its wheels' static friction hold.
    /// </summary>
    public enum TrailerStaticHoldBypassMode
    {
        /// <summary>Release whenever the tractor commands throttle/brake/handbrake (original behaviour).</summary>
        OnTractorInput,
        /// <summary>Release only when the rig is moving or the tractor launches (throttle without brake); holds otherwise.</summary>
        OnRigMotion
    }

    /// <summary>
    /// Module for vehicles that can be towed as trailers.
    /// </summary>
    /// <remarks>
    /// Puts a trigger collider on the attachment point for TrailerHitchModule to find. While
    /// attached the trailer takes its input states from the tractor, so braking and lights follow.
    /// A vehicle that both tows and is towed (train car, road train) carries both modules.
    /// </remarks>
    /// <seealso cref="TrailerHitchModule"/>
    /// <seealso cref="ModuleManager"/>
    /// <seealso cref="VehicleController"/>
    [Serializable]
    public partial class TrailerModule : VehicleComponent
    {
        /// <summary>
        /// Indicates whether this trailer is attached to a towing vehicle.
        /// </summary>
        /// <remarks>
        /// Set by OnAttach and OnDetach, not by hand.
        /// </remarks>
        [Tooltip(
            "True if object is trailer and is attached to a towing vehicle and also true if towing vehicle and has trailer\r\nattached.")]
        public bool attached;

        /// <summary>
        /// Physics layer for the attachment point trigger.
        /// </summary>
        /// <remarks>
        /// Must match attachmentLayer on TrailerHitchModule or the pair never detects.
        /// Use a dedicated layer to keep other colliders out of it.
        /// </remarks>
        [Tooltip("The layer of the SphereCollider used to detect if the trailer hitch module is in range.")]
        public int attachmentLayer;

        /// <summary>
        /// Transform representing the trailer's coupling point.
        /// </summary>
        /// <remarks>
        /// Aligned with the hitch's attachment point on connect. Must be a child of the GameObject
        /// holding the TrailerModule. Sits at the tongue, fifth wheel pin or drawbar.
        /// </remarks>
        [Tooltip(
            "If the vehicle is a trailer, this is the object placed at the point at which it will connect to the towing vehicle." +
            " If the vehicle is towing, this is the object placed at point at which trailer will be coneected.")]
        public Transform attachmentPoint;

        /// <summary>
        /// Radius of the trigger zone at the attachment point.
        /// </summary>
        /// <remarks>
        /// Keep it smaller than the hitch's trigger radius. Typical: 0.1-0.15 precise coupler,
        /// 0.2-0.25 standard trailer coupling, 0.3-0.4 large industrial coupling.
        /// </remarks>
        [Tooltip("The radius of the SphereCollider used to detect if the trailer hitch module is in range.")]
        public float attachmentTriggerRadius = 0.2f;

        /// <summary>
        /// Event triggered when the trailer is attached to a hitch.
        /// </summary>
        /// <remarks>
        /// Fires at the end of OnAttach, after the stand is retracted and the friction cache is taken.
        /// </remarks>
        [Tooltip("Called when the trailer is attached to a hitch.")]
        public UnityEvent onAttach = new();

        /// <summary>
        /// Event triggered when the trailer is detached from a hitch.
        /// </summary>
        /// <remarks>
        /// Fires at the end of OnDetach, just before the trailer controller is disabled.
        /// </remarks>
        [Tooltip("Called when the trailer is detached from a hitch.")]
        public UnityEvent onDetach = new();

        /// <summary>
        /// Reset input states when the trailer is detached.
        /// </summary>
        /// <remarks>
        /// Clears throttle, brakes and steering on detach so the trailer does not coast on the last
        /// inputs it was handed. Leave off to keep the state.
        /// </remarks>
        [Tooltip("Should the trailer input states be reset when trailer is detached?")]
        public bool resetInputStatesOnDetach = true;

        /// <summary>
        /// Synchronize gear shifts with the towing vehicle.
        /// </summary>
        /// <remarks>
        /// For powered trailers and articulated vehicles with a drivetrain in both sections. Needs
        /// matching forward and reverse gear counts; a mismatch drops the sync for that attachment
        /// with a warning. Does nothing unless the trailer powertrain is enabled.
        /// </remarks>
        [Tooltip(
            "If enabled the trailer will keep in same gear as the tractor, assuming powertrain on trailer is enabled.")]
        public bool synchronizeGearShifts;

        /// <summary>
        /// When the trailer wheels release their static-friction hold. OnRigMotion keeps the hold while the rig is
        /// stationary (so it holds on a slope under handbrake) and releases when moving or launching. OnTractorInput
        /// releases on any tractor throttle/brake/handbrake (original behaviour).
        /// </summary>
        [Tooltip("When trailer wheels drop their static hold. OnRigMotion holds while stationary (holds on slopes), releases when moving/launching. OnTractorInput = original (any tractor input releases).")]
        public TrailerStaticHoldBypassMode staticHoldBypassMode = TrailerStaticHoldBypassMode.OnRigMotion;

        /// <summary>
        /// Reference to the hitch module this trailer is attached to.
        /// </summary>
        /// <remarks>
        /// Null while detached. Route to the towing vehicle's controller through it.
        /// </remarks>
        [NonSerialized]
        public TrailerHitchModule trailerHitch;

        /// <summary>
        /// GameObject representing the trailer's support stand or landing gear.
        /// </summary>
        /// <remarks>
        /// Deactivated on attach, reactivated on detach, so a semi-trailer does not tip forward off
        /// the hitch. Leave null for multi-axle trailers that stand on their own.
        /// </remarks>
        [Tooltip("Object that will be disabled when trailer is attached and enabled when trailer is detached.")]
        public GameObject trailerStand;

        // Pre-attach swapInputInReverse, restored on detach. While towed the flag mirrors the
        // tractor's resolved IsInputSwapped, so both units agree on which pedal is the brake.
        private bool _savedSwapInputInReverse;

        // Per-wheel StandardFriction cache + original staticFrictionStrength snapshot. Strength is
        // zeroed while the tractor commands throttle/brake/handbrake so the wheels free-roll instead
        // of holding on the static spring (up to 0.8 × peak-μ × load), which can pin a heavy rig.
        private readonly List<StandardFriction> _trailerStandardFrictions = new();
        private readonly List<float> _originalStaticFrictionStrengths = new();
        private bool _synchronizeGearShiftsThisAttachment;


        protected override void VC_Initialize()
        {
            vehicleController.input.autoSetInput = false;

            base.VC_Initialize();
        }


        public override void VC_FixedUpdate(float DeltaTime)
        {
            base.VC_FixedUpdate(DeltaTime);
            if (trailerHitch == null)
            {
                return;
            }

            if (attached)
            {
                if (_synchronizeGearShiftsThisAttachment)
                {
                    vehicleController.powertrain.transmission.ShiftInto(
                        trailerHitch.vehicleController.powertrain.transmission.Gear);
                }
                else
                {
                    // Match gear sign (forward/reverse) for input direction detection. Neutral has no
                    // direction, so the trailer keeps whatever gear it holds while the tractor is in it.
                    int tractorSign = Math.Sign(trailerHitch.vehicleController.powertrain.transmission.Gear);
                    int trailerSign = Math.Sign(vehicleController.powertrain.transmission.Gear);
                    if (tractorSign != 0 && tractorSign != trailerSign)
                    {
                        vehicleController.powertrain.transmission.ShiftInto(tractorSign);
                    }
                }

                UpdateTrailerStaticFrictionBypass();
            }
        }


        // Zeroed strength skips wantsStatic in StandardFriction, so the wheel free-rolls instead of
        // resisting the hitch with up to ~unpoweredBreakThreshold × peak-μ × load, which can pin a
        // heavy rig on launch. OnRigMotion releases on tractor drive or rig motion, so the trailer
        // holds on a slope under handbrake+throttle; OnTractorInput releases on any tractor pedal.
        private const float TRAILER_HOLD_MOVE_THRESHOLD = 0.4f; // m/s, matches static-entry speed
        private void UpdateTrailerStaticFrictionBypass()
        {
            if (_trailerStandardFrictions.Count == 0)
            {
                return;
            }

            bool release;
            if (staticHoldBypassMode == TrailerStaticHoldBypassMode.OnTractorInput)
            {
                VehicleInputHandler input = vehicleController.input;
                release = input.Throttle  > Vehicle.INPUT_DEADZONE
                          || input.Brakes    > Vehicle.INPUT_DEADZONE
                          || input.Handbrake > Vehicle.INPUT_DEADZONE;
            }
            else
            {
                // Release off the TRACTOR's drive state, not the trailer's mirrored pedals. groupDriveActive
                // is built from |motorTorque|, so it is set on forward AND reverse drive-away (the raw pedals
                // can't tell reverse from a held brake under swapInputInReverse), and groupHoldIntent forces
                // it false under handbrake-at-rest, so the trailer holds on a slope and releases in lockstep
                // with the tractor. GetGroup is an O(1) null-safe lookup, fetched fresh each FixedUpdate.
                WheelControllerGroup tractorGroup =
                    WheelControllerManager.Instance?.GetGroup(trailerHitch.vehicleController.vehicleRigidbody);
                bool tractorDriving = tractorGroup != null && tractorGroup.groupDriveActive;
                // Vehicle.Speed is absolute forward speed. Lateral slide deliberately does not count as
                // moving: a sideways-sliding trailer must keep its hold, not drop it.
                bool rigMoving = vehicleController.Speed > TRAILER_HOLD_MOVE_THRESHOLD;
                release = tractorDriving || rigMoving;
            }

            float multiplier = release ? 0f : 1f;
            int count = _trailerStandardFrictions.Count;
            for (int i = 0; i < count; i++)
            {
                StandardFriction sf = _trailerStandardFrictions[i];
                if (sf == null) continue;
                sf.staticFrictionStrength = multiplier * _originalStaticFrictionStrengths[i];
            }
        }


        // Cache trailer wheel StandardFriction components and their staticFrictionStrength.
        // Skips wheels with a non-StandardFriction model.
        private void CacheTrailerStandardFrictions()
        {
            _trailerStandardFrictions.Clear();
            _originalStaticFrictionStrengths.Clear();

            // Bound by the list, not powertrain.wheelCount: that field is only written at runtime,
            // so a prefab that has never initialised serialises 0 and would cache nothing.
            int wheelCount = vehicleController.powertrain.wheels.Count;
            for (int i = 0; i < wheelCount; i++)
            {
                WheelController wc = vehicleController.powertrain.wheels[i].wheelController;
                if (wc == null) continue;
                StandardFriction sf = wc.friction as StandardFriction;
                if (sf == null) continue;
                _trailerStandardFrictions.Add(sf);
                _originalStaticFrictionStrengths.Add(sf.staticFrictionStrength);
            }
        }


        // Write each wheel's staticFrictionStrength back to its pre-attach value, keeping the cache
        // so a module that resumes ticking picks the bypass back up. Idempotent.
        private void RestoreStaticFrictionStrengths()
        {
            int count = _trailerStandardFrictions.Count;
            for (int i = 0; i < count; i++)
            {
                StandardFriction sf = _trailerStandardFrictions[i];
                if (sf == null) continue;
                sf.staticFrictionStrength = _originalStaticFrictionStrengths[i];
            }
        }


        // Restore each wheel's staticFrictionStrength to its pre-attach value and clear the cache.
        private void RestoreTrailerStandardFrictions()
        {
            RestoreStaticFrictionStrengths();
            _trailerStandardFrictions.Clear();
            _originalStaticFrictionStrengths.Clear();
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                // The bypass overwrites a tuning value, so a module that stops ticking (LOD, script
                // disable) with it zeroed leaves the wheels unable to latch static friction at all.
                RestoreStaticFrictionStrengths();
                return true;
            }

            return false;
        }


        /// <summary>
        /// Called when the trailer is attached to a hitch.
        /// </summary>
        /// <param name="trailerHitch">The hitch module attaching to this trailer</param>
        /// <remarks>
        /// Turns off auto input, retracts the stand, and hooks the tractor's onEnable/onDisable so the
        /// trailer's enable state follows it. Safe to call again without an intervening OnDetach.
        /// </remarks>
        public void OnAttach(TrailerHitchModule trailerHitch)
        {
            Debug.Assert(vehicleController != null);

            // Attach without a detach in between: drop the previous hitch's listeners and keep the
            // first snapshots, otherwise detach restores values this module has already modified.
            bool reattach = attached;
            if (reattach && this.trailerHitch != null && this.trailerHitch.vehicleController != null)
            {
                this.trailerHitch.vehicleController.onEnable.RemoveListener(EnableTrailer);
                this.trailerHitch.vehicleController.onDisable.RemoveListener(DisableTrailer);
            }

            this.trailerHitch = trailerHitch;
            this.trailerHitch.vehicleController.onEnable.AddListener(EnableTrailer);
            this.trailerHitch.vehicleController.onDisable.AddListener(DisableTrailer);

            _synchronizeGearShiftsThisAttachment = synchronizeGearShifts;
            if (_synchronizeGearShiftsThisAttachment)
            {
                bool compatible = HaveMatchingGearDirections(
                    trailerHitch.vehicleController.powertrain.transmission.gears,
                    vehicleController.powertrain.transmission.gears);
                if (!compatible)
                {
                    _synchronizeGearShiftsThisAttachment = false;
                    Debug.LogWarning(
                        $"{vehicleController.name}: trailer gear synchronization was disabled for this attachment " +
                        "because the tractor and trailer gear counts do not match.",
                        vehicleController);
                }
            }

            if (trailerHitch.vehicleController.enabled)
            {
                EnableTrailer();
            }
            else
            {
                DisableTrailer();
            }

            vehicleController.input.autoSetInput = false;

            if (!reattach)
            {
                _savedSwapInputInReverse = vehicleController.input.swapInputInReverse;
            }

            // Adopt the tractor's resolved swap, not a hard false. With the flag off the towed side
            // resolves inputSwappedBrakes to the raw brake pedal, which under swapInputInReverse is
            // the pedal the driver holds to reverse - so the trailer braked to reverse and released
            // to stop. TrailerHitchModule re-mirrors this every tick; this is the first-frame seed.
            vehicleController.input.swapInputInReverse = trailerHitch.vehicleController.input.IsInputSwapped;

            if (trailerStand != null)
            {
                trailerStand.SetActive(false);
            }

            attached = true;
            vehicleController.isAttachedAsTrailer = true;

            if (!reattach)
            {
                CacheTrailerStandardFrictions();
            }

            onAttach.Invoke();
        }


        private static bool HaveMatchingGearDirections(List<float> tractorGears, List<float> trailerGears)
        {
            if (tractorGears == null || trailerGears == null)
            {
                return false;
            }

            int tractorForward = 0;
            int tractorReverse = 0;
            int trailerForward = 0;
            int trailerReverse = 0;

            for (int i = 0; i < tractorGears.Count; i++)
            {
                if (tractorGears[i] > 0f) tractorForward++;
                else if (tractorGears[i] < 0f) tractorReverse++;
            }

            for (int i = 0; i < trailerGears.Count; i++)
            {
                if (trailerGears[i] > 0f) trailerForward++;
                else if (trailerGears[i] < 0f) trailerReverse++;
            }

            return tractorForward == trailerForward && tractorReverse == trailerReverse;
        }


        /// <summary>
        /// Called when the trailer is detached from a hitch.
        /// </summary>
        /// <remarks>
        /// Lowers the stand, drops the tractor listeners, restores the saved friction strengths, and
        /// disables the trailer controller last.
        /// </remarks>
        public void OnDetach()
        {
            if (resetInputStatesOnDetach)
            {
                vehicleController.input.states.Reset();
            }

            vehicleController.input.autoSetInput       = false;
            vehicleController.input.swapInputInReverse = _savedSwapInputInReverse;

            if (trailerStand != null)
            {
                trailerStand.SetActive(true);
            }

            UnsubscribeFromTractor();
            trailerHitch = null;
            _synchronizeGearShiftsThisAttachment = false;

            attached = false;
            vehicleController.isAttachedAsTrailer = false;

            RestoreTrailerStandardFrictions();

            onDetach.Invoke();

            DisableTrailer();
        }


        /// <summary>
        /// Removes tractor lifecycle listeners without accessing the trailer's Unity objects.
        /// Safe to call while the trailer is being destroyed.
        /// </summary>
        internal void UnsubscribeFromTractor()
        {
            if (trailerHitch != null && trailerHitch.vehicleController != null)
            {
                trailerHitch.vehicleController.onEnable.RemoveListener(EnableTrailer);
                trailerHitch.vehicleController.onDisable.RemoveListener(DisableTrailer);
            }
        }


        /// <summary>
        /// Enables the trailer's vehicle controller.
        /// </summary>
        /// <remarks>
        /// Hooked to the tractor's onEnable while attached.
        /// </remarks>
        private void EnableTrailer()
        {
            if (vehicleController != null)
            {
                vehicleController.enabled = true;
            }
        }


        /// <summary>
        /// Disables the trailer's vehicle controller.
        /// </summary>
        /// <remarks>
        /// Hooked to the tractor's onDisable while attached; also runs at the end of OnDetach.
        /// </remarks>
        private void DisableTrailer()
        {
            if (vehicleController != null)
            {
                vehicleController.enabled = false;
            }
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Modules.Trailer
{
    [CustomPropertyDrawer(typeof(TrailerModule))]
    public partial class TrailerModuleDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.BeginSubsection("Trailer Settings");
            drawer.Field("attachmentPoint");
            drawer.Field("attachmentTriggerRadius");
            drawer.Field("attachmentLayer");
            drawer.Field("trailerStand");
            drawer.Field("synchronizeGearShifts");
            drawer.Field("staticHoldBypassMode");
            drawer.Field("resetInputStatesOnDetach");
            drawer.EndSubsection();

            drawer.BeginSubsection("Events");
            drawer.Field("onAttach");
            drawer.Field("onDetach");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}
#endif
