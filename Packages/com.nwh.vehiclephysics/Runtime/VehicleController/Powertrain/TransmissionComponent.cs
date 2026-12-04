// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NWH.Common.Utility;
using NWH.Common.Vehicles;
using NWH.VehiclePhysics2.Input;
using NWH.VehiclePhysics2.Modules.MotorcycleModule;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Serialization;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
using NWH.WheelController3D;
#endif

#endregion

namespace NWH.VehiclePhysics2.Powertrain
{
    /// <summary>
    /// Gearbox between the clutch and the differential or wheels. Holds the gear ratios and the
    /// shift logic for Manual, Automatic, AutomaticSequential, CVT and External types.
    /// </summary>
    /// <remarks>
    /// Works together with the clutch: the automatic and CVT paths drive clutch engagement
    /// themselves, manual needs driver input or an external clutch. shiftDuration and the shift
    /// points set how the box feels, from a slow torque-converter shift to a hard sequential one.
    /// </remarks>
    /// <seealso cref="EngineComponent"/>
    /// <seealso cref="ClutchComponent"/>
    /// <seealso cref="DifferentialComponent"/>
    /// <seealso cref="WheelComponent"/>
    /// <seealso cref="PowertrainComponent"/>
    /// <seealso cref="Powertrain"/>
    [Serializable]
    public partial class TransmissionComponent : PowertrainComponent
    {
        /// <summary>
        /// Custom shift logic, assigned when transmissionType is External. Use it for shift
        /// patterns the built-in types do not cover, such as a sport or economy map.
        /// </summary>
        /// <param name="vc">The vehicle controller instance</param>
        /// <param name="DeltaTime">Time elapsed since last shift update</param>
        public delegate void Shift(VehicleController vc, float DeltaTime);

        /// <summary>
        /// How much driver input a D/N/R change needs on an automatic, so the selector cannot be
        /// moved between drive modes by accident.
        /// </summary>
        public enum AutomaticTransmissionDNRShiftType
        {
            /// <summary>Automatic DNR shifting without user input requirement</summary>
            Auto,
            /// <summary>Requires specific shift input to change between D/N/R modes</summary>
            RequireShiftInput,
            /// <summary>Requires repeated input presses for DNR mode changes</summary>
            RepeatInput,
        }

        /// <summary>
        /// Transmission type, from fully automatic through to fully manual.
        /// </summary>
        public enum TransmissionShiftType
        {
            /// <summary>Manual transmission requiring clutch control and gear selection</summary>
            Manual = 0,
            /// <summary>Automatic transmission with torque converter and automatic shifting</summary>
            Automatic = 1,
            /// <summary>
            /// Reserved. Holds ordinal 2 so pre-14.0 serialized data keeps its meaning.
            /// Remapped to <see cref="Automatic" /> in VC_Initialize.
            /// </summary>
            AutomaticSequential_Obsolete = 2,
            /// <summary>Continuously Variable Transmission with infinite gear ratios</summary>
            CVT = 3,
            /// <summary>External custom transmission logic via delegate assignment</summary>
            External = 4,
        }

        /// <summary>
        /// Lets an automatic drop several gears at once under heavy braking, 5th straight to 2nd.
        /// Worth it on trucks and high-gear-count vehicles. No effect in sequential or manual.
        /// </summary>
        public bool allowDownshiftGearSkipping = true;

        /// <summary>
        /// Lets an automatic climb several gears at once on light throttle, 2nd straight to 4th.
        /// No effect in sequential or manual.
        /// </summary>
        public bool allowUpshiftGearSkipping;


        /// <summary>
        /// Behavior when switching from neutral to forward or reverse gear.
        /// </summary>
        [FormerlySerializedAs("automaticTransmissionReverseType")]
        [FormerlySerializedAs("reverseType")]
        [Tooltip("Behavior when switching from neutral to forward or reverse gear.")]
        public AutomaticTransmissionDNRShiftType automaticTransmissionDNRShiftType =
            AutomaticTransmissionDNRShiftType.Auto;

        /// <summary>
        /// Maximum clutch engagement allowed for manual shifts. Set to 1 to disable clutch shift gating.
        /// </summary>
        [Tooltip(
            "Maximum clutch engagement allowed for manual shifts. Set to 1 to disable clutch shift gating.")]
        public float clutchInputShiftThreshold = 1.0f;

        /// <summary>
        /// Current gear ratio.
        /// </summary>
        [Tooltip("Current gear ratio.")]
        [ShowInTelemetry]
        public float currentGearRatio;

        /// <summary>
        /// Speed at which the vehicle can switch between D/N/R gears.
        /// </summary>
        [Tooltip("Speed at which the vehicle can switch between D/N/R gears.")]
        public float dnrSpeedThreshold = 0.4f;

        /// <summary>
        /// Final gear multiplier. Each gear gets multiplied by this value.
        /// Equivalent to an axle/differential ratio in real life.
        /// </summary>
        [Tooltip(
            "    Final gear multiplier. Each gear gets multiplied by this value.\r\n    Equivalent to axle/differential ratio in real life.")]
        [ShowInSettings("Final Ratio", 1f, 20f, 1f)]
        public float finalGearRatio = 6;

        /// <summary>
        /// Number of forward gears.
        /// </summary>
        [Tooltip("Number of forward gears.")]
        public int forwardGearCount;

        /// <summary>
        /// Current gear index in the gear list.
        /// Different from gear because gear uses -1 = R, 0 = N and D = 1, while this is the absolute index
        /// in the range of 0 to gear list size minus one.
        /// Use Gear to get the actual gear.
        /// </summary>
        [NonSerialized]
        [ShowInTelemetry]
        [Tooltip(
            "Current gear index in the gears list.\r\nDifferent from gear because gear uses -1 = R, 0 = N and D = 1, while this is the absolute index\r\nin the range of 0 to gear list size minus one.\r\nUse Gear to get the actual gear.")]
        public int gearIndex;

        /// <summary>
        /// A list of gear ratios in order of negative, neutral and then positive.
        /// E.g., -4, 0, 6, 4, 3, 2.
        /// Reverse gears run tallest first: R1 is the negative entry next to neutral, so with several
        /// reverse gears their magnitude increases toward neutral, the opposite of the forward gears.
        /// </summary>
        [SerializeField]
        [Tooltip(
            "A list of gears ratios in order of negative, neutral and then positive.\r\nE.g. -4, 0, 6, 4, 3, 2 => one reverse, 4 forward gears.\r\n" +
            "Reverse gears are listed tallest first - R1 is the entry next to neutral. E.g. -6.5, -8.2, -10.8, 0, 11.7, 9.2 => R1 is -10.8.")]
        public List<float> gears = new();

        /// <summary>
        /// If true, the gear input has to be held for the transmission to stay in gear; otherwise it goes to neutral.
        /// Used for hardware H-shifters.
        /// </summary>
        [Tooltip(
            "If true the gear input has to be held for the transmission to stay in gear, otherwise it goes to neutral.\r\nUsed for hardware H-shifters.")]
        public bool holdToKeepInGear;

        /// <summary>
        /// If enabled, manual transmission shifts skip the post-shift ban so the user can shift again immediately.
        /// </summary>
        [Tooltip("If enabled, manual transmission shifts skip the post-shift ban so the user can shift again immediately.")]
        public bool ignorePostShiftBanInManual = true;

        /// <summary>
        /// How much incline affects shift point position? Higher value will push the shift up and shift down RPM up depending
        /// on the current incline to prevent the vehicle from upshifting at the wrong time.
        /// </summary>
        [Range(0, 4)]
        [Tooltip(
            "How much inclines affect shift point position. Higher value will push the shift up and shift down RPM up depending \r\n" +
            "on the current incline to prevent vehicle from upshifting at the wrong time.")]
        public float inclineEffectCoeff;

        /// <summary>
        /// Is the transmission currently in the post-shift phase in which the shifting is disabled/banned to prevent gear
        /// hunting?
        /// </summary>
        [Tooltip(
            "Is the transmission currently in the post-shift phase in which the shifting is disabled/banned to prevent gear hunting?")]
        public bool isPostShiftBanActive;

        /// <summary>
        /// Is the automatic gearbox sequential?
        /// Has no effect on manual transmission.
        /// </summary>
        [ShowInSettings("Sequential")]
        [Tooltip("Is the automatic gearbox sequential?\r\nHas no effect on manual transmission.")]
        public bool isSequential;

        /// <summary>
        /// Is a gear shift currently in progress.
        /// </summary>
        [ShowInTelemetry]
        [Tooltip("Is a gear shift currently in progress.")]
        public bool isShifting;

        /// <summary>
        /// Event that gets triggered when transmission shifts down.
        /// </summary>
        [SerializeField]
        [Tooltip("Event that gets triggered when transmission shifts down.")]
        public UnityEvent onDownshift = new();

        /// <summary>
        /// Event that gets triggered when transmission shifts (up or down).
        /// </summary>
        [SerializeField]
        [Tooltip("Event that gets triggered when transmission shifts (up or down).")]
        public UnityEvent onShift = new();

        /// <summary>
        /// Event that gets triggered when transmission shifts up.
        /// </summary>
        [SerializeField]
        [Tooltip("Event that gets triggered when transmission shifts up.")]
        public UnityEvent onUpshift = new();

        /// <summary>
        /// Time after shifting in which shifting cannot be done again.
        /// </summary>
        [Tooltip("Time after shifting in which shifting cannot be done again.")]
        public float postShiftBan = 0.5f;

        /// <summary>
        /// Number of reverse gears.
        /// </summary>
        [Tooltip("Number of reverse gears.")]
        public int reverseGearCount;

        /// <summary>
        /// Function that changes the gears as required.
        /// Use transmissionType External and assign this delegate to use your own gear shift code.
        /// </summary>
        [Tooltip(
            "Function that changes the gears as required.\r\nUse transmissionType External and assign this delegate to use your own gear shift code.")]
        public Shift shiftDelegate;

        /// <summary>
        /// Time it takes transmission to shift between gears.
        /// </summary>
        [ShowInSettings("Shift Duration", 0.001f, 0.5f, 0.05f)]
        [Tooltip("Time it takes transmission to shift between gears.")]
        public float shiftDuration = 0.2f;

        /// <summary>
        /// Maximum shift duration multiplier at full damage. 3 = 3x longer shifts at damage=1.
        /// </summary>
        [Range(1f, 5f)]
        [Tooltip("Maximum shift duration multiplier at full damage. 3 = 3x longer shifts when damage=1.")]
        public float damageShiftDurationMultiplier = 3f;

        /// <summary>
        /// Should the transmission shift while the vehicle is fully in the air? All wheels must be off the ground for it to be
        /// considered as in air.
        /// </summary>
        [Tooltip(
            "Should the transmission shift while the vehicle is fully in air. All wheels must be off the ground for it to be considered as in air.")]
        public bool shiftInAir = true;

        /// <summary>
        /// Progress of the current gear shift in range of 0 to 1.
        /// </summary>
        [Tooltip("Progress of the current gear shift in range of 0 to 1.")]
        public float shiftProgress;

        /// <summary>
        /// How gears are changed. Manual shifts only on user input. Automatic shifts on its own and
        /// can skip gears, 3rd to 5th, which suits trucks and other high-gear-count vehicles.
        /// AutomaticSequential shifts on its own but one gear at a time, 3rd to 4th.
        /// </summary>
        [SerializeField]
        [Tooltip("Manual - gears can only be shifted by manual user input. " +
                 "Automatic - automatic gear changing. Allows for gear skipping (e.g. 3rd->5th) which can be useful in trucks and other high gear count vehicles. " +
                 "AutomaticSequential - automatic gear changing but only one gear at the time can be shifted (e.g. 3rd->4th)")]
        [ShowInSettings("Type")]
        [FormerlySerializedAs("_transmissionType")]
        public TransmissionShiftType transmissionType = TransmissionShiftType.Automatic;

        /// <summary>
        /// Called when the user tries to shift without the clutch input and the clutch shift threshold is below 1.
        /// </summary>
        [Tooltip("Called when user tries to shift without clutch input and the clutch shift threshold is below 1.")]
        public UnityEvent triedToShiftWithoutClutch = new();

        /// <summary>
        /// How far the shift points drop below their configured RPMs at light throttle.
        /// 0 keeps them fixed; higher values shift earlier the lighter the load.
        /// </summary>
        [Range(0, 1)]
        [Tooltip(
            "How far the shift points drop below their configured RPMs at light throttle. 0 = fixed, higher = earlier shifts when coasting.")]
        public float variableShiftIntensity = 0.3f;

        /// <summary>
        /// If enabled, transmission will adjust both the shift up and down points to match the current load.
        /// </summary>
        [ShowInSettings("Variable Shift Point")]
        [Tooltip("If enabled, transmission will adjust both the shift up and down points to match the current load.")]
        public bool variableShiftPoint = true;

        /// <summary>
        /// Engine RPM fraction (0-1) the CVT holds. Lower is economical, higher is quicker.
        /// </summary>
        [Range(0.3f, 0.9f)]
        [Tooltip("Target engine RPM percent (0-1) the CVT will try to maintain. Lower = efficiency, higher = performance.")]
        public float cvtTargetRPMPercent = 0.6f;

        /// <summary>
        /// How fast the CVT ratio moves toward its target. Higher is more responsive.
        /// </summary>
        [Range(1f, 20f)]
        [Tooltip("How quickly the CVT ratio adjusts (1-20). Higher = faster response.")]
        public float cvtResponseRate = 5f;

        /// <summary>
        /// Fraction of cvtTargetRPMPercent the CVT targets on coast; sizes engine braking.
        /// </summary>
        private const float CVT_COAST_TARGET_FACTOR = 0.5f;

        [SerializeField]
        private float _downshiftRPM = 1400;

        private Dictionary<int, string> _gearNameCache = new();
        private bool                    _isShiftCoroutineRunning;

        /// <summary>
        /// Remembers the previous value of the transmission type. Needed
        /// because assigning the shift delegate during each frame causes a lot of GC.
        /// </summary>
        private TransmissionShiftType _prevTransmissionType;

        private bool _repeatInputFlag;

        /// <summary>
        /// Limits the null-output warning in ForwardStep to a single log instead of one per substep.
        /// </summary>
        private bool _nullOutputWarned;

        /// <summary>
        /// Limits the null-shiftDelegate warning (External type with no assigned delegate) to a single log.
        /// </summary>
        private bool _nullShiftDelegateWarned;

        private Coroutine _shiftCoroutine;

        /// <summary>
        /// Timer needed to prevent manual transmission from slipping out of gear too soon when hold in gear is enabled,
        /// which could happen in FixedUpdate() runs twice for one Update() and the shift flag is reset
        /// resulting in gearbox thinking it has no shift input.
        /// </summary>
        private float _slipOutOfGearTimer;

        private float _smoothedThrottleInput;

        [ShowInTelemetry]
        private float _targetDownshiftRPM;

        [ShowInTelemetry]
        private float _targetUpshiftRPM;

        [Tooltip(
            "Full-throttle RPM at which the automatic transmission shifts up. With variable shift point enabled the actual point drops below this at lighter throttle.")]
        [SerializeField]
        [ShowInTelemetry]
        private float _upshiftRPM = 2800;

        /// <summary>
        /// Cached downstream inertia from QueryInertia pass. Refreshed once per physics tick.
        /// </summary>
        private float _cachedDownstreamInertia;

        /// <summary>
        /// Time.fixedTime the downstream inertia was last cached. Keying on gearIndex alone missed
        /// wheel geometry and differential ratio changes, which do not need a gear change.
        /// </summary>
        [NonSerialized]
        private float _downstreamInertiaTime = -1f;

        /// <summary>
        /// Time.fixedTime the shift decision last ran, plus the substep time accumulated since. The
        /// decision is per tick, not per substep, but the delegate still needs the full tick's dt.
        /// </summary>
        [NonSerialized]
        private float _shiftDecisionTime = -1f;

        [NonSerialized]
        private float _shiftDecisionDt;

        /// <summary>
        /// Set when ShiftInto refuses a request because the gearbox is busy, so ForwardStep leaves the
        /// edge-latched input flags alone and the request is retried next tick.
        /// </summary>
        [NonSerialized]
        private bool _shiftRequestBlocked;

        /// <summary>
        /// Latches the no-clutch rejection so triedToShiftWithoutClutch is edge-triggered.
        /// </summary>
        [NonSerialized]
        private bool _clutchShiftRejected;

        /// <summary>
        /// Limits the out-of-range Gear assignment warning to a single log.
        /// </summary>
        [NonSerialized]
        private bool _gearRangeWarned;

        /// <summary>
        /// Reusable yield so the shift coroutine advances on the physics clock without allocating.
        /// </summary>
        private static readonly WaitForFixedUpdate WaitOneFixedUpdate = new();

        /// <summary>
        /// Largest fraction of the upshift point the downshift point may sit at. Guarantees a shift band.
        /// </summary>
        private const float DOWNSHIFT_BAND_FACTOR = 0.7f;

        /// <summary>
        /// Fraction of the shift band a skipped upshift must clear the downshift point by.
        /// </summary>
        private const float UPSHIFT_SKIP_MARGIN_FRACTION = 0.05f;

        /// <summary>
        /// Depth cap for output-subtree walks; the powertrain graph is not checked for cycles.
        /// </summary>
        private const int MAX_POWERTRAIN_DEPTH = 32;

        /// <summary>
        /// Wheels reachable from this transmission's output, resolved on first use.
        /// </summary>
        [NonSerialized]
        private List<WheelComponent> _drivenWheels;

        [NonSerialized] public float referenceShiftRPM;

        /// <summary>Pre-14.0 name of <see cref="referenceShiftRPM" />.</summary>
        [Obsolete("Renamed to referenceShiftRPM.")]
        public float ReferenceShiftRPM => referenceShiftRPM;

        /// <summary>
        /// Full-load RPM at which the automatic transmission shifts down. With variable shift point on, the
        /// live point drops below this at lighter throttle; use TargetDownshiftRPM for the current value.
        /// </summary>
        public float DownshiftRPM
        {
            get { return _downshiftRPM; }
            // Mathf.Clamp()
            set { _downshiftRPM = value < 0f ? 0f : value; }
        }

        /// <summary>
        /// Live downshift threshold used for shift decisions, derived from DownshiftRPM scaled by load and
        /// adjusted for incline. Equals DownshiftRPM at full throttle.
        /// </summary>
        public float TargetDownshiftRPM
        {
            get { return _targetDownshiftRPM; }
        }

        /// <summary>
        /// Full-load RPM at which the automatic transmission shifts up. With variable shift point on, the
        /// live point drops below this at lighter throttle; use TargetUpshiftRPM for the current value.
        /// </summary>
        public float UpshiftRPM
        {
            get { return _upshiftRPM; }
            // Mathf.Clamp()
            set { _upshiftRPM = value < 0f ? 0f : value; }
        }

        /// <summary>
        /// Live upshift threshold used for shift decisions, derived from UpshiftRPM scaled by load and
        /// adjusted for incline. Equals UpshiftRPM at full throttle.
        /// </summary>
        public float TargetUpshiftRPM
        {
            get { return _targetUpshiftRPM; }
        }

        /// <summary>
        /// 0 for neutral, less than 0 for reverse gears and larger than 0 for forward gears.
        /// Use 'ShiftInto' to set gear.
        /// </summary>
        public int Gear
        {
            get { return IndexToGear(gearIndex); }
            set
            {
                // With no gears there is no valid index; clamping would leave gearIndex at -1 and the
                // getter would report reverse, swapping throttle and brake on a gearless vehicle.
                int maxIndex = gears.Count - 1;
                if (maxIndex < 0)
                {
                    return;
                }

                // Clamp into the gears list; scripted sets are not bounds-checked like ShiftInto.
                int index = GearToIndex(value);
                if (index < 0 || index > maxIndex)
                {
                    if (!_gearRangeWarned)
                    {
                        _gearRangeWarned = true;
                        Debug.LogWarning($"{name}: gear {value} is outside the gears list; clamping.");
                    }

                    index = index < 0 ? 0 : maxIndex;
                }

                gearIndex = index;
            }
        }

        /// <summary>
        /// Returns the current gear name as a string, e.g. "R", "R2", "N" or "1"
        /// </summary>
        public string GearName
        {
            get
            {
                int gear = Gear;

                if (_gearNameCache.TryGetValue(gear, out string gearName))
                {
                    return gearName;
                }

                if (gear == 0)
                {
                    gearName = "N";
                }
                else if (gear > 0)
                {
                    gearName = Gear.ToString();
                }
                else
                {
                    gearName = "R" + -gear;
                }

                _gearNameCache[gear] = gearName;
                return gearName;
            }
        }


        protected override void VC_Initialize()
        {
            UpdateGearCounts();
            Gear = 0;

            if (transmissionType == TransmissionShiftType.AutomaticSequential_Obsolete)
            {
                transmissionType = TransmissionShiftType.Automatic;
            }

            _downstreamInertiaTime = -1f;
            _shiftDecisionTime     = -1f;
            _shiftDecisionDt       = 0f;
            _drivenWheels          = null;
            _slipOutOfGearTimer    = 0f;

            AssignShiftDelegate();

            base.VC_Initialize();
        }


        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            inertia = 0.02f;
            gears = new List<float> { -2.216f, 0f, 3.274f, 2.093f, 1.439f, 1.084f, 0.817f, 0.651f, };
            triedToShiftWithoutClutch = new UnityEvent();
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                Gear             = 0;
                currentGearRatio = 0f;
                if (_shiftCoroutine != null)
                {
                    vehicleController.StopCoroutine(_shiftCoroutine);
                }

                isShifting               = false;
                isPostShiftBanActive     = false;
                _isShiftCoroutineRunning = false;
                _downstreamInertiaTime   = -1f;
                _shiftDecisionTime       = -1f;
                _shiftDecisionDt         = 0f;
                _drivenWheels            = null;
                _slipOutOfGearTimer      = 0f;

                return true;
            }

            return false;
        }


        public override void VC_Validate(VehicleController vc)
        {
            base.VC_Validate(vc);

            if (gears == null || gears.Count == 0)
            {
                PC_LogWarning(
                    vc,
                    $"Gears list is empty on {vc.name}. Configure gears in the VehicleController > PWR > Transmission tab.");
                return;
            }

            // Not gated on list size: the neutral slot is whatever sits at index reverseGearCount, so a
            // list without a zero entry silently treats a live ratio as neutral.
            if (gears.All(g => g != 0))
            {
                PC_LogWarning(
                    vc,
                    "There is no neutral gear. There should be one neutral gear in the gears list, placed in between the reverse" +
                    " (negative) and forward (positive) gears. Example gears list: -3, 0, 3, 2, 1.");
            }

            if (gears.Count > 2)
            {
                if (!gears.Any(g => g < 0) && vc.GetComponent<MotorcycleModuleWrapper>() == null)
                {
                    PC_LogWarning(
                        vc,
                        "Gears list does not have any reverse gears. Reverse gears should be added first to the gears list and " +
                        "should be negative. Example gears list: -3, 0, 3, 2, 1.");
                }

                if (!gears.Any(g => g > 0))
                {
                    PC_LogWarning(
                        vc,
                        "Gears list does not have any forward gears. Forward gears should be added after the reverse (negative)" +
                        " and neutral (0) gears and should be positive. Example gears list: -3, 0, 3, 2, 1.");
                }

                // Gear <-> index mapping assumes neutral sits right after the reverse gears; anything else
                // silently maps displayed gears onto the wrong ratios.
                int negativeCount = gears.Count(g => g < 0);
                int neutralCount  = gears.Count(g => g == 0f);
                if (neutralCount > 1 || (neutralCount == 1 && gears[negativeCount] != 0f))
                {
                    PC_LogWarning(
                        vc,
                        "Gears list is out of order. It must hold the reverse (negative) ratios first, then a single" +
                        " neutral (0), then the forward (positive) ratios. Example gears list: -3, 0, 3, 2, 1.");
                }

                // GearToIndex maps R1 onto the entry next to neutral, so the reverse ratios run
                // tallest-first - the opposite order to the forward gears.
                for (int i = 0; i + 1 < negativeCount; i++)
                {
                    if (gears[i] <= gears[i + 1])
                    {
                        PC_LogWarning(
                            vc,
                            "Reverse gears are out of order. They are listed tallest first, so their magnitude has to" +
                            " increase toward neutral - the opposite of the forward gears. Example: -6.5, -8.2, -10.8, 0, 11.7, 9.2.");
                        break;
                    }
                }
            }

            if (!(finalGearRatio > Vehicle.SMALL_NUMBER) || float.IsInfinity(finalGearRatio))
            {
                PC_LogWarning(
                    vc,
                    $"Final gear ratio ({finalGearRatio}) must be a finite positive value; zero leaves the vehicle" +
                    " permanently in neutral and negative reverses every gear. Using 1 instead.");
            }

            if (transmissionType == TransmissionShiftType.CVT)
            {
                // CVT needs: reverse(s), neutral, max ratio, min ratio = at least 4 gears
                if (gears.Count < reverseGearCount + 3)
                {
                    PC_LogWarning(vc,
                        "CVT requires at least 4 entries in gears list: reverse ratio(s), neutral (0), " +
                        "max ratio (low gear), min ratio (overdrive). E.g. { -2.5, 0, 2.5, 0.5 }");
                }
                else
                {
                    float maxRatio = gears[reverseGearCount + 1];
                    float minRatio = gears[reverseGearCount + 2];
                    if (minRatio >= maxRatio)
                    {
                        PC_LogWarning(vc,
                            $"CVT min ratio ({minRatio}) must be less than max ratio ({maxRatio}). " +
                            "The 3rd gear entry is max (low), 4th is min (overdrive).");
                    }
                    if (minRatio <= 0 || maxRatio <= 0)
                    {
                        PC_LogWarning(vc, "CVT forward ratios must be positive values.");
                    }
                }
            }

            if (_upshiftRPM > vc.powertrain.engine.revLimiterRPM || _downshiftRPM > vc.powertrain.engine.revLimiterRPM)
            {
                PC_LogWarning(vc, "Shift RPM exceeds engine rev limiter RPM.");
            }

            if (_upshiftRPM <= _downshiftRPM)
            {
                PC_LogWarning(vc,
                    $"Upshift RPM ({_upshiftRPM}) should be greater than downshift RPM ({_downshiftRPM}).");
            }

            // The band has to be at least as wide as the biggest RPM drop a single upshift costs, or the
            // box downshifts straight back and hunts at the postShiftBan rate.
            float tightestStep = 1f;
            for (int i = 0; i + 1 < gears.Count; i++)
            {
                if (gears[i] <= 0f || gears[i + 1] <= 0f)
                {
                    continue;
                }

                float step = gears[i + 1] / gears[i];
                tightestStep = step < tightestStep ? step : tightestStep;
            }

            if (_upshiftRPM * tightestStep <= _downshiftRPM)
            {
                PC_LogWarning(vc,
                    $"Shift band {_downshiftRPM}-{_upshiftRPM} RPM is narrower than the largest gear step" +
                    $" ({tightestStep:F2}). Post-shift RPM lands below the downshift point, so the transmission" +
                    " will hunt between two gears. Widen the band or close up the gear ratios.");
            }

            if (vc.powertrain.engine.engineType == EngineComponent.EngineType.ICE &&
                DownshiftRPM < vc.powertrain.engine.idleRPM)
            {
                PC_LogWarning(
                    vc,
                    $"Downshift RPM ({DownshiftRPM}) set to a lower value than the engine idle RPM ({vc.powertrain.engine.idleRPM}).");
            }

            // Calculate default position if not set
            if (position == Vector3.zero && vc != null)
            {
                Vector3 dims = vc.dimensions;
                position = new Vector3(0f, dims.y * 0.25f, dims.z * 0.05f);  // Just behind engine, slightly above center
            }
        }


        /// <summary>
        /// Mean absolute angular velocity of the wheels this transmission actually drives.
        /// The CVT closes its ratio loop on output shaft speed, so free-rolling axles must not be in it.
        /// </summary>
        private float GetDrivenWheelAngularVelocity()
        {
            if (_drivenWheels == null)
            {
                _drivenWheels = new List<WheelComponent>();
                CollectDrivenWheels(_output, 0);
            }

            int count = _drivenWheels.Count;
            if (count == 0)
            {
                return 0f;
            }

            float sum = 0f;
            int validCount = 0;
            for (int i = 0; i < count; i++)
            {
                WheelComponent wheel = _drivenWheels[i];
                if (wheel == null || !wheel.wheelController) continue;
                float angVel = wheel.wheelController.wheel.angularVelocity;
                sum += angVel < 0f ? -angVel : angVel;
                validCount++;
            }

            return validCount > 0 ? sum / validCount : 0f;
        }


        /// <summary>
        /// Walks the output subtree collecting wheels. Depth-capped because nothing validates the
        /// powertrain graph for cycles.
        /// </summary>
        private void CollectDrivenWheels(PowertrainComponent comp, int depth)
        {
            if (comp == null || depth > MAX_POWERTRAIN_DEPTH)
            {
                return;
            }

            if (comp is WheelComponent wheel)
            {
                _drivenWheels.Add(wheel);
                return;
            }

            CollectDrivenWheels(comp.Output, depth + 1);

            if (comp is DifferentialComponent diff)
            {
                CollectDrivenWheels(diff.OutputB, depth + 1);
            }
        }


        /// <summary>
        /// Updates currentGearRatio for the substep. Called before engine integration so the query and
        /// torque passes share one ratio per substep.
        /// </summary>
        public void RecalculateGearRatio(float dt)
        {
            UpdateGearCounts();
            currentGearRatio = CalculateTotalGearRatio(dt);
        }


        /// <summary>
        /// One guarded final drive ratio for every ratio calculation. Zero would make each gear read as
        /// neutral with no warning anywhere, negative would reverse the whole gearbox.
        /// </summary>
        private float EffectiveFinalGearRatio
        {
            get { return finalGearRatio > Vehicle.SMALL_NUMBER && !float.IsInfinity(finalGearRatio) ? finalGearRatio : 1f; }
        }


        private float CalculateTotalGearRatio(float DeltaTime)
        {
            // Malformed gears list or out-of-range scripted gear set; treat as neutral.
            if (gearIndex < 0 || gearIndex >= gears.Count)
            {
                return 0f;
            }

            // The neutral slot is a list position, not a ratio. Honour the position so a list authored
            // without a zero entry cannot leave the wheels coupled while every consumer reads neutral.
            if (gearIndex == reverseGearCount)
            {
                return 0f;
            }

            float safeFinalRatio = EffectiveFinalGearRatio;

            if (transmissionType == TransmissionShiftType.CVT)
            {
                // gears[reverseGearCount + 1] = max ratio (low gear), [+2] = min ratio (overdrive)
                float cvtMaxRatio = gears.Count > reverseGearCount + 1 ? gears[reverseGearCount + 1] : 2.5f;
                float cvtMinRatio = gears.Count > reverseGearCount + 2 ? gears[reverseGearCount + 2] : cvtMaxRatio * 0.2f;

                // In reverse, use reverse gear ratio
                if (gearIndex < reverseGearCount)
                    return gears[gearIndex] * safeFinalRatio;

                float avgWheelAngVel = GetDrivenWheelAngularVelocity();
                float throttle = vehicleController.powertrain.engine.throttlePosition;

                float idleRPM = vehicleController.powertrain.engine.idleRPM;
                float revLimiterRPM = vehicleController.powertrain.engine.revLimiterRPM;

                float targetRPM;
                if (throttle < Vehicle.INPUT_DEADZONE)
                {
                    // Coast: track a low RPM for mild engine braking. Freezing the ratio here kept
                    // overdrive engaged down to a stop and bogged the engine on re-application.
                    targetRPM = Mathf.Lerp(idleRPM, revLimiterRPM, cvtTargetRPMPercent * CVT_COAST_TARGET_FACTOR);
                }
                else
                {
                    // Interpolate target RPM: low throttle = efficiency, high throttle = power
                    float minTargetRPM = Mathf.Lerp(idleRPM, revLimiterRPM, cvtTargetRPMPercent * 0.7f);
                    float maxTargetRPM = Mathf.Lerp(idleRPM, revLimiterRPM, cvtTargetRPMPercent * 1.3f);
                    targetRPM = Mathf.Lerp(minTargetRPM, maxTargetRPM, throttle);
                }

                // engineRPM = wheelAngVel * ratio * finalGearRatio * (60 / 2π)
                float targetAngVel = targetRPM * (2f * Mathf.PI / 60f);

                float targetRatio;
                if (avgWheelAngVel > 0.1f)
                {
                    targetRatio = targetAngVel / avgWheelAngVel / safeFinalRatio;
                    targetRatio = Mathf.Clamp(targetRatio, cvtMinRatio, cvtMaxRatio);
                }
                else
                {
                    // At standstill, use max ratio for launch
                    targetRatio = cvtMaxRatio;
                }

                // Smooth transition to target ratio
                float currentRatioNormalized = currentGearRatio / safeFinalRatio;
                if (currentRatioNormalized < Vehicle.SMALL_NUMBER)
                    currentRatioNormalized = cvtMaxRatio;

                float cvtSmoothAlpha = 1f - Mathf.Exp(-cvtResponseRate * DeltaTime);
                float smoothedRatio = currentRatioNormalized + (targetRatio - currentRatioNormalized) * cvtSmoothAlpha;

                return smoothedRatio * safeFinalRatio;
            }

            return gears[gearIndex] * safeFinalRatio;
        }


        /// <summary>
        /// Calculates the would-be RPM if none of the wheels was slipping.
        /// </summary>
        /// <returns> RPM as it would be if the wheels are not slipping or in the air. </returns>
        private float CalculateNoSlipRPM()
        {
            float vehicleLocalVelocity = vehicleController.localForwardVelocity;

            // Get the average wheel RPM as if there was no slip.
            float angVelSum = 0f;
            int validWheelCount = 0;
            int wheelCount = vehicleController.powertrain.wheelCount;
            if (wheelCount == 0) return 0f;
            for (int i = 0; i < wheelCount; i++)
            {
                WheelComponent wheelComponent = vehicleController.powertrain.wheels[i];
                if (wheelComponent == null || !wheelComponent.wheelController) continue;
                float wheelRadius = wheelComponent.wheelController.wheel.radius;
                if (wheelRadius > 0.001f) // Avoid division by zero or very small radius
                {
                    angVelSum += vehicleLocalVelocity / wheelRadius;
                    validWheelCount++;
                }
            }

            if (validWheelCount == 0) return 0f;
            return UnitConverter.AngularVelocityToRPM(angVelSum / validWheelCount) *
                   currentGearRatio;
        }


        /// <summary>
        /// Gets the total gear ratio for the specified gear, including final drive ratio.
        /// </summary>
        /// <param name="g">Gear number (-1 for reverse, 0 for neutral, 1+ for forward gears)</param>
        /// <returns>Combined gear ratio (transmission gear × final drive ratio)</returns>
        /// <remarks>
        /// The full input-to-output ratio. Higher multiplies more torque and lowers top speed.
        /// </remarks>
        public float GetGearRatio(int g)
        {
            int index = GearToIndex(g);
            if (index < 0 || index >= gears.Count)
            {
                return 0f;
            }

            // Neutral is a list position, so the slot reports decoupled even when authored with a ratio.
            if (index == reverseGearCount)
            {
                return 0f;
            }

            return gears[index] * EffectiveFinalGearRatio;
        }


        public override float QueryAngularVelocity(float angularVelocity, float dt)
        {
            inputAngularVelocity = angularVelocity;

            if (_output == null ||
                (currentGearRatio <= Vehicle.SMALL_NUMBER && currentGearRatio >= -Vehicle.SMALL_NUMBER))
            {
                outputAngularVelocity = 0f;
                return angularVelocity;
            }

            outputAngularVelocity = inputAngularVelocity / currentGearRatio;
            return _output.QueryAngularVelocity(outputAngularVelocity, dt) * currentGearRatio;
        }


        public override float QueryInertia(float DeltaTime)
        {
            if (_output == null ||
                (currentGearRatio <= Vehicle.SMALL_NUMBER && currentGearRatio >= -Vehicle.SMALL_NUMBER))
            {
                return inertia;
            }

            // Refresh once per physics tick rather than on gear change: the downstream total also moves
            // with wheel geometry and differential ratios, neither of which needs a shift.
            if (_downstreamInertiaTime != Time.fixedTime)
            {
                _cachedDownstreamInertia = _output.QueryInertia(DeltaTime);
                _downstreamInertiaTime = Time.fixedTime;
            }

            return inertia + _cachedDownstreamInertia / (currentGearRatio * currentGearRatio);
        }


        /// <summary>
        /// Converts axle RPM to engine RPM for the given gear in the Gears list.
        /// </summary>
        public float ReverseTransmitRPM(float inputRPM, int g)
        {
            int index = GearToIndex(g);
            if (index < 0 || index >= gears.Count)
            {
                return 0f;
            }

            // Neutral is a list position, so the slot reports decoupled even when authored with a ratio.
            if (index == reverseGearCount)
            {
                return 0f;
            }

            float outRpm = inputRPM * gears[index] * EffectiveFinalGearRatio;
            // Mathf.Abs()
            return outRpm < 0f ? -outRpm : outRpm;
        }


        private void AssignShiftDelegate()
        {
            if (transmissionType == TransmissionShiftType.Manual)
            {
                shiftDelegate = ManualShift;
            }
            else if (transmissionType == TransmissionShiftType.Automatic)
            {
                shiftDelegate = AutomaticShift;
            }
            else if (transmissionType == TransmissionShiftType.CVT)
            {
                shiftDelegate = CVTShift;
            }
            // External keeps the user-assigned delegate, but drops a built-in one left over from a previous type.
            else if (shiftDelegate == ManualShift || shiftDelegate == AutomaticShift || shiftDelegate == CVTShift)
            {
                shiftDelegate = null;
            }
        }


        private void UpdateGearCounts()
        {
            forwardGearCount = 0;
            reverseGearCount = 0;
            int gearCount = gears.Count;
            for (int i = 0; i < gearCount; i++)
            {
                float gear = gears[i];
                if (gear > 0)
                {
                    forwardGearCount++;
                }
                else if (gear < 0)
                {
                    reverseGearCount++;
                }
            }
        }


        public override float ForwardStep(float torque, float inertiaSum, float DeltaTime)
        {
            inputTorque  = torque;
            inputInertia = inertiaSum;

            if (_output == null)
            {
                if (!_nullOutputWarned)
                {
                    PC_LogWarning(vehicleController, "Transmission output is null.");
                    _nullOutputWarned = true;
                }
                return inputTorque;
            }

            // currentGearRatio is set per substep in RecalculateGearRatio (before engine integration).
            // Gear counts come from there too.

            // The shift decision is per tick, not per substep: its inputs are per-tick input flags and
            // repeating it re-issued the same request up to 8 times. The delegate still gets the whole
            // tick's dt so its filters integrate at the same rate.
            _shiftDecisionDt += DeltaTime;
            if (_shiftDecisionTime != Time.fixedTime)
            {
                _shiftDecisionTime = Time.fixedTime;

                if (_prevTransmissionType != transmissionType)
                {
                    AssignShiftDelegate();
                }

                _prevTransmissionType = transmissionType;

                referenceShiftRPM = CalculateNoSlipRPM();
                if (shiftDelegate != null)
                {
                    shiftDelegate.Invoke(vehicleController, _shiftDecisionDt);
                }
                else if (!_nullShiftDelegateWarned)
                {
                    // Only External can leave this null; built-in types always assign it.
                    PC_LogWarning(vehicleController,
                        "Transmission type is External but shiftDelegate is not assigned. Assign it from your code or pick a built-in transmission type.");
                    _nullShiftDelegateWarned = true;
                }

                _shiftDecisionDt = 0f;

                // Reset any input related to shifting, now that the shifting has been processed. A
                // request the gearbox was too busy to take keeps its flags so it is retried next tick.
                if (!_shiftRequestBlocked)
                {
                    vehicleController.input.ResetShiftFlags();
                }

                _shiftRequestBlocked = false;
            }

            // Run the physics step
            // No output, simply return the torque to the sender
            if (_output == null)
            {
                return torque;
            }

            // In neutral, do not send any torque but update components downstream
            if (currentGearRatio <= Vehicle.SMALL_NUMBER && currentGearRatio >= -Vehicle.SMALL_NUMBER)
            {
                outputTorque  = 0;
                outputInertia = 0f; // neutral disconnects inertia
                _output.ForwardStep(outputTorque, outputInertia, DeltaTime);
                return 0f; // neutral returns no torque to engine
            }

            // Always send torque to keep wheels updated
            outputTorque  = torque * currentGearRatio;
            outputInertia = (inertiaSum + inertia) * (currentGearRatio * currentGearRatio);
            return _output.ForwardStep(torque * currentGearRatio, outputInertia, DeltaTime) / currentGearRatio;
        }


        public override float QueryReturnTorque()
        {
            // Neutral: no torque coupling
            if (currentGearRatio <= Vehicle.SMALL_NUMBER && currentGearRatio >= -Vehicle.SMALL_NUMBER)
            {
                return 0f;
            }

            // Scale return torque by inverse gear ratio (same as ForwardStep)
            return (_output?.QueryReturnTorque() ?? 0f) / currentGearRatio;
        }


        /// <summary>
        /// Shifts into given gear. 0 for neutral, less than 0 for reverse and above 0 for forward gears.
        /// Does nothing if the target gear is equal to the current gear.
        /// </summary>
        public void ShiftInto(int targetGear, bool instant = false)
        {
            int  currentGear            = Gear;
            bool isShiftFromOrToNeutral = targetGear == 0 || currentGear == 0;

            // Check if shift can happen at all
            if (targetGear == currentGear || targetGear < VehicleInputStates.NO_SHIFT_THRESHOLD || _damage == 1f)
            {
                return;
            }

            // Convert gear to gear list index
            int targetIndex = GearToIndex(targetGear);

            // Check for gear list bounds
            if (targetIndex < 0 || targetIndex >= gears.Count)
            {
                return;
            }

            // Refuse the shift while the clutch is still engaged above the threshold. input.Clutch is
            // the pedal (1 = pressed = disengaged), so engagement is its complement. Manual only; the
            // automatic and CVT delegates have no driver clutch and re-request the same shift every tick.
            if (transmissionType == TransmissionShiftType.Manual &&
                1f - Mathf.Clamp01(vehicleController.input.Clutch) > clutchInputShiftThreshold)
            {
                // Edge-triggered so the event fires once per rejected request, not once per tick.
                if (!_clutchShiftRejected)
                {
                    _clutchShiftRejected = true;
                    triedToShiftWithoutClutch.Invoke();
                }

                return;
            }

            _clutchShiftRejected = false;

            // Airborne shifts are refused before the coroutine starts; bailing from inside it after it
            // had stopped its predecessor used to leak isPostShiftBanActive and freeze the gearbox.
            if (!shiftInAir && !vehicleController.IsGrounded())
            {
                return;
            }

            if (isShifting || (!isShiftFromOrToNeutral && isPostShiftBanActive))
            {
                _shiftRequestBlocked = true;
                return;
            }

            _shiftCoroutine = vehicleController.StartCoroutine(ShiftCoroutine(currentGear, targetGear,
                                                                   isShiftFromOrToNeutral || instant));

            // If in neutral, reset the repeated input flag
            if (targetGear == 0)
            {
                _repeatInputFlag = false;
            }
        }


        private IEnumerator ShiftCoroutine(int currentGear, int targetGear, bool instant)
        {
            // If already shifting, stop the previous shift coroutine to allow interruption. Its ban is
            // cleared too; this coroutine re-raises it if it applies.
            if (_isShiftCoroutineRunning && _shiftCoroutine != null)
            {
                vehicleController.StopCoroutine(_shiftCoroutine);
                _isShiftCoroutineRunning = false;
                isShifting = false;
                isPostShiftBanActive = false;
            }

            _isShiftCoroutineRunning = true;

            bool isManual      = transmissionType == TransmissionShiftType.Manual;
            bool applyShiftBan = !isManual || !ignorePostShiftBanInManual;

            // Immediately start a shift ban to prevent repeated shifts while this one has not finished
            if (applyShiftBan)
            {
                isPostShiftBanActive = true;
            }

            isShifting    = true;
            shiftProgress = 0f;

            // Calculate effective shift duration including damage effects
            float effectiveShiftDuration = shiftDuration * (1f + _damage * (damageShiftDurationMultiplier - 1f));

            // Elapsed physics time, advanced once per FixedUpdate. shiftProgress drives the clutch torque
            // cut, which is sampled per FixedUpdate, so measuring it on the render clock made the depth
            // of the cut at the ratio swap a function of frame rate.
            // WaitForFixedUpdate resumes at the end of the step it was yielded from, and every consumer
            // of isShifting (engine throttle cut, clutch modulation, TCS) has already run by then, hence
            // the explicit wait for the clock to move. An instant shift used to set and clear isShifting
            // inside one ForwardStep call where nothing could see it, and wrote Gear into a substep whose
            // currentGearRatio was already fixed.
            float shiftStartTime = Time.fixedTime;
            float halfDuration   = effectiveShiftDuration * 0.5f;
            if (instant)
            {
                shiftProgress = 0.5f;
                while (Time.fixedTime <= shiftStartTime)
                {
                    yield return WaitOneFixedUpdate;
                }
            }
            else
            {
                while (Time.fixedTime - shiftStartTime < halfDuration || Time.fixedTime <= shiftStartTime)
                {
                    shiftProgress = (Time.fixedTime - shiftStartTime) / effectiveShiftDuration;
                    yield return WaitOneFixedUpdate;
                }
            }

            // Do the shift at the half-point of shift duration
            Gear = targetGear;
            if (currentGear < targetGear)
            {
                onUpshift.Invoke();
            }
            else
            {
                onDownshift.Invoke();
            }

            onShift.Invoke();

            // Run the second half of the shift timer
            if (!instant)
            {
                while (Time.fixedTime - shiftStartTime < effectiveShiftDuration)
                {
                    shiftProgress = (Time.fixedTime - shiftStartTime) / effectiveShiftDuration;
                    yield return WaitOneFixedUpdate;
                }
            }

            // Shift has finished
            shiftProgress = 1f;
            isShifting    = false;

            // Post-shift ban prevents auto transmission hunting; manual skips it by default
            // (ignorePostShiftBanInManual) as blocking user input feels unresponsive.
            if (applyShiftBan)
            {
                float banStartTime = Time.fixedTime;
                while (Time.fixedTime - banStartTime < postShiftBan)
                {
                    yield return WaitOneFixedUpdate;
                }

                isPostShiftBanActive = false;
            }

            _isShiftCoroutineRunning = false;
        }


        /// <summary>
        /// Handles CVT shifting - only D/N/R transitions, no gear steps.
        /// The ratio is continuously variable and handled in CalculateTotalGearRatio().
        /// </summary>
        private void CVTShift(VehicleController vc, float DeltaTime)
        {
            float vehicleSpeed = vc.Speed;
            float throttleInput = vc.input.InputSwappedThrottle;
            float brakeInput = vc.input.InputSwappedBrakes;
            int currentGear = Gear;

            // CVT only has R (-1), N (0), D (1) - no gear numbers within drive
            if (currentGear == 0) // Neutral
            {
                if (automaticTransmissionDNRShiftType == AutomaticTransmissionDNRShiftType.Auto)
                {
                    if (throttleInput > Vehicle.INPUT_DEADZONE)
                        ShiftInto(1);
                    else if (brakeInput > Vehicle.INPUT_DEADZONE)
                        ShiftInto(-1);
                }
                else if (automaticTransmissionDNRShiftType == AutomaticTransmissionDNRShiftType.RequireShiftInput)
                {
                    if (vc.input.ShiftUp || vc.input.ShiftInto == 1)
                        ShiftInto(1);
                    else if (vc.input.ShiftDown || vc.input.ShiftInto == -1)
                        ShiftInto(-1);
                }
                else if (automaticTransmissionDNRShiftType == AutomaticTransmissionDNRShiftType.RepeatInput)
                {
                    if (!_repeatInputFlag && throttleInput < Vehicle.INPUT_DEADZONE && brakeInput < Vehicle.INPUT_DEADZONE)
                        _repeatInputFlag = true;

                    if (_repeatInputFlag)
                    {
                        if (throttleInput > Vehicle.INPUT_DEADZONE)
                            ShiftInto(1);
                        else if (brakeInput > Vehicle.INPUT_DEADZONE)
                            ShiftInto(-1);
                    }
                }
            }
            else if (currentGear < 0) // Reverse
            {
                if (automaticTransmissionDNRShiftType == AutomaticTransmissionDNRShiftType.RequireShiftInput)
                {
                    if (vc.input.ShiftUp || vc.input.ShiftInto == 0)
                        ShiftInto(0);
                    else if (vc.input.ShiftInto == 1 && vehicleSpeed < dnrSpeedThreshold)
                        ShiftInto(1);
                }
                else
                {
                    if (vehicleSpeed < dnrSpeedThreshold && throttleInput < Vehicle.INPUT_DEADZONE)
                        ShiftInto(0);
                }
            }
            else // Forward (Drive)
            {
                if (automaticTransmissionDNRShiftType == AutomaticTransmissionDNRShiftType.RequireShiftInput)
                {
                    if (vc.input.ShiftDown || vc.input.ShiftInto == 0)
                        ShiftInto(0);
                    else if (vc.input.ShiftInto == -1 && vehicleSpeed < dnrSpeedThreshold)
                        ShiftInto(-1);
                }
                else
                {
                    if (vehicleSpeed < dnrSpeedThreshold && throttleInput < Vehicle.INPUT_DEADZONE)
                        ShiftInto(0);
                }
            }
        }


        /// <summary>
        /// Handles automatic and automatic sequential shifting.
        /// </summary>
        private void AutomaticShift(VehicleController vc, float DeltaTime)
        {
            float vehicleSpeed  = vc.Speed;
            float throttleInput = vc.input.InputSwappedThrottle;
            float brakeInput    = vc.input.InputSwappedBrakes;
            int   currentGear   = Gear;

            // Assign base shift points
            _targetDownshiftRPM = _downshiftRPM;
            _targetUpshiftRPM   = _upshiftRPM;

            // Configured Upshift/Downshift RPMs are the full-load shift points. Lighter load pulls both
            // down together by the same factor, so the band keeps its ratio at every load and low gears
            // can't hunt. Anchoring at the top also lets the point vary even when it is tuned near redline.
            if (variableShiftPoint)
            {
                // Smooth throttle so the shift point does not jump and cause gear hunting.
                float throttleSmoothAlpha = 1f - Mathf.Exp(-2.0f * DeltaTime);
                _smoothedThrottleInput += (throttleInput - _smoothedThrottleInput) * throttleSmoothAlpha;

                // Mathf.Clamp01()
                float smoothedThrottle01 = _smoothedThrottleInput < 0f ? 0f : (_smoothedThrottleInput > 1f ? 1f : _smoothedThrottleInput);
                float revLimiterRPM = vc.powertrain.engine.revLimiterRPM;

                // 1 at full throttle, down to (1 - variableShiftIntensity) when coasting.
                float loadScale = 1f - variableShiftIntensity * (1f - smoothedThrottle01);
                _targetUpshiftRPM   = _upshiftRPM   * loadScale;
                _targetDownshiftRPM = _downshiftRPM * loadScale;

                // Floor the downshift point above idle. Keep the upshift point under the rev limiter and
                // above downshiftMin/0.7 so the band cannot invert at high variableShiftIntensity.
                float downshiftMin = vc.powertrain.engine.idleRPM * 1.1f;
                float upshiftMax = revLimiterRPM * 0.97f;
                // Cap the floor under the limiter so a low-rev engine (limiter near idle) can't freeze in gear.
                // Mathf.Min()
                float upshiftMin = downshiftMin / 0.7f;
                upshiftMin = upshiftMin > upshiftMax ? upshiftMax : upshiftMin;
                // Mathf.Clamp()
                _targetUpshiftRPM = _targetUpshiftRPM < upshiftMin ? upshiftMin : (_targetUpshiftRPM > upshiftMax ? upshiftMax : _targetUpshiftRPM);

                // Mathf.Clamp()
                float downshiftMax = _targetUpshiftRPM * DOWNSHIFT_BAND_FACTOR;
                _targetDownshiftRPM = _targetDownshiftRPM < downshiftMin ? downshiftMin : (_targetDownshiftRPM > downshiftMax ? downshiftMax : _targetDownshiftRPM);

                // Incline pushes both points up so heavy vehicles don't upshift early on a climb.
                // Mathf.Clamp01()
                float inclineTemp = Vector3.Dot(vc.vehicleTransform.forward, Vector3.up) * inclineEffectCoeff;
                float inclineModifier = inclineTemp < 0f ? 0f : (inclineTemp > 1f ? 1f : inclineTemp);
                _targetUpshiftRPM   += revLimiterRPM * inclineModifier;
                _targetDownshiftRPM += revLimiterRPM * inclineModifier;

                // A climb may deliberately push the upshift point above the limiter to hold gear,
                // but the downshift threshold must remain reachable and below the shift-band ceiling.
                float inclinedDownshiftMax = _targetUpshiftRPM * DOWNSHIFT_BAND_FACTOR;
                float limiterDownshiftMax  = revLimiterRPM * 0.97f;
                if (inclinedDownshiftMax > limiterDownshiftMax)
                {
                    inclinedDownshiftMax = limiterDownshiftMax;
                }
                if (_targetDownshiftRPM > inclinedDownshiftMax)
                {
                    _targetDownshiftRPM = inclinedDownshiftMax;
                }
            }
            else
            {
                // Same band guarantee the variable path gets. Nothing else constrains the serialized
                // points, and a band narrower than a gear step hunts at the postShiftBan rate.
                float downshiftMax = _targetUpshiftRPM * DOWNSHIFT_BAND_FACTOR;
                _targetDownshiftRPM = _targetDownshiftRPM > downshiftMax ? downshiftMax : _targetDownshiftRPM;
            }

            // In neutral
            if (currentGear == 0)
            {
                if (automaticTransmissionDNRShiftType == AutomaticTransmissionDNRShiftType.Auto)
                {
                    if (throttleInput > Vehicle.INPUT_DEADZONE)
                    {
                        ShiftInto(1);
                    }
                    else if (brakeInput > Vehicle.INPUT_DEADZONE)
                    {
                        ShiftInto(-1);
                    }
                }
                else if (automaticTransmissionDNRShiftType == AutomaticTransmissionDNRShiftType.RequireShiftInput)
                {
                    if (vc.input.ShiftUp || vc.input.ShiftInto == 1)
                    {
                        ShiftInto(1);
                    }
                    else if (vc.input.ShiftDown || vc.input.ShiftInto == -1)
                    {
                        ShiftInto(-1);
                    }
                }
                else if (automaticTransmissionDNRShiftType == AutomaticTransmissionDNRShiftType.RepeatInput)
                {
                    if (_repeatInputFlag == false && throttleInput < Vehicle.INPUT_DEADZONE &&
                        brakeInput < Vehicle.INPUT_DEADZONE)
                    {
                        _repeatInputFlag = true;
                    }

                    if (_repeatInputFlag)
                    {
                        if (throttleInput > Vehicle.INPUT_DEADZONE)
                        {
                            ShiftInto(1);
                        }
                        else if (brakeInput > Vehicle.INPUT_DEADZONE)
                        {
                            ShiftInto(-1);
                        }
                    }
                }
            }
            // In reverse
            else if (currentGear < 0)
            {
                // Shift into neutral
                if (automaticTransmissionDNRShiftType == AutomaticTransmissionDNRShiftType.RequireShiftInput)
                {
                    if (vc.input.ShiftUp || vc.input.ShiftInto == 0)
                    {
                        ShiftInto(0);
                    }
                    // Speed guard mirrors the forward->reverse and CVT siblings; blocks a high-speed reverse->drive flip.
                    else if (vc.input.ShiftInto == 1 && vehicleSpeed < dnrSpeedThreshold)
                    {
                        ShiftInto(1);
                    }
                }
                else
                {
                    if (vehicleSpeed < dnrSpeedThreshold &&
                        (brakeInput > Vehicle.INPUT_DEADZONE || throttleInput < Vehicle.INPUT_DEADZONE))
                    {
                        ShiftInto(0);
                    }
                }

                // Reverse upshift
                float absGearMinusOne = currentGear - 1;
                absGearMinusOne = absGearMinusOne < 0 ? -absGearMinusOne : absGearMinusOne;
                if (referenceShiftRPM > TargetUpshiftRPM && absGearMinusOne <= reverseGearCount)
                {
                    ShiftInto(currentGear - 1);
                }
                // Reverse downshift
                else if (referenceShiftRPM < TargetDownshiftRPM && currentGear < -1)
                {
                    ShiftInto(currentGear + 1);
                }
            }
            // In forward
            else
            {
                if (vehicleSpeed > dnrSpeedThreshold)
                {
                    // Upshift
                    if (currentGear < forwardGearCount && referenceShiftRPM > TargetUpshiftRPM)
                    {
                        if (!isSequential && allowUpshiftGearSkipping)
                        {
                            int g = currentGear;

                            while (g < forwardGearCount)
                            {
                                g++;

                                float wouldBeEngineRPM = ReverseTransmitRPM(referenceShiftRPM / currentGearRatio, g);
                                // Margin as a fraction of the shift band. shiftDuration was used here as a
                                // dimensionless weight, which it is not - it is a time in seconds.
                                float skipMargin = (_targetUpshiftRPM - _targetDownshiftRPM) * UPSHIFT_SKIP_MARGIN_FRACTION;
                                if (wouldBeEngineRPM < _targetDownshiftRPM + skipMargin)
                                {
                                    g--;
                                    break;
                                }
                            }

                            if (g != currentGear)
                            {
                                ShiftInto(g);
                            }
                        }
                        else
                        {
                            ShiftInto(currentGear + 1);
                        }
                    }
                    // Downshift
                    else if (referenceShiftRPM < TargetDownshiftRPM)
                    {
                        // Non-sequential
                        if (!isSequential && allowDownshiftGearSkipping)
                        {
                            if (currentGear != 1)
                            {
                                int g = currentGear;
                                while (g > 1)
                                {
                                    g--;
                                    float wouldBeEngineRPM =
                                        ReverseTransmitRPM(referenceShiftRPM / currentGearRatio, g);
                                    if (wouldBeEngineRPM > _targetUpshiftRPM)
                                    {
                                        g++;
                                        break;
                                    }
                                }

                                if (g != currentGear)
                                {
                                    ShiftInto(g);
                                }
                            }
                            else if (vehicleSpeed < dnrSpeedThreshold && throttleInput < Vehicle.INPUT_DEADZONE
                                                                      && automaticTransmissionDNRShiftType !=
                                                                      AutomaticTransmissionDNRShiftType
                                                                         .RequireShiftInput)
                            {
                                ShiftInto(0);
                            }
                        }
                        // Sequential
                        else
                        {
                            if (currentGear != 1)
                            {
                                ShiftInto(currentGear - 1);
                            }
                            else if (vehicleSpeed < dnrSpeedThreshold && throttleInput < Vehicle.INPUT_DEADZONE &&
                                     brakeInput < Vehicle.INPUT_DEADZONE
                                     && automaticTransmissionDNRShiftType !=
                                     AutomaticTransmissionDNRShiftType.RequireShiftInput)
                            {
                                ShiftInto(0);
                            }
                        }
                    }
                }
                // Shift into neutral
                else
                {
                    if (automaticTransmissionDNRShiftType != AutomaticTransmissionDNRShiftType.RequireShiftInput)
                    {
                        if (throttleInput < Vehicle.INPUT_DEADZONE)
                        {
                            ShiftInto(0);
                        }
                    }
                    else
                    {
                        if (vc.input.ShiftDown || vc.input.ShiftInto == 0)
                        {
                            ShiftInto(0);
                        }
                        else if (vc.input.ShiftInto == -1 && vc.Speed < dnrSpeedThreshold)
                        {
                            ShiftInto(-1);
                        }
                    }
                }
            }
        }


        private int GearToIndex(int g)
        {
            return g + reverseGearCount;
        }


        private int IndexToGear(int g)
        {
            return g - reverseGearCount;
        }


        private void ManualShift(VehicleController vc, float DeltaTime)
        {
            if (vc.input.ShiftUp)
            {
                ShiftInto(Gear + 1);
                return;
            }

            if (vc.input.ShiftDown)
            {
                ShiftInto(Gear - 1);
                return;
            }

            int shiftIntoSignal = vc.input.ShiftInto;
            if (shiftIntoSignal > VehicleInputStates.NO_SHIFT_THRESHOLD)
            {
                ShiftInto(shiftIntoSignal);
                _slipOutOfGearTimer = 0;
            }
            else if (holdToKeepInGear)
            {
                _slipOutOfGearTimer += DeltaTime;
                if (Gear != 0 && _slipOutOfGearTimer > 0.1f)
                {
                    ShiftInto(0);
                }
            }
        }


        /// <summary>
        /// Gets the world position of the transmission component.
        /// </summary>
        /// <param name="vc">The vehicle controller.</param>
        /// <returns>Transmission position in world space.</returns>
        public override Vector3 GetWorldPosition(VehicleController vc)
        {
            if (vc == null)
            {
                return Vector3.zero;
            }

            Transform vTransform = vc.vehicleTransform ?? vc.transform;
            return vTransform.TransformPoint(position);
        }


#if UNITY_EDITOR
        /// <summary>
        /// Draws transmission gizmo as a cylinder shape.
        /// </summary>
        public override void VC_DrawGizmos()
        {
            base.VC_DrawGizmos();

            if (vehicleController == null)
            {
                return;
            }

            if (!Application.isPlaying)
            {
                LoadComponentFromHash(vehicleController, ref _output, ref outputNameHash);
            }

            Vector3 worldPos = GetWorldPosition(vehicleController);

            if (_output != null)
            {
                DrawShaftGizmo(vehicleController, worldPos, _output, outputTorque);
            }

            Vector3 dimensions = vehicleController.dimensions;
            float scale = Mathf.Max(dimensions.x, dimensions.y, dimensions.z) * 0.045f;

            Transform vTransform = vehicleController.vehicleTransform ?? vehicleController.transform;

            Vector3 direction = _output != null
                ? (_output.GetWorldPosition(vehicleController) - worldPos).normalized
                : -vTransform.forward;

            UnityEditor.Handles.color = new Color(0f, 1f, 1f, 1f);
            UnityEditor.Handles.ConeHandleCap(0, worldPos, Quaternion.LookRotation(direction), scale, EventType.Repaint);
        }
#endif
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Powertrain
{
    [CustomPropertyDrawer(typeof(TransmissionComponent))]
    public partial class TransmissionComponentDrawer : PowertrainComponentDrawer
    {
        private TransmissionComponent tc;


        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            tc = SerializedPropertyHelper.GetTargetObjectOfProperty(property) as TransmissionComponent;
            if (tc == null)
            {
                return false;
            }

            SerializedProperty transmissionType = property.FindPropertyRelative("transmissionType");
            TransmissionComponent.TransmissionShiftType type =
                (TransmissionComponent.TransmissionShiftType)transmissionType.enumValueIndex;

            DrawCommonProperties();

            drawer.BeginSubsection("Position");
            drawer.Field("position");
            drawer.EndSubsection();

            drawer.BeginSubsection("General");
            drawer.Field("transmissionType");
            drawer.Field("shiftInAir");
            drawer.EndSubsection();

            if (type != TransmissionComponent.TransmissionShiftType.CVT)
            {
                drawer.BeginSubsection("Shifting");
                if (!drawer.Field("isSequential").boolValue)
                {
                    drawer.Field("allowUpshiftGearSkipping");
                    drawer.Field("allowDownshiftGearSkipping");
                }

                drawer.Field("shiftDuration", true, "s");
                drawer.Field("damageShiftDurationMultiplier");
                drawer.Field("postShiftBan",  true, "s");
                drawer.Field("clutchInputShiftThreshold");

                if (Application.isPlaying)
                {
                    drawer.Label("Status: " +
                                 $"{(tc.isShifting ? " Shifting" : "--------")} | " +
                                 $"{(tc.isPostShiftBanActive ? " Post Shift Ban" : "-------------")}");
                }

                if (type != TransmissionComponent.TransmissionShiftType.Manual)
                {
                    drawer.Field("automaticTransmissionDNRShiftType", true, null, "D/N/R Shift Type");
                    drawer.Field("dnrSpeedThreshold",                 true, null, "D/N/R Speed Threshold");
                    drawer.Field("_upshiftRPM",                       true, "rpm");
                    drawer.Field("_downshiftRPM",                     true, "rpm");
                    if (Application.isPlaying)
                    {
                        drawer.Label("Reference RPM:\t" + tc.referenceShiftRPM);
                    }

                    if (drawer.Field("variableShiftPoint").boolValue)
                    {
                        drawer.Field("variableShiftIntensity");
                        drawer.Field("inclineEffectCoeff");
                        drawer.Info(
                            "High Incline Effect Coefficient values can prevent vehicle from changing gears as it is possible to get the Target Upshift RPM value higher than Rev Limiter RPM value. " +
                            "This is intentional to prevent heavy vehicles from upshifting on steep inclines.");
                        if (Application.isPlaying)
                        {
                            drawer.Label("Target Upshift RPM: " + tc.TargetUpshiftRPM);
                            drawer.Label("Target Downshift RPM: " + tc.TargetDownshiftRPM);
                        }
                    }

                    drawer.EndSubsection();
                }
                else
                {
                    drawer.Field("holdToKeepInGear");
                    drawer.Field("ignorePostShiftBanInManual");
                    drawer.EndSubsection();
                }
            }
            else
            {
                // CVT-specific settings
                drawer.BeginSubsection("CVT Settings");
                drawer.Field("cvtTargetRPMPercent", true, null, "Target RPM %");
                drawer.Field("cvtResponseRate");
                drawer.Field("shiftDuration",                 true, "s");
                drawer.Field("damageShiftDurationMultiplier");
                drawer.Field("postShiftBan",                  true, "s");
                drawer.Info("Shift timing applies only to direct R<->D changes; N transitions are instant. The CVT ratio itself is continuous.");
                drawer.Field("automaticTransmissionDNRShiftType", true, null, "D/N/R Shift Type");
                drawer.Field("dnrSpeedThreshold", true, null, "D/N/R Speed Threshold");

                // Show current CVT info
                if (tc.gears != null && tc.gears.Count >= 4)
                {
                    int rc = tc.gears.Count(g => g < 0);
                    if (tc.gears.Count > rc + 2)
                    {
                        drawer.Label($"Max Ratio (low gear): {tc.gears[rc + 1]:F2}");
                        drawer.Label($"Min Ratio (overdrive): {tc.gears[rc + 2]:F2}");
                    }
                }
                if (Application.isPlaying)
                {
                    drawer.Label($"Current Ratio: {tc.currentGearRatio:F2}");
                }
                drawer.EndSubsection();
            }

            drawer.BeginSubsection("Gearing");
            if (Application.isPlaying)
            {
                drawer.Label($"Current gear: {tc.Gear}");
                drawer.Label($"Current gear ratio:\t{tc.currentGearRatio}");
            }

            drawer.Field("finalGearRatio");
            drawer.ReorderableList("gears");
            if (type == TransmissionComponent.TransmissionShiftType.CVT)
            {
                drawer.Info("CVT gears format: [Reverse], [0 = Neutral], [Max ratio (low)], [Min ratio (overdrive)]");
            }
            drawer.EndSubsection();

            // TOP SPEEDS PER GEAR
            VehicleController vc = property.serializedObject.targetObject as VehicleController;

            if (vc)
            {
                WheelController wc = vc.gameObject.GetComponentInChildren<WheelController>();

                if (wc)
                {
                    drawer.BeginSubsection("Top Speed Per Gear");

                    float revLimiterRPM = vc.powertrain.engine.revLimiterRPM;
                    float wheelRadius   = wc.wheel.radius;

                    if (tc.gears != null)
                    {
                        int reverseGearCount = tc.gears.Count(g => g < 0);
                        for (int i = 0; i < tc.gears.Count; i++)
                        {
                            if (i == reverseGearCount)
                            {
                                continue;
                            }

                            float  gearRatio = tc.gears[i];
                            float  wheelRPM  = revLimiterRPM / (gearRatio * tc.finalGearRatio);
                            float  topSpeed  = wheelRadius * (2f * Mathf.PI / 60f) * wheelRPM;
                            string prefix    = i < reverseGearCount ? "R" : i == reverseGearCount ? "N" : "D";
                            drawer.Label($"{prefix}{Mathf.Abs(i - reverseGearCount)}:" +
                                         $"\t{topSpeed:0.0} m/s | " +
                                         $"{topSpeed * 3.6f:0.0} km/h" +
                                         $" | {topSpeed * 2.24f:0.0} mph");
                        }
                    }

                    drawer.EndSubsection();
                }
            }

            drawer.BeginSubsection("Events");
            drawer.Field("onShift");
            drawer.Field("onUpshift");
            drawer.Field("onDownshift");
            if (type == TransmissionComponent.TransmissionShiftType.Manual)
            {
                drawer.Field("triedToShiftWithoutClutch");
            }

            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
