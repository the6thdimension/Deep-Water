using System;
using System.Collections.Generic;
using UnityEditor;

namespace vietlabs.fr2
{
    /// <summary>
    /// Runs an action once on a later editor update tick. Unlike <see cref="EditorApplication.delayCall"/>, which
    /// the editor may not flush while it is idle or in the background, update ticks keep running, so FR2's
    /// startup, refresh and persistence callbacks are never left waiting.
    /// </summary>
    internal static class FR2_Defer
    {
        private static readonly Dictionary<Action, EditorApplication.CallbackFunction> Pending =
            new Dictionary<Action, EditorApplication.CallbackFunction>();

        /// <summary>Schedules <paramref name="action"/>; a pending schedule of the same action is replaced.</summary>
        internal static void Once(Action action)
        {
            if (action == null) return;
            Cancel(action);

            EditorApplication.CallbackFunction tick = null;
            tick = () =>
            {
                EditorApplication.update -= tick;
                Pending.Remove(action);
                action();
            };
            Pending[action] = tick;
            EditorApplication.update += tick;
        }

        internal static void Cancel(Action action)
        {
            if (action == null || !Pending.TryGetValue(action, out var tick)) return;
            EditorApplication.update -= tick;
            Pending.Remove(action);
        }
    }
}
