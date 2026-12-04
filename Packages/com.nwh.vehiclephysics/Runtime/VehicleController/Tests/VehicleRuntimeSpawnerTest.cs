// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using UnityEngine;

#endregion

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Tests
{
    /// <summary>
    /// Spawns a vehicle prefab at runtime after 300 frames to test instantiation,
    /// prefab initialization, and dynamic spawning behavior.
    /// </summary>
    public partial class VehicleRuntimeSpawnerTest : MonoBehaviour
    {
        /// <summary>
        /// World position where the vehicle will be spawned.
        /// </summary>
        public  Vector3    position;

        /// <summary>
        /// Vehicle prefab to instantiate. Should contain a VehicleController component.
        /// </summary>
        public  GameObject vehicleToSpawn;
        private bool       _spawned;
        private int        _startFrame;


        private void Start()
        {
            _startFrame = Time.frameCount;
        }


        private void Update()
        {
            if (!_spawned && Time.frameCount - _startFrame > 300)
            {
                _spawned = true;
                GameObject        spawnedGO = Instantiate(vehicleToSpawn, position, Quaternion.identity);
                VehicleController vc        = spawnedGO.GetComponent<VehicleController>();
            }
        }
    }
}
#endif