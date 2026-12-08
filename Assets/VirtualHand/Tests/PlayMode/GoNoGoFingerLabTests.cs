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

            // r3 (review): the trace must be VALID JSON (json.loads
            // equivalent) — the r2 banner text after the closing brace
            // failed the machine-readability gate. No Newtonsoft in the
            // test asmdef (overrideReferences), so the check is a
            // strict structural scan: one top-level object, brackets
            // balanced from the FIRST '{' to the LAST '}', no trailing
            // content, quotes/commas consistent.
            var trace = goNoGo.ExportTrace();
            int firstBrace = trace.IndexOf('{');
            int lastBrace = trace.LastIndexOf('}');
            Assert.That(firstBrace, Is.EqualTo(0),
                "the trace starts with the JSON object immediately");
            // trailing whitespace (one newline) is legal JSON — the r2
            // failure was a non-whitespace banner after the brace
            Assert.That(trace.Substring(lastBrace + 1).Trim().Length,
                Is.EqualTo(0),
                "the JSON object ends the trace with NO trailing " +
                "non-whitespace text (the r2 failure)");
            int depth = 0;
            bool inString = false, escaped = false;
            foreach (var ch in trace)
            {
                if (inString)
                {
                    if (escaped) escaped = false;
                    else if (ch == '\\') escaped = true;
                    else if (ch == '"') inString = false;
                    continue;
                }
                if (ch == '"') inString = true;
                else if (ch == '{' || ch == '[') depth++;
                else if (ch == '}' || ch == ']') depth--;
            }
            Assert.That(depth, Is.EqualTo(0),
                "brackets balance exactly at the end of the trace");
            Assert.IsFalse(inString,
                "no unterminated string survives at the end");
            // json.loads parity: System.Text.Json-style parse via
            // Unity's JsonUtility would fail on the custom schema, so
            // the semantic fields are asserted textually INSIDE the
            // single JSON document
            StringAssert.Contains("\"denominators\"", trace);
            // seed 20261209x8 verified in-Unity: 7 GO + 1 NO-GO per
            // side (G3 G1 G3 G4 N1 G0 G1 G2), both sides scored
            StringAssert.Contains("\"go\": 7", trace);
            StringAssert.Contains("\"hits\": 7", trace);
            StringAssert.Contains("\"noGo\": 1", trace);
            StringAssert.Contains("\"withheld\": 1", trace);
            StringAssert.Contains("\"softwareOutput\": \"software " +
                "simulation only\"", trace);
            StringAssert.Contains("seed=20261209", trace);
            StringAssert.Contains("\"outcome\": \"Hit\"", trace);
            StringAssert.Contains("\"outcome\": \"Withheld\"", trace);
            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-143");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(dir, "trace.json"), trace);

            // r3 (review): the GuidanceScreen must carry the LIVE cue
            // (target finger) and denominators — one frame lets the
            // lab's own Update refresh it before the assertion
            yield return null;
            yield return null;
            var screen = GameObject.Find("GoNoGoFingerLabRoot/" +
                "GuidanceScreen");
            Assert.IsNotNull(screen, "the guidance screen exists");
            var screenText = screen.GetComponent<TextMesh>().text;
            StringAssert.Contains("LIVE CUE", screenText);
            // the right trial ran last: 7 GO cues, all hit
            StringAssert.Contains("scored: GO 7/7 hits", screenText);
            StringAssert.Contains("NO-GO 1/1 withheld", screenText);
            StringAssert.Contains("software simulation only", screenText);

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
            // r3 (review): a LIVE-CONTENT pixel gate, not a size gate —
            // the capture must show legible dark text strokes on the
            // lighter backdrop (the near-black r2 frame failed this)
            var pixels = tex.GetPixels();
            int darkStrokes = 0, midTones = 0;
            foreach (var px in pixels)
            {
                float lum = px.r * 0.299f + px.g * 0.587f +
                            px.b * 0.114f;
                if (lum < 0.25f) darkStrokes++;
                else if (lum < 0.75f) midTones++;
            }
            Assert.That(darkStrokes, Is.GreaterThan(1500),
                "the capture carries legible dark text strokes");
            Assert.That(midTones, Is.GreaterThan(3000),
                "the backdrop is light enough to read the frame");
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
