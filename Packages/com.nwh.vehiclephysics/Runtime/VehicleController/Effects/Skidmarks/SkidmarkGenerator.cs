// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System.Collections.Generic;
using NWH.VehiclePhysics2.Powertrain;
using NWH.WheelController3D;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
#endif

#endregion

namespace NWH.VehiclePhysics2.Effects
{
    /// <summary>
    /// Generates procedural skidmark meshes dynamically as wheels slip on surfaces.
    /// </summary>
    public partial class SkidmarkGenerator
    {
        private const string SimplifiedShadingKeyword = "_SKIDMARK_SIMPLE";

        // Mesh data
        private Color[] _colors;

        private SkidmarkRect    _currentRect;
        private SkidmarkRect    _anchorRect; // geometry anchor, updated only on commit
        private GameObject      _currentSkidObject;
        private float           _distAccumulator;
        private float           _uvV; // accumulated texture V at the anchor edge, flows along the strip
        private bool            _groundedFlag;
        private bool            _intensityFlag;
        private bool            _isGrounded;
        private MeshFilter      _meshFilter;
        private MeshRenderer    _meshRenderer;
        private float           _minSqrDistance;
        private Vector3[]       _normals;
        private SkidmarkRect    _previousRect;
        private int             _sectionCount;
        private int             _sectionCapacity; // sections the current mesh arrays were sized for
        private int             _uploadedTriSections; // sections whose indices are already in the mesh
        private SkidmarkDestroy _skidmarkDestroy;

        // Parent skidmark manager
        private SkidmarkManager _skidmarkManager;
        private Mesh            _skidmarkMesh;

        // Skid objects
        private Queue<GameObject> _skidObjectQueue = new();

        private bool           _surfaceChangedFlag;
        private Vector4[]      _tangents;
        private WheelComponent _targetWheelComponent;
        private int[]          _triangles;
        private Vector2[]      _uvs;
        private Vector3[]      _vertices;
        private bool           _wasGrounded;


        /// <summary>
        /// Binds the generator to its manager and wheel and resets state. The first skidmark object is
        /// created on the first grounded tick that reports a valid surface.
        /// </summary>
        /// <param name="skidmarkManager">Owning skidmark manager supplying settings and the container.</param>
        /// <param name="wheelComponent">Wheel this generator tracks.</param>
        public void Initialize(SkidmarkManager skidmarkManager, WheelComponent wheelComponent)
        {
            _skidmarkManager      = skidmarkManager;
            _targetWheelComponent = wheelComponent;
            _minSqrDistance       = skidmarkManager.minDistance * skidmarkManager.minDistance;
            _sectionCount         = 0;
            _uvV                  = 0f;

            if (_skidObjectQueue != null)
            {
                while (_skidObjectQueue.Count > 0)
                {
                    GameObject go = _skidObjectQueue.Dequeue();
                    if (go) Object.Destroy(go);
                }
            }
            _skidObjectQueue = new Queue<GameObject>();

            _currentRect.intensity        = 0f;
            _currentRect.position         = Vector3.zero;
            _currentRect.rightDirection   = Vector3.right;
            _currentRect.normal           = Vector3.up;
            _currentRect.forwardDirection = Vector3.forward;
            _currentRect.color            = Color.white;
            _currentRect.surfaceMapIndex  = -999;

            _previousRect = _currentRect;
            _anchorRect = _currentRect;

            // The first section is spawned on the first grounded tick, once the surface and its material
            // are known. Retires a section left over from an earlier Initialize().
            FinalizeCurrentSection();
        }


        /// <summary>
        /// Offsets the cached world-space positions by an origin shift, so the next quad spans the wheel's
        /// real travel instead of the jump. The mesh itself needs nothing: the skid objects are shifted
        /// with the rest of the scene and their vertices are local.
        /// </summary>
        /// <param name="offset">Delta already applied to every root transform.</param>
        public void ApplyOriginShift(Vector3 offset)
        {
            // _previousRect is overwritten from _currentRect at the top of every Update, so _currentRect
            // is the one that would otherwise carry the pre-shift position into the next tick.
            _currentRect.position  += offset;
            _previousRect.position += offset;
            _anchorRect.position   += offset;
        }


        /// <summary>
        /// Smooths toward target intensity and appends or commits skidmark geometry for this wheel.
        /// </summary>
        /// <param name="surfaceMapIndex">Index of the current surface; negative means no skidmark surface.</param>
        /// <param name="targetIntensity">Target skidmark alpha to lerp toward.</param>
        /// <param name="dt">Time step since the last update.</param>
        public void Update(int surfaceMapIndex, float targetIntensity, float dt)
        {
            WheelController wheelCtrl = _targetWheelComponent?.wheelController;
            if (wheelCtrl == null)
            {
                FinalizeCurrentSection();
                _currentRect.intensity       = 0f;
                _currentRect.color.a         = 0f;
                _currentRect.surfaceMapIndex = -1;
                _distAccumulator             = 0f;
                _isGrounded                  = false;
                _wasGrounded                 = false;
                _groundedFlag                = false;
                _intensityFlag               = false;
                _surfaceChangedFlag          = false;
                return;
            }

            _previousRect = _currentRect;

            // rate-to-weight conversion, so the fade tracks intensitySmoothing in 1/s at any tick length
            float lerpSpeed  = _skidmarkManager.intensitySmoothing > 0 ? _skidmarkManager.intensitySmoothing : 10f;
            float lerpWeight = 1f - Mathf.Exp(-lerpSpeed * dt);
            _currentRect.intensity = Mathf.Lerp(_currentRect.intensity, targetIntensity, lerpWeight);

            _currentRect.color.a         = _currentRect.intensity;
            _currentRect.surfaceMapIndex = surfaceMapIndex;

            _wasGrounded = _isGrounded;
            _isGrounded  = wheelCtrl.isGrounded;

            if (surfaceMapIndex >= 0 && _currentRect.surfaceMapIndex != _previousRect.surfaceMapIndex)
            {
                _surfaceChangedFlag = true;
            }

            if (_isGrounded && !_wasGrounded)
            {
                _groundedFlag = true;
            }

            if (_currentRect.intensity > _skidmarkManager.lowerIntensityThreshold &&
                _previousRect.intensity <= _skidmarkManager.lowerIntensityThreshold)
            {
                _intensityFlag = true;
            }

            _currentRect.position = GetCurrentPosition(dt);
            _currentRect.normal = wheelCtrl.wheelHit.normal;

            // Calculate skidmark direction
            Vector3 hitNormal   = wheelCtrl.wheelHit.normal;
            Vector3 skidForward = Vector3.zero;
            if (wheelCtrl.frictionSpeed.sqrMagnitude > 1e-4f)
            {
                skidForward = Vector3.ProjectOnPlane(
                    wheelCtrl.transform.forward * wheelCtrl.frictionSpeed.x +
                    wheelCtrl.transform.right * wheelCtrl.frictionSpeed.y, hitNormal);
            }

            if (skidForward.sqrMagnitude < 1e-6f)
            {
                skidForward = Vector3.ProjectOnPlane(wheelCtrl.transform.forward, hitNormal);
                if (skidForward.sqrMagnitude < 1e-6f) skidForward = wheelCtrl.transform.forward;
            }
            skidForward.Normalize();

            // Cross(forward, normal) points to the wheel's left; the fallback matches that sign so the
            // quad winding stays consistent when the normal is degenerate.
            Vector3 skidRight = Vector3.Cross(skidForward, hitNormal);
            skidRight = skidRight.sqrMagnitude > 1e-6f ? skidRight.normalized : -wheelCtrl.transform.right;

            _currentRect.forwardDirection = skidForward;
            _currentRect.rightDirection   = skidRight;

            // end the trail only once both target and smoothed intensity fall below threshold
            if (targetIntensity <= _skidmarkManager.lowerIntensityThreshold && 
                _currentRect.intensity <= _skidmarkManager.lowerIntensityThreshold)
            {
                _distAccumulator = 0f;
                return;
            }

            float sqrDist = (_currentRect.position - _previousRect.position).sqrMagnitude;

            if (_currentRect.surfaceMapIndex < 0 || !_isGrounded)
            {
                return;
            }

            if (_intensityFlag || _groundedFlag)
            {
                _previousRect.position         = _currentRect.position;
                _previousRect.rightDirection   = _currentRect.rightDirection;
                _previousRect.forwardDirection = _currentRect.forwardDirection;
                _previousRect.normal           = _currentRect.normal;
                _previousRect.color            = Color.white;
                _previousRect.intensity        = 0f;
                _distAccumulator               = _skidmarkManager.minDistance;

                // anchor geometry at current position to start a new skid
                _anchorRect = _currentRect;
                _anchorRect.intensity = 0f;
                _anchorRect.color = Color.white;
            }

            if (_surfaceChangedFlag)
            {
                GenerateNewSkidmark();
                _previousRect = _currentRect;
                _anchorRect = _currentRect;
                _distAccumulator = 0f;
                _surfaceChangedFlag = false;
                return;
            }

            if (_sectionCount >= _sectionCapacity)
            {
                SkidmarkRect carriedAnchor = _anchorRect;
                float        carriedUvV    = _uvV;
                GenerateNewSkidmark();
                // A capacity rollover is still the same strip. Keep the last committed edge and texture phase so
                // this tick's quad joins the old object to the new one without a travel-sized hole.
                _anchorRect = carriedAnchor;
                _uvV        = carriedUvV;
            }
            
            if (sqrDist > 0.0001f || _distAccumulator < _skidmarkManager.minDistance)
            {
                AppendGeometry();
            }

            _intensityFlag = false;
            _groundedFlag  = false;
        }


        private Vector3 GetCurrentPosition(float dt)
        {
            WheelController wheelCtrl       = _targetWheelComponent.wheelController;
            Transform       ctrlTransform   = wheelCtrl.transform;
            Vector3         currentPosition = wheelCtrl.wheelHit.point;

            Vector3 localPosition = ctrlTransform.InverseTransformPoint(currentPosition);
            localPosition.x +=  wheelCtrl.frictionSpeed.y * dt * 0.5f;
            localPosition.z +=  wheelCtrl.frictionSpeed.x * dt * 0.5f;
            currentPosition =  ctrlTransform.TransformPoint(localPosition);

            currentPosition += wheelCtrl.wheelHit.normal * _skidmarkManager.groundOffset;
            return currentPosition;
        }


        /// <summary>
        /// Spawns a new skidmark GameObject with mesh and renderer, and trims the oldest when over the triangle budget.
        /// </summary>
        public void GenerateNewSkidmark()
        {
            FinalizeCurrentSection();

            WheelController wheelController = _targetWheelComponent?.wheelController;
            if (wheelController == null)
            {
                return;
            }
            
            _currentSkidObject = new GameObject("Skidmark")
            {
                transform =
                {
                    parent   = _skidmarkManager.skidmarkContainer.transform,
                    position = wheelController.wheelHit.point,
                }
            };

            _skidmarkDestroy                     = _currentSkidObject.AddComponent<SkidmarkDestroy>();
            _skidmarkDestroy.targetTransform     = _targetWheelComponent.wheelController.transform;
            _skidmarkDestroy.distanceThreshold   = _skidmarkManager.EffectiveSkidmarkDestroyDistance;
            _skidmarkDestroy.timeThreshold       = _skidmarkManager.skidmarkDestroyTime;
            _skidmarkDestroy.skidmarkIsBeingUsed = true;

            _meshRenderer = _currentSkidObject.GetComponent<MeshRenderer>();
            if (!_meshRenderer)
            {
                _meshRenderer = _currentSkidObject.AddComponent<MeshRenderer>();
            }

            Material skidmarkMaterial =
                _targetWheelComponent.surfacePreset && _targetWheelComponent.surfacePreset.skidmarkMaterial
                    ? _targetWheelComponent.surfacePreset.skidmarkMaterial
                    : _skidmarkManager.fallbackMaterial;
            if (skidmarkMaterial)
            {
                _meshRenderer.sharedMaterial = skidmarkMaterial;
                Material materialInstance = _meshRenderer.material;
                if (_skidmarkManager.simplifiedShading)
                {
                    materialInstance.EnableKeyword(SimplifiedShadingKeyword);
                }
                else
                {
                    materialInstance.DisableKeyword(SimplifiedShadingKeyword);
                }
            }

            _meshRenderer.shadowCastingMode          = ShadowCastingMode.Off;
            _meshRenderer.lightProbeUsage            = LightProbeUsage.Off;
            _meshRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;

            _meshFilter = _currentSkidObject.AddComponent<MeshFilter>();

            // a section holds at least one quad, otherwise every update would spawn an empty skidmark
            int maxSections  = Mathf.Max(1, _skidmarkManager.maxTrisPerSection / 2);
            _sectionCapacity = maxSections;
            int vertexCount  = maxSections * 4;
            int triCount     = maxSections * 6;

            _vertices  = new Vector3[vertexCount];
            _normals   = new Vector3[vertexCount];
            _tangents  = new Vector4[vertexCount];
            _colors    = new Color[vertexCount];
            _uvs       = new Vector2[vertexCount];
            _triangles = new int[triCount];

            _skidmarkMesh = new Mesh();
            _skidmarkMesh.MarkDynamic();
            _skidmarkMesh.name = "SkidmarkMesh";

            // vertex buffer is sized by the first UploadMesh; triangles follow once geometry exists
            
            _meshFilter.mesh = _skidmarkMesh;

            _sectionCount        = 0;
            _uvV                 = 0f;
            _uploadedTriSections = 0;

            _skidObjectQueue.Enqueue(_currentSkidObject);
            int skidObjectCount = _skidObjectQueue.Count;
            if (skidObjectCount > 1 &&
                skidObjectCount * Mathf.Max(1, _skidmarkManager.maxTrisPerSection) >
                _skidmarkManager.EffectiveMaxTotalTris)
            {
                GameObject lastSection = _skidObjectQueue.Dequeue();
                if (lastSection) 
                {
                    SkidmarkDestroy sd = lastSection.GetComponent<SkidmarkDestroy>();
                    if (sd) sd.destroyFlag = true;
                    else Object.Destroy(lastSection);
                }
            }
        }


        /// <summary>
        /// Marks the current section complete so its normal distance/time cleanup can run after this generator retires.
        /// </summary>
        public void FinalizeCurrentSection()
        {
            if (_skidmarkDestroy)
            {
                _skidmarkDestroy.skidmarkIsBeingUsed = false;
            }
        }


        private void AppendGeometry()
        {
            WheelController wheelCtrl     = _targetWheelComponent.wheelController;
            Transform       skidTransform = _currentSkidObject.transform;

            // accumulate frame-to-frame path length
            Vector3 posDelta = _currentRect.position - _previousRect.position;
            float   dist     = posDelta.magnitude;
            _distAccumulator += dist;

            float uvLen    = Mathf.Max(_skidmarkManager.textureLengthMeters, 1e-3f);
            float anchorV  = _uvV;
            float currentV = _uvV + _distAccumulator / uvLen;

            Vector3 rightOffset   = wheelCtrl.wheel.width * 0.5f * _currentRect.rightDirection;
            Vector3 positionLeft  = _currentRect.position - rightOffset;
            Vector3 positionRight = _currentRect.position + rightOffset;

            // previous-edge vertices use the anchor, fixed until commit
            Vector3 anchorRightOffset   = wheelCtrl.wheel.width * 0.5f * _anchorRect.rightDirection;
            Vector3 anchorPositionLeft  = _anchorRect.position - anchorRightOffset;
            Vector3 anchorPositionRight = _anchorRect.position + anchorRightOffset;

            int vertIndex = _sectionCount * 4;
            int Vi0 = vertIndex + 3;
            int Vi1 = vertIndex + 2;
            int Vi2 = vertIndex + 1;
            int Vi3 = vertIndex + 0;

            Color currentColor = _currentRect.color * _currentRect.intensity;
            currentColor.a = _currentRect.intensity;
            Color anchorColor = _anchorRect.color * _anchorRect.intensity;
            anchorColor.a = _anchorRect.intensity;

            bool isCommit = _distAccumulator >= _skidmarkManager.minDistance;

            // An in-place rewrite that would push the same data is skipped; a stationary burnout
            // otherwise re-uploads the whole section every tick while producing no new geometry.
            if (!isCommit && dist <= 1e-5f &&
                currentColor == _colors[Vi0] && anchorColor == _colors[Vi2] &&
                _currentRect.normal == _normals[Vi0])
            {
                return;
            }

            _vertices[Vi0] = skidTransform.InverseTransformPoint(positionLeft);
            _vertices[Vi1] = skidTransform.InverseTransformPoint(positionRight);
            _vertices[Vi2] = skidTransform.InverseTransformPoint(anchorPositionLeft);
            _vertices[Vi3] = skidTransform.InverseTransformPoint(anchorPositionRight);

            _colors[Vi0] = currentColor;
            _colors[Vi1] = currentColor;
            _colors[Vi2] = anchorColor;
            _colors[Vi3] = anchorColor;

            PopulateTopology(vertIndex, Vi0, Vi1, Vi2, Vi3, anchorV, currentV);
            UploadMesh();

            // below threshold: the quad was rewritten in place, don't advance
            if (!isCommit)
            {
                return;
            }

            // commit: advance to the next quad
            _distAccumulator = 0f;
            _sectionCount++;

            _uvV = currentV; // advance anchor V only on commit; in-place rewrites keep it

            // anchor for the next section so the strip stays continuous
            _anchorRect = _currentRect;
        }


        private void UploadMesh()
        {
            // Only the quads written so far are pushed, so the cost tracks used sections rather than
            // configured capacity and the bounds cover real geometry. Vertices must be set before triangles.
            int usedVertices = (_sectionCount + 1) * 4;
            _skidmarkMesh.SetVertices(_vertices, 0, usedVertices);
            _skidmarkMesh.SetUVs(0, _uvs, 0, usedVertices);
            _skidmarkMesh.SetNormals(_normals, 0, usedVertices);
            _skidmarkMesh.SetTangents(_tangents, 0, usedVertices);
            _skidmarkMesh.SetColors(_colors, 0, usedVertices);

            // A quad's indices never change once written, and assigning them revalidates the whole
            // index range against the vertex count, so push them once per quad rather than per tick.
            if (_uploadedTriSections <= _sectionCount)
            {
                _skidmarkMesh.triangles = _triangles;
                _uploadedTriSections    = _sectionCount + 1;
            }

            // Real bounds, so a section behind the camera can be culled.
            _skidmarkMesh.RecalculateBounds();
        }

        private void PopulateTopology(int vertIndex, int Vi0, int Vi1, int Vi2, int Vi3, float anchorV, float currentV)
        {
            int triIndex  = _sectionCount * 6;

            _uvs[Vi0] = new Vector2(0f, currentV);
            _uvs[Vi1] = new Vector2(1f, currentV);
            _uvs[Vi2] = new Vector2(0f, anchorV);
            _uvs[Vi3] = new Vector2(1f, anchorV);

            _normals[Vi0] = _currentRect.normal;
            _normals[Vi1] = _currentRect.normal;
            _normals[Vi2] = _anchorRect.normal;
            _normals[Vi3] = _anchorRect.normal;

            Vector4 currentTangent = _currentRect.rightDirection;
            currentTangent.w = 1f; // w sets bitangent handedness toward travel (+V); flip to -1 if relief lights inverted
            Vector4 anchorTangent = _anchorRect.rightDirection;
            anchorTangent.w = 1f;

            _tangents[Vi0] = currentTangent;
            _tangents[Vi1] = currentTangent;
            _tangents[Vi2] = anchorTangent;
            _tangents[Vi3] = anchorTangent;

            _triangles[triIndex + 0] = Vi2;
            _triangles[triIndex + 1] = Vi1;
            _triangles[triIndex + 2] = Vi0;

            _triangles[triIndex + 3] = Vi2;
            _triangles[triIndex + 4] = Vi3;
            _triangles[triIndex + 5] = Vi1;
        }
    }
}
