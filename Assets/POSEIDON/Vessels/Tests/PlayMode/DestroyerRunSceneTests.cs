using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using POSEIDON.Vessels.Examples;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace POSEIDON.Vessels.PlayTests
{
    /// <summary>
    /// Loads the real demo scene in Play Mode and works its controls as a person would: pause, 1x, 4x,
    /// 16x, then replay the Log and read the match. This proves the scene's wiring runs. It does not
    /// show how the picture looks.
    /// </summary>
    public class DestroyerRunSceneTests
    {
        private const string ScenePath = "Assets/POSEIDON/Vessels/Examples/Scenes/DestroyerRun.unity";

        [UnityTest]
        public IEnumerator Scene_Runs_AtEverySpeed_AndReplayMatches()
        {
#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            Assert.Ignore("Needs the Editor to load the scene by path.");
#endif
            var driver = UnityEngine.Object.FindFirstObjectByType<DestroyerRunDriver>();
            Assert.IsNotNull(driver, "the scene has no DestroyerRunDriver");
            yield return null;

            // Pause holds the clock.
            driver.SetSpeed(0);
            long held = driver.LiveTick;
            for (int i = 0; i < 30; i++) yield return null;
            Assert.AreEqual(held, driver.LiveTick, "pause did not hold the clock");

            // Each speed for a second of real time: the tick rate should be near 50 Hz times it.
            foreach (int speed in new[] { 1, 4, 16 })
            {
                driver.SetSpeed(speed);
                long before = driver.LiveTick;
                float start = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - start < 1f) yield return null;
                double rate = (driver.LiveTick - before) / (double)(Time.realtimeSinceStartup - start);
                Debug.Log($"[VESSELS] scene at {speed}x: {rate:0} ticks per real second (ideal {50 * speed})");
                Assert.Greater(rate, 50 * speed * 0.8, $"{speed}x fell well short");
            }

            // Run the whole script at 16x, stopping for a picture just before the hit if one was asked for.
            driver.SetSpeed(16);
            float limit = Time.realtimeSinceStartup + 120f;
            string captureDirectory = Environment.GetEnvironmentVariable("POSEIDON_CAPTURE_DIR");
            if (!string.IsNullOrEmpty(captureDirectory))
            {
                while (driver.LiveTick < 7090 && Time.realtimeSinceStartup < limit) yield return null;
                driver.SetSpeed(0);
                for (int i = 0; i < 5; i++) yield return null;
                ScreenCapture.CaptureScreenshot(Path.Combine(captureDirectory, "destroyer-run.png"));
                for (int i = 0; i < 5; i++) yield return null;
                driver.SetSpeed(16);
            }
            while (!driver.LiveFinished && Time.realtimeSinceStartup < limit) yield return null;
            Assert.IsTrue(driver.LiveFinished, $"16x did not finish in 120 s; reached tick {driver.LiveTick} of {driver.DurationTicks}");
            Assert.GreaterOrEqual(driver.LiveContacts.FirstContactTick, 0, "the run ended with no collision");

            // The hull views must have followed the reckoned state.
            Assert.Greater(Vector3.Distance(driver.RhibView.position, new Vector3(300f, 0f, 0f)), 10f, "the RHIB's view never moved");

            // Replay the Log at 16x and read the on-screen match numbers.
            driver.StartReplay();
            limit = Time.realtimeSinceStartup + 120f;
            while (!driver.ReplayCaughtUp && Time.realtimeSinceStartup < limit) yield return null;
            Assert.IsTrue(driver.ReplayCaughtUp, $"replay did not catch up; reached {driver.ReplayTick} of {driver.LiveTick}");

            Debug.Log($"[VESSELS] scene replay: {driver.ReplayMatchedTicks} of {driver.LiveTick} ticks matched, first mismatch {driver.ReplayMismatchTick}; " +
                      $"live overlap {driver.LiveContacts.MaxOverlapM:0.0000} m, replay overlap {driver.ReplayContacts.MaxOverlapM:0.0000} m");
            Assert.AreEqual(-1, driver.ReplayMismatchTick, "replay differed from live");
            Assert.AreEqual(driver.LiveTick, driver.ReplayMatchedTicks);

            driver.ReturnToLive();
            yield return null;
        }
    }
}
