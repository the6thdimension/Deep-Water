// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;

#endregion

namespace NWH.Common.Utility
{
    /// <summary>
    /// Extension methods for array manipulation.
    /// </summary>
    public static class ArrayExtensions
    {
        /// <summary>
        /// Fills an array with a repeating pattern of values, using a doubling strategy for performance.
        /// </summary>
        /// <typeparam name="T">Type of array elements.</typeparam>
        /// <param name="destinationArray">Array to fill.</param>
        /// <param name="value">Pattern of values to repeat throughout the array.</param>
        public static void Fill<T>(this T[] destinationArray, params T[] value)
        {
            int destinationLength = destinationArray.Length;
            if (destinationLength == 0)
            {
                return;
            }

            int valueLength = value.Length;
            if (valueLength == 0)
            {
                return;
            }

            int copyLength = Math.Min(valueLength, destinationLength);
            Array.Copy(value, destinationArray, copyLength);

            while (copyLength < destinationLength)
            {
                int remainingLength = destinationLength - copyLength;
                int currentCopyLength = Math.Min(copyLength, remainingLength);
                Array.Copy(destinationArray, 0, destinationArray, copyLength, currentCopyLength);
                copyLength += currentCopyLength;
            }
        }
    }
}
