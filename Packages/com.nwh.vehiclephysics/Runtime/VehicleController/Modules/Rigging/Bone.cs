// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.Modules.Rigging
{
    /// <summary>
    /// One animated transform in the vehicle rig: a suspension arm, driveshaft, tie rod or shock.
    /// Driven off one or two target transforms, with three behaviours that can be combined:
    /// look at the target, stretch along Z to reach it, and sit midway between two targets.
    /// </summary>
    /// <seealso cref="RiggingModule"/>
    /// <seealso cref="NWH.VehiclePhysics2.Powertrain.WheelComponent"/>
    [Serializable]
    public partial class Bone
    {
        /// <summary>
        /// Puts the bone at the midpoint of targetTransform and targetTransformB, rotated to look
        /// at targetTransform. For parts spanning two moving points, such as a drive axle between
        /// the left and right wheels. Needs targetTransformB assigned or the bone is skipped.
        /// </summary>
        [Tooltip("Should the object be positioned between two points. Also affects position besides rotation.")]
        public bool doubleSided;

        /// <summary>
        /// Points the bone's forward axis at targetTransform every frame. The vehicle up vector is
        /// used as the LookAt up, so the bone stays aligned to the body through roll and yaw.
        /// </summary>
        [Tooltip("Should the object be rotated to look at the target?")]
        public bool lookAtTarget = true;

        /// <summary>
        /// Scales the bone on Z by the current distance to targetTransform, so shocks, tie rods and
        /// control arms stay visually connected as the target moves. The scale is relative to the
        /// distance and Z scale captured in Initialize().
        /// </summary>
        [Tooltip("Should the object be stretched between pivot and target?")]
        public bool stretchToTarget = true;

        /// <summary>
        /// Primary target: what lookAtTarget faces and what stretchToTarget reaches. Usually a
        /// wheel or WheelController transform, or another bone for a chained linkage.
        /// </summary>
        [Tooltip("The transform that represents the lookAtTarget and stretch target.")]
        public Transform targetTransform;

        /// <summary>
        /// Second target, used only while doubleSided is on: the bone sits midway between it and
        /// targetTransform. Axles, anti-roll bars and cross-members.
        /// </summary>
        [Tooltip(
            "    Second target. Object will be stretched positioned between targetTransform and targetTransformB if doubleSided is\r\n    true.")]
        public Transform targetTransformB;

        /// <summary>
        /// The transform this bone drives, a child of the vehicle model. Its position, rotation
        /// and Z scale are written every frame.
        /// </summary>
        [Tooltip("The transform that represents the bone.")]
        public Transform thisTransform;

        private float _initDistance;
        private float _initZScale;


        /// <summary>
        /// Captures the rest-pose bone-to-target distance and Z scale that stretchToTarget scales
        /// against. Must run before the first Update() or stretching has no reference.
        /// </summary>
        public void Initialize()
        {
            if (thisTransform == null || targetTransform == null) return;

            _initDistance = Vector3.Distance(thisTransform.position, targetTransform.position);
            _initZScale   = thisTransform.localScale.z;
        }


        /// <summary>
        /// Writes the bone's position, rotation and scale for this frame:
        /// <see cref="doubleSided"/> centers it between the two targets, <see cref="lookAtTarget"/>
        /// rotates it to face the target, <see cref="stretchToTarget"/> scales it to reach.
        /// </summary>
        /// <param name="up">Vehicle up direction for LookAt alignment.</param>
        public void Update(Vector3 up)
        {
            if (thisTransform == null || targetTransform == null) return;

            // Double-sided positioning is independent from the optional look-at and stretch behaviors.
            if (doubleSided)
            {
                if (targetTransformB == null) return;

                Vector3 position = (targetTransform.position + targetTransformB.position) / 2f;
                thisTransform.position = position;
                if (lookAtTarget && (targetTransform.position - position).sqrMagnitude > 1e-12f)
                {
                    thisTransform.LookAt(targetTransform, up);
                }
            }
            else if (lookAtTarget)
            {
                // Coincident target and bone give LookRotation a zero direction.
                Vector3 direction = targetTransform.position - thisTransform.position;
                if (direction.sqrMagnitude > 1e-12f)
                {
                    Vector3 rot = Quaternion.LookRotation(direction, up).eulerAngles;
                    thisTransform.rotation = Quaternion.Euler(rot);
                }
            }

            if (stretchToTarget && _initDistance != 0)
            {
                float   distance  = Vector3.Distance(thisTransform.position, targetTransform.position);
                float   newZScale = distance / _initDistance * _initZScale;
                Vector3 scale     = thisTransform.localScale;
                thisTransform.localScale = new Vector3(scale.x, scale.y, newZScale);
            }
        }


        /// <summary>
        /// Compatibility overload. forward is unused, so this is identical to Update(up).
        /// </summary>
        [Obsolete("forward is unused. Call Update(up).")]
        public void Update(Vector3 forward, Vector3 up)
        {
            Update(up);
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Modules.Rigging
{
    [CustomPropertyDrawer(typeof(Bone))]
    public partial class BoneDrawer : NUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Field("thisTransform");
            drawer.Field("targetTransform");
            drawer.Field("stretchToTarget");
            drawer.Field("lookAtTarget");
            if (drawer.Field("doubleSided").boolValue)
            {
                drawer.Field("targetTransformB");
            }

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
