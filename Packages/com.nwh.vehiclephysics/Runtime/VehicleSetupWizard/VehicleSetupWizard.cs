// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System.Collections.Generic;
using System.Linq;
using NWH.Common.Cameras;
using NWH.Common.CoM;
using NWH.Common.Input;
using NWH.Common.Utility;
using NWH.VehiclePhysics2.Input;
using NWH.VehiclePhysics2.Modules.MotorcycleModule;
using NWH.VehiclePhysics2.Powertrain;
using NWH.VehiclePhysics2.Powertrain.Wheel;
using NWH.WheelController3D;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.SetupWizard
{
    /// <summary>
    /// Automated vehicle setup tool that configures a VehicleController from a 3D model.
    /// Can be used through the editor inspector or called at runtime via scripting.
    /// Requires a model with separate wheel GameObjects and Unity-correct scale (1,1,1), rotation, and pivots.
    /// </summary>
    public partial class VehicleSetupWizard : MonoBehaviour
    {
        private const  float IdleRpmRatio              = 0.15f;
        private const  float ClutchEngagementRatio     = 0.2f;
        private const  float MinClutchEngagementRange  = 300f;
        private const  float MaxClutchEngagementRange  = 1000f;
        private const  float UpshiftRatio              = 0.7f;
        private const  float DownshiftRatio            = 0.3f;
        private const  float DefaultSpringLength       = 0.35f;
        private const  float DefaultSpringForceScale   = 1.4f;
        private const  float DefaultDamperRateScale    = 1.4f;
        private const  float MinWheelRadius            = 0.05f;
        private const  float MaxWheelRadius            = 1f;
        private const  string EnterExitPointTag        = "EnterExitPoint";

        private static readonly string[] RequiredTags = { "Vehicle", "Wheel" };

        // Anisotropic, roll-low tensor for motorcycles (pitch, yaw, roll). Roll inertia is the lean
        // controller's denominator (torque/I), so it must match what the MotorcycleModule gains assume -
        // a flat tensor makes the same gains lean far too lazily. Cuboid estimate understates a bike's
        // roll inertia (no rider, point-mass), so an explicit value is used instead of CalculateInertiaTensor.
        private static readonly Vector3 MotorcycleInertiaTensor = new(160f, 110f, 70f);

        /// <summary>
        /// Vehicle width in meters. Used for inertia tensor calculation.
        /// </summary>
        public float width = 1.8f;

        /// <summary>
        /// Vehicle height in meters. Used for center of mass and inertia tensor calculation.
        /// </summary>
        public float height = 1.5f;

        /// <summary>
        /// Vehicle length in meters. Used for inertia tensor calculation.
        /// </summary>
        public float length = 4.5f;

        /// <summary>
        /// When enabled, adds a default vehicle camera with CameraMouseDrag component and CameraChanger to the vehicle.
        /// </summary>
        [Tooltip("Should a default vehicle camera and camera changer be added?")]
        public bool addCamera = true;

        /// <summary>
        /// When enabled, creates left and right enter/exit points for character interaction with the vehicle.
        /// </summary>
        [Tooltip("Should character enter/exit points be added?")]
        public bool addCharacterEnterExitPoints = true;

        /// <summary>
        /// Configuration preset that defines vehicle type-specific settings such as mass, power, suspension, etc.
        /// </summary>
        public VehicleSetupWizardPreset preset;

        /// <summary>
        /// When enabled, the VehicleSetupWizard component will be removed after successful setup completion.
        /// </summary>
        public bool removeWizardOnComplete = true;

        /// <summary>
        /// List of wheel model GameObjects, in any order. Axles and sides are sorted by position in vehicle space.
        /// </summary>
        [Tooltip("Wheel model GameObjects, in any order. Sorted front-to-back, left-to-right by position.")]
        public List<GameObject> wheelGameObjects = new();


        // Verbose setup trace, stripped from player builds. Validation LogWarning/LogError stay live.
        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        private static void Log(object message)
        {
            Debug.Log(message);
        }


        // ReSharper disable Unity.PerformanceAnalysis
        /// <summary>
        /// Creates a complete vehicle setup from a 3D model, adding all necessary components.
        /// This includes: Rigidbody, VehicleController, WheelControllers, camera (optional), and enter/exit points (optional).
        /// After running setup, call RunConfiguration to apply a VehicleSetupWizardPreset for vehicle-type-specific tuning.
        /// </summary>
        /// <param name="targetGO">Root GameObject of the vehicle model. Must have scale [1,1,1] and at least one Collider.</param>
        /// <param name="wheelGOs">Wheel model GameObjects in any order; sorted by position.</param>
        /// <param name="addCamera">When true, adds a default vehicle camera with CameraMouseDrag and CameraChanger components.</param>
        /// <param name="addCharacterEnterExitPoints">When true, creates left and right enter/exit points for character interaction.
        /// Skipped with a warning if the EnterExitPoint tag is not defined.</param>
        /// <param name="width">Vehicle width in meters, used for inertia tensor calculation.</param>
        /// <param name="height">Vehicle height in meters, used for center of mass and inertia tensor calculation.</param>
        /// <param name="length">Vehicle length in meters, used for inertia tensor calculation.</param>
        /// <returns>The newly created VehicleController component if setup succeeds, or null if setup fails.</returns>
        public static VehicleController RunSetup(GameObject targetGO, List<GameObject> wheelGOs,
            bool addCamera = true, bool addCharacterEnterExitPoints = true, float width = 1.8f, float height = 1.5f, float length = 4.5f)
        {
            Log("======== VEHICLE SETUP START ========");

            // ***** Get cached values *****
            Transform transform = targetGO.transform;

            // ***** Check for scale issues *****
            if (transform.localScale != Vector3.one)
            {
                Debug.LogError(
                    "Scale of a parent object should be [1,1,1] for Rigidbody and VehicleController to function properly.");

                return null;
            }

            // ***** Add body collider (if needed) *****
            Collider[] colliders = targetGO.GetComponentsInChildren<Collider>();
            if (colliders.Length == 0)
            {
                Debug.LogError(
                    "No colliders present on the vehicle. Attach at least one collider (BoxCollider, MeshCollider, etc.)!");
                return null;
            }

            // ***** Abort if WheelControllers already exist (re-running would duplicate wheels) *****
            WheelController[] existingWheelControllers = targetGO.GetComponentsInChildren<WheelController>(true);
            if (existingWheelControllers.Length > 0)
            {
                Debug.LogError(
                    $"Vehicle already has {existingWheelControllers.Length} WheelController(s). Remove them before running setup to avoid duplicate wheels. Aborting.");
                return null;
            }

            // Tag assignment throws when a package tag was not imported. Validate every tag before
            // the first mutation so a first-run setup cannot leave a half-built vehicle behind.
            if (!ValidateRequiredTags())
            {
                return null;
            }

            if (addCharacterEnterExitPoints && !TagExists(EnterExitPointTag))
            {
                Debug.LogWarning(
                    $"'{EnterExitPointTag}' tag is not defined, skipping enter/exit points. Add it in Project Settings > Tags and Layers to generate them.");
                addCharacterEnterExitPoints = false;
            }

            #if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                Undo.RegisterCompleteObjectUndo(targetGO, "Run Vehicle Setup Wizard");
            }
            #endif

            // ***** Set vehicle tag *****
            targetGO.tag = "Vehicle";

            // ***** Add rigidbody *****
            Log($"Adding Rigidbody to {targetGO.name}");

            Rigidbody vehicleRigidbody = targetGO.gameObject.GetComponent<Rigidbody>();
            if (!vehicleRigidbody)
            {
                vehicleRigidbody = AddTrackedComponent<Rigidbody>(targetGO);
                if (!vehicleRigidbody)
                {
                    Debug.LogError(
                        "Failed to add a Rigidbody. Make sure the target GameObject is active and does not already restrict adding one.");
                    return null;
                }
            }

            RecordTracked(vehicleRigidbody);
            vehicleRigidbody.mass                 = 1400f;
            vehicleRigidbody.interpolation        = RigidbodyInterpolation.Interpolate;
            vehicleRigidbody.collisionDetectionMode = CollisionDetectionMode.Continuous;
            vehicleRigidbody.ResetCenterOfMass();
            vehicleRigidbody.ResetInertiaTensor();

            // ***** Create WheelController GOs and add WheelControllers *****
            foreach (GameObject wheelObject in wheelGOs)
            {
                if (wheelObject == null)
                {
                    Debug.LogWarning("Null entry in the wheel GameObjects list. Skipping.");
                    continue;
                }

                string objName = $"{wheelObject.name}_WheelController";

                Log($"Creating new wheel controller object {objName}");

                GameObject wcGo = CreateTrackedGameObject(objName);
                wcGo.tag = "Wheel";
                SetTrackedParent(wcGo.transform, transform);

                // Wheel position, vehicle rotation
                wcGo.transform.SetPositionAndRotation(wheelObject.transform.position, transform.rotation);

                Log($"   |-> Adding WheelController to {wcGo.name}");

                WheelController wheelController = AddTrackedComponent<WheelController>(wcGo);

                if (wcGo.GetComponent<FrictionBase>() == null)
                {
                    AddTrackedComponent<StandardFriction>(wcGo);
                    Log($"   |-> Added StandardFriction to {wcGo.name}");
                }

                wheelController.FindOrSpawnVisualContainers();

                // The controller transform is the spring mount, not the wheel centre. Start with the
                // visual at half travel (the visual-container default); RunConfiguration refines this
                // from the final spring force and length.
                float initialRestLength = wheelController.spring.maxLength * 0.5f;
                wcGo.transform.position = wheelObject.transform.position + transform.up * initialRestLength;
                SetTrackedParent(wheelObject.transform, wheelController.wheel.rotatingContainer.transform);
                wheelObject.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

                // Attempt to find radius and width. Wheel pivots are often empty with the mesh on a child.
                MeshRenderer mr = wheelObject.GetComponentInChildren<MeshRenderer>();
                if (mr)
                {
                    (float wheelRadius, float wheelWidth) = VehicleUtility.DetectWheelDimensions(wheelObject);

                    if (wheelRadius < MinWheelRadius || wheelRadius > MaxWheelRadius)
                    {
                        Debug.LogWarning(
                            $"Detected unusual wheel radius of {wheelRadius}. Using default. Adjust WheelController's radius field manually.");
                    }
                    else
                    {
                        Log($"   |-> Setting radius to {wheelRadius}");
                        wheelController.wheel.radius = wheelRadius;
                    }

                    if (wheelWidth < 0.02f || wheelWidth > 1f || wheelWidth > wheelRadius)
                    {
                        Debug.LogWarning(
                            $"Detected unusual wheel width of {wheelWidth}. Using default. Adjust WheelController's width field manually.");
                    }
                    else
                    {
                        Log($"   |-> Setting width to {wheelWidth}");
                        wheelController.wheel.width = wheelWidth;
                    }
                }
                else
                {
                    Debug.LogWarning(
                        $"Radius and width could not be auto configured. Wheel {wheelObject.name} does not contain a MeshRenderer.");
                }
            }

            // ***** Add VehicleController *****
            VehicleController vehicleController = targetGO.GetComponent<VehicleController>();
            if (!vehicleController)
            {
                Log($"Adding VehicleController to {targetGO.name}");

                vehicleController = AddTrackedComponent<VehicleController>(targetGO);
            }
            else
            {
                Debug.LogWarning(
                    $"{targetGO.name} already has a VehicleController. Setup resets it to defaults and rebuilds the powertrain from the wheels created above.");
                RecordTracked(vehicleController);
            }

            // SetDefaults is the only route to Powertrain.VC_SetDefaults, which discovers the
            // WheelControllers and builds the wheel groups and differentials. Must run whether or not
            // the VehicleController is new, otherwise the powertrain stays empty and configuration aborts.
            vehicleController.dimensions = new Vector3(width, height, length);
            vehicleController.SetDefaults();

            // Match the hierarchy to the powertrain's front-to-back, left-to-right order.
            foreach (WheelComponent wheel in vehicleController.powertrain.wheels)
            {
                if (wheel != null && wheel.wheelController)
                {
                    wheel.wheelController.transform.SetAsLastSibling();
                }
            }

            vehicleRigidbody.centerOfMass = VehicleUtility.CalculateCenterOfMass(vehicleController,  -height * 0.1f);
            
            // ***** Add camera *****
            if (addCamera)
            {
                Log("Adding Cameras.");

                GameObject camerasContainer = CreateTrackedGameObject("Cameras");
                SetTrackedParent(camerasContainer.transform, transform);

                Log("Adding a camera follow.");

                GameObject cameraGO = CreateTrackedGameObject("Vehicle Camera");
                SetTrackedParent(cameraGO.transform, camerasContainer.transform);
                Transform t = vehicleController.transform;
                cameraGO.transform.SetPositionAndRotation(t.position, t.rotation);

                Camera camera = AddTrackedComponent<Camera>(cameraGO);
                camera.fieldOfView = 80f;

                AddTrackedComponent<AudioListener>(cameraGO);

                CameraMouseDrag cameraMouseDrag = AddTrackedComponent<CameraMouseDrag>(cameraGO);
                cameraMouseDrag.target = vehicleController.transform;
                cameraMouseDrag.tag    = "MainCamera";

                // Add last so initialization finds the camera.
                AddTrackedComponent<CameraChanger>(camerasContainer);
            }

            // ***** Add enter/exit points *****
            if (addCharacterEnterExitPoints)
            {
                Log("Adding enter/exit points.");

                GameObject leftPoint  = CreateTrackedGameObject("LeftEnterExitPoint");
                GameObject rightPoint = CreateTrackedGameObject("RightEnterExitPoint");

                SetTrackedParent(leftPoint.transform, transform);
                SetTrackedParent(rightPoint.transform, transform);

                leftPoint.transform.position  = transform.position - transform.right;
                rightPoint.transform.position = transform.position + transform.right;

                leftPoint.tag  = EnterExitPointTag;
                rightPoint.tag = EnterExitPointTag;
            }

            // ***** Validate setup *****
            Log("Validating setup.");

            // Run VC_Validate() on VehicleController which will report if there are any problems with the setup.
            vehicleController.Validate();

            // Check if there are any InputProviders present.
            #if UNITY_EDITOR
            if (!FindAnyObjectByType<VehicleInputProviderBase>())
            {
                Debug.LogWarning(
                    "No VehicleInputProviders present in the scene. Make sure to add one or the vehicle will not receive any player input. " +
                    "Add InputSystemVehicleInputProvider for InputSystem (recommended), or InputManagerVehicleInputProvider for InputManager, there are others available too.");
            }

            if (!FindAnyObjectByType<SceneInputProviderBase>())
            {
                Debug.LogWarning(
                    "No SceneInputProviders present in the scene. Make sure to add one or camera and other controls will not get any player input." +
                    "Add InputSystemSceneInputProvider for InputSystem (recommended), or InputManagerSceneInputProvider for InputManager, there are others available too.");
            }

            EditorUtility.SetDirty(vehicleController);
            #endif

            Log("Setup done.");

            Log("======== VEHICLE SETUP END ========");

            return vehicleController;
        }


        // ReSharper disable Unity.PerformanceAnalysis
        /// <summary>
        /// Applies vehicle-type-specific configuration settings to a VehicleController using a preset.
        /// Configures mass, inertia, powertrain (engine, clutch, transmission, differentials), suspension, sound, and modules.
        /// Call this after RunSetup to tune the vehicle for a specific vehicle type (car, sports car, truck, motorcycle, etc.).
        /// </summary>
        /// <param name="vehicle">The VehicleController to configure.</param>
        /// <param name="preset">Preset containing vehicle-type-specific settings such as mass, power, gearing, and suspension parameters.</param>
        public static void RunConfiguration(VehicleController vehicle, VehicleSetupWizardPreset preset)
        {
            // Run checks
            if (!preset)
            {
                Debug.LogError("Configuration can not be ran with null VehicleSetupWizardPreset.");
                return;
            }

            Log($"=== RUNNING CONFIGURATION ({preset.name}) ===");

            List<WheelController> wheelControllers = vehicle.GetComponentsInChildren<WheelController>().ToList();
            if (wheelControllers.Count == 0)
            {
                Debug.LogError("Vehicle does not have any wheels. Stopping configuration.");
                return;
            }

            if (vehicle.powertrain.wheels.Count == 0)
            {
                Debug.LogError("Vehicle powertrain has no wheels configured. Run powertrain auto-setup first.");
                return;
            }

            WheelController gearingWheel = null;
            foreach (WheelComponent wheel in vehicle.powertrain.wheels)
            {
                if (wheel == null || !wheel.wheelController) continue;
                gearingWheel = wheel.wheelController;
                break;
            }

            if (!gearingWheel)
            {
                Debug.LogError("Vehicle powertrain has no assigned WheelControllers. Run powertrain auto-setup first.");
                return;
            }

            if (preset.vehicleType == VehicleSetupWizardPreset.VehicleType.Motorcycle)
            {
                if (vehicle.powertrain.wheels.Count != 2)
                {
                    Debug.LogError("Wheel count for a motorcycle needs to be 2.");
                    return;
                }
            }

            // Record mutated objects so the edits land in the setup undo group.
            Rigidbody            rb   = vehicle.GetComponent<Rigidbody>();
            VariableCenterOfMass vcom = vehicle.GetComponent<VariableCenterOfMass>();
            RecordTracked(vehicle);
            RecordTracked(rb);
            RecordTracked(vcom);
            foreach (WheelController recordWc in wheelControllers)
            {
                RecordTracked(recordWc);
            }

            // Preset dimensions are authoritative; CoM and inertia derive from them.
            vehicle.dimensions        = new Vector3(preset.width, preset.height, preset.length);
            rb.mass                   = preset.mass;
            rb.automaticInertiaTensor = false;
            rb.centerOfMass           = VehicleUtility.CalculateCenterOfMass(vehicle, -preset.height * 0.1f);
            rb.inertiaTensor          = VehicleUtility.CalculateInertiaTensor(preset.mass, vehicle.dimensions);

            if (vcom)
            {
                vcom.baseMass = preset.mass;

                if (preset.vehicleType == VehicleSetupWizardPreset.VehicleType.Motorcycle)
                {
                    vcom.useDefaultInertia = false;
                    vcom.inertiaTensor     = MotorcycleInertiaTensor;
                }
            }

            vehicle.stateSettings = preset.vehicleType switch
            {
                // State settings
                VehicleSetupWizardPreset.VehicleType.SemiTruck => Resources.Load(
                                                                          "NWH Vehicle Physics 2/Defaults/SemiTruckStateSettings")
                                                                      as StateSettings,
                VehicleSetupWizardPreset.VehicleType.Trailer => Resources.Load(
                                                                        "NWH Vehicle Physics 2/Defaults/TrailerStateSettings")
                                                                    as StateSettings,
                _ => Resources.Load("NWH Vehicle Physics 2/Defaults/DefaultStateSettings") as StateSettings,
            };

            // Powertrain
            EngineComponent       engine       = vehicle.powertrain.engine;
            ClutchComponent       clutch       = vehicle.powertrain.clutch;
            TransmissionComponent transmission = vehicle.powertrain.transmission;
            float                 inertiaBase  = GetEngineInertiaBasedOnVehicleType(preset.vehicleType);

            // Calculate RPMs based on max RPM
            float maxRPM              = preset.engineMaxRPM;
            float idleRPM             = maxRPM * IdleRpmRatio;
            float clutchEngagementRPM = maxRPM * ClutchEngagementRatio;
            // Band sized from the idle->engage gap so lockup finishes just above the engage point.
            float clutchEngagementRange = Mathf.Clamp(clutchEngagementRPM - idleRPM, MinClutchEngagementRange, MaxClutchEngagementRange);
            float downshiftRPM = maxRPM * DownshiftRatio;
            float upshiftRPM   = maxRPM * UpshiftRatio;

            // Engine
            engine.inertia       = inertiaBase;
            engine.idleRPM       = idleRPM;
            engine.maxPower      = preset.enginePower;
            engine.revLimiterRPM = preset.engineMaxRPM;
            engine.forcedInduction.useForcedInduction =
                preset.vehicleType == VehicleSetupWizardPreset.VehicleType.SportsCar;
            engine.UpdatePeakPowerAndTorque();
            float enginePeakPowerAngVel = UnitConverter.RPMToAngularVelocity(engine.EstimatedPeakPowerRPM);
            float enginePeakTorque =
                PowertrainComponent.PowerInKWToTorque(enginePeakPowerAngVel, engine.EstimatedPeakPower);

            // Clutch
            clutch.inertia                        = inertiaBase * 0.4f;
            clutch.engagementRPM                  = clutchEngagementRPM;
            clutch.engagementRange                = clutchEngagementRange;
            vehicle.powertrain.clutch.slipTorque = Mathf.Max(800f, enginePeakTorque * 4f);

            // Transmission
            transmission.inertia = inertiaBase * 0.2f;
            float shiftDuration = preset.vehicleType == VehicleSetupWizardPreset.VehicleType.SemiTruck ? 0.4f : 0.2f;
            vehicle.powertrain.transmission.shiftDuration = shiftDuration;
            vehicle.powertrain.transmission.postShiftBan  = 0.3f + shiftDuration;
            vehicle.powertrain.transmission.UpshiftRPM    = upshiftRPM;
            vehicle.powertrain.transmission.DownshiftRPM  = downshiftRPM;
            float finalGearRatio = 6f * (gearingWheel.wheel.radius / 0.45f) *
                                   preset.transmissionGearing;
            vehicle.powertrain.transmission.finalGearRatio = finalGearRatio;

            vehicle.powertrain.transmission.gears = preset.vehicleType switch
            {
                VehicleSetupWizardPreset.VehicleType.SportsCar => new List<float>
                {
                    -3.79f,
                    0,
                    3.08f,
                    2.19f,
                    1.63f,
                    1.29f,
                    1.03f,
                    0.84f,
                    0.66f,
                },
                VehicleSetupWizardPreset.VehicleType.SemiTruck => new List<float>
                {
                    -8f,
                    -11f,
                    0,
                    25f,
                    18f,
                    13.2f,
                    10f,
                    7.9f,
                    5.5f,
                    4.7f,
                    4.38f,
                    3.74f,
                    3.2f,
                    2.73f,
                    2.29f,
                    1.95f,
                    1.62f,
                    1.38f,
                    1.17f,
                    1f,
                    0.86f,
                    0.73f,
                },
                _ => vehicle.powertrain.transmission.gears,
            };

            // Drivetrain
            // ~3.5x mass matches the hand-tuned sample fleet (IHH/Niva/SportsCar ~3.7-4.2x); 2x under-braked.
            vehicle.brakes.maxTorque = preset.mass * 3.5f;

            // Assumes diff 0 is front, diff 1 is rear, and diff 2 is center - this is the output from the wizard setup.
            if (preset.vehicleType == VehicleSetupWizardPreset.VehicleType.Motorcycle)
            {
                vehicle.powertrain.differentials.Clear();
                vehicle.powertrain.transmission.Output =
                    vehicle.powertrain.wheels[1]; // Send power to the rear wheel directly.
            }
            else
            {
                if (vehicle.powertrain.wheels.Count == 4 && vehicle.powertrain.differentials.Count == 3)
                {
                    if (preset.drivetrainConfiguration == VehicleSetupWizardPreset.DrivetrainConfiguration.FWD)
                    {
                        vehicle.powertrain.differentials[2].biasAB = 0f;
                    }
                    else if (preset.drivetrainConfiguration == VehicleSetupWizardPreset.DrivetrainConfiguration.RWD)
                    {
                        vehicle.powertrain.differentials[2].biasAB = 1f;
                    }

                    // LSD parameters: preloadTorque + slipTorqueCoefficient + power/coast ramp angles.
                    if (preset.vehicleType == VehicleSetupWizardPreset.VehicleType.SportsCar)
                    {
                        // Race LSD (2-way)
                        vehicle.powertrain.differentials[1].preloadTorque         = 100f;
                        vehicle.powertrain.differentials[1].slipTorqueCoefficient = 0.8f;
                        vehicle.powertrain.differentials[1].powerRampAngle        = 45f;
                        vehicle.powertrain.differentials[1].coastRampAngle        = 45f;
                    }
                    else if (preset.vehicleType == VehicleSetupWizardPreset.VehicleType.OffRoad ||
                             preset.vehicleType == VehicleSetupWizardPreset.VehicleType.MonsterTruck)
                    {
                        // Off-Road LSD (2-way, strong lock)
                        vehicle.powertrain.differentials[1].preloadTorque         = 80f;
                        vehicle.powertrain.differentials[1].slipTorqueCoefficient = 0.7f;
                        vehicle.powertrain.differentials[1].powerRampAngle        = 40f;
                        vehicle.powertrain.differentials[1].coastRampAngle        = 40f;
                    }
                }
            }

            // Suspension
            float springLength = DefaultSpringLength;
            springLength *= preset.suspensionTravelCoeff;
            Debug.Assert(springLength > 0.01f, "Spring length should be >0!");
            springLength = Mathf.Clamp(springLength, 0.1f, 1f);

            foreach (WheelController wheelController in wheelControllers)
            {
                wheelController.spring.maxLength   = springLength;

                // Size mass from the wheel as detected, before the motorcycle branch below narrows
                // the width. Left alone every wheel sits at the 30 kg component default, so a truck
                // and a hatchback get the same rotating inertia.
                wheelController.wheel.autoCalculateMass = true;
                wheelController.wheel.mass              = wheelController.wheel.CalculateMass();

                // Motorcycle should be represented with a very narrow wheel
                if (preset.vehicleType == VehicleSetupWizardPreset.VehicleType.Motorcycle)
                {
                    wheelController.wheel.width = 0.03f;

                    // That width is a contact-patch fudge, not a physical one, and mass goes as
                    // radius^2 * width. Pin the mass measured above, otherwise Initialize re-derives
                    // it from 0.03 and the bike spins up on a wheel a fifth of its real inertia.
                    wheelController.wheel.autoCalculateMass = false;
                }

                // Load rating normalises the friction curves and is sized from vehicle mass and wheel
                // count, so the narrow width above does not reach it. At the flat 5400 N default a semi
                // truck and a hatchback share one grip curve. Global default stays off to protect
                // imported prefabs; the wizard opts in per wheel.
                wheelController.autoCalculateLoadRating = true;
            }
            
            VehicleUtility.ConfigureSuspension(vehicle, 0.3f, 0.3f);

            // Apply wizard defaults and preset stiffness to the load-based suspension.
            float stiffnessCoeff = Mathf.Max(0.01f, preset.suspensionStiffnessCoeff);
            float springCoeff    = DefaultSpringForceScale * stiffnessCoeff;
            float damperCoeff    = DefaultDamperRateScale * Mathf.Sqrt(stiffnessCoeff);
            foreach (WheelController wheelController in wheelControllers)
            {
                wheelController.spring.maxForce    *= springCoeff;
                wheelController.damper.bumpRate    *= damperCoeff;
                wheelController.damper.reboundRate *= damperCoeff;
            }

            // Anti-roll bar sized from the final spring rate. Single-track vehicles (motorcycle) get none.
            if (wheelControllers.Count >= 4)
            {
                foreach (WheelController wheelController in wheelControllers)
                {
                    wheelController.arbStiffness = wheelController.spring.maxForce * 0.12f;
                    wheelController.arbDamping   = wheelController.arbStiffness   * 0.08f;
                }
            }

            // Place each suspension mount above its authored wheel visual using the final spring
            // force and length. The same total sag convention is used by CalculateCenterOfMass().
            PositionWheelMountsAtStaticRideHeight(vehicle, wheelControllers);

            // The first CoM pass seeds the load distribution used to size the springs. Re-evaluate
            // height after those springs and their mount positions are final.
            rb.centerOfMass = VehicleUtility.CalculateCenterOfMass(vehicle, -preset.height * 0.1f);

            foreach (WheelGroup wheelGroup in vehicle.powertrain.wheelGroups)
            {
                if (wheelGroup.steerCoefficient == 0)
                {
                    wheelGroup.addAckerman = false;
                }

                if (preset.vehicleType == VehicleSetupWizardPreset.VehicleType.Motorcycle)
                {
                    wheelGroup.addAckerman = false;
                    wheelGroup.ToeAngle    = 0;
                }
            }

            // Sound
            AudioClip engineRunningClip = preset.vehicleType switch
            {
                VehicleSetupWizardPreset.VehicleType.SportsCar =>
                    Resources.Load(GetResourcePath("Sounds/SportsCar")) as AudioClip,
                VehicleSetupWizardPreset.VehicleType.MonsterTruck =>
                    Resources.Load(GetResourcePath("Sounds/MuscleCar")) as AudioClip,
                VehicleSetupWizardPreset.VehicleType.SemiTruck =>
                    Resources.Load(GetResourcePath("Sounds/SemiTruck")) as AudioClip,
                _ => Resources.Load(GetResourcePath("Sounds/Car")) as AudioClip,
            };

            var engineRunningComponent = vehicle.soundManager.engineRunningComponent;
            engineRunningComponent.clips.Clear();
            engineRunningComponent.engineSamples.Clear();
            if (engineRunningClip != null)
            {
                engineRunningComponent.engineSamples.Add(
                    new NWH.VehiclePhysics2.Sound.SoundComponents.EngineRunningComponent.EngineSample
                    {
                        clip = engineRunningClip,
                        baseRPM = Mathf.Max(vehicle.powertrain.engine.idleRPM,
                                            vehicle.powertrain.engine.revLimiterRPM * 0.5f)
                    });
            }

            // Modules
            if (preset.vehicleType == VehicleSetupWizardPreset.VehicleType.Motorcycle)
            {
                AddTrackedComponent<MotorcycleModuleWrapper>(vehicle.gameObject);
            }

            // Physics
            if (preset.vehicleType == VehicleSetupWizardPreset.VehicleType.Motorcycle)
            {
                rb.inertiaTensor = MotorcycleInertiaTensor;
            }

            Log($"Vehicle configured using {preset.name} preset.");
            Log("======== VEHICLE CONFIGURATION SUCCESS ========");
        }


        private static float GetEngineInertiaBasedOnVehicleType(VehicleSetupWizardPreset.VehicleType vehicleType)
        {
            switch (vehicleType)
            {
                case VehicleSetupWizardPreset.VehicleType.SemiTruck:
                    return 1.5f;
                case VehicleSetupWizardPreset.VehicleType.SportsCar:
                    return 0.2f;
                case VehicleSetupWizardPreset.VehicleType.Motorcycle:
                    return 0.15f;
                default:
                    return 0.3f;
            }
        }


        private static string GetResourcePath(string name)
        {
            return $"NWH Vehicle Physics 2/VehicleSetupWizard/{name}";
        }


        private static bool ValidateRequiredTags()
        {
            foreach (string tag in RequiredTags)
            {
                if (!TagExists(tag))
                {
                    Debug.LogError(
                        $"Vehicle setup requires the '{tag}' tag. Add it in Project Settings > Tags and Layers, then run setup again.");
                    return false;
                }
            }

            return true;
        }


        // Tag lookup throws for an undefined tag.
        private static bool TagExists(string tag)
        {
            try
            {
                GameObject.FindGameObjectWithTag(tag);
                return true;
            }
            catch (UnityException)
            {
                return false;
            }
        }


        private static void PositionWheelMountsAtStaticRideHeight(
            VehicleController vehicle, List<WheelController> wheelControllers)
        {
            Rigidbody rb = vehicle.GetComponent<Rigidbody>();
            if (rb == null || wheelControllers.Count == 0)
            {
                return;
            }

            float totalMaxForce = 0f;
            for (int i = 0; i < wheelControllers.Count; i++)
            {
                if (wheelControllers[i] != null)
                {
                    totalMaxForce += Mathf.Max(0f, wheelControllers[i].spring.maxForce);
                }
            }

            float sag = totalMaxForce > 0.001f
                            ? Mathf.Clamp(rb.mass * Physics.gravity.magnitude / totalMaxForce, 0.02f, 0.9f)
                            : 0.3f;

            for (int i = 0; i < wheelControllers.Count; i++)
            {
                WheelController wheelController = wheelControllers[i];
                if (wheelController == null || wheelController.wheel.rotatingContainer == null ||
                    wheelController.wheel.rotatingContainer.childCount == 0)
                {
                    continue;
                }

                Transform mount = wheelController.transform;
                Transform rotating = wheelController.wheel.rotatingContainer;
                Transform nonRotating = wheelController.wheel.nonRotatingContainer;
                Vector3 visualPosition = rotating.GetChild(0).position;
                float restLength = wheelController.spring.maxLength * (1f - sag);

                RecordTracked(mount);
                RecordTracked(rotating);
                RecordTracked(nonRotating);

                mount.position = visualPosition + rb.transform.up * restLength;
                rotating.localPosition = Vector3.down * restLength;
                if (nonRotating != null)
                {
                    nonRotating.localPosition = Vector3.down * restLength;
                }
            }
        }


        // Creation/mutation helpers route through Undo in editor edit-mode; fall back to plain Unity APIs at runtime.
        private static GameObject CreateTrackedGameObject(string name)
        {
            GameObject go = new(name);
            #if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                Undo.RegisterCreatedObjectUndo(go, "Run Vehicle Setup Wizard");
            }
            #endif
            return go;
        }


        private static T AddTrackedComponent<T>(GameObject go) where T : Component
        {
            #if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                return Undo.AddComponent<T>(go);
            }
            #endif
            return go.AddComponent<T>();
        }


        private static void SetTrackedParent(Transform child, Transform parent)
        {
            #if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                Undo.SetTransformParent(child, parent, "Run Vehicle Setup Wizard");
                return;
            }
            #endif
            child.SetParent(parent);
        }


        private static void RecordTracked(UnityEngine.Object obj)
        {
            #if UNITY_EDITOR
            if (!Application.isPlaying && obj)
            {
                Undo.RecordObject(obj, "Run Vehicle Setup Wizard");
            }
            #endif
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.SetupWizard
{
    [CustomEditor(typeof(VehicleSetupWizard))]
    [CanEditMultipleObjects]
    public partial class VehicleSetupWizardEditor : VehiclePhysicsNUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            VehicleSetupWizard sw = drawer.GetObject<VehicleSetupWizard>();
            if (!sw)
            {
                return false;
            }

            drawer.Info("VehicleSetupWizard can also be used from scripting and during runtime!");

            if (!sw.gameObject.GetComponentInChildren<Collider>())
            {
                drawer.Info(
                    "Vehicle has no Colliders attached. Make sure to have at least one collider (BoxCollider, SphereCollider, etc.) present" +
                    " on the body of the vehicle!", MessageType.Error);
            }
            
            drawer.Space();

            drawer.Field("width");
            drawer.Field("height");
            drawer.Field("length");

            drawer.Space();

            drawer.BeginSubsection("Preset");
            drawer.Field("preset");
            drawer.EndSubsection();

            if (!sw.preset)
            {
                drawer.Info("Select a preset to continue.");
                drawer.EndEditor(this);
                return false;
            }

            drawer.BeginSubsection("Wheels");
            if (sw.preset.vehicleType == VehicleSetupWizardPreset.VehicleType.Motorcycle)
            {
                drawer.Info(
                    "* Add both wheel GameObjects (2 wheels total), in any order. Front and rear are detected from position.\n" +
                    "* These objects should represent wheel models.\n" +
                    "* Make sure that no WheelController has been attached to the vehicle previously.\n");
            }
            else
            {
                drawer.Info(
                    "* Add all wheel GameObjects in any order. Axles and sides are detected from position, so the vehicle must face +Z.\n" +
                    "* These objects should represent wheel models.\n" +
                    "* Make sure that no WheelController has been attached to the vehicle previously.\n");
            }

            drawer.ReorderableList("wheelGameObjects");
            drawer.EndSubsection();

            drawer.BeginSubsection("Options");
            drawer.Field("addCamera");
            drawer.Field("addCharacterEnterExitPoints");
            drawer.Field("removeWizardOnComplete");

            drawer.EndSubsection();

            drawer.HorizontalRuler();

            drawer.Info(
                "InputProvider will not be added automatically to the scene. Add VehicleInputProvider and SceneInputProvider " +
                "for the used input type if they are already not present (e.g. InputSystemVehicleInputProvider and InputSystemSceneInputProvider). " +
                "Without this vehicle will not receive input.", MessageType.Warning);

            VehicleController generatedVehicleController = null;
            int               undoGroup                  = -1;
            if (drawer.Button("Run Setup"))
            {
                Undo.IncrementCurrentGroup();
                undoGroup = Undo.GetCurrentGroup();

                generatedVehicleController = VehicleSetupWizard.RunSetup(sw.gameObject, sw.wheelGameObjects,
                                                                         sw.addCamera, sw.addCharacterEnterExitPoints, sw.width, sw.height, sw.length);
                // A null controller means RunSetup already logged why it stopped.
                if (generatedVehicleController)
                {
                    VehicleSetupWizard.RunConfiguration(generatedVehicleController, sw.preset);
                }
            }

            drawer.EndEditor(this);

            // Collapse the whole setup into a single undo step.
            if (generatedVehicleController)
            {
                if (sw && sw.removeWizardOnComplete)
                {
                    Undo.DestroyObjectImmediate(sw);
                }

                Undo.SetCurrentGroupName("Run Vehicle Setup Wizard");
                Undo.CollapseUndoOperations(undoGroup);
            }

            return true;
        }


        public override bool UseDefaultMargins()
        {
            return false;
        }
    }
}

#endif
