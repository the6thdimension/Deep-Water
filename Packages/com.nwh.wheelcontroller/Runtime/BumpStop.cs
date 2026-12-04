// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

using System;
using NWH.Common.Vehicles;
using UnityEngine;

namespace NWH.WheelController3D
{
    /// <summary>
    /// Progressive spring + damping force near suspension travel limits.
    /// Resists bottoming (compression) and over-extension (droop) past per-side activation thresholds.
    /// </summary>
    [Serializable]
    public class BumpStop
    {
        // ═══════════════════════════════════════════════════════════════════
        // COMPRESSION BUMP STOP (prevents bottoming out)
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Enable compression bump stop. Additional force applied when suspension
        /// compression exceeds the activation threshold.
        /// </summary>
        [Tooltip("Enable bump stop force when suspension approaches full compression.")]
        public bool compressionEnabled = true;

        /// <summary>
        /// Compression value (0-1) at which bump stop begins to engage.
        /// Below this value, bump stop provides no force.
        /// Typical values: 0.80-0.90 (engages in last 10-20% of travel).
        /// </summary>
        [Range(0.5f, 0.95f)]
        [Tooltip("Compression threshold (0-1) where bump stop activates. 0.85 = last 15% of travel.")]
        public float compressionActivation = 0.85f;

        /// <summary>
        /// Peak of the compression bump stop's progressive spring term in Newtons [N].
        /// Damping adds on top of it, so the assembled stop force can exceed this.
        /// Should be 2-5x the spring maxForce to effectively prevent bottoming.
        /// </summary>
        [Tooltip("Peak bump stop spring force in Newtons; damping adds on top. Typically 2-5x spring maxForce.")]
        public float compressionMaxForce = 50000f;

        /// <summary>
        /// Compression force curve exponent. 1 = linear, 2 = quadratic (rubber), 3+ = hydraulic.
        /// </summary>
        [Range(1f, 4f)]
        [Tooltip("Force curve shape. 2.0 = quadratic (rubber), 3.0+ = aggressive (hydraulic).")]
        public float compressionProgressiveness = 2f;

        /// <summary>
        /// Damping rate applied when compression bump stop is active [Ns/m].
        /// Provides velocity-dependent resistance to absorb impact energy.
        /// </summary>
        [Tooltip("Damping rate when bump stop active [Ns/m]. 0 = spring-only bump stop.")]
        public float compressionDamping = 5000f;

        // ═══════════════════════════════════════════════════════════════════
        // EXTENSION BUMP STOP / DROOP STOP (prevents over-extension)
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Enable extension bump stop (droop stop). Force applied when suspension
        /// extension exceeds the activation threshold.
        /// </summary>
        [Tooltip("Enable droop stop force when suspension approaches full extension.")]
        public bool extensionEnabled = true;

        /// <summary>
        /// Extension value (0-1) at which droop stop begins to engage.
        /// Extension = 1 - Compression, so 0.95 means nearly fully extended.
        /// Typical values: 0.90-0.98 (engages in last 2-10% of extension travel).
        /// </summary>
        [Range(0.5f, 0.98f)]
        [Tooltip("Extension threshold (0-1) where droop stop activates. 0.95 = last 5% of travel.")]
        public float extensionActivation = 0.95f;

        /// <summary>
        /// Peak of the extension bump stop's progressive spring term in Newtons [N].
        /// Damping adds on top of it, so the assembled stop force can exceed this.
        /// Typically lower than compression bump stop as droop stops experience less load.
        /// </summary>
        [Tooltip("Peak droop stop spring force in Newtons; damping adds on top.")]
        public float extensionMaxForce = 20000f;

        /// <summary>
        /// Progressiveness of the extension bump stop force curve.
        /// </summary>
        [Range(1f, 4f)]
        [Tooltip("Force curve shape for droop stop.")]
        public float extensionProgressiveness = 2f;

        /// <summary>
        /// Damping rate applied when extension bump stop is active [Ns/m].
        /// </summary>
        [Tooltip("Damping rate when droop stop active [Ns/m].")]
        public float extensionDamping = 3000f;

        // ═══════════════════════════════════════════════════════════════════
        // RUNTIME STATE (Non-Serialized)
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Current bump stop force being applied [N].
        /// Positive for compression, negative for extension.
        /// </summary>
        [NonSerialized]
        [ShowInTelemetry(min: -50000f, max: 50000f, format: "0", unit: "N")]
        public float forceMagnitude;

        /// <summary>
        /// True when compression bump stop is currently engaged.
        /// </summary>
        [NonSerialized]
        [ShowInTelemetry]
        public bool isCompressionActive;

        /// <summary>
        /// True when extension bump stop is currently engaged.
        /// </summary>
        [NonSerialized]
        [ShowInTelemetry]
        public bool isExtensionActive;


        /// <summary>
        /// Clears the runtime state. Called on the wheel paths that assemble no suspension force.
        /// </summary>
        public void ResetState()
        {
            forceMagnitude      = 0f;
            isCompressionActive = false;
            isExtensionActive   = false;
        }


        /// <summary>
        /// Compatibility overload for integrations compiled before implicit bump-stop damping was added.
        /// </summary>
        [Obsolete("Use Calculate(compression, compressionVelocity, effectiveMass, deltaTime, implicitDamping) for substep-correct damping.")]
        public float Calculate(float compression, float compressionVelocity)
        {
            return Calculate(compression, compressionVelocity, 0f, 0f, false);
        }


        /// <summary>
        /// Calculates the total bump stop force based on current suspension state.
        /// </summary>
        /// <param name="compression">Current spring compression (0-1)</param>
        /// <param name="compressionVelocity">Compression velocity in m/s (positive = compressing)</param>
        /// <param name="effectiveMass">Sprung mass per wheel, for the implicit damping correction. 0 skips it.</param>
        /// <param name="deltaTime">Substep delta time, for the implicit damping correction.</param>
        /// <param name="implicitDamping">When true, the damping terms get the same overshoot correction as the main damper.</param>
        /// <returns>Total bump stop force in Newtons (positive = push wheel down)</returns>
        public float Calculate(float compression, float compressionVelocity,
                               float effectiveMass = 0f, float deltaTime = 0f, bool implicitDamping = false)
        {
            forceMagnitude = 0f;
            isCompressionActive = false;
            isExtensionActive = false;

            bool useImplicit = implicitDamping && effectiveMass > 0f && deltaTime > 0f;

            float extension = 1f - compression;

            // Compression bump stop (bottoming out)
            if (compressionEnabled && compression > compressionActivation)
            {
                isCompressionActive = true;
                float t = (compression - compressionActivation) / (1f - compressionActivation);
                t = t < 0f ? 0f : (t > 1f ? 1f : t);

                // Progressive spring force
                forceMagnitude = compressionMaxForce * Mathf.Pow(t, compressionProgressiveness);

                // Damping force (only during compression, not rebound through bump stop)
                if (compressionVelocity > 0f && compressionDamping > 0f)
                {
                    float damp = compressionDamping * compressionVelocity * t;
                    if (useImplicit) damp *= 1f / (1f + compressionDamping * t * deltaTime / effectiveMass);
                    forceMagnitude += damp;
                }
            }

            // Extension bump stop (droop stop) - applies negative force (pulls wheel up)
            if (extensionEnabled && extension > extensionActivation)
            {
                isExtensionActive = true;
                float t = (extension - extensionActivation) / (1f - extensionActivation);
                t = t < 0f ? 0f : (t > 1f ? 1f : t);

                // Progressive spring force (negative to resist extension)
                forceMagnitude -= extensionMaxForce * Mathf.Pow(t, extensionProgressiveness);

                // Damping force (only during extension, i.e., negative velocity)
                if (compressionVelocity < 0f && extensionDamping > 0f)
                {
                    float damp = extensionDamping * (-compressionVelocity) * t;
                    if (useImplicit) damp *= 1f / (1f + extensionDamping * t * deltaTime / effectiveMass);
                    forceMagnitude -= damp;
                }
            }

            return forceMagnitude;
        }
    }
}
