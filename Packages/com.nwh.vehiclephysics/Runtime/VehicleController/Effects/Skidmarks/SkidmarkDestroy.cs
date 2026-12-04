// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using UnityEngine;
using Random = UnityEngine.Random;

#if UNITY_EDITOR
#endif

#endregion

namespace NWH.VehiclePhysics2.Effects
{
    /// <summary>
    /// Manages the lifecycle of skidmark GameObjects, destroying them when they exceed distance or time thresholds.
    /// </summary>
    /// <remarks>
    /// One per skidmark section. Cleanup is triggered by distance from the wheel or by age, then the
    /// section fades before being destroyed so it does not pop out. Conditions are checked once a
    /// second on an InvokeRepeating, not every frame.
    /// </remarks>
    [RequireComponent(typeof(MeshRenderer))]
    public partial class SkidmarkDestroy : MonoBehaviour
    {
        /// <summary>
        /// When set to true, forces the skidmark to fade out and be destroyed on the next check cycle.
        /// Used by SkidmarkManager to manually trigger cleanup when exceeding total triangle limits.
        /// </summary>
        [Tooltip("Set to true to trigger the fade out and destroy even with the next check.")]
        public bool destroyFlag;

        /// <summary>
        /// Maximum distance in meters from the target transform before triggering destruction.
        /// Skidmark begins fading when this distance is exceeded. Set to 0 to disable distance-based cleanup.
        /// </summary>
        [Tooltip("Distance at which the GameObject will be destroyed.")]
        public float distanceThreshold = 100f;

        /// <summary>
        /// Indicates whether this skidmark section is still actively receiving new geometry from the generator.
        /// While true, destruction checks are skipped. Set to false by the generator when moving to a new section.
        /// </summary>
        [Tooltip("True if the skidmark is still the currently active skidmark")]
        public bool skidmarkIsBeingUsed;

        /// <summary>
        /// The wheel transform used for distance calculations.
        /// Skidmark distance is measured from this transform's position. Typically set to the generating wheel's transform.
        /// </summary>
        [Tooltip("Transform to which the object belongs to.")]
        public Transform targetTransform;

        /// <summary>
        /// Maximum lifetime in seconds before triggering destruction.
        /// Skidmark begins fading when this age is exceeded. Set to 0 to disable time-based cleanup.
        /// </summary>
        [Tooltip("Time after which the GameObject will be destroyed.")]
        public float timeThreshold = 20f;

        private float _fadeOutDuration = 5f;

        private float        _fadeOutTimer;
        private float        _initMatAlpha;
        private float        _lifeTimer;
        private MeshRenderer _meshRenderer;


        private void Start()
        {
            _meshRenderer = GetComponent<MeshRenderer>();

            // renderer can come up without a material when no skidmark material was resolved
            Material material = _meshRenderer.material;
            _initMatAlpha = material == null ? 1f : material.color.a;

            // floor keeps fully transparent materials from dividing by zero in Fade()
            _fadeOutDuration = Mathf.Max(_initMatAlpha * 10f, 0.05f);
            _fadeOutTimer    = 0;
            Debug.Assert(_meshRenderer);

            InvokeRepeating(nameof(Check), Random.Range(1f, 2f), 1f);
        }


        private void Fade()
        {
            float fadePercent = _fadeOutTimer / _fadeOutDuration;

            if (fadePercent >= 1f)
            {
                Destroy(gameObject);
            }
            else
            {
                Material material = _meshRenderer.material;
                if (material != null)
                {
                    Color color = material.color;
                    material.color = new Color(color.r, color.g, color.b,
                                               _initMatAlpha * Mathf.Clamp01(1f - fadePercent));
                }
            }

            _fadeOutTimer += 0.05f;
        }


        private void OnDestroy()
        {
            CancelInvoke();

            MeshFilter meshFilter = GetComponent<MeshFilter>();
            if (meshFilter != null && meshFilter.sharedMesh != null)
            {
                Destroy(meshFilter.sharedMesh);
            }

            MeshRenderer meshRenderer = GetComponent<MeshRenderer>();
            if (meshRenderer != null && meshRenderer.material != null)
            {
                Destroy(meshRenderer.material);
            }
        }


        private void Check()
        {
            if (!targetTransform)
            {
                Destroy(gameObject);
                return;
            }

            bool distanceFlag = distanceThreshold > 0 &&
                                Vector3.Distance(transform.position, targetTransform.position) > distanceThreshold;
            bool timeFlag     = timeThreshold > 0 && _lifeTimer >= timeThreshold;

            if (!skidmarkIsBeingUsed && (distanceFlag || timeFlag || destroyFlag))
            {
                CancelInvoke(nameof(Check));
                if (!IsInvoking(nameof(Fade)))
                {
                    InvokeRepeating(nameof(Fade), 0f, 0.05f);
                }
            }

            _lifeTimer += 1f;
        }
    }
}