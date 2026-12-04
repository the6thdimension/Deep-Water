// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.WheelController3D
{
    public partial class WheelController
    {
        #if UNITY_EDITOR
        /// <summary>
        /// Scale multiplier for all gizmo elements.
        /// </summary>
        [UnityEngine.Serialization.FormerlySerializedAs("gizmoScale")]
        [SerializeField]
        [Range(0.1f, 3f)]
        [Tooltip("Scale multiplier for all gizmo elements.")]
        private float _gizmoScale = 1f;

        /// <summary>
        /// Enable camera-relative sizing for better visibility at different distances.
        /// </summary>
        [SerializeField]
        [Tooltip("Enable camera-relative sizing for better visibility at different distances.")]
        private bool _gizmoCameraRelativeSize = true;

        /// <summary>
        /// Checks whether Unity's gizmo system is active, skipping expensive calculations
        /// when Scene view gizmo rendering is disabled.
        /// </summary>
        public static bool ShouldDrawGizmos()
        {
            #if UNITY_EDITOR
            var sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null) return false;
            return sceneView.drawGizmos;
            #else
            return false;
            #endif
        }

        /// <summary>
        /// Calculates gizmo size based on wheel radius, scale setting, and optional camera distance.
        /// </summary>
        private float GetGizmoSize(float baseSize)
        {
            #if UNITY_EDITOR
            float size = baseSize * _gizmoScale;

            if (_gizmoCameraRelativeSize && Camera.current != null)
            {
                float handleSize = HandleUtility.GetHandleSize(wheelWorldPosition);
                size *= Mathf.Clamp(handleSize * 0.15f, 0.5f, 3f);
            }

            return size;
            #else
            return baseSize;
            #endif
        }

        /// <summary>
        /// Draws a force arrow with a cone head.
        /// </summary>
        private void DrawArrow(Vector3 from, Vector3 direction, float magnitude, Color color, string label = null)
        {
            #if UNITY_EDITOR
            if (magnitude < 0.01f) return;

            Vector3 to = from + direction;

            Handles.color = color;
            Handles.DrawLine(from, to, 2f);

            // Draw arrow head
            float arrowHeadLength = GetGizmoSize(0.1f);
            float arrowHeadAngle = 20f;

            if (direction.magnitude > arrowHeadLength)
            {
                Vector3 right = Vector3.Cross(direction, Vector3.up).normalized;
                if (right.magnitude < 0.1f) right = Vector3.Cross(direction, Vector3.right).normalized;

                Vector3 arrowTip = to;
                Vector3 arrowBase = arrowTip - direction.normalized * arrowHeadLength;

                Quaternion rot1 = Quaternion.AngleAxis(arrowHeadAngle, right);
                Quaternion rot2 = Quaternion.AngleAxis(-arrowHeadAngle, right);

                Vector3 arrowSide1 = arrowBase + rot1 * -direction.normalized * arrowHeadLength * 0.5f;
                Vector3 arrowSide2 = arrowBase + rot2 * -direction.normalized * arrowHeadLength * 0.5f;

                Handles.DrawLine(arrowTip, arrowSide1, 2f);
                Handles.DrawLine(arrowTip, arrowSide2, 2f);
            }

            if (!string.IsNullOrEmpty(label))
            {
                Handles.Label(to, $"  {label}: {magnitude:F0}N");
            }
            #endif
        }
        #endif

        /// <summary>
        /// Visual representation of the wheel and its more important vectors.
        /// </summary>
        private void OnDrawGizmosSelected()
        {
            #if UNITY_EDITOR
            // skip when gizmos off or Scene view gizmo rendering disabled
            if (!showGizmos || !ShouldDrawGizmos())
            {
                return;
            }

            if (!Application.isPlaying)
            {
                localPosition      = transform.localPosition;
                worldPosition      = transform.position;
                forward            = transform.forward;
                right              = transform.right;
                up                 = transform.up;
                wheelWorldPosition = worldPosition - up * spring.maxLength * 0.7f + right * (SideSign() * wheel.rimOffset);
                wheelForward       = transform.forward;
                wheelRight         = transform.right;
                wheelUp            = transform.up;
            }
            else
            {
                // Nothing to draw against without a parent Rigidbody; Initialize() already logged it.
                if (targetRigidbody == null) return;

                // Transforms are stale by the time gizmos draw; recompute them. Editor-only, so cost is fine.
                UpdateVehicleTransforms(targetRigidbody.transform.localToWorldMatrix);
                UpdateSuspensionTransforms();
                UpdateWheelTransforms(0f);
            }

            // suspension and wheel axes already live in world space, in both edit and play mode
            Vector3 debugUp      = up;
            Vector3 debugRight   = right;
            Vector3 debugForward = forward;

            Vector3 debugWheelUp      = wheelUp;
            Vector3 debugWheelRight   = wheelRight;
            Vector3 debugWheelForward = wheelForward;

            // spring color: green relaxed, red compressed
            float compressionRatio = Application.isPlaying ? spring.compression : 0f;
            Gizmos.color = Color.Lerp(Color.green, Color.red, compressionRatio);

            Vector3 forwardOffset = forward * 0.05f;
            Vector3 springOffset  = up * spring.maxLength;

            // travel limit markers at top and bottom
            Gizmos.color = new Color(0.5f, 0.5f, 0.5f, 0.7f);
            Gizmos.DrawLine(worldPosition - forwardOffset * 1.5f, worldPosition + forwardOffset * 1.5f);
            Gizmos.DrawLine(worldPosition - springOffset - forwardOffset * 1.5f,
                            worldPosition - springOffset + forwardOffset * 1.5f);

            // spring line
            Gizmos.color = Color.Lerp(Color.green, Color.red, compressionRatio);
            Gizmos.DrawLine(worldPosition, worldPosition - springOffset);

            // damper bar: bump/rebound state
            if (Application.isPlaying)
            {
                Vector3 damperOffset = right * 0.04f;
                Vector3 damperTop = worldPosition + damperOffset;
                Vector3 damperBottom = worldPosition - springOffset + damperOffset;

                // damper body
                Gizmos.color = new Color(0.4f, 0.4f, 0.4f, 0.8f);
                Gizmos.DrawLine(damperTop, damperBottom);

                // damper piston: color by state, length by force
                Color damperColor;
                if (spring.compressionVelocity > 0.01f)
                    damperColor = new Color(1f, 0.5f, 0f, 0.9f); // Orange = bump
                else if (spring.compressionVelocity < -0.01f)
                    damperColor = new Color(0f, 0.8f, 1f, 0.9f); // Cyan = rebound
                else
                    damperColor = new Color(0.6f, 0.6f, 0.6f, 0.9f); // Gray = static

                float damperForceNormalized = Mathf.Clamp01(Mathf.Abs(damper.forceMagnitude) / 5000f);
                float pistonLength = spring.maxLength * 0.5f * damperForceNormalized;
                Vector3 pistonEnd = damperTop - up * pistonLength;

                Handles.color = damperColor;
                Handles.DrawLine(damperTop, pistonEnd, 3f);
            }

            // compression disc at suspension anchor
            if (Application.isPlaying)
            {
                Color discColor = Color.Lerp(Color.green, Color.red, compressionRatio);
                discColor.a = 0.5f;
                Handles.color = discColor;
                Handles.DrawSolidDisc(worldPosition, up, GetGizmoSize(wheel.radius * 0.1f));

                string damperState = spring.compressionVelocity > 0.01f ? "bump" :
                                     spring.compressionVelocity < -0.01f ? "rebound" : "static";
                string stateInfo = $"Comp: {compressionRatio * 100f:F0}%\n" +
                                   $"Load: {load:F0}N\n" +
                                   $"Damper: {Mathf.Abs(damper.forceMagnitude):F0}N ({damperState})";
                Handles.Label(worldPosition + right * wheel.radius * 0.3f, stateInfo);
            }

            // Draw force app. point
            if (Application.isPlaying)
            {
                Gizmos.color = Color.red;
                Gizmos.DrawSphere(treadPosition, GetGizmoSize(wheel.radius * 0.02f));
                Handles.Label(treadPosition, "    Tread Pos.");
            }

            // Draw wheel
            Gizmos.color  = Color.yellow;
            Handles.color = Color.yellow;
            Gizmos.DrawSphere(wheelWorldPosition, GetGizmoSize(wheel.radius * 0.04f));
            Vector3 c0 = wheelWorldPosition - wheelRight * wheel.width * 0.5f;
            Vector3 c1 = wheelWorldPosition + wheelRight * wheel.width * 0.5f;
            Handles.DrawWireDisc(c0, wheelRight, wheel.radius);
            Handles.DrawWireDisc(c1, wheelRight, wheel.radius);
            Handles.DrawLine(c0 - wheelUp * wheel.radius, c1 - wheelUp * wheel.radius);
            Handles.DrawLine(c0 + wheelUp * wheel.radius, c1 + wheelUp * wheel.radius);
            Handles.DrawLine(c0 - wheelUp * wheel.radius, c0 + wheelUp * wheel.radius);
            Handles.DrawLine(c1 - wheelUp * wheel.radius, c1 + wheelUp * wheel.radius);

            // Draw wheel anchor normals
            Gizmos.color = Color.green;
            Gizmos.DrawRay(new Ray(wheelWorldPosition, debugWheelUp * wheel.radius * 0.5f));
            Gizmos.color = Color.blue;
            Gizmos.DrawRay(new Ray(wheelWorldPosition, debugWheelForward * wheel.radius * 0.5f));
            Gizmos.color = Color.red;
            Gizmos.DrawRay(new Ray(wheelWorldPosition, debugWheelRight * wheel.radius * 0.5f));

            // Draw suspension directions
            Gizmos.color = Color.green;
            Gizmos.DrawRay(new Ray(worldPosition, debugUp * wheel.radius * 0.5f));
            Gizmos.color = Color.blue;
            Gizmos.DrawRay(new Ray(worldPosition, debugForward * wheel.radius * 0.5f));
            Gizmos.color = Color.red;
            Gizmos.DrawRay(new Ray(worldPosition, debugRight * wheel.radius * 0.5f));

            // Rim offset, from the steer axis to the wheel centre
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(wheelWorldPosition - wheelRight * (SideSign() * wheel.rimOffset), wheelWorldPosition);

            if (isGrounded)
            {
                Vector3 worldHitPoint = localToWorldMatrix.MultiplyPoint(wheelHit.localPoint);
                Vector3 worldHitNormal = localToWorldMatrix.MultiplyVector(wheelHit.localNormal);
                // steered wheel directions, vehicle space to world
                Vector3 worldForward = vehicleLocalToWorldMatrix.MultiplyVector(localForward);
                Vector3 worldRight = vehicleLocalToWorldMatrix.MultiplyVector(localRight);

                // total friction force
                float totalForceMag = frictionForce.magnitude;
                DrawArrow(worldHitPoint, frictionForce * 3e-4f, totalForceMag,
                         new Color(1f, 1f, 1f, 0.9f), "Total");

                // longitudinal friction force
                float forwardForceMag = Mathf.Abs(frictionForceMagnitude.x);
                Vector3 forwardForceDir = worldForward * (frictionForceMagnitude.x * 2e-4f);
                DrawArrow(worldHitPoint, forwardForceDir, forwardForceMag,
                         new Color(0.2f, 1f, 0.2f, 0.8f), "Long");

                // lateral friction force
                float lateralForceMag = Mathf.Abs(frictionForceMagnitude.y);
                Vector3 lateralForceDir = worldRight * (frictionForceMagnitude.y * 2e-4f);
                DrawArrow(worldHitPoint, lateralForceDir, lateralForceMag,
                         new Color(1f, 0.2f, 0.2f, 0.8f), "Lat");

                // Draw hit point
                Gizmos.color = new Color(1f, 0.5f, 0f);
                Gizmos.DrawWireSphere(worldHitPoint, GetGizmoSize(wheel.radius * 0.044f));

                Gizmos.color = new Color(1f, 0.5f, 0f, 0.8f);
                Gizmos.DrawSphere(worldHitPoint, GetGizmoSize(wheel.radius * 0.04f));

                Gizmos.DrawRay(worldHitPoint, worldHitNormal * 0.5f);

                // slip visualization at contact patch
                float combinedSlip = normalizedSlip.magnitude;
                if (combinedSlip > 0.01f)
                {
                    // green low slip, yellow moderate, red high
                    Color slipColor = combinedSlip < 0.3f
                        ? Color.Lerp(Color.green, Color.yellow, combinedSlip / 0.3f)
                        : Color.Lerp(Color.yellow, Color.red, (combinedSlip - 0.3f) / 0.7f);
                    slipColor.a = 0.6f;

                    // slip disc sized by slip magnitude
                    float slipRadius = GetGizmoSize(wheel.radius * 0.15f * (1f + combinedSlip));
                    Handles.color = slipColor;
                    Handles.DrawSolidDisc(worldHitPoint, worldHitNormal, slipRadius);

                    // Draw slip direction vectors
                    Vector3 longSlipDir = worldForward * frictionSlip.x * 0.1f;
                    Vector3 latSlipDir = worldRight * frictionSlip.y * 0.1f;

                    Handles.color = new Color(0.2f, 1f, 0.2f, 0.9f);
                    Handles.DrawLine(worldHitPoint, worldHitPoint + longSlipDir, 2f);

                    Handles.color = new Color(1f, 0.2f, 0.2f, 0.9f);
                    Handles.DrawLine(worldHitPoint, worldHitPoint + latSlipDir, 2f);

                    // Display slip values
                    Handles.Label(worldHitPoint + worldHitNormal * GetGizmoSize(0.05f),
                                 $"Slip: {combinedSlip:F2}\nL:{frictionSlip.x:F2} S:{frictionSlip.y:F2}");
                }
            }
            #endif
        }
    }
}