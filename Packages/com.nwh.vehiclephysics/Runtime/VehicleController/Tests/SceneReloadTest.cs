// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using UnityEngine;
using UnityEngine.SceneManagement;

#endregion

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Tests
{
    /// <summary>
    /// Reloads the active scene every 3 seconds, in a loop. Stress test for vehicle
    /// initialization, leaks and scene loading.
    /// </summary>
    public partial class SceneReloadTest : MonoBehaviour
    {
        private void Update()
        {
            if (Time.timeSinceLevelLoad > 3)
            {
                Scene scene = SceneManager.GetActiveScene();

                // Scenes missing from Build Settings have index -1, which LoadScene rejects.
                // Those reload by path instead, which only works in the editor.
                if (scene.buildIndex < 0)
                {
                    if (string.IsNullOrEmpty(scene.path))
                    {
                        Debug.LogWarning($"Scene '{scene.name}' has never been saved and can not be reloaded.", this);
                        enabled = false;
                        return;
                    }

                    UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                        scene.path, new LoadSceneParameters(LoadSceneMode.Single));
                    return;
                }

                SceneManager.LoadScene(scene.buildIndex);
            }
        }
    }
}
#endif