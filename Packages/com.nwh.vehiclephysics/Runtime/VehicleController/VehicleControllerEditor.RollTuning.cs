// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#if UNITY_EDITOR
using System.Collections.Generic;
using NWH.NUI;
using NWH.WheelController3D;
using UnityEditor;
using UnityEngine;

namespace NWH.VehiclePhysics2
{
    public partial class VehicleControllerEditor
    {
        // Editor-session target roll gradient in degrees of body roll per 1 g of lateral acceleration.
        private static float _targetRollGradient = 4f;

        private struct RollAnalysis
        {
            public bool  valid;
            public float rollStiffness; // Nm/rad, springs + anti-roll bars
            public float groundLocalY;  // contact plane in rigidbody-local space
            public float mass;
            public int   axleCount;
            public bool  hasGeometricRollCenter;
        }


        // Sets the Rigidbody center of mass height that yields a chosen body-roll gradient.
        // With a contact-level lateral force and no geometric roll center, small-angle steady roll is
        // phi = m*g*h / (K_roll - m*g*h). The second term is the destabilizing moment from the static
        // spring preload as its contact-point lever arms rotate with the body.
        private void DrawRollTuning()
        {
            drawer.BeginSubsection("Roll Tuning (Center of Mass)");

            Rigidbody    rb = _vc.GetComponent<Rigidbody>();
            RollAnalysis a  = AnalyzeRoll(_vc, rb);

            if (!a.valid)
            {
                drawer.Info(
                    "Needs a Rigidbody and at least one left/right wheel pair with springs to compute roll stiffness.",
                    MessageType.Warning);
                drawer.EndSubsection();
                return;
            }

            if (a.hasGeometricRollCenter)
            {
                drawer.Info(
                    "Roll tuning is unavailable while a participating wheel has Roll Center Height enabled. " +
                    "The front/rear lateral-force split is not known in edit mode, so a single equivalent roll " +
                    "center cannot be derived reliably.", MessageType.Warning);
                drawer.EndSubsection();
                return;
            }

            Rect r = drawer.positionRect;
            r.height = NUISettings.fieldHeight;
            _targetRollGradient = EditorGUI.FloatField(r, "Target Roll Gradient [deg/g]", _targetRollGradient);
            drawer.AdvancePosition();
            _targetRollGradient = Mathf.Clamp(_targetRollGradient, 0.5f, 20f);

            float g           = Mathf.Abs(Physics.gravity.y);
            float hCurrent    = rb.centerOfMass.y - a.groundLocalY;
            float weight      = a.mass * g;
            if (weight < 1e-3f)
            {
                drawer.Info("Roll tuning needs non-zero vehicle mass and vertical gravity.", MessageType.Warning);
                drawer.EndSubsection();
                return;
            }

            float gravityRollStiffness = weight * hCurrent;
            float effectiveRollStiffness = a.rollStiffness - gravityRollStiffness;
            float targetRollRadians = _targetRollGradient * Mathf.Deg2Rad;
            float hTarget = targetRollRadians * a.rollStiffness /
                            (weight * (1f + targetRollRadians));
            float comYTarget  = a.groundLocalY + hTarget;

            if (effectiveRollStiffness > 1e-3f)
            {
                float gradCurrent = gravityRollStiffness / effectiveRollStiffness * Mathf.Rad2Deg;
                drawer.Label($"Current: {gradCurrent:F2} deg/g  (K_roll {a.rollStiffness:F0} Nm/rad)");
            }
            else
            {
                drawer.Info(
                    $"Current CoM has no static roll-stiffness margin (K_roll {a.rollStiffness:F0} Nm/rad).",
                    MessageType.Warning);
            }

            if (hTarget < 0.02f)
            {
                drawer.Info(
                    "Target needs a near-ground CoM - the suspension is soft for this gradient. Stiffer anti-roll bars would be more realistic.",
                    MessageType.Warning);
            }
            else if (_vc.dimensions.y > 0.01f && hTarget > _vc.dimensions.y)
            {
                drawer.Info(
                    "Target needs a CoM above the vehicle height. Raise the target gradient or stiffen anti-roll bars.",
                    MessageType.Warning);
            }

            if (drawer.Button($"Apply: set CoM height for {_targetRollGradient:F1} deg/g"))
            {
                Undo.RecordObject(rb, "Tune CoM For Roll Gradient");
                rb.automaticCenterOfMass = false;
                Vector3 com = rb.centerOfMass;
                com.y          = comYTarget;
                rb.centerOfMass = com;
                EditorUtility.SetDirty(rb);
                Debug.Log(
                    $"[Roll Tuning] {_vc.name}: CoM.y set to {comYTarget:F3} (ground {a.groundLocalY:F3} + {hTarget:F3} m) " +
                    $"for {_targetRollGradient:F1} deg/g. K_roll = {a.rollStiffness:F0} Nm/rad.");
            }

            drawer.EndSubsection();
        }


        // Reads the vehicle's own WheelControllers to derive roll stiffness and the ground plane.
        private static RollAnalysis AnalyzeRoll(VehicleController vc, Rigidbody rb)
        {
            RollAnalysis a = new();
            if (rb == null)
            {
                return a;
            }

            WheelController[] wheels = vc.GetComponentsInChildren<WheelController>(true);
            if (wheels == null || wheels.Length < 2)
            {
                return a;
            }

            int       n  = wheels.Length;
            Vector3[] lp = new Vector3[n];   // wheel mount position in rigidbody-local space
            float[]   k  = new float[n];     // vertical spring rate, N/m
            float     g             = Mathf.Abs(Physics.gravity.y);

            a.mass = rb.mass;

            for (int i = 0; i < n; i++)
            {
                lp[i] = vc.transform.InverseTransformPoint(wheels[i].transform.position);
                if (wheels[i].rollCenterHeight > 0.001f)
                {
                    a.hasGeometricRollCenter = true;
                }
            }

            // Preserve the existing equal-compression approximation, but solve it against each spring's actual
            // force curve. The tangent at that compression is the rate that resists a small roll perturbation.
            float s = SolveStaticCompression(wheels, a.mass * g);
            float groundSum = 0f;
            for (int i = 0; i < n; i++)
            {
                float maxLength      = Mathf.Max(wheels[i].spring.maxLength, 1e-4f);
                float maxForce       = Mathf.Max(wheels[i].spring.maxForce, 0f);
                float progressiveness = Mathf.Max(wheels[i].spring.progressiveness, 0.01f);
                k[i] = maxForce * progressiveness * Mathf.Pow(s, progressiveness - 1f) / maxLength;

                float restLength = wheels[i].spring.maxLength * (1f - s);
                groundSum += lp[i].y - restLength - wheels[i].wheel.radius;
            }
            a.groundLocalY = groundSum / n;

            // Spring roll stiffness is sum of k_i * lateral_offset^2 over all wheels (moment about the
            // ground-level roll axis). Anti-roll bars add their stiffness once per left/right pair.
            float kRoll = 0f;
            for (int i = 0; i < n; i++)
            {
                kRoll += k[i] * lp[i].x * lp[i].x;
            }

            int     axleCount = 0;
            bool[]  taken     = new bool[n];
            float   zTol      = 0.35f;
            for (int i = 0; i < n; i++)
            {
                if (taken[i])
                {
                    continue;
                }

                int   left = -1, right = -1;
                float minX = float.MaxValue, maxX = float.MinValue;
                for (int j = 0; j < n; j++)
                {
                    if (taken[j] || Mathf.Abs(lp[j].z - lp[i].z) > zTol)
                    {
                        continue;
                    }

                    taken[j] = true;
                    if (lp[j].x < minX) { minX = lp[j].x; left  = j; }
                    if (lp[j].x > maxX) { maxX = lp[j].x; right = j; }
                }

                if (left < 0 || right < 0 || left == right || Mathf.Abs(maxX - minX) < 1e-3f)
                {
                    continue;
                }

                axleCount++;
                kRoll += EffectiveARB(wheels[left].arbStiffness, wheels[right].arbStiffness);
            }

            a.axleCount     = axleCount;
            a.rollStiffness = kRoll;
            a.valid         = axleCount >= 1 && kRoll > 1e-3f;
            return a;
        }


        private static float SolveStaticCompression(WheelController[] wheels, float vehicleWeight)
        {
            float totalMaxForce = 0f;
            for (int i = 0; i < wheels.Length; i++)
            {
                totalMaxForce += Mathf.Max(wheels[i].spring.maxForce, 0f);
            }

            if (totalMaxForce < 1e-3f)
            {
                return 0.3f;
            }

            float low = 0f;
            float high = 1f;
            for (int iteration = 0; iteration < 24; iteration++)
            {
                float compression = (low + high) * 0.5f;
                float springForce = 0f;
                for (int i = 0; i < wheels.Length; i++)
                {
                    float maxForce = Mathf.Max(wheels[i].spring.maxForce, 0f);
                    float progressiveness = Mathf.Max(wheels[i].spring.progressiveness, 0.01f);
                    springForce += maxForce * Mathf.Pow(compression, progressiveness);
                }

                if (springForce < vehicleWeight)
                {
                    low = compression;
                }
                else
                {
                    high = compression;
                }
            }

            return Mathf.Clamp((low + high) * 0.5f, 0.02f, 0.9f);
        }


        // Matches WheelControllerGroup.GetEffectiveARBValue: average when both set, else the non-zero one.
        private static float EffectiveARB(float x, float y)
        {
            if (x > 0f && y > 0f)
            {
                return (x + y) * 0.5f;
            }

            return x > 0f ? x : y;
        }
    }
}
#endif
