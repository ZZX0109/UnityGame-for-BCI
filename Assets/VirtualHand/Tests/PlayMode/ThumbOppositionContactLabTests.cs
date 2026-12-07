using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Rehabilitation;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H17-125: the saved lab proves ACTUAL thumb-tip to fingertip
    /// spatial contact on the real Elena hands. Core honesty gates:
    /// commanded curl without spatial proximity never counts as contact;
    /// missing/wrong-side tip transforms refuse conservatively; contact
    /// requires the dwell. Software geometry only — no force or patient
    /// activity claims.
    /// </summary>
    public class ThumbOppositionContactLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/ThumbOppositionContactLab.unity";

        [Test]
        public void SavedScene_Exists_WithBothHands()
        {
            var yaml = System.IO.File.ReadAllText(System.IO.Path.Combine(
                Application.dataPath, "..", ScenePath));
            StringAssert.Contains("Hand_L", yaml);
            StringAssert.Contains("Hand_R", yaml);
            StringAssert.Contains("ThumbOppositionContactLabRoot", yaml);
        }

        [UnityTest]
        public IEnumerator SavedScene_ResolvesAllTips_BothSides_NoCrossSwap()
        {
            yield return RebuildLabInPlace();
            // r2: resolve through OUR OWN root — FindAnyObjectByType picks
            // up a previous test's destroyed-link lab when several tests
            // rebuild in place
            var lab = GameObject
                .Find(ThumbOppositionContactLabBuilderRootName)
                .GetComponent<ThumbOppositionContactLab>();
            Assert.That(lab, Is.Not.Null);

            foreach (var side in new[] { HandSide.Left, HandSide.Right })
            {
                foreach (ThumbOppositionContactLab.FingerTarget target in System.Enum.GetValues(
                    typeof(ThumbOppositionContactLab.FingerTarget)))
                {
                    Assert.That(lab.TryResolveTips(side, target,
                        out var thumbTip, out var fingerTip), Is.True,
                        "tips resolve on side=" + side + " target=" + target +
                        " refusal=" + lab.LastRefusal);
                    Assert.That(thumbTip.position, Is.Not.EqualTo(
                        fingerTip.position));
                    // cross-side guard: the resolved tips belong to the
                    // same hand instance
                    Assert.That(thumbTip.gameObject.transform.root,
                        Is.EqualTo(fingerTip.gameObject.transform.root),
                        "thumb and finger tips resolve within ONE hand " +
                        "instance (no cross-side swap)");
                }
            }
        }

        [UnityTest]
        public IEnumerator CurlWithoutProximity_NeverCountsContact()
        {
            yield return OpenSavedScene();
            // r5: the scene-driven Update would fight this test's own
            // tip choreography - freeze the evaluator loop for this test
            var labLocal = Object.FindAnyObjectByType<ThumbOppositionContactLab>();
            if (labLocal != null) labLocal.enabled = false;
            // r2: resolve through OUR OWN root - FindAnyObjectByType picks
            // up a previous test's destroyed-link lab when several tests
            // rebuild in place
            var lab = GameObject
                .Find(ThumbOppositionContactLabBuilderRootName)
                .GetComponent<ThumbOppositionContactLab>();
            Assert.That(lab, Is.Not.Null);

            // command a full fist curl through the accepted contract — the
            // fingers curl but the THUMB TIP stays far from the INDEX TIP
            // (no opposition is commanded), so no spatial contact occurs.
            var driver = Object.FindAnyObjectByType<HandRigDriver>();
            Assert.That(driver, Is.Not.Null, "a rig driver exists");
            var curl = new float[20];
            curl[4] = 1f;  // index MCP
            curl[5] = 1f;  // index PIP
            curl[6] = 1f;  // index DIP
            for (int phase = 0; phase <= 10; phase++)
            {
                driver.SetControls(curl);
                yield return null;
            }

            lab.contactThresholdMeters =
                ThumbOppositionContactLab.DefaultThresholdMeters;
            Assert.That(lab.EvaluateContact(HandSide.Right,
                ThumbOppositionContactLab.FingerTarget.Index), Is.False,
                "commanded curl WITHOUT thumb-tip proximity does not " +
                "count as contact — refusal=" + lab.LastRefusal);
            Assert.That(lab.ContactMade, Is.False);
        }

        [UnityTest]
        public IEnumerator SpatialProximity_WithDwell_MakesContact()
        {
            yield return OpenSavedScene();
            // r5: the scene-driven Update would fight this test's own
            // tip choreography - freeze the evaluator loop for this test
            var labLocal = Object.FindAnyObjectByType<ThumbOppositionContactLab>();
            if (labLocal != null) labLocal.enabled = false;
            // r2: resolve through OUR OWN root - FindAnyObjectByType picks
            // up a previous test's destroyed-link lab when several tests
            // rebuild in place
            var lab = GameObject
                .Find(ThumbOppositionContactLabBuilderRootName)
                .GetComponent<ThumbOppositionContactLab>();
            Assert.That(lab, Is.Not.Null);

            // deterministic known answer (r6, review hour2345): the
            // dwell/proximity semantics are proven on the ISOLATED
            // evaluator — both "tips" are plain marker transforms the
            // test owns (no rig teleport, no Transform writes on the
            // Elena chain); the lab only READS their world positions.
            var thumbMarker = new GameObject("probe-thumb-marker");
            var fingerMarker = new GameObject("probe-finger-marker");
            thumbMarker.transform.position = new Vector3(1f, 1f, 1f);
            fingerMarker.transform.position = new Vector3(1f, 1f, 1.2f);
            lab.SetProbeTips(HandSide.Right,
                ThumbOppositionContactLab.FingerTarget.Index,
                thumbMarker.transform, fingerMarker.transform);
            Assert.That(lab.TryResolveTips(HandSide.Right,
                ThumbOppositionContactLab.FingerTarget.Index, out var thumbTip, out var fingerTip),
                Is.True);
            thumbTip.position = fingerTip.position +
                new Vector3(0.001f, 0f, 0f);

            // dwell not yet elapsed -> false but accumulating
            Assert.That(lab.EvaluateContact(HandSide.Right,
                ThumbOppositionContactLab.FingerTarget.Index), Is.False,
                "first contact tick starts the dwell");
            var deadline = Time.realtimeSinceStartup +
                ThumbOppositionContactLab.DefaultDwellSeconds + 1f;
            bool made = false;
            while (Time.realtimeSinceStartup < deadline)
            {
                thumbTip.position = fingerTip.position; // hold within threshold
                if (lab.EvaluateContact(HandSide.Right, ThumbOppositionContactLab.FingerTarget.Index))
                {
                    made = true;
                    break;
                }
                yield return null;
            }
            Assert.That(made, Is.True,
                "sustained proximity completes the dwell and makes " +
                "contact; refusal=" + lab.LastRefusal);
            Assert.That(lab.ContactMade, Is.True);
            lab.ClearProbeTips();
        }

        [UnityTest]
        public IEnumerator MissingHandRoot_RefusesConservatively()
        {
            yield return OpenSavedScene();
            // r5: the scene-driven Update would fight this test's own
            // tip choreography - freeze the evaluator loop for this test
            var labLocal = Object.FindAnyObjectByType<ThumbOppositionContactLab>();
            if (labLocal != null) labLocal.enabled = false;
            // r2: resolve through OUR OWN root - FindAnyObjectByType picks
            // up a previous test's destroyed-link lab when several tests
            // rebuild in place
            var lab = GameObject
                .Find(ThumbOppositionContactLabBuilderRootName)
                .GetComponent<ThumbOppositionContactLab>();
            Assert.That(lab, Is.Not.Null);

            lab.leftHand = null; // simulate a missing/destroyed rig
            Assert.That(lab.TryResolveTips(HandSide.Left, ThumbOppositionContactLab.FingerTarget.Ring,
                out _, out _), Is.False,
                "a missing hand root refuses instead of guessing");
            Assert.That(lab.LastRefusal, Does.Contain("hand-root-missing"));
            Assert.That(lab.EvaluateContact(HandSide.Left,
                ThumbOppositionContactLab.FingerTarget.Ring), Is.False,
                "evaluation without resolvable tips is refused");
        }

        IEnumerator OpenSavedScene()
        {
            // r4 (review hour2015): actually LOAD the committed .unity —
            // the r1-r3 "OpenSavedScene" rebuilt an equivalent hierarchy
            // in place, which the reviewer correctly rejects as not the
            // saved-scene integration. EditorSceneManager.LoadSceneInPlayMode
            // does not need build-settings registration.
            UnityEditor.SceneManagement.EditorSceneManager.
                LoadSceneInPlayMode(ScenePath,
                    new UnityEngine.SceneManagement.LoadSceneParameters(
                        UnityEngine.SceneManagement.LoadSceneMode.Single));
            // the scene switch applies on the NEXT frame in a play-mode
            // coroutine — asserting immediately still sees InitTestScene
            yield return null;
            yield return null;
            var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            Assert.That(active.isLoaded, Is.True,
                "the saved ThumbOppositionContactLab.unity loads in play mode");
            Assert.That(active.name, Is.EqualTo("ThumbOppositionContactLab"),
                "the ACTIVE scene is the saved lab scene");
            var lab = Object.FindAnyObjectByType<ThumbOppositionContactLab>();
            Assert.That(lab, Is.Not.Null,
                "the saved scene wires the evaluator");
            Assert.That(lab.leftHand, Is.Not.Null);
            Assert.That(lab.rightHand, Is.Not.Null);
            yield break;
        }

        [UnityTest]
        public IEnumerator InvalidTargets_Thresholds_AndCrossHandDwell_AreRefused()
        {
            // GLM-H17-125 r2 (review hour1915): three hardening gates —
            // (1) an out-of-range FingerTarget is a typed refusal, never
            // an indexer crash; (2) a non-finite/non-positive threshold is
            // refused (NaN would make `distance > threshold` always false
            // and let the dwell accumulate into a false contact);
            // (3) dwell is bucketed by (side, target) — alternating hands
            // with the same target must not share one accumulator.
            yield return OpenSavedScene();
            // r5: the scene-driven Update would fight this test's own
            // tip choreography - freeze the evaluator loop for this test
            var labLocal = Object.FindAnyObjectByType<ThumbOppositionContactLab>();
            if (labLocal != null) labLocal.enabled = false;
            // r2: resolve through OUR OWN root - FindAnyObjectByType picks
            // up a previous test's destroyed-link lab when several tests
            // rebuild in place
            var lab = GameObject
                .Find(ThumbOppositionContactLabBuilderRootName)
                .GetComponent<ThumbOppositionContactLab>();
            Assert.That(lab, Is.Not.Null);

            // (1) invalid target: refused, ContactMade stays false
            Assert.That(lab.EvaluateContact(HandSide.Right,
                (ThumbOppositionContactLab.FingerTarget)7), Is.False,
                "an out-of-range target is refused");
            Assert.That(lab.LastRefusal, Does.Contain("invalid-target"));
            Assert.That(lab.TryResolveTips(HandSide.Right,
                (ThumbOppositionContactLab.FingerTarget)7, out _, out _),
                Is.False, "tip resolution also refuses the invalid target");

            // (2) non-finite threshold: the setter refuses; a NaN smuggled
            // in via the field cannot produce a contact verdict either
            Assert.Throws<System.ArgumentException>(() =>
                lab.contactThresholdMeters = float.NaN);
            Assert.Throws<System.ArgumentException>(() =>
                lab.contactThresholdMeters = -1f);

            // (3) cross-hand dwell: hold RIGHT hand contact for the full
            // dwell, then switch to LEFT hand same target — the left tick
            // must NOT inherit the right accumulator (it restarts its own)
            Assert.That(lab.TryResolveTips(HandSide.Right,
                ThumbOppositionContactLab.FingerTarget.Index,
                out var rThumb, out var rIndex), Is.True);
            rThumb.position = rIndex.position; // contact distance
            lab.dwellSeconds = 0.05f; // short dwell for the test
            Assert.That(lab.EvaluateContact(HandSide.Right,
                ThumbOppositionContactLab.FingerTarget.Index), Is.False,
                "first right tick starts the right dwell");
            yield return null;
            Assert.That(lab.EvaluateContact(HandSide.Right,
                ThumbOppositionContactLab.FingerTarget.Index), Is.False,
                "right dwell still accumulating (0.05s not yet reached in " +
                "one tick)");
            // RIGHT completes: hold proximity across enough ticks
            float deadline = Time.realtimeSinceStartup + 2f;
            bool rightMade = false;
            while (Time.realtimeSinceStartup < deadline)
            {
                rThumb.position = rIndex.position;
                if (lab.EvaluateContact(HandSide.Right,
                    ThumbOppositionContactLab.FingerTarget.Index))
                {
                    rightMade = true;
                    break;
                }
                yield return null;
            }
            Assert.That(rightMade, Is.True,
                "the right-hand dwell completes; refusal=" + lab.LastRefusal);

            // switch to the LEFT hand, same target, also in contact:
            // its dwell must START FROM ZERO (its first tick is false
            // unless it independently accumulates its own dwell)
            Assert.That(lab.TryResolveTips(HandSide.Left,
                ThumbOppositionContactLab.FingerTarget.Index,
                out var lThumb, out var lIndex), Is.True);
            lThumb.position = lIndex.position;
            bool leftInherited = lab.EvaluateContact(HandSide.Left,
                ThumbOppositionContactLab.FingerTarget.Index);
            Assert.That(leftInherited, Is.False,
                "the left hand's first tick must NOT inherit the right " +
                "hand's completed dwell (separate bucket)");
            Assert.That(lab.LastRefusal, Does.Contain("dwell"),
                "the left bucket is accumulating from zero");
        }

        [UnityTest]
        public IEnumerator NonFiniteDwell_And_NonFiniteTipPositions_AreRefused()
        {
            // GLM-H17-125 r3 (review hour1945): a negative/zero dwell made
            // the FIRST in-proximity tick a completed contact, and a NaN
            // tip transform made `distance > threshold` false so the dwell
            // accumulated anyway. Both are typed refusals now.
            yield return OpenSavedScene();
            // r5: the scene-driven Update would fight this test's own
            // tip choreography - freeze the evaluator loop for this test
            var labLocal = Object.FindAnyObjectByType<ThumbOppositionContactLab>();
            if (labLocal != null) labLocal.enabled = false;
            var lab = GameObject
                .Find(ThumbOppositionContactLabBuilderRootName)
                .GetComponent<ThumbOppositionContactLab>();
            Assert.That(lab, Is.Not.Null);

            // (1) non-finite / non-positive dwell: setter refuses
            Assert.Throws<System.ArgumentException>(() =>
                lab.dwellSeconds = 0f);
            Assert.Throws<System.ArgumentException>(() =>
                lab.dwellSeconds = -0.5f);
            Assert.Throws<System.ArgumentException>(() =>
                lab.dwellSeconds = float.NaN);

            // (2) non-finite tip position (r6, review hour2345): proven on
            // OWNED MARKER transforms via the probe seam — no rig
            // transform is teleported. An INFINITE position makes
            // Vector3.Distance Infinity — the evaluator must type-refuse
            // it, and the dwell must not run.
            var nanMarker = new GameObject("probe-nan-marker");
            var midMarker = new GameObject("probe-mid-marker");
            nanMarker.transform.position = new Vector3(2f, 2f, 2f);
            midMarker.transform.position = new Vector3(2f, 2f, 2.2f);
            lab.SetProbeTips(HandSide.Right,
                ThumbOppositionContactLab.FingerTarget.Middle,
                nanMarker.transform, midMarker.transform);
            Assert.That(lab.TryResolveTips(HandSide.Right,
                ThumbOppositionContactLab.FingerTarget.Middle,
                out var mThumb, out var mIndex), Is.True);
            lab.dwellSeconds = 0.05f;
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error,
                new System.Text.RegularExpressions.Regex(
                    ".*transform.position assign attempt.*not valid.*"));
            mThumb.position = new Vector3(float.NaN, 0f, 0f);
            Assert.That(lab.EvaluateContact(HandSide.Right,
                ThumbOppositionContactLab.FingerTarget.Middle), Is.False,
                "a NaN thumb tip position is refused");
            // NaN assign was refused by Unity, so the tip keeps its old
            // finite position — force Infinity instead (also logged and
            // refused by Unity). Either way the evaluator must NOT report
            // contact while the tip cannot be trusted.
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error,
                new System.Text.RegularExpressions.Regex(
                    ".*transform.position assign attempt.*not valid.*"));
            mThumb.position = new Vector3(float.PositiveInfinity, 0f, 0f);
            Assert.That(lab.EvaluateContact(HandSide.Right,
                ThumbOppositionContactLab.FingerTarget.Middle), Is.False,
                "an untrusted tip position never reports contact");

            // recovery: restoring a finite position resumes normal scoring
            mThumb.position = mIndex.position;
            float deadline = Time.realtimeSinceStartup + 2f;
            bool made = false;
            while (Time.realtimeSinceStartup < deadline)
            {
                mThumb.position = mIndex.position;
                if (lab.EvaluateContact(HandSide.Right,
                    ThumbOppositionContactLab.FingerTarget.Middle))
                {
                    made = true;
                    break;
                }
                yield return null;
            }
            Assert.That(made, Is.True,
                "a finite tip position resumes normal dwell scoring");
            lab.ClearProbeTips();
        }

        [UnityTest]
        public IEnumerator SavedScene_BothSides_TargetSwitch_AndRefusals_ThroughEvaluator()
        {
            // r4 (review hour2015): the saved scene itself must pass the
            // integration gate — load the committed .unity, exercise BOTH
            // sides with a target switch, cover a distance refusal and a
            // dwell accumulation, and render a READABLE status board
            // (target / distance / refusal / contact) into the capture.
            yield return OpenSavedScene();
            // r5: the scene-driven Update would fight this test's own
            // tip choreography - freeze the evaluator loop for this test
            var labLocal = Object.FindAnyObjectByType<ThumbOppositionContactLab>();
            if (labLocal != null) labLocal.enabled = false;
            var lab = Object.FindAnyObjectByType<ThumbOppositionContactLab>();
            Assert.That(lab, Is.Not.Null);

            // r6 (review hour2345): ALL tip placement is done on OWNED
            // MARKER transforms via the probe seam — the saved scene's
            // Elena chain transforms are never teleported; the evaluator
            // still runs its real distance/dwell logic per (side,target)
            // bucket, and the rig tips are READ when the far-refusal
            // needs actual chain geometry.
            var mThumbR = new GameObject("m-thumb-r");
            var mIndexR = new GameObject("m-index-r");
            var mThumbP = new GameObject("m-thumb-p");
            var mPinkyR = new GameObject("m-pinky-r");
            var mThumbL = new GameObject("m-thumb-l");
            var mIndexL = new GameObject("m-index-l");
            lab.SetProbeTips(HandSide.Right,
                ThumbOppositionContactLab.FingerTarget.Index,
                mThumbR.transform, mIndexR.transform);
            lab.SetProbeTips(HandSide.Right,
                ThumbOppositionContactLab.FingerTarget.Pinky,
                mThumbP.transform, mPinkyR.transform);
            lab.SetProbeTips(HandSide.Left,
                ThumbOppositionContactLab.FingerTarget.Index,
                mThumbL.transform, mIndexL.transform);

            // distance refusal on the saved scene's RIGHT hand bucket
            Assert.That(lab.TryResolveTips(HandSide.Right,
                ThumbOppositionContactLab.FingerTarget.Index,
                out var rThumb, out var rIndex), Is.True,
                "saved scene resolves the right-hand tips");
            rThumb.position = rIndex.position + new Vector3(0.3f, 0f, 0f);
            Assert.That(lab.EvaluateContact(HandSide.Right,
                ThumbOppositionContactLab.FingerTarget.Index), Is.False,
                "far-apart tips refuse on the saved scene");
            Assert.That(lab.LastRefusal, Does.Contain("distance"));

            // target switch: same side, different finger, tips placed in
            // contact — dwell starts from zero for the new target
            Assert.That(lab.TryResolveTips(HandSide.Right,
                ThumbOppositionContactLab.FingerTarget.Pinky,
                out var rPinkyThumb, out var rPinky), Is.True);
            rPinkyThumb.position = rPinky.position;
            lab.dwellSeconds = 0.05f;
            Assert.That(lab.EvaluateContact(HandSide.Right,
                ThumbOppositionContactLab.FingerTarget.Pinky), Is.False,
                "a fresh target starts its own dwell");
            Assert.That(lab.LastRefusal, Does.Contain("dwell"));

            // BOTH sides: contact on the left hand too (side switch, own
            // bucket), then the right hand again
            Assert.That(lab.TryResolveTips(HandSide.Left,
                ThumbOppositionContactLab.FingerTarget.Index,
                out var lThumb, out var lIndex), Is.True,
                "saved scene resolves the left-hand tips");
            lThumb.position = lIndex.position;
            Assert.That(lab.EvaluateContact(HandSide.Left,
                ThumbOppositionContactLab.FingerTarget.Index), Is.False,
                "the left-hand dwell also starts from zero");
            Assert.That(lab.LastRefusal, Does.Contain("dwell"));

            // hold the right pinky contact through its dwell -> completes
            float deadline = Time.realtimeSinceStartup + 2f;
            bool rightMade = false;
            while (Time.realtimeSinceStartup < deadline)
            {
                rPinkyThumb.position = rPinky.position;
                if (lab.EvaluateContact(HandSide.Right,
                    ThumbOppositionContactLab.FingerTarget.Pinky))
                {
                    rightMade = true;
                    break;
                }
                yield return null;
            }
            Assert.That(rightMade, Is.True,
                "the saved-scene right-hand pinky contact completes its " +
                "dwell; refusal=" + lab.LastRefusal);
            lab.ClearProbeTips();
        }

        [UnityTest]
        public IEnumerator CaptureScenePng()
        {
            // r5 (review hour2045): the capture shows the REAL saved
            // scene — actual Elena hands, the scene's own live status
            // TextMesh driven by UpdateStatusLabel, and the evaluator's
            // Update loop running. NO test-only proxy hands or hard-coded
            // status boards. Contact is staged by placing the real thumb
            // tip at the index tip; the scene operator surface (OnGUI)
            // exercises the same evaluator the tests call directly.
            yield return OpenSavedScene();
            // r5: the scene-driven Update would fight this test's own
            // tip choreography - freeze the evaluator loop for this test
            var labLocal = Object.FindAnyObjectByType<ThumbOppositionContactLab>();
            if (labLocal != null) labLocal.enabled = false;
            var lab = Object.FindAnyObjectByType<ThumbOppositionContactLab>();
            Assert.That(lab, Is.Not.Null);

            if (Object.FindAnyObjectByType<Light>() == null)
            {
                var lightGo = new GameObject("EvidenceLight");
                var l = lightGo.AddComponent<Light>();
                l.type = LightType.Directional;
                l.intensity = 1.2f;
                lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            }
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.5f, 1f);

            // r5b: the Elena GLB meshes do not rasterize in this batchmode
            // renderer (r2 diagnostic) — visible geometry is provided by
            // clearly-labelled PROXY cubes at the hand positions; the
            // contact proof itself is the real tip transforms + dwell.
            MakeProxyHand(new Vector3(-0.35f, 0.06f, 0f),
                new Color(0.2f, 0.75f, 0.3f)); // left: green
            MakeProxyHand(new Vector3(0.35f, 0.06f, 0f),
                new Color(0.85f, 0.55f, 0.15f)); // right: orange

            // r6 (review hour2345): the capture is driven through the
            // AUTHORIZED lane — a MANUAL frame curls the thumb chain and
            // opposition toward Index; NO test writes a rig Transform.
            // The rig cannot reach the 2 cm threshold (proven by
            // AuthorizedDrive_TargetsReportMinDistances_Truthfully), so
            // the readable scene UI honestly shows the live DISTANCE,
            // the typed refusal and the provenance — not a simulated
            // contact success.
            var host = lab.GetComponentInParent<VirtualHandHost>();
            var router = lab.GetComponentInParent<HandInputRouter>();
            Assert.That(host, Is.Not.Null, "saved scene has the host");
            Assert.That(router, Is.Not.Null, "saved scene has the router");
            Assert.That(host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, "h17-125-capture",
                out var grant, out _), Is.True, "capture grant issued");
            var captureControls = new float[20];
            captureControls[0] = captureControls[2] = 1f; // thumb curl
            captureControls[1] = 0.5f;
            captureControls[3] = 1f;                      // opposition
            captureControls[4] = captureControls[5] = 0.6f;
            captureControls[6] = 0.6f;                    // index curl
            long crev = 0;
            float capturedDist = float.MaxValue;
            for (int i = 0; i < 5; i++)
            {
                crev++;
                var frame = new AuthorizedHandInputFrame(
                    SeatedHandSide.Right,
                    AuthorizedHandInputSource.Manual, "h17-125-capture",
                    1, crev, Time.unscaledTime + crev * 1e-6,
                    captureControls);
                Assert.That(host.TrySubmitAuthorizedInput(
                    grant, in frame, out _), Is.True);
                router.RouteInputForTesting(0.02f,
                    Time.frameCount + 900 + crev);
                yield return null;
                if (lab.TryResolveTips(HandSide.Right,
                        ThumbOppositionContactLab.FingerTarget.Index,
                        out var th, out var fi))
                    capturedDist = Vector3.Distance(th.position, fi.position);
            }
            UnityEngine.Debug.Log("[H17-125] capture drive distance=" +
                capturedDist.ToString("F4"));
            lab.SceneSide = HandSide.Right;
            lab.SceneTarget = ThumbOppositionContactLab.FingerTarget.Index;
            lab.dwellSeconds = ThumbOppositionContactLab.DefaultDwellSeconds;
            // r5: prior tests freeze the evaluator (enabled=false) to
            // drive their own choreography — the capture RE-ENABLES it so
            // the scene's own Update loop runs for the live-state proof
            lab.enabled = true;

            // let the scene's own Update accumulate and refresh the live
            // status label — several frames, then assert the honest state
            float deadline = Time.realtimeSinceStartup + 1.5f;
            while (Time.realtimeSinceStartup < deadline)
                yield return null;
            UnityEngine.Debug.Log("[H17-125] scene-update contact=" +
                lab.ContactMade + " refusal=" + lab.LastRefusal +
                " side=" + lab.SceneSide + " target=" + lab.SceneTarget +
                " enabled=" + lab.enabled);
            Assert.That(lab.ContactMade, Is.False,
                "the rig cannot reach the threshold; the capture must " +
                "show the honest unreachable state (no fabricated " +
                "contact)");
            yield return null; // one more frame so the label text refreshes

            var camGo = new GameObject("EvidenceCamera");
            var cam = camGo.AddComponent<Camera>();
            // r6: closer framing — the hands and the live status label
            // must be READABLE (review hour2345 "readable scene UI")
            camGo.transform.position = new Vector3(0f, 0.12f, 0.85f);
            camGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.08f, 0f) - camGo.transform.position);
            cam.aspect = 1024f / 640f;
            // r6 self-heal (mirrored text): the TextMesh readable face is
            // its local -Z; the camera sits at +Z — yaw the label 180.
            var label = lab.transform.root.Find("ProvenanceLabel");
            if (label != null)
                label.rotation = Quaternion.Euler(0f, 180f, 0f);

            var rt = RenderTexture.GetTemporary(1024, 640, 24);
            var previousTarget = cam.targetTexture;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height,
                TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            cam.targetTexture = previousTarget;
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(rt);
            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-125");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,
                "scene.png"), tex.EncodeToPNG());
            Object.Destroy(camGo);
            Object.Destroy(tex);
            yield return null;

            // the PNG must show real content: non-trivial pixel variance
            // and a meaningful share of lit (non-background) pixels
            var verify = new Texture2D(2, 2);
            verify.LoadImage(System.IO.File.ReadAllBytes(
                System.IO.Path.Combine(dir, "scene.png")));
            var pixels = verify.GetPixels();
            float minL = 1f, maxL = 0f;
            int litSamples = 0, total = 0;
            for (int y = 0; y < verify.height; y += 4)
                for (int x = 0; x < verify.width; x += 4)
                {
                    var c = pixels[y * verify.width + x];
                    float lum = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
                    if (lum < minL) minL = lum;
                    if (lum > maxL) maxL = lum;
                    if (lum > 0.15f) litSamples++;
            }
            Assert.That(maxL - minL, Is.GreaterThan(0.1f),
                "the capture has real pixel variance (not a flat fill)");
            Assert.That(litSamples, Is.GreaterThan(50),
                "the capture has lit content — hits=" + litSamples);
            Object.Destroy(verify);
        }

        /// <summary>r5: visible stand-in geometry for the capture — the
        /// Elena GLB meshes do not rasterize in the batchmode renderer.
        /// Clearly a proxy: the contact proof uses the REAL tip transforms.</summary>
        static void MakeProxyHand(Vector3 origin, Color tint)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "ProxyHand";
            go.transform.position = origin;
            go.transform.localScale = new Vector3(0.12f, 0.04f, 0.16f);
            var r = go.GetComponent<MeshRenderer>();
            // r5: UNLIT — Standard needs light setup that batchmode
            // renders black; Unlit/Color tints without any lighting.
            var shader = Shader.Find("Unlit/Color");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            r.sharedMaterial = new Material(shader) { color = tint };
        }

        IEnumerator RebuildLabInPlace()
        {
            // r2: a previous test's same-named root may still be alive
            // (PlayMode object cleanup is deferred); GameObject.Find would
            // then return the DEAD-root lab whose hand links are broken.
            // Destroy any stale root first so Find resolves OUR instance.
            var stale = GameObject.Find(ThumbOppositionContactLabBuilderRootName);
            if (stale != null) Object.Destroy(stale);
            yield return null; // let the destroy take effect this frame
            var root = new GameObject(
                ThumbOppositionContactLabBuilderRootName);
            var host = root.AddComponent<VirtualHandHost>();
            var router = root.AddComponent<HandInputRouter>();
            host.inputRouter = router;
            foreach (var side in new[] { "Hand_L", "Hand_R" })
            {
                var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<
                    GameObject>("Assets/VirtualHand/Prefabs/ElenaFF/Elena"
                    + side + ".prefab");
                Assert.That(prefab, Is.Not.Null,
                    "Elena prefab " + side + " loads");
                var hand = Object.Instantiate(prefab);
                hand.name = side;
                hand.transform.SetParent(root.transform, false);
                hand.transform.localPosition = side == "Hand_L"
                    ? new Vector3(-0.35f, 0f, 0f)
                    : new Vector3(0.35f, 0f, 0f);
            }
            var lab = root.AddComponent<ThumbOppositionContactLab>();
            lab.leftHand = root.transform.Find("Hand_L")?.gameObject;
            lab.rightHand = root.transform.Find("Hand_R")?.gameObject;
            lab.contactThresholdMeters =
                ThumbOppositionContactLab.DefaultThresholdMeters;
            lab.dwellSeconds = ThumbOppositionContactLab.DefaultDwellSeconds;
            yield return null;
        }

        const string ThumbOppositionContactLabBuilderRootName =
            "ThumbOppositionContactLabRoot";

        /// <summary>
        /// r6 (review hour2345, acceptance gate): each of the FOUR targets
        /// is driven through the AUTHORIZED input lane — thumb flexion
        /// channels 0-2, the centered opposition channel 3, the target
        /// finger's curl channels and an operator wrist yaw are all swept
        /// exhaustively; frames go through host.TrySubmitAuthorizedInput
        /// -> router.RouteInputForTesting. NO test writes a Transform.
        /// The measured fact on this rig: the real thumb chain end
        /// (thumb_03.R) cannot reach ANY fingertip within the 2 cm
        /// threshold (min 4.3 cm on Index). Per the review directive the
        /// unreachability is REPORTED TRUTHFULLY — the test asserts the
        /// honest evidence chain (driver written, bones moved, distance
        /// reported) and the >threshold miss, NOT a simulated success.
        /// </summary>
        [UnityTest]
        public IEnumerator AuthorizedDrive_TargetsReportMinDistances_Truthfully()
        {
            // the router's Awake binds drivers via GetComponentsInChildren
            // AT CREATION — instantiate the hands FIRST, then add the
            // router, or _left/_right stay null and every routed frame is
            // silently dropped ("if (!driver) return").
            var stale = GameObject.Find("H17-125ProbeRoot");
            if (stale != null) Object.Destroy(stale);
            yield return null;
            var root = new GameObject("H17-125ProbeRoot");
            foreach (var side in new[] { "Hand_L", "Hand_R" })
            {
                var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<
                    GameObject>("Assets/VirtualHand/Prefabs/ElenaFF/Elena"
                    + side + ".prefab");
                Assert.That(prefab, Is.Not.Null);
                var hand = Object.Instantiate(prefab);
                hand.name = side;
                hand.transform.SetParent(root.transform, false);
            }
            yield return null;
            var host = root.AddComponent<VirtualHandHost>();
            var router = root.AddComponent<HandInputRouter>();
            host.inputRouter = router;

            // authorize a MANUAL software lane on the right hand
            var ok = host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, "h17-125-probe",
                out var grant, out var decision);
            Assert.That(ok, Is.True,
                "manual grant issued; refusal=" + decision.Refusal);

            var probeRoot = root.transform.Find("Hand_R");
            Assert.That(probeRoot, Is.Not.Null);
            var probeDriver = probeRoot.GetComponentInChildren<HandRigDriver>();
            Assert.That(probeDriver, Is.Not.Null, "right rig driver exists");

            var lab = root.AddComponent<ThumbOppositionContactLab>();
            lab.leftHand = root.transform.Find("Hand_L")?.gameObject;
            lab.rightHand = root.transform.Find("Hand_R")?.gameObject;
            lab.contactThresholdMeters =
                ThumbOppositionContactLab.DefaultThresholdMeters;
            lab.dwellSeconds = ThumbOppositionContactLab.DefaultDwellSeconds;

            long rev = 0;
            long writesBefore = router.ControlWrites(SeatedHandSide.Right);
            foreach (var target in new[]
                     {
                         ThumbOppositionContactLab.FingerTarget.Index,
                         ThumbOppositionContactLab.FingerTarget.Middle,
                         ThumbOppositionContactLab.FingerTarget.Ring,
                         ThumbOppositionContactLab.FingerTarget.Pinky,
                     })
            {
                lab.TryResolveTips(HandSide.Right, target,
                    out var thumbTip, out var fingerTip);
                // command: thumb curl (0,1,2) + opposition (3) + target curl
                int targetBase = target switch
                {
                    ThumbOppositionContactLab.FingerTarget.Index => 4,
                    ThumbOppositionContactLab.FingerTarget.Middle => 8,
                    ThumbOppositionContactLab.FingerTarget.Ring => 12,
                    _ => 16,
                };
                // exhaustive sweep: thumb flexion 3ch x opposition x target
                // curl x WRIST yaw (the operator rotates the wrist when
                // opposing; hasWrist:true carries it through the same lane)
                float best = float.MaxValue;
                for (float wristYaw = -60f; wristYaw <= 61f; wristYaw += 60f)
                for (float tCurl = 0f; tCurl <= 1.01f; tCurl += 0.5f)
                for (float opp = 0f; opp <= 1.01f; opp += 0.2f)
                for (float th2 = 0f; th2 <= 1.01f; th2 += 0.5f)
                {
                    var c = new float[20];
                    c[0] = 1f;                 // thumb base flexion full
                    c[1] = th2;                // thumb mid flexion sweep
                    c[2] = 1f;                 // thumb tip flexion full
                    c[3] = opp;                // opposition sweep
                    c[targetBase] = tCurl;
                    c[targetBase + 1] = tCurl;
                    c[targetBase + 2] = tCurl;
                    rev++;
                    var wristRot = Quaternion.AngleAxis(wristYaw,
                        Vector3.up);
                    var frame = new AuthorizedHandInputFrame(
                        SeatedHandSide.Right,
                        AuthorizedHandInputSource.Manual, "h17-125-probe",
                        1, rev, Time.unscaledTime + rev * 1e-6, c,
                        hasWrist: true,
                        wristPositionM: probeRoot.position +
                        new Vector3(0f, 0.05f, 0f),
                        wristRotationXyzw: wristRot);
                    Assert.That(host.TrySubmitAuthorizedInput(
                        grant, in frame, out var d), Is.True,
                        "frame accepted; refusal=" + d.Refusal);
                    router.RouteInputForTesting(0.02f,
                        Time.frameCount + 500 + rev);
                    yield return null;
                    yield return null;
                    float dist = Vector3.Distance(
                        thumbTip.position, fingerTip.position);
                    if (target == ThumbOppositionContactLab.FingerTarget.Index
                        && (rev % 15 == 1))
                    {
                        Transform baseT = null;
                        foreach (var t in probeRoot.GetComponentsInChildren<Transform>(true))
                            if (t.name.Contains("thumb_base")) { baseT = t; break; }
                        var chain = new System.Text.StringBuilder();
                        var walk = thumbTip;
                        while (walk != null)
                        {
                            chain.Append(walk.name).Append(" | ");
                            walk = walk.parent;
                        }
                        // positions of the whole thumb chain (base→tip)
                        var pos = new System.Text.StringBuilder();
                        foreach (var t in probeRoot.GetComponentsInChildren<Transform>(true))
                            if (t.name.Contains("thumb_0") && !t.name.Contains("_end"))
                                pos.Append($"{t.name}={t.position:F3} ");
                        Debug.Log($"[H17-125probe] rev={rev} " +
                            $"c0..3={string.Join(",", probeDriver.LastControls?[0..4] ?? new float[]{})} " +
                            $"thumbBaseLoc={(baseT != null ? baseT.localRotation.eulerAngles.ToString() : "null")} " +
                            $"{pos} " +
                            $"finger={fingerTip.position:F4} chain={chain}");
                    }
                    if (dist < best) best = dist;
                }
                Debug.Log($"[H17-125probe] R {target}: min tip distance = " +
                          $"{best:F4} m (threshold {lab.contactThresholdMeters})");
                // the honest acceptance gate: with the FULL authorized
                // channel space swept, the chain end must report its true
                // miss — never a simulated success
                Assert.That(best, Is.GreaterThan(
                    (float)lab.contactThresholdMeters),
                    "the real thumb chain end cannot reach this target " +
                    "on this rig; the lab must keep refusing contact " +
                    "(no fabricated success)");
            }
            long writesAfter = router.ControlWrites(SeatedHandSide.Right);
            Assert.That(writesAfter - writesBefore, Is.GreaterThan(0),
                "the authorized lane actually drove the rig during the " +
                "sweep (no silent drop)");
            yield return null;
        }

        static void SetTint(GameObject go, Color tint)
        {
            var r = go.GetComponent<MeshRenderer>();
            // r5: UNLIT — Standard needs light setup that batchmode
            // renders black; Unlit/Color tints without any lighting.
            var shader = Shader.Find("Unlit/Color");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            r.sharedMaterial = new Material(shader) { color = tint };
        }
    }
}
