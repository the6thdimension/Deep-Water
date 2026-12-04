// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Serialization;
#if UNITY_EDITOR
using NWH.NUI;
using NWH.WheelController3D;
using UnityEditor;
#endif

#endregion

namespace NWH.Common.Vehicles
{
    /// <summary>
    /// Tire friction characteristics for one surface type, stored as Pacejka Magic Formula BCDE
    /// parameters. Assign to WheelController.activeFrictionPreset, or let GroundDetection swap it
    /// per surface at runtime (NVP2 does this).
    /// </summary>
    /// <remarks>
    /// The curve maps slip ratio to friction coefficient: zero at zero slip, rising to a peak
    /// (0.1-0.2 slip on tarmac), then falling off as the tire slides.
    /// Peak mu and slip at peak of the shipped presets:
    /// - Dry Asphalt: 1.15 at slip 0.15
    /// - Wet Asphalt: 0.72 at slip 0.11
    /// - Rock: 0.95 at slip 0.22
    /// - Gravel: 0.74 at slip 0.28
    /// - Grass: 0.45 at slip 0.25
    /// - Snow: 0.32 at slip 0.31
    /// - Sand: 0.45 at slip 0.49
    /// - Ice: 0.12 at slip 0.78
    /// </remarks>
    /// <seealso cref="NWH.WheelController3D.WheelController"/>
    [Serializable]
    [CreateAssetMenu(fileName = "NWH Vehicle Physics 2", menuName = "NWH/Vehicle Physics 2/Friction Preset", order = 1)]
    public class FrictionPreset : ScriptableObject
    {
        /// <summary>
        /// Pacejka Magic Formula parameters (B, C, D, E) defining the tire friction curve.
        /// </summary>
        /// <remarks>
        /// Ranges the shipped presets use:
        /// - B (stiffness): initial slope, higher is sharper peak (1.5-14; ice 1.5, tarmac 11-14)
        /// - C (shape): taller and narrower peak as it rises (1.4-2.3)
        /// - D (peak): maximum friction coefficient (0.12-1.15)
        /// - E (curvature): falloff shape, gradual near 1.0 and sharper below (0.70-1.0)
        ///
        /// Shipped presets:
        /// - Dry Tarmac: (12, 1.9, 1.15, 0.97)
        /// - Wet Tarmac: (11, 2.2, 0.72, 1.0)
        /// - Gravel: (8, 1.7, 0.74, 0.85)
        /// - Ice: (1.5, 2.2, 0.12, 1.0)
        ///
        /// The solver reads the LUTs, so a runtime change here does nothing until
        /// <see cref="UpdateAllCurves"/> is called.
        /// </remarks>
        [Tooltip("B, C, D and E parameters of short version of Pacejka's magic formula.")]
        public Vector4 BCDE = new(12.0f, 1.9f, 1.0f, 0.97f);

        /// <summary>
        /// Inspector preview of the Pacejka friction formula. X-axis slip, Y-axis friction coefficient.
        /// Generated from BCDE via UpdateFrictionCurve(); hand edits are overwritten on the next regenerate.
        /// </summary>
        /// <remarks>
        /// Preview only - nothing at runtime reads it. The solver evaluates <see cref="curveLUT"/>,
        /// which is sampled uniformly and regenerated from BCDE in OnEnable.
        /// </remarks>
        [FormerlySerializedAs("_curve")]
        public AnimationCurve curve;

        /// <summary>
        /// LUT sample count. Uniform over the whole slip domain, so resolution on the rising flank
        /// is what sets accuracy: 512 keeps interpolation error near 1% even for a B = 30 preset.
        /// </summary>
        public const int LUT_SIZE = 512;

        /// <summary>
        /// Max slip covered by the LUT. Covers high-stiffness presets and combined high-slip without clamping at the edge.
        /// </summary>
        public const float LUT_MAX_SLIP = 2f;

        /// <summary>
        /// Scale factor for LUT indexing: (LUT_SIZE - 1) / LUT_MAX_SLIP.
        /// </summary>
        public const float LUT_SCALE = (LUT_SIZE - 1) / LUT_MAX_SLIP;

        /// <summary>
        /// Pre-sampled friction curve lookup table for fast evaluation.
        /// Generated from Pacejka formula at runtime to avoid AnimationCurve overhead.
        /// </summary>
        [NonSerialized] public float[] curveLUT;

        /// <summary>
        /// Pre-sampled derivative lookup table for Newton-Raphson Jacobian calculation.
        /// Eliminates the need to call EstimateCurveDerivative() at runtime.
        /// </summary>
        [NonSerialized] public float[] derivativeLUT;

        /// <summary>
        /// Pre-sampled lateral friction curve lookup table.
        /// Null when HasSeparateLateralCurve is false (falls back to longitudinal LUT).
        /// </summary>
        [NonSerialized] public float[] curveLateralLUT;

        /// <summary>
        /// Pre-sampled lateral derivative lookup table.
        /// Null when HasSeparateLateralCurve is false (falls back to longitudinal LUT).
        /// </summary>
        [NonSerialized] public float[] derivativeLateralLUT;

        /// <summary>
        /// Actual maximum of the longitudinal friction curve. Equals BCDE.z for typical shape
        /// factors (1 &lt; C &lt; 2) but sits below it when C &lt;= 1. 0 until LUTs are generated.
        /// </summary>
        [NonSerialized] public float peakValue;

        /// <summary>
        /// Actual maximum of the lateral friction curve. Equals peakValue when no separate lateral curve is set.
        /// </summary>
        [NonSerialized] public float peakValueLateral;

        /// <summary>
        /// Slip value where the friction curve reaches its maximum (peak grip).
        /// Recomputed from the LUT by GenerateLUT(), so it always tracks the current BCDE.
        /// Shipped presets: 0.15 asphalt, 0.28 gravel, 0.49 sand, 0.78 ice.
        /// </summary>
        /// <remarks>
        /// Live physics input, not a readout: StandardFriction uses it for the free-wheel snap-back,
        /// the per-substep motor-impulse cap and the low-speed lateral peak clamp.
        /// </remarks>
        [Tooltip("Slip at which the friction preset has highest friction.")]
        public float peakSlip = 0.15f;

        /// <summary>
        /// Lateral BCDE parameters for separate lateral friction curve.
        /// If zero vector, uses longitudinal BCDE for both directions (backward compatible).
        /// On loose surfaces (gravel, sand), lateral grip typically peaks earlier and falls off faster.
        /// </summary>
        [Tooltip("Lateral BCDE. If zero, uses longitudinal curve for both directions.")]
        public Vector4 BCDELateral = Vector4.zero;

        /// <summary>
        /// Inspector preview of the lateral curve. Preview only, same as <see cref="curve"/>;
        /// the solver reads <see cref="curveLateralLUT"/>.
        /// </summary>
        public AnimationCurve curveLateral;

        /// <summary>
        /// Slip at which lateral friction peaks. Recomputed from the lateral LUT by GenerateLUT(),
        /// and equal to peakSlip when there is no separate lateral curve. Normalises the pneumatic
        /// trail, so a value below the real peak collapses the aligning moment early.
        /// </summary>
        [Tooltip("Slip at which lateral friction is highest.")]
        public float peakSlipLateral = 0.15f;

        /// <summary>
        /// Fraction of grip lost when the contact patch slides at or above slideGripFalloffSpeed.
        /// Rubber friction decays with sliding velocity: ~0.2 dry asphalt, ~0.05 loose surfaces, 0 disables.
        /// </summary>
        [Range(0f, 1f)]
        [Tooltip("Fraction of grip lost at/above Slide Grip Falloff Speed. ~0.2 dry asphalt, ~0.05 loose surfaces, 0 = off.")]
        public float slideGripFalloff;

        /// <summary>
        /// Slide speed (m/s) at which the full slideGripFalloff is reached. Falloff ramps linearly up to it.
        /// </summary>
        [Range(1f, 60f)]
        [Tooltip("Slide speed (m/s) at which the full grip falloff is reached.")]
        public float slideGripFalloffSpeed = 30f;

        /// <summary>
        /// Longitudinal sinkage drag as a fraction of wheel load. Models soft-material displacement
        /// (gravel, sand, snow). Applied as a body force that fades to zero at standstill. 0 for firm surfaces.
        /// </summary>
        [Range(0f, 0.5f)]
        [Tooltip("Longitudinal sinkage drag as a fraction of wheel load. 0 = firm surface.")]
        public float surfaceDrag;

        /// <summary>
        /// Lateral plow resistance as a fraction of wheel load, opposing sideways sliding on soft
        /// surfaces (bulldozed material builds up against the tire). Not friction-limited. 0 for firm surfaces.
        /// </summary>
        [Range(0f, 0.5f)]
        [Tooltip("Lateral plow resistance as a fraction of wheel load, opposing sideways slides. 0 = firm surface.")]
        public float lateralPlow;

        /// <summary>
        /// Peak-to-peak grip variation from surface patchiness, as a fraction of nominal grip.
        /// Sampled from deterministic spatial noise at the contact point; average grip is unchanged.
        /// ~0.1-0.2 loose surfaces, ~0.03 worn tarmac, 0 disables.
        /// </summary>
        [Range(0f, 0.5f)]
        [Tooltip("Peak-to-peak grip variation from surface patchiness. ~0.1-0.2 loose surfaces, ~0.03 tarmac, 0 = off.")]
        public float gripNoiseAmplitude;

        /// <summary>
        /// Size of a grip noise patch in meters.
        /// </summary>
        [Range(0.1f, 10f)]
        [Tooltip("Grip noise patch size (m).")]
        public float gripNoiseScale = 1f;

        /// <summary>
        /// Returns true if this preset has separate lateral friction parameters.
        /// </summary>
        /// <remarks>
        /// Requires B, C and D together. The magic formula is D*sin(C*atan(...)), so a partially
        /// filled BCDELateral - the state after dragging one of the four independent lateral
        /// sliders - evaluates to exactly zero at every slip. Arming the lateral curve on that
        /// would leave the tire with no cornering force at all.
        /// </remarks>
        public bool HasSeparateLateralCurve =>
            BCDELateral.x > 0.01f && BCDELateral.y > 0.01f && BCDELateral.z > 0.01f;


        /// <summary>
        /// Slip at which the longitudinal curve peaks, derived from the LUT.
        /// </summary>
        /// <returns>Slip value (0 to LUT_MAX_SLIP) where the friction coefficient is highest</returns>
        public float GetPeakSlip()
        {
            if (curveLUT == null || curveLUT.Length != LUT_SIZE) GenerateLUT();
            return peakSlip;
        }


        // Argmax of a freshly built table, refined by a parabolic fit through the peak node's two
        // neighbours so the result is not quantised to the sample grid. Positive fallback: the
        // runtime compares slip against this (free-roll snap-back), so a degenerate curve must not
        // report zero.
        private static float PeakSlipFromLUT(float[] lut, float slipStep, float fallback)
        {
            int best = 0;
            float yMax = 0f;
            for (int i = 0; i < lut.Length; i++)
            {
                if (lut[i] > yMax)
                {
                    yMax = lut[i];
                    best = i;
                }
            }

            if (best <= 0) return fallback;
            // Monotone rising across the whole domain - no peak to refine.
            if (best >= lut.Length - 1) return best * slipStep;

            float y0 = lut[best - 1];
            float y1 = lut[best];
            float y2 = lut[best + 1];
            float denom = y0 - 2f * y1 + y2;
            float offset = denom < -1e-12f ? 0.5f * (y0 - y2) / denom : 0f;
            if (offset < -0.5f) offset = -0.5f;
            else if (offset > 0.5f) offset = 0.5f;
            return (best + offset) * slipStep;
        }


        /// <summary>
        /// Rebuilds the longitudinal preview AnimationCurve from BCDE and regenerates the LUTs.
        /// Keyframes are denser in the low-slip region and span the full LUT domain.
        /// </summary>
        /// <param name="keyframeCount">Total number of curve keyframes (default 20 for good balance of accuracy and memory)</param>
        /// <param name="detailedRegionRatio">Fraction of keyframes to use in the critical low-slip region (default 0.5)</param>
        public void UpdateFrictionCurve(
            int   keyframeCount       = 20,
            float detailedRegionRatio = 0.5f)
        {
            Keyframe[]  keyframes             = new Keyframe[keyframeCount];
            int         detailedKeyframeCount = Mathf.RoundToInt(keyframeCount * detailedRegionRatio);
            float       t                     = 0f;
            float       detailedStep          = DetailedPreviewStep;
            float       regularStep           = RegularPreviewStep(keyframeCount, detailedKeyframeCount);

            for (int i = 0; i < keyframeCount; i++)
            {
                float frictionValue = Evaluate(t);
                keyframes[i] = new Keyframe(t, frictionValue);

                // Use smaller steps for detailed region, larger steps afterward
                t += i < detailedKeyframeCount ? detailedStep : regularStep;
            }

            // Array ctor is cheaper than adding keys one at a time
            curve = new AnimationCurve(keyframes);

            for (int i = 0; i < keyframeCount; i++)
            {
                curve.SmoothTangents(i, 0f);
            }

            // LUTs carry the peak value and peak slip
            GenerateLUT();
        }


        private const float DetailedPreviewStep = 0.02f;


        // Spreads the remaining keyframes over the rest of the LUT domain so the preview covers the
        // same slip range the solver evaluates.
        private static float RegularPreviewStep(int keyframeCount, int detailedKeyframeCount)
        {
            int regularCount = keyframeCount - detailedKeyframeCount;
            // The first regular point is already placed by the transition step after the last
            // detailed point. Spread the remaining regular points over regularCount - 1 intervals
            // so the final serialized key lands exactly on LUT_MAX_SLIP.
            if (regularCount < 2) return DetailedPreviewStep;
            float remaining = LUT_MAX_SLIP - detailedKeyframeCount * DetailedPreviewStep;
            return remaining > 0f ? remaining / (regularCount - 1) : DetailedPreviewStep;
        }


        /// <summary>
        /// Calculates friction coefficient for a given slip value using the Pacejka Magic Formula.
        /// Returns the Y value (friction coefficient) for a given X value (slip) on the friction curve.
        /// </summary>
        /// <param name="slip">Slip ratio (0-1) where 0=no slip, 1=full slide</param>
        /// <returns>Friction coefficient multiplier</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float Evaluate(float slip)
        {
            float bt     = BCDE.x * slip;
            float atanBt = Mathf.Atan(bt);
            float mu     = BCDE.z * Mathf.Sin(BCDE.y * Mathf.Atan(bt - BCDE.w * (bt - atanBt)));
            // The sine wraps past pi for C above ~3, and E above 1 drives the inner term negative,
            // both inside the inspector's slider range. A negative coefficient would point the tire
            // force along the slip instead of against it.
            return mu > 0f ? mu : 0f;
        }

        /// <summary>
        /// Calculates lateral friction coefficient using BCDELateral parameters.
        /// Falls back to longitudinal Evaluate if no lateral parameters set.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float EvaluateLateral(float slip)
        {
            if (!HasSeparateLateralCurve) return Evaluate(slip);

            float bt     = BCDELateral.x * slip;
            float atanBt = Mathf.Atan(bt);
            float mu     = BCDELateral.z * Mathf.Sin(BCDELateral.y * Mathf.Atan(bt - BCDELateral.w * (bt - atanBt)));
            return mu > 0f ? mu : 0f;
        }

        /// <summary>
        /// Generates the lateral AnimationCurve from BCDELateral parameters.
        /// Call after modifying BCDELateral to update the curve.
        /// </summary>
        public void UpdateLateralFrictionCurve(
            int   keyframeCount       = 20,
            float detailedRegionRatio = 0.5f)
        {
            if (!HasSeparateLateralCurve)
            {
                curveLateral = null;
                // Drops any lateral table left over from a previous parameter set - the runtime
                // LUT path does not re-check HasSeparateLateralCurve once a table exists.
                GenerateLUT();
                return;
            }

            Keyframe[]  keyframes             = new Keyframe[keyframeCount];
            int         detailedKeyframeCount = Mathf.RoundToInt(keyframeCount * detailedRegionRatio);
            float       t                     = 0f;
            float       detailedStep          = DetailedPreviewStep;
            float       regularStep           = RegularPreviewStep(keyframeCount, detailedKeyframeCount);

            for (int i = 0; i < keyframeCount; i++)
            {
                float frictionValue = EvaluateLateral(t);
                keyframes[i] = new Keyframe(t, frictionValue);
                t += i < detailedKeyframeCount ? detailedStep : regularStep;
            }

            curveLateral = new AnimationCurve(keyframes);

            for (int i = 0; i < keyframeCount; i++)
            {
                curveLateral.SmoothTangents(i, 0f);
            }

            GenerateLUT();
        }

        /// <summary>
        /// Updates both longitudinal and lateral curves from their BCDE parameters.
        /// </summary>
        public void UpdateAllCurves()
        {
            UpdateFrictionCurve();
            UpdateLateralFrictionCurve();
        }

        /// <summary>
        /// Generates the lookup tables the solver evaluates, plus the peak value and peak slip of
        /// both axes. Called by UpdateFrictionCurve(), OnValidate() and OnEnable().
        /// </summary>
        public void GenerateLUT()
        {
            if (curveLUT == null || curveLUT.Length != LUT_SIZE)
                curveLUT = new float[LUT_SIZE];
            if (derivativeLUT == null || derivativeLUT.Length != LUT_SIZE)
                derivativeLUT = new float[LUT_SIZE];

            float slipStep = LUT_MAX_SLIP / (LUT_SIZE - 1);

            float maxMu = 0f;
            for (int i = 0; i < LUT_SIZE; i++)
            {
                curveLUT[i] = Evaluate(i * slipStep);
                if (curveLUT[i] > maxMu) maxMu = curveLUT[i];
            }
            peakValue = maxMu;
            FillIntervalSlopes(curveLUT, derivativeLUT, slipStep);
            // Peaks come from the table, so a serialized value can never disagree with the curve
            // the solver is evaluating.
            peakSlip = PeakSlipFromLUT(curveLUT, slipStep, 0.2f);

            if (HasSeparateLateralCurve)
            {
                if (curveLateralLUT == null || curveLateralLUT.Length != LUT_SIZE)
                    curveLateralLUT = new float[LUT_SIZE];
                if (derivativeLateralLUT == null || derivativeLateralLUT.Length != LUT_SIZE)
                    derivativeLateralLUT = new float[LUT_SIZE];

                float maxMuLat = 0f;
                for (int i = 0; i < LUT_SIZE; i++)
                {
                    curveLateralLUT[i] = EvaluateLateral(i * slipStep);
                    if (curveLateralLUT[i] > maxMuLat) maxMuLat = curveLateralLUT[i];
                }
                peakValueLateral = maxMuLat;
                FillIntervalSlopes(curveLateralLUT, derivativeLateralLUT, slipStep);
                peakSlipLateral = PeakSlipFromLUT(curveLateralLUT, slipStep, 0.2f);
            }
            else
            {
                curveLateralLUT = null;
                derivativeLateralLUT = null;
                peakValueLateral = peakValue;
                peakSlipLateral = peakSlip;
            }
        }


        // Each entry is the chord slope of its own interval, i.e. the exact derivative of the
        // piecewise-linear function EvaluateLUT presents, so the Newton Jacobian and the residual
        // describe the same curve. The last node is zero to match the flat clamp above the domain.
        private static void FillIntervalSlopes(float[] lut, float[] slopes, float slipStep)
        {
            float invStep = 1f / slipStep;
            int last = lut.Length - 1;
            for (int i = 0; i < last; i++) slopes[i] = (lut[i + 1] - lut[i]) * invStep;
            slopes[last] = 0f;
        }

        /// <summary>
        /// Fast friction curve evaluation using pre-sampled lookup table with linear interpolation.
        /// Falls back to Pacejka formula if LUT not generated.
        /// </summary>
        /// <param name="slip">Slip ratio (0 to LUT_MAX_SLIP)</param>
        /// <returns>Friction coefficient</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float EvaluateLUT(float slip)
        {
            if (curveLUT == null) return Evaluate(slip);

            // Bounds tested on the float before the cast, negated so NaN takes the low branch.
            // Testing i0 is not equivalent: the cast truncates toward zero, so a slip in the first
            // interval below zero lands on i0 = 0 with negative t and extrapolates to a negative
            // coefficient, and an out-of-int-range float saturates to int.MinValue on Mono/IL2CPP.
            float index = slip * LUT_SCALE;
            if (!(index > 0f)) return curveLUT[0];
            if (!(index < LUT_SIZE - 1)) return curveLUT[LUT_SIZE - 1];

            int i0 = (int)index;
            float t = index - i0;
            return curveLUT[i0] + (curveLUT[i0 + 1] - curveLUT[i0]) * t;
        }

        /// <summary>
        /// Fast derivative evaluation using pre-sampled lookup table with linear interpolation.
        /// Used by Newton-Raphson solver for Jacobian calculation.
        /// </summary>
        /// <param name="slip">Slip ratio (0 to LUT_MAX_SLIP)</param>
        /// <returns>Derivative of friction coefficient with respect to slip</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float EvaluateDerivativeLUT(float slip)
        {
            if (derivativeLUT == null)
            {
                // Numerical difference when the LUT is not generated. Forward below h: Evaluate
                // clamps negative coefficients away, so a centred stencil there straddles the clamp
                // and reports half the true slope.
                const float h = 0.01f;
                if (slip < h) return (Evaluate(slip + h) - Evaluate(slip)) / h;
                return (Evaluate(slip + h) - Evaluate(slip - h)) / (2f * h);
            }

            float index = slip * LUT_SCALE;
            if (!(index > 0f)) return derivativeLUT[0];
            if (!(index < LUT_SIZE - 1)) return derivativeLUT[LUT_SIZE - 1];

            // Entries are per-interval chord slopes, so no interpolation - this is exactly the
            // slope of the value LUT in the interval the slip falls in.
            return derivativeLUT[(int)index];
        }

        /// <summary>
        /// Fast lateral friction curve evaluation using lateral LUT.
        /// Falls back to longitudinal EvaluateLUT when no separate lateral curve exists.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float EvaluateLateralLUT(float slip)
        {
            // Mirrors EvaluateDerivativeLateralLUT: a preset whose lateral parameters were set after
            // the LUTs were built has no lateral table yet, and falling through to the longitudinal
            // table would silently return the wrong curve.
            if (curveLateralLUT == null)
                return HasSeparateLateralCurve ? EvaluateLateral(slip) : EvaluateLUT(slip);

            float index = slip * LUT_SCALE;
            if (!(index > 0f)) return curveLateralLUT[0];
            if (!(index < LUT_SIZE - 1)) return curveLateralLUT[LUT_SIZE - 1];

            int i0 = (int)index;
            float t = index - i0;
            return curveLateralLUT[i0] + (curveLateralLUT[i0 + 1] - curveLateralLUT[i0]) * t;
        }

        /// <summary>
        /// Fast lateral derivative evaluation using lateral derivative LUT.
        /// Falls back to longitudinal EvaluateDerivativeLUT when no separate lateral curve exists.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float EvaluateDerivativeLateralLUT(float slip)
        {
            if (derivativeLateralLUT == null)
            {
                if (HasSeparateLateralCurve)
                {
                    const float h = 0.01f;
                    if (slip < h) return (EvaluateLateral(slip + h) - EvaluateLateral(slip)) / h;
                    return (EvaluateLateral(slip + h) - EvaluateLateral(slip - h)) / (2f * h);
                }
                return EvaluateDerivativeLUT(slip);
            }

            float index = slip * LUT_SCALE;
            if (!(index > 0f)) return derivativeLateralLUT[0];
            if (!(index < LUT_SIZE - 1)) return derivativeLateralLUT[LUT_SIZE - 1];

            return derivativeLateralLUT[(int)index];
        }

        private void OnEnable()
        {
            // The tables are NonSerialized, so they are rebuilt from the current BCDE on every load
            // and domain reload. Empty presets have nothing to sample.
            if (BCDE.x > 0.01f || BCDE.z > 0.01f)
            {
                GenerateLUT();
            }
        }

        private void OnValidate()
        {
            // Any editor-side BCDE edit, including through the default inspector, rebuilds the
            // tables the solver reads. Runtime edits must call UpdateAllCurves themselves.
            if (BCDE.x > 0.01f || BCDE.z > 0.01f)
            {
                UpdateAllCurves();
            }
        }

        private void Reset()
        {
            UpdateAllCurves();
        }
    }
}

#if UNITY_EDITOR

namespace NWH.Common.Vehicles
{
    /// <summary>
    /// Editor for FrictionPreset.
    /// </summary>
    [CustomEditor(typeof(FrictionPreset))]
    [CanEditMultipleObjects]
    public class FrictionPresetEditor : WheelController3DNUIEditor
    {
        private FrictionPreset preset;


        // BCDE and BCDELateral are plain fields, so the sliders and buttons here have to write every
        // selected asset themselves - only the drawer.Field rows go through serializedObject.
        private FrictionPreset[] SelectedPresets()
        {
            FrictionPreset[] presets = new FrictionPreset[targets.Length];
            int count = 0;

            foreach (UnityEngine.Object t in targets)
            {
                if (t is FrictionPreset p)
                {
                    presets[count++] = p;
                }
            }

            if (count != presets.Length)
            {
                Array.Resize(ref presets, count);
            }

            return presets;
        }


        // True when the selection disagrees on one BCDE component.
        private bool IsMixed(FrictionPreset[] presets, bool lateral, int component)
        {
            float reference = lateral ? preset.BCDELateral[component] : preset.BCDE[component];

            foreach (FrictionPreset p in presets)
            {
                float value = lateral ? p.BCDELateral[component] : p.BCDE[component];
                if (value != reference)
                {
                    return true;
                }
            }

            return false;
        }


        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            preset = (FrictionPreset)target;
            FrictionPreset[] presets = SelectedPresets();
            Vector4 initialBCDE = preset.BCDE;
            Vector4 initialBCDELateral = preset.BCDELateral;

            // Longitudinal parameters
            float B = preset.BCDE.x;
            float C = preset.BCDE.y;
            float D = preset.BCDE.z;
            float E = preset.BCDE.w;

            drawer.BeginSubsection("Longitudinal (Accel/Brake)");

            drawer.SplitRectVertically(drawer.positionRect, 0.2f, out Rect labelRect, out Rect valueRect);
            EditorGUI.LabelField(labelRect, "B (stiffness)");
            EditorGUI.showMixedValue = IsMixed(presets, false, 0);
            B = EditorGUI.Slider(valueRect, B, 0, 30);
            EditorGUI.showMixedValue = false;
            drawer.AdvancePosition();

            drawer.SplitRectVertically(drawer.positionRect, 0.2f, out labelRect, out valueRect);
            EditorGUI.LabelField(labelRect, "C (shape)");
            EditorGUI.showMixedValue = IsMixed(presets, false, 1);
            C = EditorGUI.Slider(valueRect, C, 0, 5);
            EditorGUI.showMixedValue = false;
            drawer.AdvancePosition();

            drawer.SplitRectVertically(drawer.positionRect, 0.2f, out labelRect, out valueRect);
            EditorGUI.LabelField(labelRect, "D (peak)");
            EditorGUI.showMixedValue = IsMixed(presets, false, 2);
            D = EditorGUI.Slider(valueRect, D, 0, 2);
            EditorGUI.showMixedValue = false;
            drawer.AdvancePosition();

            drawer.SplitRectVertically(drawer.positionRect, 0.2f, out labelRect, out valueRect);
            EditorGUI.LabelField(labelRect, "E (curvature)");
            EditorGUI.showMixedValue = IsMixed(presets, false, 3);
            E = EditorGUI.Slider(valueRect, E, 0, 2);
            EditorGUI.showMixedValue = false;
            drawer.AdvancePosition();

            Vector4 newBCDE = new Vector4(B, C, D, E);
            if (newBCDE != preset.BCDE)
            {
                foreach (FrictionPreset p in presets)
                {
                    Undo.RecordObject(p, "Modified FrictionPreset");
                    p.BCDE = newBCDE;
                    EditorUtility.SetDirty(p);
                }
            }
            drawer.EndSubsection();

            // Lateral parameters
            float BLat = preset.BCDELateral.x;
            float CLat = preset.BCDELateral.y;
            float DLat = preset.BCDELateral.z;
            float ELat = preset.BCDELateral.w;

            drawer.BeginSubsection("Lateral (Cornering)");
            drawer.Info("Set to non-zero for separate lateral curve. Zero = use longitudinal.");

            drawer.SplitRectVertically(drawer.positionRect, 0.2f, out labelRect, out valueRect);
            EditorGUI.LabelField(labelRect, "B (stiffness)");
            EditorGUI.showMixedValue = IsMixed(presets, true, 0);
            BLat = EditorGUI.Slider(valueRect, BLat, 0, 30);
            EditorGUI.showMixedValue = false;
            drawer.AdvancePosition();

            drawer.SplitRectVertically(drawer.positionRect, 0.2f, out labelRect, out valueRect);
            EditorGUI.LabelField(labelRect, "C (shape)");
            EditorGUI.showMixedValue = IsMixed(presets, true, 1);
            CLat = EditorGUI.Slider(valueRect, CLat, 0, 5);
            EditorGUI.showMixedValue = false;
            drawer.AdvancePosition();

            drawer.SplitRectVertically(drawer.positionRect, 0.2f, out labelRect, out valueRect);
            EditorGUI.LabelField(labelRect, "D (peak)");
            EditorGUI.showMixedValue = IsMixed(presets, true, 2);
            DLat = EditorGUI.Slider(valueRect, DLat, 0, 2);
            EditorGUI.showMixedValue = false;
            drawer.AdvancePosition();

            drawer.SplitRectVertically(drawer.positionRect, 0.2f, out labelRect, out valueRect);
            EditorGUI.LabelField(labelRect, "E (curvature)");
            EditorGUI.showMixedValue = IsMixed(presets, true, 3);
            ELat = EditorGUI.Slider(valueRect, ELat, 0, 2);
            EditorGUI.showMixedValue = false;
            drawer.AdvancePosition();

            Vector4 newBCDELateral = new Vector4(BLat, CLat, DLat, ELat);
            if (newBCDELateral != preset.BCDELateral)
            {
                foreach (FrictionPreset p in presets)
                {
                    Undo.RecordObject(p, "Modified FrictionPreset");
                    p.BCDELateral = newBCDELateral;
                    EditorUtility.SetDirty(p);
                }
            }

            // B, C and D must all be set for the curve to produce anything - D*sin(C*atan(...)) is
            // identically zero if any of them is zero. Say so rather than silently using the
            // longitudinal curve.
            bool lateralPartiallySet = (BLat > 0.01f || CLat > 0.01f || DLat > 0.01f)
                                       && !preset.HasSeparateLateralCurve;
            if (lateralPartiallySet)
            {
                drawer.Info("Lateral B, C and D must all be non-zero. Longitudinal curve is used until then.");
            }

            if (drawer.Button("Copy from Longitudinal"))
            {
                foreach (FrictionPreset p in presets)
                {
                    Undo.RecordObject(p, "Copy BCDE to Lateral");
                    p.BCDELateral = p.BCDE;
                    EditorUtility.SetDirty(p);
                }
            }

            drawer.EndSubsection();

            drawer.BeginSubsection("Surface Response");
            drawer.Field("slideGripFalloff", true, null, "Slide Grip Falloff");
            drawer.Field("slideGripFalloffSpeed", true, "m/s", "Falloff Speed");
            drawer.Field("surfaceDrag", true, "x load", "Sinkage Drag");
            drawer.Field("lateralPlow", true, "x load", "Lateral Plow");
            drawer.Field("gripNoiseAmplitude", true, null, "Grip Noise");
            drawer.Field("gripNoiseScale", true, "m", "Noise Patch Size");
            drawer.EndSubsection();

            // Curve previews
            drawer.BeginSubsection("Curve Preview");

            drawer.SplitRectVertically(drawer.positionRect, 0.5f, out Rect leftRect, out Rect rightRect);

            // Longitudinal curve
            EditorGUI.LabelField(new Rect(leftRect.x, leftRect.y, leftRect.width, 16f), "Longitudinal", EditorStyles.miniLabel);
            Rect longCurveRect = new(leftRect.x, leftRect.y + 18f, leftRect.width - 4f, 70f);
            if (preset.curve != null)
                EditorGUI.CurveField(longCurveRect, preset.curve);
            drawer.AdvancePosition();

            // Lateral curve
            EditorGUI.LabelField(new Rect(rightRect.x + 4f, rightRect.y, rightRect.width, 16f), "Lateral", EditorStyles.miniLabel);
            Rect latCurveRect = new(rightRect.x + 4f, rightRect.y + 18f, rightRect.width - 4f, 70f);
            if (preset.HasSeparateLateralCurve && preset.curveLateral != null)
                EditorGUI.CurveField(latCurveRect, preset.curveLateral);
            else if (preset.curve != null)
                EditorGUI.CurveField(latCurveRect, preset.curve);

            drawer.AdvancePosition(72f);
            drawer.Info("X: Slip | Y: Friction coefficient");
            drawer.EndSubsection();

            // Generate button
            bool paramsChanged = preset.BCDE != initialBCDE || preset.BCDELateral != initialBCDELateral;
            if (drawer.Button("Generate Curves") || paramsChanged)
            {
                foreach (FrictionPreset p in presets)
                {
                    Undo.RecordObject(p, "Modified FrictionPreset");
                    p.UpdateAllCurves();
                    EditorUtility.SetDirty(p);
                }
            }

            drawer.EndEditor(this);
            return true;
        }
    }
}

#endif
