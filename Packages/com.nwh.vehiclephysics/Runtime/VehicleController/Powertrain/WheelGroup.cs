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
using NWH.WheelController3D;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.Powertrain.Wheel
{
    /// <summary>
    /// Represents a group of wheels that share common properties and behaviors.
    /// Typically used to represent an axle, connecting wheels to differentials and applying
    /// brake distribution, steering coefficients, and wheel geometry settings.
    /// </summary>
    /// <seealso cref="WheelComponent"/>
    /// <seealso cref="WheelGroupSelector"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.Powertrain"/>
    /// <seealso cref="NWH.VehiclePhysics2.Steering"/>
    /// <seealso cref="NWH.VehiclePhysics2.Brakes"/>
    [Serializable]
    public partial class WheelGroup
    {
        /// <summary>
        /// Determines whether Ackerman steering geometry should be applied to this wheel group.
        /// Ackerman steering adjusts inner and outer wheel angles during turns to reduce tire scrub.
        /// The angle is automatically calculated based on the vehicle's wheelbase and track width.
        /// </summary>
        [ShowInSettings("Add Ackerman")]
        [Tooltip("Should the Ackerman steering angle be added to the axle?\r\nThe angle is auto-calculated.")]
        public bool addAckerman = true;

        /// <summary>
        /// Determines whether the caster angle should be applied to wheels in this group.
        /// Caster angle affects steering feel and self-centering behavior.
        /// </summary>
        [Tooltip("Set to true if the caster angle should be applied to the wheel group.")]
        public bool applyCasterAngle;

        /// <summary>
        /// Determines whether the toe angle should be applied to wheels in this group.
        /// Toe angle affects straight-line stability and turn-in response.
        /// </summary>
        [Tooltip("Set to true if the toe angle should be applied to the wheel group.")]
        public bool applyToeAngle;

        /// <summary>
        /// Brake torque distribution coefficient for this wheel group.
        /// A value of 1 means the group receives full brake torque as defined by the vehicle's max brake torque.
        /// A value of 0 means no braking is applied to this group.
        /// Intermediate values proportionally reduce the applied brake torque.
        /// </summary>
        [Tooltip(
            "If set to 1 axle will receive full brake torque as set by Max Torque parameter under Brake section while " +
            "0 means no breaking at all.")]
        [Range(0f, 1f)]
        [ShowInSettings("Brake Coeff.", 0f, 1f)]
        public float brakeCoefficient = 1f;

        /// <summary>
        /// Handbrake torque distribution coefficient for this wheel group.
        /// A value of 1 means the group receives full brake torque when the handbrake is applied.
        /// A value of 0 means the handbrake has no effect on this group.
        /// Values above 1 reach full torque at partial handbrake input; per-wheel torque stays capped at Brakes maxTorque.
        /// </summary>
        [Range(0f, 2f)]
        [ShowInSettings("Handbrake Coeff.", 0f, 2f)]
        [Tooltip("If set to 1 axle will receive full brake torque when handbrake is used.")]
        public float handbrakeCoefficient;

        /// <summary>
        /// When enabled, treats the wheel group as a solid axle for camber calculation.
        /// Camber angles are automatically calculated based on the suspension travel difference
        /// between left and right wheels, simulating a rigid axle connection.
        /// Works on any even number of wheels, taken as consecutive left/right pairs.
        /// </summary>
        [Tooltip(
            "Setting to true will override camber settings and camber will be calculated from position of the (imaginary) axle object instead.")]
        [ShowInSettings]
        public bool isSolid;

        /// <summary>
        /// Name used to identify the wheel group.
        /// Typically describes the axle position (e.g., "Front Axle", "Rear Axle").
        /// </summary>
        [Tooltip("Name of the WheelGroup.")]
        public string name;

        /// <summary>
        /// Steering coefficient determining how much steering input is applied to this wheel group.
        /// A value of 1 applies full steering angle, 0 means no steering.
        /// Negative values reverse the steering direction, useful for rear-wheel steering or counter-steering setups.
        /// </summary>
        [Tooltip(
            "Determines what percentage of the steer angle will be applied to the wheel. If set to negative value" +
            " wheels will turn in direction opposite of input.")]
        [Range(-1f, 1f)]
        [ShowInSettings("Steer Coeff.", -1f, 1f)]
        public float steerCoefficient;

        /// <summary>
        /// Distance between the left and right wheels in this group (track width).
        /// Automatically calculated when the group contains exactly two wheels. Zero otherwise.
        /// Used for solid axle camber calculations and Ackerman steering geometry.
        /// </summary>
        [Tooltip("Width of the axle track. 0 if wheel count is not 2.")]
        public float trackWidth;

        /// <summary>
        /// Reference to the parent VehicleController.
        /// </summary>
        public VehicleController vc;

        /// <summary>
        /// List of all WheelComponents belonging to this group.
        /// </summary>
        [SerializeField]
        public List<WheelComponent> wheels = new();

        private float _camber;

        /// <summary>
        /// True while the solid-axle camber curve override is applied, so it is only reconciled on change.
        /// </summary>
        [NonSerialized]
        private bool _solidAxleApplied;

        /// <summary>
        /// Per-wheel useCamberCurve values from before the solid-axle override, restored when it is lifted.
        /// </summary>
        [NonSerialized]
        private List<bool> _savedUseCamberCurve = new();

        /// <summary>
        /// Per-wheel camber values from before the solid-axle override; the curve does not rewrite camber
        /// when it is disabled, so it has to be put back by hand.
        /// </summary>
        [NonSerialized]
        private List<float> _savedCamber = new();

        /// <summary>
        /// Caster angle applied to the wheels in this group, in degrees.
        /// Positive caster angles the wheel's steering axis toward the front of the vehicle,
        /// improving straight-line stability and steering self-centering.
        /// Negative caster (like a shopping cart wheel) reduces stability but allows easier steering.
        /// Typical values range from 0 to 8 degrees for most vehicles.
        /// </summary>
        [Tooltip(
            "Positive caster means that whe wheel will be angled towards the front of the vehicle while negative " +
            " caster will angle the wheel in opposite direction (shopping cart wheel).")]
        [Range(-8f, 8f)]
        [ShowInTelemetry]
        [SerializeField]
        private float _casterAngle;

        /// <summary>
        /// Toe angle applied to the wheels in this group, in degrees.
        /// Positive toe means the wheels point inward (toe-in), improving straight-line stability.
        /// Negative toe means the wheels point outward (toe-out), improving turn-in response but reducing stability.
        /// Typical values range from -2 to 2 degrees.
        /// </summary>
        [Tooltip(
            "Positive toe angle means that the wheels will face inwards (front of the wheel angled toward longitudinal center of the vehicle).")]
        [Range(-8f, 8f)]
        [SerializeField]
        [ShowInTelemetry]
        private float _toeAngle;

        /// <summary>
        /// Gets or sets the toe angle. Setting this property automatically applies the geometry values to all wheels.
        /// </summary>
        public float ToeAngle
        {
            get { return _toeAngle; }
            set
            {
                _toeAngle = value;
                ApplyGeometryValues();
            }
        }

        /// <summary>
        /// Gets or sets the caster angle. Setting this property automatically applies the geometry values to all wheels.
        /// </summary>
        public float CasterAngle
        {
            get { return _casterAngle; }
            set
            {
                _casterAngle = value;
                ApplyGeometryValues();
            }
        }

        /// <summary>
        /// Gets the list of WheelComponents in this group.
        /// </summary>
        public List<WheelComponent> Wheels
        {
            get { return wheels; }
        }


        /// <summary>
        /// Initializes the wheel group by finding and assigning all wheels that belong to it,
        /// then applies the geometry settings to those wheels.
        /// </summary>
        public void Initialize()
        {
            FindBelongingWheels();
            ApplyGeometryValues();

            // The wheel list was just rebuilt, so the saved camber-curve flags are indexed against the
            // old membership. Reconcile from scratch.
            _solidAxleApplied = false;
            _savedUseCamberCurve.Clear();
            _savedCamber.Clear();
            ConfigureSolidAxle();
        }


        /// <summary>
        /// Takes camber ownership away from the per-wheel camber curve while solid axle is enabled, and
        /// hands it back when it is disabled. Covers every wheel that Update() pairs up, and is
        /// re-evaluated each tick so a runtime isSolid toggle takes effect.
        /// </summary>
        private void ConfigureSolidAxle()
        {
            int pairedCount = (wheels.Count / 2) * 2;
            bool applySolid = isSolid && pairedCount >= 2;

            if (applySolid == _solidAxleApplied)
            {
                return;
            }

            if (applySolid)
            {
                // Solid axle drives camber directly; per-wheel camber curve would overwrite it every substep.
                _savedUseCamberCurve.Clear();
                _savedCamber.Clear();
                for (int i = 0; i < pairedCount; i++)
                {
                    WheelController controller = wheels[i]?.wheelController;
                    _savedUseCamberCurve.Add(controller != null && controller.useCamberCurve);
                    _savedCamber.Add(controller != null ? controller.camber : 0f);
                    if (controller != null)
                    {
                        controller.useCamberCurve = false;
                    }
                }
            }
            else
            {
                int restoreCount = _savedUseCamberCurve.Count < wheels.Count ? _savedUseCamberCurve.Count : wheels.Count;
                if (_savedCamber.Count < restoreCount)
                {
                    restoreCount = _savedCamber.Count;
                }

                for (int i = 0; i < restoreCount; i++)
                {
                    WheelController controller = wheels[i]?.wheelController;
                    if (controller != null)
                    {
                        controller.useCamberCurve = _savedUseCamberCurve[i];
                        controller.camber         = _savedCamber[i];
                    }
                }

                _savedUseCamberCurve.Clear();
                _savedCamber.Clear();
            }

            _solidAxleApplied = applySolid;
        }


        /// <summary>
        /// Updates the wheel group each frame. Calculates solid axle camber.
        /// Supports 2-wheel axles directly and multi-wheel axles (tandem/tridem) by
        /// processing consecutive left/right pairs.
        /// </summary>
        public void Update()
        {
            // Picks up a runtime isSolid toggle; no-op once the applied state already matches.
            ConfigureSolidAxle();

            if (!isSolid)
            {
                return;
            }

            int count = wheels.Count;
            if (count < 2)
            {
                return;
            }

            // Consecutive pairs (0-1, 2-3, ...): even index = left, odd index = right.
            for (int i = 0; i + 1 < count; i += 2)
            {
                WheelComponent  leftWheel       = wheels[i];
                WheelComponent  rightWheel      = wheels[i + 1];
                if (leftWheel?.wheelController == null || rightWheel?.wheelController == null)
                {
                    continue;
                }

                WheelController leftController  = leftWheel.wheelController;
                WheelController rightController = rightWheel.wheelController;

                // Lateral-only (X) track width; 3D distance would bias on Y/Z offset.
                float pairTrackWidth = rightController.transform.localPosition.x
                                     - leftController.transform.localPosition.x;
                if (pairTrackWidth < 0f)
                {
                    pairTrackWidth = -pairTrackWidth;
                }

                if (pairTrackWidth < Mathf.Epsilon)
                {
                    continue;
                }

                float s0          = leftController.spring.length;
                float s1          = rightController.spring.length;
                float travelDelta = s1 - s0;

                // Negated: body-frame camber must oppose body roll to keep wheels ground-vertical.
                _camber = -Mathf.Atan2(travelDelta, pairTrackWidth) * Mathf.Rad2Deg;

                leftController.camber  = _camber;
                rightController.camber = _camber;
            }
        }


        /// <summary>
        /// Finds all wheels that belong to this group based on their WheelGroupSelector index,
        /// adds them to the group, and calculates the track width if exactly two wheels are found.
        /// </summary>
        public void FindBelongingWheels()
        {
            if (vc == null)
            {
                Debug.LogError($"WheelGroup '{name}': vehicle controller reference is null; cannot find belonging wheels.");
                return;
            }

            int groupIndex = vc.powertrain.wheelGroups.IndexOf(this);

            // Drop the backlinks this group owns before the list is rebuilt.
            foreach (WheelComponent wheel in wheels)
            {
                if (wheel != null && wheel.wheelGroup == this)
                {
                    wheel.wheelGroup = null;
                }
            }

            wheels.Clear();

            foreach (WheelComponent wheel in FindWheelsBelongingToGroup(ref vc.powertrain.wheels, groupIndex))
            {
                AddWheel(wheel);
            }

            // Track width is only defined for a two-wheel axle.
            trackWidth = 0f;

            if (wheels.Count == 2
                && wheels[0]?.wheelController != null
                && wheels[1]?.wheelController != null)
            {
                // Lateral-only (X) track width; Vector3.Distance would fold in Y/Z rig
                // offsets and bias the solid-axle camber atan2. Rim offset moves each wheel
                // outboard of its mount.
                float dx = WheelCenterX(wheels[1].wheelController) - WheelCenterX(wheels[0].wheelController);
                trackWidth = dx < 0f ? -dx : dx;
            }

            ValidateWheelOrdering();
        }


        private static float WheelCenterX(WheelController wc)
        {
            float x = wc.transform.localPosition.x;
            return x + WheelController.SideSign(x) * wc.wheel.rimOffset;
        }


        /// <summary>
        /// Validates wheel ordering in the group. Ensures left wheels (negative x) are at even indices
        /// and right wheels (positive x) are at odd indices. Logs warnings if ordering is incorrect.
        /// Single wheels and centered wheels (motorcycles, trikes) are always valid.
        /// </summary>
        /// <returns>True if wheel ordering is correct, false otherwise.</returns>
        private bool ValidateWheelOrdering()
        {
            if (wheels.Count == 0)
            {
                return true;
            }

            if (wheels.Count == 1)
            {
                return true;
            }

            const float centerThreshold = 0.01f; // Tolerance for centered wheels (motorcycles)
            bool isValid = true;

            for (int i = 0; i < wheels.Count; i++)
            {
                if (wheels[i] == null || wheels[i].wheelController == null)
                {
                    continue;
                }

                float xPosition = wheels[i].wheelController.transform.localPosition.x;

                // Skip centered wheels (motorcycles, single wheels in trikes)
                if (Mathf.Abs(xPosition) < centerThreshold)
                {
                    continue;
                }

                bool isEvenIndex = i % 2 == 0;
                bool isLeftWheel = xPosition < 0f;

                // Even index = left (negative x), odd index = right (positive x)
                if (isEvenIndex && !isLeftWheel)
                {
                    Debug.LogWarning(
                        $"WheelGroup '{name}': Wheel at index {i} is expected to be a left wheel (negative x) but has x={xPosition:F2}. " +
                        "Please ensure wheels are added in left-right pairs (0=left, 1=right, 2=left, 3=right, etc.).",
                        vc.gameObject);
                    isValid = false;
                }
                else if (!isEvenIndex && isLeftWheel)
                {
                    Debug.LogWarning(
                        $"WheelGroup '{name}': Wheel at index {i} is expected to be a right wheel (positive x) but has x={xPosition:F2}. " +
                        "Please ensure wheels are added in left-right pairs (0=left, 1=right, 2=left, 3=right, etc.).",
                        vc.gameObject);
                    isValid = false;
                }
            }

            return isValid;
        }


        /// <summary>
        /// Applies toe and caster angle settings to all wheels in the group.
        /// Automatically mirrors angles for left and right wheels based on their position.
        /// </summary>
        public void ApplyGeometryValues()
        {
            foreach (WheelComponent wheel in Wheels)
            {
                WheelController wheelController = wheel?.wheelController;
                if (wheelController != null && (applyCasterAngle || applyToeAngle))
                {
                    Transform wheelTransform = wheelController.transform;
                    Vector3 currentAngles = wheelTransform.localEulerAngles;
                    Vector3 targetAngles = new(
                        applyCasterAngle ? -_casterAngle : currentAngles.x,
                        applyToeAngle
                            ? (wheelTransform.localPosition.x >= 0f ? -_toeAngle : _toeAngle)
                            : currentAngles.y,
                        currentAngles.z);
                    Quaternion previousRotation = wheelTransform.localRotation;
                    wheelTransform.localEulerAngles = targetAngles;

                    // WheelController caches its mount frame. Re-seed only for a real runtime rotation;
                    // an uninitialized controller will seed the authored transform in its own Start().
                    if (Application.isPlaying && wheelController.initialized &&
                        Quaternion.Angle(previousRotation, wheelTransform.localRotation) > 0.0001f)
                    {
                        wheelController.Initialize();
                    }
                }
            }
        }


        /// <summary>
        /// Adds a wheel to this group and sets the wheel's group reference.
        /// </summary>
        /// <param name="wheel">The WheelComponent to add to the group.</param>
        public void AddWheel(WheelComponent wheel)
        {
            Wheels.Add(wheel);
            wheel.wheelGroup = this;
        }


        /// <summary>
        /// Finds all wheels from the provided list that have their WheelGroupSelector set to this group's index.
        /// </summary>
        /// <param name="inWheels">The list of wheels to search through.</param>
        /// <param name="thisGroupIndex">The index of this group in the vehicle's wheelGroups list.</param>
        /// <returns>A list of WheelComponents that belong to this group.</returns>
        public List<WheelComponent> FindWheelsBelongingToGroup(ref List<WheelComponent> inWheels, int thisGroupIndex)
        {
            List<WheelComponent> belongingWheels = new();
            foreach (WheelComponent wheelComponent in inWheels)
            {
                if (wheelComponent.wheelGroupSelector.index == thisGroupIndex)
                {
                    belongingWheels.Add(wheelComponent);
                }
            }

            return belongingWheels;
        }


        /// <summary>
        /// Removes a wheel from this group.
        /// </summary>
        /// <param name="wheel">The WheelComponent to remove.</param>
        public void RemoveWheel(WheelComponent wheel)
        {
            if (wheel != null && wheel.wheelGroup == this)
            {
                wheel.wheelGroup = null;
            }

            Wheels.Remove(wheel);
        }


        /// <summary>
        /// Sets the wheels for this group and updates their group references.
        /// </summary>
        /// <param name="inWheels">The list of wheels to assign to this group.</param>
        public void SetWheels(List<WheelComponent> inWheels)
        {
            foreach (WheelComponent wheelComponent in wheels)
            {
                if (wheelComponent != null && wheelComponent.wheelGroup == this)
                {
                    wheelComponent.wheelGroup = null;
                }
            }

            wheels = inWheels;
            foreach (WheelComponent wheelComponent in inWheels)
            {
                wheelComponent.wheelGroup = this;
            }
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Powertrain.Wheel
{
    [CustomPropertyDrawer(typeof(WheelGroup))]
    public partial class WheelGroupDrawer : NUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            WheelGroup wheelGroup = SerializedPropertyHelper.GetTargetObjectOfProperty(property) as WheelGroup;

            drawer.BeginSubsection("General");
            drawer.Field("name");
            drawer.EndSubsection();

            drawer.BeginSubsection("Steering");
            drawer.Field("steerCoefficient");
            drawer.Field("addAckerman");
            drawer.EndSubsection();

            drawer.BeginSubsection("Brakes");
            drawer.Field("brakeCoefficient");
            drawer.Field("handbrakeCoefficient");
            drawer.EndSubsection();

            drawer.BeginSubsection("Geometry");
            if (drawer.Field("applyToeAngle").boolValue)
            {
                drawer.Field("_toeAngle", true, "deg");
            }

            if (drawer.Field("applyCasterAngle").boolValue)
            {
                drawer.Field("_casterAngle", true, "deg");
            }

            if (Application.isPlaying)
            {
                if (drawer.Button("Apply Geometry") && wheelGroup != null)
                {
                    wheelGroup.ApplyGeometryValues();
                }
            }

            drawer.EndSubsection();

            drawer.BeginSubsection("Axle");
            drawer.Info(
                "Anti-Roll Bar settings have moved to individual WheelController components. " +
                "Set 'ARB Stiffness' and 'ARB Damping' on each wheel for proper substepped physics.");
            drawer.Space(10);
            drawer.Field("isSolid");
            drawer.Info(
                "Field 'Axle Is Solid' needs an even number of wheels, ordered as left/right pairs " +
                "(0=left, 1=right, 2=left, ...). It takes over camber from the per-wheel camber curve.");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
