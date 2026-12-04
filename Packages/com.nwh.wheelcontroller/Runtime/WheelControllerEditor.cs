// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#if UNITY_EDITOR

#region

using NWH.NUI;
using UnityEditor;
using UnityEngine;

#endregion

namespace NWH.WheelController3D
{
    /// <summary>
    /// Compatibility type retained for editor integrations compiled against the Beta 2 preview updater.
    /// </summary>
    /// <remarks>
    /// Preview updates are now driven by the WheelController editor lifecycle, so this type has no
    /// runtime behavior.
    /// </remarks>
    [System.Obsolete("Wheel previews are updated by the WheelController editor lifecycle.")]
    public static class WheelControllerVisualPreview
    {
    }


    /// <summary>
    /// Editor for WheelController.
    /// </summary>
    [CustomEditor(typeof(WheelController))]
    [CanEditMultipleObjects]
    public class WheelControllerEditor : WheelController3DNUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            WheelController wc = target as WheelController;
            if (wc == null)
            {
                return false;
            }

            float logoHeight = 40f;
            Rect  texRect    = drawer.positionRect;
            texRect.height = logoHeight;
            drawer.DrawEditorTexture(texRect, "Wheel Controller 3D/Editor/logo_wc3d", ScaleMode.ScaleToFit);
            drawer.Space(logoHeight + 4);

            int tabIndex = drawer.HorizontalToolbar("wc3dMenu",
                                                    new[] { "Wheel", "Suspension", "Friction", "Misc", "Debug", }, true,
                                                    true);

            if (tabIndex == 0) // WHEEL
            {
                drawer.BeginSubsection("Wheel");
                drawer.Field("wheel.radius",    true, "m", "Radius");
                drawer.Field("wheel.width",     true, "m", "Width");
                drawer.Field("wheel.rimOffset", true, "m", "Rim Offset");
                if (!drawer.Field("wheel.autoCalculateMass").boolValue)
                {
                    drawer.Field("wheel.mass", true, "kg", "Mass");
                }
                if (!drawer.Field("autoCalculateLoadRating").boolValue)
                {
                    drawer.Field("loadRating", true, "N");
                    drawer.Info("It is important to set the load rating correctly as it affects friction drastically.\r\n" +
                                "A value of about 2x of the Load at rest (Debug tab) is a good guidance.");
                }
                drawer.Field("rollingResistanceTorque", true, "Nm");
                drawer.EndSubsection();
            }
            else if (tabIndex == 1) // SUSPENSION
            {
                drawer.BeginSubsection("Spring");
                drawer.Field("spring.maxForce", true, "N@100%", "Max Force");
                if (Application.isPlaying)
                {
                    if (wc.targetRigidbody != null)
                    {
                        float minRecommended = wc.targetRigidbody.mass * -Physics.gravity.y / 4f;
                        if (wc.spring.maxForce < minRecommended)
                        {
                            drawer.Info(
                                "MaxForce of Spring is most likely too low for the vehicle mass. Minimum recommended for current configuration is" +
                                $" {minRecommended}N.", MessageType.Warning);
                        }
                    }
                }

                drawer.Field("spring.maxLength", true, "m", "Max Length");
                // range matches Spring.progressiveness; 1 is linear
                drawer.FloatSlider("spring.progressiveness", 0.5f, 2f, "Digressive", "Progressive", true, "Progressiveness");

                // Ride height label and buttons on same line
                Rect lineRect = drawer.positionRect;
                lineRect.height = NUISettings.fieldHeight;
                float buttonWidth = 26f;
                float buttonSpacing = 2f;
                float buttonsWidth = buttonWidth * 2 + buttonSpacing;
                Rect labelRect = new Rect(lineRect.x, lineRect.y, lineRect.width - buttonsWidth - 4f, lineRect.height);
                Rect minusRect = new Rect(lineRect.xMax - buttonsWidth, lineRect.y, buttonWidth, lineRect.height);
                Rect plusRect = new Rect(lineRect.xMax - buttonWidth, lineRect.y, buttonWidth, lineRect.height);
                EditorGUI.LabelField(labelRect, "Ride Height");
                // The transform is the spring's top mount, so it moves opposite to ride height.
                if (GUI.Button(minusRect, "-", EditorStyles.miniButton))
                {
                    foreach (Object o in targets)
                    {
                        WheelController targetWC = (WheelController)o;
                        Undo.RecordObject(targetWC.transform, "Adjust Ride Height");
                        targetWC.transform.localPosition += new Vector3(0, 0.01f, 0);
                        EditorUtility.SetDirty(targetWC);
                    }
                }
                if (GUI.Button(plusRect, "+", EditorStyles.miniButton))
                {
                    foreach (Object o in targets)
                    {
                        WheelController targetWC = (WheelController)o;
                        Undo.RecordObject(targetWC.transform, "Adjust Ride Height");
                        targetWC.transform.localPosition += new Vector3(0, -0.01f, 0);
                        EditorUtility.SetDirty(targetWC);
                    }
                }
                drawer.AdvancePosition(lineRect.height + NUISettings.fieldSpacing);

                // Spring compression visual bar at runtime
                if (Application.isPlaying && wc != null)
                {
                    drawer.Space(4);
                    float compression = wc.spring.compression;
                    Rect barRect = new Rect(drawer.positionRect.x, drawer.positionRect.y, drawer.positionRect.width, 18);

                    // Background
                    EditorGUI.DrawRect(barRect, new Color(0.2f, 0.2f, 0.2f, 1f));

                    // green = good, yellow = high, red = bottomed
                    Color barColor = compression < 0.4f ? new Color(0.3f, 0.7f, 0.3f, 1f) :
                                     compression < 0.7f ? new Color(0.8f, 0.7f, 0.2f, 1f) :
                                                          new Color(0.8f, 0.3f, 0.2f, 1f);
                    Rect fillRect = new Rect(barRect.x + 1, barRect.y + 1, (barRect.width - 2) * compression, barRect.height - 2);
                    EditorGUI.DrawRect(fillRect, barColor);

                    // Ideal range indicator (25-35%)
                    float idealStart = 0.25f;
                    float idealEnd = 0.35f;
                    Rect idealRect = new Rect(barRect.x + barRect.width * idealStart, barRect.y,
                                              barRect.width * (idealEnd - idealStart), barRect.height);
                    EditorGUI.DrawRect(idealRect, new Color(1f, 1f, 1f, 0.15f));

                    // Label
                    EditorGUI.LabelField(barRect, $"  Compression: {compression * 100f:F0}% (ideal: 30%)",
                        new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = Color.white } });
                    drawer.AdvancePosition(22);
                }
                drawer.EndSubsection();

                drawer.BeginSubsection("Damper");
                drawer.Field("damper.bumpRate",             true, "Ns/m", "Bump Rate");
                drawer.FloatSlider("damper.slowBump", 0f, 3f, "Soft", "Stiff", true, "Slow Bump");
                drawer.FloatSlider("damper.fastBump", 0f, 3f, "Soft", "Stiff", true, "Fast Bump");
                drawer.FloatSlider("damper.bumpDivisionVelocity", 0f, 0.2f, "Low", "High", true, "Bump Division Velocity");
                drawer.Space();
                drawer.Field("damper.reboundRate",             true, "Ns/m", "Rebound Rate");
                drawer.FloatSlider("damper.slowRebound", 0f, 3f, "Soft", "Stiff", true, "Slow Rebound");
                drawer.FloatSlider("damper.fastRebound", 0f, 3f, "Soft", "Stiff", true, "Fast Rebound");
                drawer.FloatSlider("damper.reboundDivisionVelocity", 0f, 0.2f, "Low", "High", true, "Rebound Division Velocity");
                drawer.Field("implicitDamping");
                drawer.EndSubsection();

                drawer.BeginSubsection("Load Smoothing");
                if (!drawer.Field("autoCalculateLoadSmoothingFactor").boolValue)
                {
                    drawer.FloatSlider("loadSmoothingFactor", 0.3f, 0.9f, "Smooth", "Responsive", true,
                                       "Load Smoothing Factor");
                }
                drawer.EndSubsection();

                drawer.BeginSubsection("Camber");
                if (drawer.Field("useCamberCurve").boolValue)
                {
                    // The curve overwrites camber every substep, so drawing the field as editable
                    // would present a value that is discarded on the first physics step.
                    drawer.Field("camberCurve");
                    drawer.Info("Camber comes from the curve - spring compression on X, camber in deg on Y, mirrored " +
                                "for right-side wheels. Disable the curve to set a fixed camber.");
                }
                else
                {
                    drawer.Field("camber", true, "deg");
                }
                drawer.Info("Solid axle setting in VehicleController WheelGroup will overwrite camber if enabled.");
                drawer.EndSubsection();

                drawer.BeginSubsection("Anti-Roll Bar");
                drawer.Field("arbStiffness", true, "Nm/rad");
                drawer.Field("arbDamping", true, "Nm*s/rad");
                drawer.Field("rollCenterHeight", true, "m");
                drawer.Info("Wheels are auto-paired by position (similar Z, opposite X). " +
                            "Both wheels in a pair can have settings - effective value is averaged.");
                drawer.EndSubsection();

                drawer.BeginSubsection("Bump Stops");
                drawer.Field("bumpStop.compressionEnabled", true, null, "Compression Enabled");
                if (wc.bumpStop.compressionEnabled)
                {
                    drawer.FloatSlider("bumpStop.compressionActivation", 0.5f, 0.95f, "Early", "Late", true, "Activation Point");
                    drawer.Field("bumpStop.compressionMaxForce", true, "N", "Max Force");
                    drawer.FloatSlider("bumpStop.compressionProgressiveness", 1f, 4f, "Linear", "Aggressive", true, "Progressiveness");
                    drawer.Field("bumpStop.compressionDamping", true, "Ns/m", "Damping");
                }
                drawer.Space();
                drawer.Field("bumpStop.extensionEnabled", true, null, "Extension (Droop) Enabled");
                if (wc.bumpStop.extensionEnabled)
                {
                    drawer.FloatSlider("bumpStop.extensionActivation", 0.5f, 0.98f, "Early", "Late", true, "Activation Point");
                    drawer.Field("bumpStop.extensionMaxForce", true, "N", "Max Force");
                    drawer.FloatSlider("bumpStop.extensionProgressiveness", 1f, 4f, "Linear", "Aggressive", true, "Progressiveness");
                    drawer.Field("bumpStop.extensionDamping", true, "Ns/m", "Damping");
                }
                drawer.Info("Progressive forces at suspension travel limits. Prevents harsh bottoming (compression) and over-extension (droop).");
                drawer.Field("applySuspensionAtContactPoint", true, null, "Apply Force At Contact Point");
                drawer.Field("maxSuspensionForceScale", true, "x capacity", "Max Force Cap");
                drawer.Field("seedCompressionVelocityFromContact", true, null, "Seed Landing Velocity From Contact");
                drawer.EndSubsection();
            }
            else if (tabIndex == 2) // FRICTION
            {
                drawer.BeginSubsection("Friction");
                drawer.Field("activeFrictionPreset");

                if (wc.activeFrictionPreset != null)
                {
                    drawer.EmbeddedObjectEditor<NUIEditor>(wc.activeFrictionPreset, drawer.positionRect);
                }

                drawer.Info("When used with VehicleController, the Active Friction Preset field is auto-populated based on the surface the wheel is on.");
                drawer.EndSubsection();

                drawer.BeginSubsection("Stability Control");
                if (drawer.Field("stabilityControl.absEnabled", true, null, "ABS Enabled").boolValue)
                {
                    drawer.Field("stabilityControl.absSlipThreshold", true, null, "ABS Slip Threshold");
                    drawer.Field("stabilityControl.absSlipRange",     true, null, "ABS Slip Range");
                }

                drawer.Space();
                if (drawer.Field("stabilityControl.tcsEnabled", true, null, "TCS Enabled").boolValue)
                {
                    drawer.Field("stabilityControl.tcsSlipThreshold",          true, null, "TCS Slip Threshold");
                    drawer.Field("stabilityControl.tcsMaxCounterTorqueRatio", true, null,
                                 "TCS Max Counter-Torque Ratio");
                    drawer.Field("stabilityControl.tcsMaxCounterTorque", true, "Nm", "TCS Max Counter-Torque");
                }
                drawer.EndSubsection();
            }
            else if (tabIndex == 3) // MISC
            {
                drawer.BeginSubsection("Setup Actions");
                if (drawer.Button("Position WheelController to Visual"))
                {
                    Undo.IncrementCurrentGroup();
                    int undoGroup = Undo.GetCurrentGroup();
                    Undo.SetCurrentGroupName("WC3D: PositionToVisual");
                    foreach (Object o in targets)
                    {
                        WheelController targetWC = (WheelController)o;
                        Undo.RecordObject(targetWC, "WC3D: PositionToVisual");
                        RecordPositionToVisualObjects(targetWC);
                        targetWC.PositionToVisual();
                        EditorUtility.SetDirty(targetWC);
                    }

                    Undo.CollapseUndoOperations(undoGroup);
                }
                drawer.Info("Moves the WheelController transform to match the first child of the rotating container.");

                if (drawer.Button("Generate Visual Containers"))
                {
                    Undo.IncrementCurrentGroup();
                    int undoGroup = Undo.GetCurrentGroup();
                    Undo.SetCurrentGroupName("WC3D: FindOrSpawnVisualContainers");
                    foreach (Object o in targets)
                    {
                        WheelController targetWC = (WheelController)o;
                        Undo.RecordObject(targetWC, "WC3D: FindOrSpawnVisualContainers");
                        Transform oldRotating    = targetWC.wheel.rotatingContainer;
                        Transform oldNonRotating = targetWC.wheel.nonRotatingContainer;
                        targetWC.FindOrSpawnVisualContainers();
                        RegisterCreatedContainers(targetWC, oldRotating, oldNonRotating,
                                                  "WC3D: FindOrSpawnVisualContainers");
                        EditorUtility.SetDirty(targetWC);
                    }

                    Undo.CollapseUndoOperations(undoGroup);
                }
                drawer.Info("Creates rotating and non-rotating container GameObjects if they don't exist.");
                drawer.EndSubsection();

                drawer.BeginSubsection("Legacy / Migration");
                if (drawer.Button("Upgrade from v11"))
                {
                    Undo.IncrementCurrentGroup();
                    int undoGroup = Undo.GetCurrentGroup();
                    Undo.SetCurrentGroupName("WC3D: UpdateFromV11");
                    foreach (Object o in targets)
                    {
                        WheelController targetWC = (WheelController)o;
                        Undo.RecordObject(targetWC, "WC3D: UpdateFromV11");
                        UpgradeFromV11(targetWC);
                        EditorUtility.SetDirty(targetWC);
                    }

                    Undo.CollapseUndoOperations(undoGroup);
                }
                drawer.Info("Migrates visual references from v11 format to the new container-based system.");
                drawer.EndSubsection();

                drawer.BeginSubsection("Damage");
                {
                    drawer.Field("damageMaxWobbleAngle");
                    drawer.Field("damageGripReduction");
                    drawer.Field("damageRollingResistanceMultiplier");
                    drawer.Field("damageCamberDrift");
                }
                drawer.EndSubsection();

                drawer.BeginSubsection("Rendering");
                {
                    drawer.Field("disableMotionVectors");
                }
                drawer.EndSubsection();

                drawer.BeginSubsection("Layers");
                {
                    drawer.Field("layerMask");
                    drawer.Field("meshColliderLayer");
                }
                drawer.EndSubsection();

                drawer.BeginSubsection("Other");
                {
                    drawer.Field("useContactModification");
                    drawer.Field("otherBodyForceScale");
                }
                drawer.EndSubsection();
            }
            else // DEBUG TAB
            {
                drawer.BeginSubsection("Gizmos");
                drawer.Field("showGizmos");
                drawer.Field("_gizmoScale");
                drawer.Field("_gizmoCameraRelativeSize");
                drawer.EndSubsection();

                drawer.BeginSubsection("Runtime Data");

                if (!Application.isPlaying)
                {
                    drawer.Info("Runtime data is only available during Play mode.");
                }
                else
                {
                    // Grounded state indicator
                    Rect groundedRect = new Rect(drawer.positionRect.x, drawer.positionRect.y, drawer.positionRect.width, 20);
                    Color groundedColor = wc.isGrounded
                        ? new Color(0.2f, 0.7f, 0.3f, 1f)  // Green for grounded
                        : new Color(0.7f, 0.3f, 0.2f, 1f); // Red for airborne
                    EditorGUI.DrawRect(groundedRect, groundedColor);
                    EditorGUI.LabelField(groundedRect, wc.isGrounded ? "  GROUNDED" : "  AIRBORNE",
                        new GUIStyle(EditorStyles.boldLabel) { normal = { textColor = Color.white } });
                    drawer.AdvancePosition(24);

                    if (wc.isGrounded)
                    {
                        drawer.Label($"Hit Collider: {wc.wheelHit.collider?.name ?? "None"}");
                    }

                    drawer.Space();

                    // Friction state indicator
                    FrictionBase friction = wc.GetComponent<FrictionBase>();
                    if (friction != null)
                    {
                        Rect frictionRect = new Rect(drawer.positionRect.x, drawer.positionRect.y, drawer.positionRect.width, 18);
                        Color frictionColor = friction.isStaticActive
                            ? new Color(0.3f, 0.6f, 0.3f, 1f)  // Green for static
                            : new Color(0.3f, 0.5f, 0.7f, 1f); // Blue for dynamic
                        EditorGUI.DrawRect(frictionRect, frictionColor);
                        EditorGUI.LabelField(frictionRect, friction.isStaticActive ? "  Static Friction" : "  Dynamic Friction",
                            new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = Color.white } });
                        drawer.AdvancePosition(22);
                    }

                    drawer.Label("Suspension", true);
                    drawer.Label($"\tSpring Compression: {wc.spring.compression * 100.0f:F1}%");
                    drawer.Label($"\tIdeal at rest: ~30%. Adjust spring rate if needed.");
                    drawer.Label($"\tLoad: {wc.load:F0} N");
                    drawer.Label($"\tSpring Length: {wc.spring.length:F3} m");
                    drawer.Label($"\tSpring Force: {wc.spring.forceMagnitude:F0} N");
                    drawer.Label($"\tSpring Velocity: {wc.spring.compressionVelocity:F3} m/s");
                    drawer.Label($"\tDamper Force: {wc.damper.forceMagnitude:F0} N");

                    drawer.Space();

                    drawer.Label("Wheel", true);
                    drawer.Label($"\tSteer Angle: {wc.steerAngle:F1} deg");
                    drawer.Label($"\tMotor Torque: {wc.motorTorque:F0} Nm");
                    drawer.Label($"\tBrake Torque: {wc.brakeTorque:F0} Nm");
                    drawer.Label($"\tAng. Velocity: {wc.wheel.angularVelocity:F1} rad/s");
                    drawer.Label($"\tRPM: {wc.wheel.angularVelocity * 60f / (2f * Mathf.PI):F0}");

                    drawer.Space();

                    drawer.Label("Friction", true);
                    drawer.Label($"\tLng. Slip: {wc.frictionSlip.x:F3}");
                    drawer.Label($"\tLng. Speed: {wc.frictionSpeed.x:F2} m/s");
                    drawer.Label($"\tLng. Force: {wc.frictionForceMagnitude.x:F0} N");
                    drawer.Label($"\tLat. Slip: {wc.frictionSlip.y:F3}");
                    drawer.Label($"\tLat. Speed: {wc.frictionSpeed.y:F2} m/s");
                    drawer.Label($"\tLat. Force: {wc.frictionForceMagnitude.y:F0} N");
                }
                drawer.EndSubsection();
            }

            drawer.EndEditor(this);
            return true;
        }


        public override bool UseDefaultMargins()
        {
            return false;
        }


        private void UpgradeFromV11(WheelController wheelController)
        {
            //Disable warning for Obsolete
            #pragma warning disable CS0612
            Transform oldRotating    = wheelController.wheel.rotatingContainer;
            Transform oldNonRotating = wheelController.wheel.nonRotatingContainer;
            if (wheelController.wheel.rotatingContainer == null || wheelController.wheel.nonRotatingContainer == null)
            {
                Debug.Log("Spawning visual containers.");
                wheelController.FindOrSpawnVisualContainers();
                RegisterCreatedContainers(wheelController, oldRotating, oldNonRotating, "WC3D: UpdateFromV11");
            }

            if (wheelController.wheel.nonRotatingVisual != null)
            {
                Debug.Log("Parenting the NonRotatingVisual to the nonRotatingContainer.");
                Debug.Assert(wheelController.wheel.nonRotatingContainer != null);
                Undo.SetTransformParent(wheelController.wheel.nonRotatingVisual.transform,
                                        wheelController.wheel.nonRotatingContainer, "WC3D: UpdateFromV11");
            }

            if (wheelController.wheel.visual != null)
            {
                Debug.Log("Parenting the Visual to the rotatingContainer.");
                Debug.Assert(wheelController.wheel.rotatingContainer != null);
                Undo.RecordObject(wheelController.wheel.visual.transform, "WC3D: UpdateFromV11");
                Undo.SetTransformParent(wheelController.wheel.visual.transform,
                                        wheelController.wheel.rotatingContainer, "WC3D: UpdateFromV11");

                Debug.Log("Updating the Visual transform.");
                wheelController.wheel.visual.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            }

            Debug.Log("Removing references to obsolete visual and nonRotatingVisual.");
            wheelController.wheel.visual            = null;
            wheelController.wheel.nonRotatingVisual = null;

            Debug.Log("Upgrade from v11 complete.");
            #pragma warning restore CS0612
        }


        private static void RecordPositionToVisualObjects(WheelController wheelController)
        {
            Undo.RecordObject(wheelController.transform, "WC3D: PositionToVisual");
            RecordContainerChildren(wheelController.wheel.rotatingContainer, "WC3D: PositionToVisual");
            RecordContainerChildren(wheelController.wheel.nonRotatingContainer, "WC3D: PositionToVisual");
        }


        private static void RecordContainerChildren(Transform container, string undoName)
        {
            if (container == null)
            {
                return;
            }

            foreach (Transform child in container)
            {
                Undo.RecordObject(child, undoName);
            }
        }


        private static void RegisterCreatedContainers(WheelController wheelController, Transform oldRotating,
            Transform oldNonRotating, string undoName)
        {
            if (oldRotating == null && wheelController.wheel.rotatingContainer != null)
            {
                Undo.RegisterCreatedObjectUndo(wheelController.wheel.rotatingContainer.gameObject, undoName);
            }

            if (oldNonRotating == null && wheelController.wheel.nonRotatingContainer != null)
            {
                Undo.RegisterCreatedObjectUndo(wheelController.wheel.nonRotatingContainer.gameObject, undoName);
            }
        }
    }
}

#endif
