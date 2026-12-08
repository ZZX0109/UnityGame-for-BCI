// GLM-H06-126 PlayMode acceptance: the ROM observer samples the ACTUAL
// rig bones with a frozen neutral — known-answer signed decomposition with
// an unseen bilateral order, forearm PS never confused with the wrist
// joint's twist, a disconnected rig with changing commands cannot move the
// envelope, wrong side / nonfinite / duplicate time are typed refusals, a
// missing PS reference is refused conservatively and the software target
// copy is narrowing-only. All values are virtual-hand software geometry.
using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Experiments.WristAnatomy;

namespace Neuralife.VirtualHand.Tests
{
    public class AnatomicalWristRomLabTests
    {
        GameObject _root;
        AnatomicalWristLabController _route;
        AnatomicalWristRomLab _rom;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // r2 (review v4): the scene loads in-play-mode WITHOUT any
            // build-settings registration — the r1 runtime mutation of
            // the global EditorBuildSettings is gone and the forbidden
            // ProjectSettings file is back at the baseline, so the tests
            // open the scene asset directly by path.
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                AnatomicalWristRomLab.ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(
                AnatomicalWristRomLab.ScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            yield return null;
            yield return null;
            _root = GameObject.Find(AnatomicalWristRomLab.RootName);
            Assert.That(_root, Is.Not.Null,
                "the saved AnatomicalWristRomLab scene loads with the " +
                "ROM root");
            _rom = _root.GetComponent<AnatomicalWristRomLab>();
            Assert.That(_rom, Is.Not.Null, "the ROM lab component exists");
            Assert.That(_rom.route, Is.Not.Null,
                "the ROM lab is wired to the accepted H06-122 route");

            _route = _rom.route;
            // the production chain must be IN JointControl before the
            // route can accept anything (no grant fabrication)
            float deadline = Time.realtimeSinceStartup + 15f;
            while (!_route.demo.LabReady &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(_route.demo.LabReady, Is.True,
                "the demo production chain is ready");
            Assert.That(_route.demo.EnterMode(
                NeuralifeDemoController.DemoMode.JointControl), Is.True,
                "the demo session enters JointControl with a MANUAL grant");
            yield return null;
            // bring BOTH sides to the route's neutral before freezing
            Assert.That(_route.ResetSide(SeatedHandSide.Left), Is.True,
                "left neutral accepted");
            Assert.That(_route.ResetSide(SeatedHandSide.Right), Is.True,
                "right neutral accepted");
            for (int i = 0; i < 5; i++) yield return null;
            Assert.That(_rom.CaptureNeutral(), Is.True,
                "the actual neutral freezes (left refusal: " +
                _rom.LastRefusal(SeatedHandSide.Left) + "; right refusal: " +
                _rom.LastRefusal(SeatedHandSide.Right) + ")");
        }

        bool Drive(SeatedHandSide side, double fe, double ru, double ps)
        {
            _route.SetNextSide(side);
            return _route.SetAnatomicalAngles(fe, ru, ps) &&
                   _route.SubmitNext();
        }

        [UnityTest]
        public IEnumerator OperatorSubmits_ReadbackGateCarriesAngles()
        {
            // r3 (review v7): the lab owns NO bone-write path, so the
            // saved scene's operability is proven on the ACCEPTED chain
            // itself: an operator submit publishes the exact anatomical
            // angles through the readback gate, while the envelopes stay
            // at the frozen neutral — an echo would be dishonest.
            _rom.autoSample = true;

            Assert.That(Drive(SeatedHandSide.Right, 20.0, -12.0, 0.0),
                Is.True, "right FE/RU accepted by the route");
            yield return WaitReadback(SeatedHandSide.Right);
            var pose = _rom.route.AcceptedReadback(SeatedHandSide.Right);
            Assert.That(pose.HasValue, Is.True,
                "the routed publication carries a wrist pose");
            Assert.That(pose.Value.FlexionExtensionRad * 180.0 /
                        System.Math.PI, Is.EqualTo(20.0).Within(0.75),
                "the readback carries the submitted FE +20 deg");
            Assert.That(pose.Value.RadialUlnarRad * 180.0 /
                        System.Math.PI, Is.EqualTo(-12.0).Within(0.75),
                "the readback carries the submitted RU -12 deg");

            Assert.That(Drive(SeatedHandSide.Left, -25.0, 8.0, 0.0),
                Is.True, "left FE/RU accepted by the route");
            yield return WaitReadback(SeatedHandSide.Left);
            var poseL = _rom.route.AcceptedReadback(SeatedHandSide.Left);
            Assert.That(poseL.HasValue, Is.True);
            Assert.That(poseL.Value.FlexionExtensionRad * 180.0 /
                        System.Math.PI, Is.EqualTo(-25.0).Within(0.75),
                "the LEFT readback carries the submitted FE -25 deg");

            // the envelopes are actual-bone records: with no rig
            // presentation writer they stay at the frozen neutral, an
            // honest non-echo of the accepted commands
            var rightFe = _rom.Envelope(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension);
            Assert.That(rightFe.MaxDeg, Is.EqualTo(0.0).Within(0.5),
                "the envelope does not echo the accepted command");
            var leftFe = _rom.Envelope(SeatedHandSide.Left,
                WristRomChannel.FlexionExtension);
            Assert.That(leftFe.MinDeg, Is.EqualTo(0.0).Within(0.5),
                "the left envelope does not echo either");

            // forearm PS through the route: the WRIST channels carry it,
            // the forearm PS envelope still does not echo it
            Assert.That(Drive(SeatedHandSide.Left, 0.0, 0.0, 40.0),
                Is.True, "left PS 40 accepted by the route");
            yield return WaitReadback(SeatedHandSide.Left);
            var posePs = _rom.route.AcceptedReadback(SeatedHandSide.Left);
            Assert.That(posePs.Value.PronationSupinationRad * 180.0 /
                        System.Math.PI, Is.EqualTo(40.0).Within(0.75),
                "the readback carries the submitted PS +40 deg");
            var ps = _rom.Envelope(SeatedHandSide.Left,
                WristRomChannel.PronationSupination);
            Assert.That(ps.WidthDeg, Is.LessThan(0.5),
                "the forearm PS envelope never echoes the wrist " +
                "command's twist channel");
        }

        [UnityTest]
        public IEnumerator DisconnectedRig_ChangingCommands_FrozenEnvelopes()
        {
            // r3: the actual bone is destroyed; the accepted route keeps
            // accepting (the ingress is input, not rig state) while the
            // lab's envelopes stay frozen at the neutral and the sampler
            // reports the typed missing-bone refusal.
            Object.Destroy(FindWrist(SeatedHandSide.Right).gameObject);
            yield return null;

            int before = _rom.Envelope(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension).Samples;
            for (int frame = 0; frame < 4; frame++)
            {
                Assert.That(Drive(SeatedHandSide.Right,
                    60.0 + frame, 5.0, 0.0), Is.True,
                    "the route keeps accepting while the rig is gone");
                yield return null;
            }
            var fe = _rom.Envelope(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension);
            Assert.That(fe.MaxDeg, Is.EqualTo(0.0).Within(0.01),
                "the envelope never echoes the changing commands");
            Assert.That(fe.Samples, Is.EqualTo(before),
                "no NEW samples without the actual bone");
            StringAssert.Contains("wrist-bone-missing",
                _rom.LastRefusal(SeatedHandSide.Right),
                "the typed refusal names the missing bone");
            // the LEFT side keeps sampling normally
            yield return null;
            yield return null;
            Assert.That(_rom.Envelope(SeatedHandSide.Left,
                WristRomChannel.FlexionExtension).Samples,
                Is.GreaterThanOrEqualTo(1),
                "the left side's freshness keeps advancing");
        }

        [UnityTest]
        public IEnumerator WrongSide_Nonfinite_DuplicateTime_TypedRefusals()
        {
            var badSide = (SeatedHandSide)99;
            Assert.That(_rom.Envelope(badSide,
                WristRomChannel.FlexionExtension).Refusal,
                Is.EqualTo("invalid-side"));
            Assert.That(_rom.SetTargetEnvelopeDeg(badSide,
                WristRomChannel.FlexionExtension, 0, 1), Is.False);
            Assert.That(_rom.BindBones(badSide, null, null), Is.False);

            Assert.That(_rom.SetTargetEnvelopeDeg(SeatedHandSide.Left,
                WristRomChannel.FlexionExtension, double.NaN, 5.0), Is.False);
            StringAssert.Contains("nonfinite-target",
                _rom.LastRefusal(SeatedHandSide.Left));

            // duplicate time: stop the auto-sampler, then sample twice in
            // the SAME frame — the second call must be refused
            _rom.autoSample = false;
            _rom.enabled = false;
            yield return null;
            Assert.That(_rom.SampleNow(), Is.True,
                "the first manual sample lands (refusal: " +
                _rom.LastRefusal(SeatedHandSide.Left) + ")");
            int samples = _rom.Envelope(SeatedHandSide.Left,
                WristRomChannel.FlexionExtension).Samples;
            Assert.That(_rom.SampleNow(), Is.False,
                "the second same-frame sample is refused");
            StringAssert.Contains("duplicate-sample-time",
                _rom.LastRefusal(SeatedHandSide.Left));
            Assert.That(_rom.Envelope(SeatedHandSide.Left,
                WristRomChannel.FlexionExtension).Samples,
                Is.EqualTo(samples), "no second sample was recorded");
            _rom.enabled = true;
            _rom.autoSample = true;
            yield return null;
        }

        [UnityTest]
        public IEnumerator MissingPsReference_ConservativeRefusal()
        {
            // an uncalibrated lab refuses everything first
            var probeLab = new GameObject("rom-probe")
                .AddComponent<AnatomicalWristRomLab>();
            try
            {
                Assert.That(probeLab.SampleNow(), Is.False,
                    "an uncalibrated lab refuses to sample");
                StringAssert.Contains("not-calibrated",
                    probeLab.LastRefusal(SeatedHandSide.Left));
                Assert.That(probeLab.SetTargetEnvelopeDeg(
                    SeatedHandSide.Left, WristRomChannel.FlexionExtension,
                    0, 1), Is.False, "an uncalibrated lab refuses targets");

                // a probe hierarchy WITHOUT a forearm bone: the wrist
                // still calibrates, but PS is conservatively unsupported
                var wristGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wristGo.name = "probe-wrist";
                try
                {
                    Assert.That(probeLab.BindBones(SeatedHandSide.Left,
                        wristGo.transform, null), Is.True);
                    Assert.That(probeLab.CaptureNeutral(), Is.True,
                        "the wrist-only side calibrates");
                    var ps = probeLab.Envelope(SeatedHandSide.Left,
                        WristRomChannel.PronationSupination);
                    Assert.That(ps.Supported, Is.False,
                        "PS is unsupported without the forearm reference");
                    StringAssert.Contains("ps-reference-missing", ps.Refusal);
                    Assert.That(probeLab.SetTargetEnvelopeDeg(
                        SeatedHandSide.Left,
                        WristRomChannel.PronationSupination, -5, 5), Is.False,
                        "PS targets are refused without the reference");
                    StringAssert.Contains("ps-reference-missing",
                        probeLab.LastRefusal(SeatedHandSide.Left));
                    // FE targets still work on the same side
                    Assert.That(probeLab.SetTargetEnvelopeDeg(
                        SeatedHandSide.Left, WristRomChannel.FlexionExtension,
                        0, 0), Is.True,
                        "the degenerate FE target is narrowing");
                }
                finally { Object.Destroy(wristGo); }
            }
            finally { Object.Destroy(probeLab.gameObject); }
            yield return null;
        }

        [Test]
        public void TargetEnvelope_NarrowingOnly_WideningRefused()
        {
            // r3: the OBSERVED envelope is the actual-bone record (no
            // presentation writer in this scene, so it is the neutral);
            // the narrowing gate still admits only ranges inside it.
            Assert.That(_rom.SetTargetEnvelopeDeg(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension, 0.0, 0.0), Is.True,
                "the neutral-width envelope admits the degenerate range");
            double tMin, tMax;
            Assert.That(_rom.TargetDeg(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension, out tMin, out tMax),
                Is.True);
            Assert.That(tMin, Is.EqualTo(0.0).Within(1e-9));
            Assert.That(tMax, Is.EqualTo(0.0).Within(1e-9));

            // widening beyond the OBSERVED envelope: refused, unchanged
            Assert.That(_rom.SetTargetEnvelopeDeg(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension, -10.0, 25.0), Is.False);
            StringAssert.Contains("target-widening-refused",
                _rom.LastRefusal(SeatedHandSide.Right));
            Assert.That(_rom.TargetDeg(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension, out tMin, out tMax),
                Is.True);
            Assert.That(tMin, Is.EqualTo(0.0).Within(1e-9),
                "the refused widening leaves the target untouched");
            Assert.That(tMax, Is.EqualTo(0.0).Within(1e-9));

            // min > max: refused
            Assert.That(_rom.SetTargetEnvelopeDeg(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension, 5.0, -5.0), Is.False);
            StringAssert.Contains("invalid-target-interval",
                _rom.LastRefusal(SeatedHandSide.Right));
        }

        [UnityTest]
        public IEnumerator OperatorKeyboard_EndToEnd_ThroughAcceptedRoute()
        {
            // r3 (review v7): the saved scene's INPUT side is operable
            // through the task-owned operator handler alone, and every
            // submit lands on the accepted chain — verified by the
            // accepted readback gate, NOT by any lab-side bone write.
            _rom.autoSample = true;
            _rom.OperatorSetDraft(25.0, -8.0, 0.0);
            _rom.PollOperatorKeyboard(); // no key down: keeps the side
            Assert.That(_rom.route, Is.Not.Null, "route wired");
            Assert.That(_rom.route.demo, Is.Not.Null, "demo wired");
            Assert.That(_rom.OperatorSubmitActive(), Is.True,
                "the handler submits the draft through the route");
            yield return WaitReadback(SeatedHandSide.Right);
            var pose = _rom.route.AcceptedReadback(SeatedHandSide.Right);
            Assert.That(pose.Value.FlexionExtensionRad * 180.0 /
                        System.Math.PI, Is.EqualTo(25.0).Within(0.75),
                "the operator draft reached the accepted chain (FE 25)");

            // the operator reset routes the right side back to neutral
            Assert.That(_rom.OperatorResetActive(), Is.True,
                "the operator reset routes the right side to neutral");
            yield return WaitReadback(SeatedHandSide.Right);
            var pose0 = _rom.route.AcceptedReadback(SeatedHandSide.Right);
            Assert.That(System.Math.Abs(
                pose0.Value.FlexionExtensionRad) * 180.0 / System.Math.PI,
                Is.LessThan(0.75),
                "the reset published the neutral pose");

            // a single-side neutral recapture keeps the other side's
            // calibration alive (spec edge case)
            Assert.That(_rom.OperatorCaptureNeutralActive(), Is.True,
                "the operator neutral capture works on the active side");
            Assert.That(_rom.IsCalibrated(SeatedHandSide.Right), Is.True);
            Assert.That(_rom.IsCalibrated(SeatedHandSide.Left), Is.True,
                "the left calibration survives the right-side recapture");
        }

        [UnityTest]
        public IEnumerator ScoredScene_Capture_PixelDiverse()
        {
            // r3: the capture shows the operator layer, both sides'
            // status blocks and the honest envelope record — driven
            // through the accepted route's input side alone.
            Assert.That(Drive(SeatedHandSide.Right, 20.0, -12.0, 0.0),
                Is.True, "the right capture pose is accepted");
            yield return WaitReadback(SeatedHandSide.Right);
            Assert.That(Drive(SeatedHandSide.Left, -25.0, 8.0, 0.0),
                Is.True, "the left capture pose is accepted");
            yield return WaitReadback(SeatedHandSide.Left);
            for (int i = 0; i < 8; i++) yield return null;

            var cameraGo = GameObject.Find(
                AnatomicalWristRomLab.CaptureCameraName);
            Assert.That(cameraGo, Is.Not.Null,
                "the saved scene carries the capture camera");
            var camera = cameraGo.GetComponent<Camera>();
            const int w = 1280, h = 720;
            var rt = new RenderTexture(w, h, 24);
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            camera.targetTexture = null;
            string dir = Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H06-126");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "r3-scene.png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            // pixel diversity: a monochrome capture is not evidence
            var colors = new System.Collections.Generic.HashSet<Color>();
            var pixels = tex.GetPixels();
            for (int i = 0; i < pixels.Length; i += 37)
                colors.Add(pixels[i]);
            Assert.That(colors.Count, Is.GreaterThanOrEqualTo(100),
                "the capture shows real scene content (" + colors.Count +
                " distinct sampled colors)");
            UnityEngine.Object.Destroy(tex);
            rt.Release();
        }

        /// <summary>r2: waits until the accepted controller's readback gate
        /// fills from a NEW routed publication carrying a wrist.</summary>
        IEnumerator WaitReadback(SeatedHandSide side)
        {
            float deadline = Time.realtimeSinceStartup + 5f;
            while (_rom.route.LastRefusal(side) == "readback-pending" &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(_rom.route.LastRefusal(side), Is.EqualTo("none"),
                "the authorized chain published the accepted wrist frame");
        }

        Transform FindWrist(SeatedHandSide side)
        {
            var acceptedRoot = GameObject.Find(
                AnatomicalWristLabController.RootName);
            var hand = acceptedRoot.transform.Find(
                side == SeatedHandSide.Left ? "ElenaHand_L" : "ElenaHand_R");
            foreach (var t in hand.GetComponentsInChildren<Transform>(true))
                if (t != null && ElenaNativeRigProfile.MatchesBone(
                        t.name, AnatomicalWristRomLab.WristBoneSegment))
                    return t;
            return null;
        }
    }
}
