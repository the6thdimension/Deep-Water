// Editor command to regenerate derived friction curves while preserving authored BCDE values.

#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using NWH.Common.Vehicles;

namespace NWH.WheelController3D.Editor
{
    public static class RegenerateFrictionCurves
    {
        [MenuItem("Tools/NWH/Wheel Controller 3D/Regenerate All Friction Curves (Keep Current Values)")]
        public static void RegenerateOnly()
        {
            string[] guids = AssetDatabase.FindAssets("t:FrictionPreset");
            int count = 0;

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                FrictionPreset preset = AssetDatabase.LoadAssetAtPath<FrictionPreset>(path);

                if (preset != null)
                {
                    Undo.RecordObject(preset, "Regenerate Friction Curves");

                    preset.UpdateAllCurves();

                    float longPeak = GetCurvePeak(preset.curve);
                    float latPeak = preset.HasSeparateLateralCurve && preset.curveLateral != null
                        ? GetCurvePeak(preset.curveLateral)
                        : longPeak;

                    Debug.Log($"Regenerated {preset.name}: Long={longPeak:F2}, Lat={latPeak:F2}");

                    EditorUtility.SetDirty(preset);
                    AssetDatabase.SaveAssetIfDirty(preset);
                    count++;
                }
            }

            Debug.Log($"Regenerated curves for {count} friction presets.");
        }


        /// <summary>
        /// Compatibility entry point for editor tooling compiled against Beta 2.
        /// </summary>
        /// <remarks>
        /// Routes to RegenerateOnly, which leaves authored lateral BCDE values alone.
        /// </remarks>
        [System.Obsolete("Use RegenerateOnly(); lateral BCDE values are no longer overwritten.")]
        public static void SetLateralAndRegenerate()
        {
            RegenerateOnly();
        }

        private static float GetCurvePeak(AnimationCurve curve)
        {
            if (curve == null) return 0f;
            float max = 0f;
            for (float t = 0f; t <= FrictionPreset.LUT_MAX_SLIP; t += 0.01f)
            {
                float v = curve.Evaluate(t);
                if (v > max) max = v;
            }
            return max;
        }
    }
}
#endif
