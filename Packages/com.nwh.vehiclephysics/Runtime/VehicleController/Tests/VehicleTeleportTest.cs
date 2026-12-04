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
    /// Test utility that repeatedly teleports a vehicle to random positions every 2 seconds.
    /// Useful for testing vehicle physics stability, reinitialization after teleportation, and collision recovery.
    /// Teleports the vehicle within a 10x10 meter area while maintaining the original Y position.
    /// </summary>
    public partial class VehicleTeleportTest : MonoBehaviour
    {
        /// <summary>
        /// The VehicleController to teleport during testing.
        /// </summary>
        public VehicleController targetVehicle;

        private Vector3 _initPos;
        private float   _timer;


        private void Awake()
        {
            _initPos = targetVehicle.transform.position;
        }


        private void Update()
        {
            _timer += Time.deltaTime;

            if (_timer > 2f)
            {
                targetVehicle.transform.position =
                    new Vector3(_initPos.x + Random.Range(-5f, 5f), targetVehicle.transform.position.y,
                                _initPos.z + Random.Range(-5f, 5f));
                // Without this the next FixedUpdate differences against the pre-teleport pose.
                targetVehicle.ResetVelocityCache();
                _timer = 0;
            }
        }
    }
}
#endif