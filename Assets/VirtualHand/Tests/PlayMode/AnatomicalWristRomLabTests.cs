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
            AnatomicalWristLabController.EnsureInSceneBuildSettings();
            AnatomicalWristRomLab.EnsureInSceneBuildSettings();
            SceneManager.LoadScene(
                AnatomicalWristRomLab.ScenePath, LoadSceneMode.Single);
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
            // The accepted MANUAL route publishes the wrist pose through
            // the authorized chain, but no presentation layer is wired in
            // this lab scene — the actual bones move only when an actual
            // arm moves them. The test plays the operator: it writes the
            // KNOWN anatomical local rotations (through the accepted
            // mapper's own composition) onto the actual rig bones, and
            // the lab must recover them from the bones alone.
            _rom.autoSample = true;
            Assert.That(Drive(SeatedHandSide.Right, 20.0, -12.0, 0.0),
                Is.True, "right FE/RU accepted by the route");
            Assert.That(Drive(SeatedHandSide.Left, -25.0, 8.0, 0.0),
                Is.True, "left FE/RU accepted by the route");
            for (int i = 0; i < 4; i++) yield return null;
            // the route alone moves no bone: the envelopes honestly stay
            // at the frozen neutral
            Assert.That(_rom.Envelope(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension).MaxDeg,
                Is.EqualTo(0.0).Within(0.5),
                "the command echo does not fake the right envelope");

            // UNSEEN order: the actual RIGHT hand moves first, then the
            // LEFT — per-side envelopes stay independent
            Transform rightWrist = FindWrist(SeatedHandSide.Right);
            Assert.That(_rom.ComposeActualLocal(SeatedHandSide.Right,
                20.0, -12.0, 0.0, out var rightLocal), Is.True);
            rightWrist.localRotation = rightLocal;
            yield return null;
            yield return null;

            Transform leftWrist = FindWrist(SeatedHandSide.Left);
            Assert.That(_rom.ComposeActualLocal(SeatedHandSide.Left,
                -25.0, 8.0, 0.0, out var leftLocal), Is.True);
            leftWrist.localRotation = leftLocal;
            yield return null;
            yield return null;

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
            Assert.That(_rom.ComposeActualLocal(SeatedHandSide.Right,
                30.0, 0.0, 0.0, out var rightLocal2), Is.True);
            rightWrist.localRotation = rightLocal2;
            yield return null;
            yield return null;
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
            Assert.That(rightRu.MaxDeg, Is.EqualTo(0.0).Within(1.5));
            Assert.That(rightRu.MinDeg, Is.EqualTo(-12.0).Within(1.5),
                "the right RU envelope carries the signed -12 deg");

            // forearm PS known answer: rotate the LEFT forearm bone around
            // the frozen long axis — the operator's actual forearm motion
            Vector3 axis = _rom.PsAxisWorld(SeatedHandSide.Left);
            Assert.That(axis.sqrMagnitude, Is.GreaterThan(0.5f),
                "the frozen PS axis is a unit vector");
            Transform forearmBone = leftWrist.parent;
            Assert.That(forearmBone, Is.Not.Null,
                "the wrist bone has a forearm parent as the PS reference");
            forearmBone.rotation = Quaternion.AngleAxis(40f, axis)
                                   * forearmBone.rotation;
            yield return null;
            yield return null;
            var ps = _rom.Envelope(SeatedHandSide.Left,
                WristRomChannel.PronationSupination);
            Assert.That(ps.MaxDeg, Is.EqualTo(40.0).Within(1.0),
                "the LEFT forearm PS envelope carries the known +40 deg");
            // q and -q are the same rotation (double cover): rotate BACK
            // by 80 deg around the same axis — the envelope must reach
            // -40 deg and the rotation itself is invariant to its
            // quaternion sign
            forearmBone.rotation = Quaternion.AngleAxis(-80f, axis)
                                   * forearmBone.rotation;
            yield return null;
            yield return null;
            var psWide = _rom.Envelope(SeatedHandSide.Left,
                WristRomChannel.PronationSupination);
            Assert.That(psWide.MinDeg, Is.EqualTo(-40.0).Within(1.0),
                "the PS envelope reaches the -40 deg twist (signed, " +
                "invariant to the quaternion's sign)");
            // the RIGHT forearm PS stays untouched by all of this
            Assert.That(_rom.Envelope(SeatedHandSide.Right,
                WristRomChannel.PronationSupination).WidthDeg,
                Is.LessThan(0.5),
                "the right forearm PS envelope stays at the neutral");
        }

        [UnityTest]
        public IEnumerator ForearmPs_NeverConfused_WithWristJointTwist()
        {
            // The accepted route's PS channel composes INTO the wrist
            // command quaternion; no presentation layer moves the actual
            // bones. The FOREARM bone must stay exactly where it was —
            // the forearm PS envelope must not echo the wrist command's
            // twist channel as forearm motion.
            Assert.That(Drive(SeatedHandSide.Right, 0.0, 0.0, 45.0),
                Is.True, "right PS 45 accepted by the route");
            for (int i = 0; i < 8; i++) yield return null;
            var ps = _rom.Envelope(SeatedHandSide.Right,
                WristRomChannel.PronationSupination);
            Assert.That(ps.WidthDeg, Is.LessThan(0.5),
                "the forearm PS envelope does not echo the wrist " +
                "command's twist channel");
            // and a FE command reaches the wrist bone's DECOMPOSITION only
            // through an actual bone motion — the sampler must not accept
            // a commanded angle as an observed angle
            Assert.That(Drive(SeatedHandSide.Right, 15.0, 0.0, 0.0),
                Is.True);
            for (int i = 0; i < 8; i++) yield return null;
            var fe = _rom.Envelope(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension);
            Assert.That(fe.MaxDeg, Is.EqualTo(0.0).Within(0.5),
                "the FE envelope does not echo the command either");
            // while the sampler itself stays healthy and fresh
            Assert.That(fe.Samples, Is.GreaterThanOrEqualTo(8),
                "samples kept flowing (source: actual bones only)");
            StringAssert.Contains("none",
                _rom.LastRefusal(SeatedHandSide.Right));
        }

        [UnityTest]
        public IEnumerator DisconnectedRig_ChangingCommands_FrozenEnvelopes()
        {
            // real observed motion first (the actual bone moves)
            Transform wristBone = FindWrist(SeatedHandSide.Right);
            Assert.That(_rom.ComposeActualLocal(SeatedHandSide.Right,
                20.0, 0.0, 0.0, out var local), Is.True);
            wristBone.localRotation = local;
            yield return null;
            yield return null;
            var before = _rom.Envelope(SeatedHandSide.Right,
                WristRomChannel.FlexionExtension);
            Assert.That(before.MaxDeg, Is.EqualTo(20.0).Within(1.5),
                "the pre-disconnect motion was observed");

            // disconnect: the actual wrist bone ceases to exist
            Object.Destroy(wristBone.gameObject);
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
            Transform wristBone = FindWrist(SeatedHandSide.Right);
            Assert.That(_rom.ComposeActualLocal(SeatedHandSide.Right,
                20.0, 0.0, 0.0, out var local), Is.True);
            wristBone.localRotation = local;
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
        public IEnumerator ScoredScene_Capture_PixelDiverse()
        {
            // distinct actual poses on both sides: the capture must show
            // the bones in asymmetric non-neutral poses
            Transform rightWrist = FindWrist(SeatedHandSide.Right);
            Assert.That(_rom.ComposeActualLocal(SeatedHandSide.Right,
                20.0, -12.0, 0.0, out var rightLocal), Is.True);
            rightWrist.localRotation = rightLocal;
            Transform leftWrist = FindWrist(SeatedHandSide.Left);
            Assert.That(_rom.ComposeActualLocal(SeatedHandSide.Left,
                -25.0, 8.0, 0.0, out var leftLocal), Is.True);
            leftWrist.localRotation = leftLocal;
            for (int i = 0; i < 8; i++) yield return null;
            var leftFe = _rom.Envelope(SeatedHandSide.Left,
                WristRomChannel.FlexionExtension);
            Assert.That(leftFe.MinDeg, Is.EqualTo(-25.0).Within(1.5),
                "the left actual pose was observed before the capture");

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
            string path = Path.Combine(dir, "r1-scene.png");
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
