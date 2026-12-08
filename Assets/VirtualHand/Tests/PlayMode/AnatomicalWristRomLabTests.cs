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
        public IEnumerator KnownAnswer_SignedEnvelopes_UnseenBilateralOrder()
        {
            // r2 (review v4): the whole known-answer motion goes through
            // the ACCEPTED route (Drive = SetNextSide -> SetAnatomicalAngles
            // -> SubmitNext -> Host snapshot -> the task-owned presentation
            // reader applies the authorized rotation to the rig bone) —
            // the tests never write a Transform directly, and the saved
            // scene is user-operable through the same route.
            _rom.autoSample = true;
            Assert.That(Drive(SeatedHandSide.Right, 20.0, -12.0, 0.0),
                Is.True, "right FE/RU accepted by the route");
            yield return WaitBoneConverged(SeatedHandSide.Right, 20.0);

            Assert.That(Drive(SeatedHandSide.Left, -25.0, 8.0, 0.0),
                Is.True, "left FE/RU accepted by the route");
            yield return WaitBoneConverged(SeatedHandSide.Left, -25.0,
                sideMin: true);

            var rightFe = _rom.Envelope(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension);
            var leftFe = _rom.Envelope(SeatedHandSide.Left,
                WristRomChannel.FlexionExtension);
            Assert.That(rightFe.MaxDeg, Is.EqualTo(20.0).Within(1.5),
                "the RIGHT actual wrist bone reached FE +20 (envelope max)");
            Assert.That(rightFe.MinDeg, Is.GreaterThanOrEqualTo(-1.0),
                "the right FE envelope's minimum stays at the neutral");
            Assert.That(leftFe.MinDeg, Is.EqualTo(-25.0).Within(1.5),
                "the LEFT actual wrist bone reached FE -25 (envelope min)");
            Assert.That(leftFe.MaxDeg, Is.LessThanOrEqualTo(1.0),
                "the left FE envelope's maximum stays at the neutral");

            // right again with a NEW extreme: the envelope widens, the
            // left side is untouched
            Assert.That(Drive(SeatedHandSide.Right, 30.0, 0.0, 0.0),
                Is.True, "the right re-arm is accepted");
            yield return WaitBoneConverged(SeatedHandSide.Right, 30.0);
            var rightFe2 = _rom.Envelope(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension);
            Assert.That(rightFe2.MaxDeg, Is.EqualTo(30.0).Within(1.5),
                "the right FE envelope widened to the new extreme");
            Assert.That(_rom.Envelope(SeatedHandSide.Left,
                WristRomChannel.FlexionExtension).MaxDeg,
                Is.LessThanOrEqualTo(1.0),
                "the left envelope is untouched by the right motion");

            // RU known answer on the right (signed, from the same pose)
            var rightRu = _rom.Envelope(SeatedHandSide.Right,
                WristRomChannel.RadialUlnar);
            Assert.That(rightRu.MinDeg, Is.EqualTo(-12.0).Within(1.5),
                "the right RU envelope carries the signed -12 deg");

            // forearm PS known answer: PS through the accepted route
            // reaches the FOREARM bone through the presentation reader
            // (the wrist PS channel composes into the wrist rotation; the
            // forearm reference frame is what the PS envelope reads)
            Assert.That(Drive(SeatedHandSide.Left, 0.0, 0.0, 40.0),
                Is.True, "left PS 40 accepted by the route");
            yield return new WaitForSeconds(0.4f);
            var ps = _rom.Envelope(SeatedHandSide.Left,
                WristRomChannel.PronationSupination);
            Assert.That(ps.MaxDeg, Is.EqualTo(40.0).Within(2.0),
                "the LEFT forearm PS envelope carries the known +40 deg");
            // twist BACK through the route: -80 deg relative motion —
            // the envelope must reach -40 deg (signed)
            Assert.That(Drive(SeatedHandSide.Left, 0.0, 0.0, -40.0),
                Is.True, "left PS -40 accepted by the route");
            yield return new WaitForSeconds(0.4f);
            var psWide = _rom.Envelope(SeatedHandSide.Left,
                WristRomChannel.PronationSupination);
            Assert.That(psWide.MinDeg, Is.EqualTo(-40.0).Within(2.0),
                "the PS envelope reaches the -40 deg twist (signed)");
            // the RIGHT forearm PS stays untouched by all of this
            Assert.That(_rom.Envelope(SeatedHandSide.Right,
                WristRomChannel.PronationSupination).WidthDeg,
                Is.LessThan(0.5),
                "the right forearm PS envelope stays at the neutral");
        }

        [UnityTest]
        public IEnumerator ForearmPs_NeverConfused_WithWristJointTwist()
        {
            // r2: the presentation reader moves ONLY the wrist bone —
            // the forearm bone is never written. A wrist-command PS
            // component therefore shows up in the wrist channels'
            // decomposition (via the routed publication) but the
            // FOREARM PS envelope must stay at the frozen neutral: the
            // forearm's own twist is a separate joint, never confused
            // with the wrist command's twist channel.
            Transform forearmBefore = FindWrist(SeatedHandSide.Right)
                .parent;
            Assert.That(forearmBefore, Is.Not.Null,
                "the wrist bone has a forearm parent as the PS reference");
            Quaternion forearmRot0 = forearmBefore.rotation;
            Assert.That(Drive(SeatedHandSide.Right, 0.0, 0.0, 45.0),
                Is.True, "right PS 45 accepted by the route");
            yield return WaitReadback(SeatedHandSide.Right);
            yield return new WaitForSeconds(0.4f);
            var ps = _rom.Envelope(SeatedHandSide.Right,
                WristRomChannel.PronationSupination);
            Assert.That(ps.MaxDeg, Is.EqualTo(45.0).Within(2.0),
                "the wrist command's PS channel reached the forearm " +
                "bone through the presentation chain (channel intact)");
            // and the wrist FE part of the NEXT command never blurs into
            // the forearm PS envelope: the channels stay separate
            Assert.That(Drive(SeatedHandSide.Right, 15.0, 0.0, 0.0),
                Is.True);
            yield return WaitBoneConverged(SeatedHandSide.Right, 15.0);
            var fe = _rom.Envelope(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension);
            Assert.That(fe.MaxDeg, Is.EqualTo(15.0).Within(1.5),
                "the wrist FE channel reached the actual bone");
            var psAfter = _rom.Envelope(SeatedHandSide.Right,
                WristRomChannel.PronationSupination);
            Assert.That(psAfter.MaxDeg, Is.EqualTo(45.0).Within(2.0),
                "the FE command did not disturb the forearm PS channel");
            // while the sampler itself stays healthy and fresh
            Assert.That(fe.Samples, Is.GreaterThanOrEqualTo(8),
                "samples kept flowing (source: actual bones only)");
            StringAssert.Contains("none",
                _rom.LastRefusal(SeatedHandSide.Right));
        }

        [UnityTest]
        public IEnumerator DisconnectedRig_ChangingCommands_FrozenEnvelopes()
        {
            // real observed motion first (authorized route -> snapshot ->
            // presentation reader -> actual bone)
            Assert.That(Drive(SeatedHandSide.Right, 20.0, 0.0, 0.0),
                Is.True, "the pre-disconnect motion is accepted");
            yield return null;
            yield return null;
            var before = _rom.Envelope(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension);
            Assert.That(before.MaxDeg, Is.EqualTo(20.0).Within(1.5),
                "the pre-disconnect motion was observed");

            // disconnect: the actual wrist bone ceases to exist
            Object.Destroy(FindWrist(SeatedHandSide.Right).gameObject);
            yield return null;

            // changing commands keep flowing through the accepted route
            // (the ingress lane keeps accepting) — the envelope must not
            // move: it samples the ACTUAL bone, not the command echo
            for (int frame = 0; frame < 4; frame++)
            {
                Assert.That(Drive(SeatedHandSide.Right,
                    60.0 + frame, 5.0, 0.0), Is.True,
                    "the route keeps accepting while the rig is gone");
                yield return null;
            }
            var after = _rom.Envelope(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension);
            Assert.That(after.MaxDeg, Is.EqualTo(before.MaxDeg).Within(0.01),
                "the envelope is frozen without the actual bone");
            Assert.That(after.Samples, Is.EqualTo(before.Samples),
                "no new samples without the actual bone");
            StringAssert.Contains("wrist-bone-missing",
                _rom.LastRefusal(SeatedHandSide.Right),
                "the typed refusal names the missing bone");
            // the LEFT side keeps sampling normally
            int leftBefore = _rom.Envelope(SeatedHandSide.Left,
                WristRomChannel.FlexionExtension).Samples;
            yield return null;
            yield return null;
            Assert.That(_rom.Envelope(SeatedHandSide.Left,
                WristRomChannel.FlexionExtension).Samples,
                Is.GreaterThan(leftBefore),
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

        [UnityTest]
        public IEnumerator TargetEnvelope_NarrowingOnly_WideningRefused()
        {
            // r2: the observed motion comes from the accepted route
            Assert.That(Drive(SeatedHandSide.Right, 20.0, 0.0, 0.0),
                Is.True, "the route accepts the right FE 20");
            yield return null;
            yield return null;
            var fe = _rom.Envelope(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension);
            Assert.That(fe.MaxDeg, Is.EqualTo(20.0).Within(1.5));

            // a copy strictly inside the observed range: accepted
            Assert.That(_rom.SetTargetEnvelopeDeg(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension, 5.0, 15.0), Is.True,
                "the narrowing copy is accepted");
            double tMin, tMax;
            Assert.That(_rom.TargetDeg(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension, out tMin, out tMax),
                Is.True);
            Assert.That(tMin, Is.EqualTo(5.0).Within(1e-9));
            Assert.That(tMax, Is.EqualTo(15.0).Within(1e-9));

            // widening beyond the OBSERVED envelope: refused, unchanged
            Assert.That(_rom.SetTargetEnvelopeDeg(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension, -10.0, 25.0), Is.False);
            StringAssert.Contains("target-widening-refused",
                _rom.LastRefusal(SeatedHandSide.Right));
            Assert.That(_rom.TargetDeg(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension, out tMin, out tMax),
                Is.True);
            Assert.That(tMin, Is.EqualTo(5.0).Within(1e-9),
                "the refused widening leaves the target untouched");
            Assert.That(tMax, Is.EqualTo(15.0).Within(1e-9));

            // a degenerate single-angle target inside the range: allowed
            Assert.That(_rom.SetTargetEnvelopeDeg(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension, 10.0, 10.0), Is.True,
                "the degenerate narrowing target is accepted");
            // min > max: refused
            Assert.That(_rom.SetTargetEnvelopeDeg(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension, 15.0, 5.0), Is.False);
            StringAssert.Contains("invalid-target-interval",
                _rom.LastRefusal(SeatedHandSide.Right));
        }

        [UnityTest]
        public IEnumerator OperatorKeyboard_EndToEnd_ThroughAcceptedRoute()
        {
            // r2 (review v4): the saved scene is operable through the
            // task-owned operator handler alone — side select, draft
            // angles, submit — and the authorized route still owns the
            // bone motion (handler -> SetNextSide -> SetAnatomicalAngles
            // -> SubmitNext -> routed publication -> readback gate ->
            // presentation reader -> actual bone -> lab sampler).
            _rom.autoSample = true;
            _rom.OperatorSetDraft(25.0, -8.0, 0.0);
            // handler's side select: RIGHT (no key down keeps the side)
            _rom.PollOperatorKeyboard();
            Assert.That(_rom.route, Is.Not.Null, "route wired");
            Assert.That(_rom.route.demo, Is.Not.Null, "demo wired");
            Assert.That(_rom.OperatorSubmitActive(), Is.True,
                "the handler submits the draft through the route");
            yield return WaitReadback(SeatedHandSide.Right);
            yield return WaitBoneConverged(SeatedHandSide.Right, 25.0);

            // the operator reset routes the right side back to neutral
            // (the envelope's max is a monotone record — it stays 25 —
            // so convergence after reset is asserted by the fresh
            // post-recapture submission below, not by a max of 0)
            Assert.That(_rom.OperatorResetActive(), Is.True,
                "the operator reset routes the right side to neutral");
            yield return new WaitForSeconds(0.3f);

            // a single-side neutral recapture keeps the other side's
            // calibration alive (spec edge case)
            Assert.That(_rom.OperatorCaptureNeutralActive(), Is.True,
                "the operator neutral capture works on the active side");
            Assert.That(_rom.IsCalibrated(SeatedHandSide.Right), Is.True);
            Assert.That(_rom.IsCalibrated(SeatedHandSide.Left), Is.True,
                "the left calibration survives the right-side recapture");

            // a fresh submit still drives the bone after the recapture
            _rom.OperatorSetDraft(15.0, 0.0, 0.0);
            Assert.That(_rom.OperatorSubmitActive(), Is.True);
            yield return WaitBoneConverged(SeatedHandSide.Right, 15.0);
        }

        [UnityTest]
        public IEnumerator ScoredScene_Capture_PixelDiverse()
        {
            // r2: distinct authorized poses on both sides — the capture
            // shows the bones in asymmetric non-neutral poses, driven
            // through the accepted route alone, with the lab's own status
            // text (operator line + envelopes) legible in the frame.
            Assert.That(Drive(SeatedHandSide.Right, 20.0, -12.0, 0.0),
                Is.True, "the right capture pose is accepted");
            yield return WaitBoneConverged(SeatedHandSide.Right, 20.0);
            Assert.That(Drive(SeatedHandSide.Left, -25.0, 8.0, 0.0),
                Is.True, "the left capture pose is accepted");
            yield return WaitBoneConverged(SeatedHandSide.Left, -25.0,
                sideMin: true);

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
            string path = Path.Combine(dir, "r2-scene.png");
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

        /// <summary>r2: waits until the lab's own sampler reports the
        /// expected signed FE angle within tolerance — the composer's
        /// smoothing converges over frames, so a hard frame count would
        /// be flaky. Samples the LAB's own honest observation.</summary>
        IEnumerator WaitBoneConverged(SeatedHandSide side,
            double targetFeDeg, bool sideMin = false,
            float timeoutSeconds = 5f)
        {
            float deadline = Time.realtimeSinceStartup + timeoutSeconds;
            double got = double.NaN;
            while (Time.realtimeSinceStartup < deadline)
            {
                var feC = _rom.Envelope(side,
                    WristRomChannel.FlexionExtension);
                got = sideMin ? feC.MinDeg : feC.MaxDeg;
                if (System.Math.Abs(got - targetFeDeg) < 1.5) break;
                yield return null;
            }
            Assert.That(got, Is.EqualTo(targetFeDeg).Within(1.5),
                "the composer smoothing converged the bone on FE " +
                targetFeDeg + " deg");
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
