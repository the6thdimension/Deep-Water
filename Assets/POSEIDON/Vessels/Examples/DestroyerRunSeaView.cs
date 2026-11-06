using DeepWater.Sea.Core;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace POSEIDON.Vessels.Examples
{
    /// <summary>
    /// Draws the reckoned sea as a plain mesh, by asking the same CPU sea the hulls float on. It only
    /// reads. Sea State's HDRP renderer is tied to its own director, and adapting it is out of this
    /// milestone, so this is honest rather than pretty: what you see is what the hulls feel.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class DestroyerRunSeaView : MonoBehaviour
    {
        [Tooltip("Vertices per side. AUTHORED.")]
        [SerializeField, Range(16, 256)] private int resolution = 128;
        [Tooltip("Side of the square the mesh covers, m. AUTHORED.")]
        [SerializeField, Min(10f)] private float sizeM = 800f;
        [Tooltip("The mesh follows this, so the sea is always under the action.")]
        [SerializeField] private Transform follow;

        private Mesh _mesh;
        private NativeArray<float3> _queries;
        private NativeArray<SeaSample> _samples;
        private Vector3[] _vertices;
        private Vector3[] _normals;

        private void Awake()
        {
            int count = resolution * resolution;
            _queries = new NativeArray<float3>(count, Allocator.Persistent);
            _samples = new NativeArray<SeaSample>(count, Allocator.Persistent);
            _vertices = new Vector3[count];
            _normals = new Vector3[count];

            var triangles = new int[(resolution - 1) * (resolution - 1) * 6];
            int t = 0;
            for (int z = 0; z < resolution - 1; z++)
            for (int x = 0; x < resolution - 1; x++)
            {
                int i = z * resolution + x;
                triangles[t++] = i;
                triangles[t++] = i + resolution;
                triangles[t++] = i + 1;
                triangles[t++] = i + 1;
                triangles[t++] = i + resolution;
                triangles[t++] = i + resolution + 1;
            }

            _mesh = new Mesh { name = "Reckoned sea", indexFormat = IndexFormat.UInt32 };
            _mesh.MarkDynamic();
            _mesh.vertices = _vertices;
            _mesh.triangles = triangles;
            GetComponent<MeshFilter>().sharedMesh = _mesh;
        }

        private void OnDestroy()
        {
            if (_queries.IsCreated) _queries.Dispose();
            if (_samples.IsCreated) _samples.Dispose();
            if (_mesh != null) Destroy(_mesh);
        }

        public void Draw(SeaSimulation sea)
        {
            Vector3 middle = follow != null ? follow.position : Vector3.zero;
            float spacing = sizeM / (resolution - 1);
            // Snap to the grid so vertices do not slide across the waves as the middle moves.
            float originX = Mathf.Round(middle.x / spacing) * spacing - 0.5f * sizeM;
            float originZ = Mathf.Round(middle.z / spacing) * spacing - 0.5f * sizeM;

            for (int z = 0; z < resolution; z++)
            for (int x = 0; x < resolution; x++)
                _queries[z * resolution + x] = new float3(originX + x * spacing, 0f, originZ + z * spacing);

            sea.Query(_queries, _samples);

            for (int i = 0; i < _vertices.Length; i++)
            {
                float3 q = _queries[i];
                SeaSample s = _samples[i];
                _vertices[i] = new Vector3(q.x, s.SurfaceHeight, q.z);
                _normals[i] = s.Normal;
            }

            _mesh.vertices = _vertices;
            _mesh.normals = _normals;
            _mesh.RecalculateBounds();
        }
    }
}
