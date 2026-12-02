using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;

namespace Neuralife.VirtualHand.Experiments.Tracking
{
    /// <summary>
    /// GLM-H07-103: builds the TrackingLab scene — board/pivot + a
    /// TrackingLabDriver instance with synthetic fixtures (crossover
    /// occlusion, high-speed switches, clock gaps + recovery) and a 3000+
    /// frame long replay per side, all from injected software fixtures.
    /// </summary>
    public static class TrackingLabBuilder
    {
        const int LongReplayFrames = 3000;

        [MenuItem("Neuralife/Tracking Lab/Build TrackingLab Scene")]
        public static void Build()
        {
            var go = new GameObject("TrackingLab");
            var driver = go.AddComponent<TrackingLabDriver>();
            BuildFixtures(driver);
            EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
            Debug.Log("[TrackingLabBuilder] scene fixtures built: " + driver.Summary());
        }

        /// <summary>
        /// Builds the synthetic fixtures on the driver: baseline hold,
        /// crossover occlusion (both sides swap positions), high-speed
        /// switch, clock gap and recovery — then a long linear sweep.
        /// </summary>
        public static void BuildFixtures(TrackingLabDriver driver)
        {
            driver.left.Frames.Clear();
            driver.right.Frames.Clear();

            double t = 0.0;
            const double dt = 0.0166;

            // Phase 1 (0..1s): baseline hold at distinct anchors.
            for (int i = 0; i < 60; i++)
            {
                AddFrames(driver, t, new Vector3(0.1f, 1.0f, 0.2f), new Vector3(-0.1f, 1.0f, 0.2f), true, "m");
                t += dt;
            }

            // Phase 2 (1..1.5s): crossover — the two hands swap positions
            // (crossing occlusion); both remain measured.
            for (int i = 0; i < 30; i++)
            {
                float k = i / 30f;
                var l = Vector3.Lerp(new Vector3(0.1f, 1.0f, 0.2f), new Vector3(-0.1f, 1.0f, 0.2f), k);
                var r = Vector3.Lerp(new Vector3(-0.1f, 1.0f, 0.2f), new Vector3(0.1f, 1.0f, 0.2f), k);
                AddFrames(driver, t, l, r, true, "m");
                t += dt;
            }

            // Phase 3 (1.5..2s): high-speed back-and-forth switch (left only).
            for (int i = 0; i < 30; i++)
            {
                var jitter = new Vector3(0.1f + 0.02f * (i % 2), 1.0f, 0.2f);
                AddFrames(driver, t, jitter, new Vector3(0.1f, 1.0f, 0.2f), true, "m");
                t += dt;
            }

            // Phase 4 (2..2.2s): clock gap — missing frames (not measured).
            for (int i = 0; i < 12; i++)
            {
                AddFrames(driver, t, Vector3.zero, Vector3.zero, false, "l");
                t += dt;
            }

            // Phase 5 (2.2..2.5s): recovery back to the anchor.
            for (int i = 0; i < 18; i++)
            {
                AddFrames(driver, t, new Vector3(0.1f, 1.0f, 0.2f), new Vector3(-0.1f, 1.0f, 0.2f), true, "r");
                t += dt;
            }

            // Phase 6 (2.5s..): long replay sweep, >= 3000 frames per side.
            for (int i = 0; i < 3000; i++)
            {
                float x = 0.1f + 0.4f * (i / 3000f);
                AddFrames(driver, t, new Vector3(x, 1.0f, 0.2f), new Vector3(-x, 1.0f, 0.2f), true, "m");
                t += dt;
            }
        }

        static void AddFrames(TrackingLabDriver driver, double t,
            Vector3 leftPos, Vector3 rightPos, bool measured, string source)
        {
            driver.left.Frames.Add(new TrackingLabDriver.ReplayFrame
            {
                TimeSeconds = t, Measured = measured,
                TruthPosition = leftPos, InputPosition = leftPos,
                InputRotation = Quaternion.identity, Valid = measured, SourceCode = source,
            });
            driver.right.Frames.Add(new TrackingLabDriver.ReplayFrame
            {
                TimeSeconds = t, Measured = measured,
                TruthPosition = rightPos, InputPosition = rightPos,
                InputRotation = Quaternion.identity, Valid = measured, SourceCode = source,
            });
        }
    }
}
