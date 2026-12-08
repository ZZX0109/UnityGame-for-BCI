// Task-owned GLM-H17-143 PlayMode acceptance: the Go/No-Go finger lab
// presents an operator-configured cue sequence on the SAVED scene and
// scores the ACTUAL Elena digit onset through the accepted causal
// chain (typed MANUAL, routed-onto-rig snapshot) with source-labelled
// software response latency. The operator responds through the REAL
// key path (HandleKey, digits 1..5) — no direct method calls in the
// scoring loop. Software simulation only — no patient measurement.
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class GoNoGoFingerLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/GoNoGoFingerLab.unity";

        [Test]
        public void InvalidConfigurations_TypedRefusals()
        {
            var root = new GameObject("GoNoGoProbe");
            var goNoGo = root.AddComponent<GoNoGoFingerLab>();
            Assert.IsFalse(goNoGo.PresentCue());
            StringAssert.Contains("sequence-not-armed",
                goNoGo.LastRefusal);
            Assert.IsFalse(goNoGo.ConfigureCueSequence(
                (HandSide)99, new[] { new GoNoGoFingerLab.Cue {
                    isGo = true, finger = 1, maxResponseS = 2f } }));
            StringAssert.Contains("invalid-side", goNoGo.LastRefusal);
            Assert.IsFalse(goNoGo.ConfigureCueSequence(
                HandSide.Right, null));
            StringAssert.Contains("sequence-empty", goNoGo.LastRefusal);
            Assert.IsFalse(goNoGo.ConfigureCueSequence(
                HandSide.Right, new[] { new GoNoGoFingerLab.Cue {
                    isGo = true, finger = 7, maxResponseS = 2f } }));
            StringAssert.Contains("invalid-cue", goNoGo.LastRefusal);
            Assert.IsFalse(goNoGo.ConfigureCueSequence(
                HandSide.Right, new[] { new GoNoGoFingerLab.Cue {
                    isGo = true, finger = 1, maxResponseS = -1f } }));
            StringAssert.Contains("invalid-cue", goNoGo.LastRefusal);
            UnityEngine.Object.DestroyImmediate(root);
        }

        [UnityTest]
        public IEnumerator SavedScene_GoHit_WrongDigit_Omission_NoGo()
        {
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("GoNoGoFingerLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var goNoGo = rootGo.GetComponent<GoNoGoFingerLab>();
            Assert.IsNotNull(goNoGo, "the saved scene carries the lab");
            Assert.IsNotNull(goNoGo.inputRouter,
                "the saved scene wires the authorized router");
            var host = rootGo.GetComponentInChildren<VirtualHandHost>();
            Assert.IsNotNull(host, "the saved scene wires the host");
            if (!goNoGo.lab.IsBound) goNoGo.lab.Bind();
            Assert.IsTrue(goNoGo.lab.IsBound, "the saved lab binds");
            // the router ships DISABLED (the bind-before-claim pattern)
            // so the pair lookup must include inactive objects
            var pair = rootGo.GetComponentInChildren<ControllerHandPair>(
                true);
            Assert.AreEqual(goNoGo.lab.rightDriver, pair.rightHand,
                "the serialized pair wiring equals the scored driver");

            // seed: index GO, middle NO-GO, little GO (unpredictable);
            // the response window is 10 s — the operator-configured
            // cue contract, sized so the routed composer's slew from
            // the open pose to the onset threshold (>= 10 deg of real
            // bone motion) fits inside the window
            Assert.IsTrue(goNoGo.ConfigureCueSequence(HandSide.Right,
                new[]
                {
                    new GoNoGoFingerLab.Cue {
                        isGo = true, finger = 1, maxResponseS = 10f },
                    new GoNoGoFingerLab.Cue {
                        isGo = false, finger = 2, maxResponseS = 10f },
                    new GoNoGoFingerLab.Cue {
                        isGo = true, finger = 2, maxResponseS = 30f },
                }), "the sequence arms: " + goNoGo.LastRefusal);

            // ---- cue 1: GO index — respond through the REAL key path
            Assert.IsTrue(goNoGo.PresentCue(), "cue 1 presents");
            goNoGo.HandleKey(KeyCode.Alpha2); // index responds
            // wait for the runtime sampling loop to score the hit
            yield return WaitCueScored(goNoGo);
            var results = goNoGo.EvaluateTrial();
            Assert.IsNotNull(results, "cue 1 scored");
            Assert.AreEqual(GoNoGoFingerLab.CueOutcome.Hit,
                results[results.Count - 1].Outcome,
                "the index onset scored a Go hit");
            var hit = results[results.Count - 1];
            Assert.That(hit.ResponseLatencyS, Is.GreaterThan(0.0),
                "the latency is a real positive duration");
            StringAssert.Contains("actual-bone-onset",
                hit.LatencySource, "the latency carries its source");
            StringAssert.Contains("MANUAL routed",
                hit.LatencySource, "the latency names the lane");

            // ---- cue 2: NO-GO middle — respond anyway (commission)
            Assert.IsTrue(goNoGo.PresentCue(), "cue 2 presents");
            goNoGo.HandleKey(KeyCode.Alpha3); // middle moves: commission
            yield return WaitCueScored(goNoGo);
            results = goNoGo.EvaluateTrial();
            Assert.AreEqual(GoNoGoFingerLab.CueOutcome.Commission,
                results[results.Count - 1].Outcome,
                "moving on a No-Go cue is a commission error");

            // ---- cue 3: GO middle — respond with the WRONG digit
            // (index) then let the window time out; the cue-2 response
            // release must settle first, or the release motion and the
            // thumb onset compete for the routed composer
            yield return new WaitForSecondsRealtime(2f);
            Assert.IsTrue(goNoGo.PresentCue(), "cue 3 presents");
            goNoGo.HandleKey(KeyCode.Alpha2); // index moves: wrong digit
            yield return WaitCueScored(goNoGo);
            results = goNoGo.EvaluateTrial();
            Assert.AreEqual(GoNoGoFingerLab.CueOutcome.WrongDigit,
                results[results.Count - 1].Outcome,
                "a non-cued digit onset is a wrong-digit error");
            Assert.AreEqual(1,
                results[results.Count - 1].MovingDigit,
                "the index is the moving digit");

            // ---- cue 4 beyond the sequence: exhausted refusal
            Assert.IsFalse(goNoGo.PresentCue(), "the sequence exhausts");
            StringAssert.Contains("sequence-exhausted",
                goNoGo.LastRefusal);

            // ---- omission: a fresh sequence, GO cue, no response
            Assert.IsTrue(goNoGo.ConfigureCueSequence(HandSide.Right,
                new[]
                {
                    new GoNoGoFingerLab.Cue {
                        isGo = true, finger = 3, maxResponseS = 0.5f },
                }), "the omission sequence arms");
            Assert.IsTrue(goNoGo.PresentCue(), "the cue presents");
            yield return WaitCueScored(goNoGo, 20f);
            results = goNoGo.EvaluateTrial();
            Assert.AreEqual(GoNoGoFingerLab.CueOutcome.Omission,
                results[results.Count - 1].Outcome,
                "an unanswered Go cue is an omission");

            // ---- withhold: NO-GO cue with NO response
            Assert.IsTrue(goNoGo.ConfigureCueSequence(HandSide.Right,
                new[]
                {
                    new GoNoGoFingerLab.Cue {
                        isGo = false, finger = 2, maxResponseS = 0.5f },
                }), "the withhold sequence arms");
            Assert.IsTrue(goNoGo.PresentCue(), "the cue presents");
            yield return WaitCueScored(goNoGo, 20f);
            results = goNoGo.EvaluateTrial();
            Assert.AreEqual(GoNoGoFingerLab.CueOutcome.Withheld,
                results[results.Count - 1].Outcome,
                "holding still on a No-Go cue is a withhold success");

            // ---- reset clears everything
            goNoGo.Reset();
            Assert.IsNull(goNoGo.EvaluateTrial(),
                "the reset cleared the scores");
            Assert.IsFalse(goNoGo.SequenceArmed,
                "the reset cleared the sequence");
        }

        IEnumerator WaitCueScored(GoNoGoFingerLab goNoGo,
            float timeoutS = 10f)
        {
            // the RUNTIME sampling loop scores; this loop only WAITS
            // until the result count grows (no scoring calls here)
            int baseline = goNoGo.Results.Count;
            var t = 0f;
            while (t < timeoutS)
            {
                if (goNoGo.Results.Count > baseline) yield break;
                yield return new WaitForSecondsRealtime(0.1f);
                t += 0.1f;
            }
        }

        [UnityTest]
        public IEnumerator SeededSequences_BothSides_RuntimeKeys_Trace()
        {
            // r2 (review v8): UNSEEN seeded Go/No-Go sequences run on
            // BOTH actual hands through the RUNTIME operator layer - O/P
            // arm the side, N presents, digits 1..5 respond via
            // HandleKey (the Update keyboard mapping is the same
            // entry), the auto-close scores the timeouts - and the
            // trial exports a machine-readable trace.
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("GoNoGoFingerLabRoot");
            var goNoGo = rootGo.GetComponent<GoNoGoFingerLab>();
            var host = rootGo.GetComponentInChildren<VirtualHandHost>();
            if (!goNoGo.lab.IsBound) goNoGo.lab.Bind();

            foreach (var side in new[] { HandSide.Left, HandSide.Right })
            {
                // seed 20261209 verified in-Unity over 8 cues:
                // G3 G1 G3 G4 N1 G0 G1 G2 (one No-Go at index 4)
                Assert.IsTrue(goNoGo.ArmSeededSequence(side, 20261209, 8),
                    "the seeded LEFT/RIGHT sequence arms: " +
                    goNoGo.LastRefusal);
                StringAssert.Contains("seed=20261209", goNoGo.SeedUsed);
                Assert.AreEqual(side, goNoGo.ConfiguredSide);
                // respond to every GO cue with its OWN digit through the
                // runtime keyboard path; No-Go cues are left to time out
                // (the auto-close scores the withhold AND advances). A
                // scored GO cue stays live, so the loop presses N exactly
                // when the last result IS the live cue (a timed-out cue
                // already auto-presented the next one); each new cue gets
                // a settle window so the previous response falls back
                // before the next onset is looked for.
                var seen = 0;
                var settle = 0;
                var guard = 0;
                while (seen < 8 && guard < 400)
                {
                    guard++;
                    var results = goNoGo.Results;
                    if (goNoGo.LiveCue == null)
                    {
                        settle = 0;
                        if (goNoGo.SequenceArmed) goNoGo.PresentCue();
                    }
                    else if (goNoGo.LiveCue.isGo &&
                             !(seen > 0 &&
                               results[seen - 1].Cue ==
                               goNoGo.LiveCue))
                    {
                        if (settle < 3) settle++;
                        else goNoGo.HandleKey(KeyCode.Alpha1 +
                                              goNoGo.LiveCue.finger);
                    }
                    yield return new WaitForSecondsRealtime(0.1f);
                    if (goNoGo.Results.Count > seen)
                    {
                        seen = goNoGo.Results.Count;
                        if (goNoGo.LiveCue != null &&
                            goNoGo.Results[seen - 1].Cue ==
                            goNoGo.LiveCue)
                            goNoGo.PresentCue();
                        settle = 0;
                    }
                }
                Assert.That(goNoGo.Results.Count,
                    Is.GreaterThanOrEqualTo(8),
                    side + " trial scored every cue (GO hits + No-Go " +
                    "misses) through the runtime layer");
                Assert.IsTrue(goNoGo.Results.All(r =>
                        r.Cue.isGo
                            ? r.Outcome == GoNoGoFingerLab.CueOutcome.Hit
                            : r.Outcome == GoNoGoFingerLab.CueOutcome
                                .Withheld),
                    side + ": every GO was hit and every No-Go " +
                    "withheld - got " + string.Join(",", goNoGo.Results
                        .Select(r => r.Outcome + (r.Cue.isGo
                            ? "G" : "N") + r.Cue.finger)));
            }

            // the trace exports machine-readable JSON with the seed and
            // the per-cue outcomes
            var trace = goNoGo.ExportTrace();
            StringAssert.Contains("seed=20261209", trace);
            StringAssert.Contains("\"outcome\": \"Hit\"", trace);
            StringAssert.Contains("\"outcome\": \"Withheld\"", trace);
            StringAssert.Contains("software simulation only", trace);
            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-143");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(dir, "trace.json"), trace);

            // the camera capture shows the scene content (the saved
            // scene's FramingCamera is a scene-level object, not a
            // child of the lab root)
            var cam = rootGo.GetComponentInChildren<Camera>();
            if (cam == null) cam = Camera.main;
            Assert.IsNotNull(cam, "the saved scene has a camera");
            var rt = new RenderTexture(1280, 720, 24);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24,
                false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            var png = tex.EncodeToPNG();
            System.IO.File.WriteAllBytes(
                System.IO.Path.Combine(dir, "scene.png"), png);
            Assert.Greater(png.Length, 20000L,
                "a content-rich capture dwarfs a flat quad");
            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(rt);
        }

        IEnumerator LoadSavedScene()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager
                .LoadSceneInPlayMode(ScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(ScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            yield return null;
            yield return null;
        }
    }
}
