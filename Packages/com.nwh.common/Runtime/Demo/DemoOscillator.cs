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

namespace NWH.Common.Demo
{
    /// <summary>
    /// Moves a Rigidbody in a sinusoidal oscillation pattern.
    /// Useful for creating moving platforms or obstacles in demo scenes.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class DemoOscillator : MonoBehaviour
    {
        /// <summary>
        /// Oscillation speed in radians per second. A full cycle takes 2*PI/speed seconds.
        /// </summary>
        public  float     speed = 1f;

        /// <summary>
        /// Maximum displacement from the starting position in each axis.
        /// </summary>
        public  Vector3   travel;
        private float     _phase;
        private Rigidbody _rb;

        private Vector3 initPos;


        private void Start()
        {
            _rb     = GetComponent<Rigidbody>();
            initPos = transform.position;
        }


        private void FixedUpdate()
        {
            float sinValue = Mathf.Sin(_phase);
            _rb.MovePosition(initPos + travel * sinValue);
            _phase += speed * Time.fixedDeltaTime;
        }
    }
}
