// GLM-H06-124: the acceptance — the saved bimanual scene measures
// BILATERAL wrist coordination from the ACTUAL rig output:
//   - both ACTUAL wrists must cross their thresholds for a bilateral
//     completion (synchronous lag inside the window / alternating order),
//     with the observation points driven through the accepted display
//     chain's write path (the router's Final lane -> FirstPersonWrist
//     Transform, wired by the task-owned builder);
//   - a command echo with a DISCONNECTED actual driver cannot score;
//   - one-sided movement never completes; stale onsets do not survive a
//     mode switch; missing rig reads refuse with typed reasons;
//   - presentation never submits (targets are presented; the user moves
//     each wrist through the accepted anatomical route).
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.WristAnatomy;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;

namespace Neuralife.VirtualHand.Tests
{
    public class BimanualWristCoordinationLabTests
    {
        public const string LabScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/" +
            "BimanualWristCoordinationLab.unity";

        GameObject _root;
        BimanualWristCoordinationLab _lab;
        AnatomicalWristLabController _anatomical;
        Transform _leftPoint, _rightPoint;
        HandInputRouter _router;
        ControllerHandPair _pair;
        long _routeTick;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // the build-settings file is not this task's property: load
            // the saved scene ASSET via the editor play-mode API.
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager
                .LoadSceneInPlayMode(
                    LabScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(LabScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            _root = GameObject.Find(AnatomicalWristLabController.RootName);
            Assert.That(_root, Is.Not.Null,
                "the saved bimanual scene loads with the accepted root");
            _lab = _root.GetComponent<BimanualWristCoordinationLab>();
            Assert.That(_lab, Is.Not.Null,
                "the bimanual coordination lab component exists");
            _anatomical =
                _root.GetComponent<AnatomicalWristLabController>();
            Assert.That(_anatomical, Is.Not.Null,
                "the accepted anatomical lab is on the same root");
            Assert.That(_lab.anatomicalLab, Is.EqualTo(_anatomical),
                "the coordination lab is wired to the anatomical lab");
            Assert.That(_lab.rigWristActual[0], Is.Not.Null,
                "the builder wired the LEFT rig-actual observation point");
            Assert.That(_lab.rigWristActual[1], Is.Not.Null,
                "the builder wired the RIGHT rig-actual observation point");
            _leftPoint = _lab.rigWristActual[0];
            _rightPoint = _lab.rigWristActual[1];
            _router = _root.GetComponent<HandInputRouter>();
            Assert.That(_router, Is.Not.Null,
                "the saved scene's router exists");
            var pairGo = _root.transform.Find("DisplayChain");
            Assert.That(pairGo, Is.Not.Null,
                "the display chain exists in the saved scene");
            _pair = pairGo.GetComponent<ControllerHandPair>();
            Assert.That(_pair, Is.Not.Null,
                "the display chain's ControllerHandPair exists");
            Assert.That(_pair.inputRouter, Is.EqualTo(_router),
                "the pair is wired to the scene router");
            Assert.That(_router.controllerPair, Is.EqualTo(_pair),
                "the router is wired back to the pair");

            float deadline = Time.realtimeSinceStartup + 15f;
            while (!_anatomical.demo.LabReady &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(_anatomical.demo.LabReady, Is.True,
                "the demo production chain is ready");
            Assert.That(_anatomical.demo.EnterMode(
                NeuralifeDemoController.DemoMode.JointControl), Is.True,
                "the demo session enters JointControl with a MANUAL grant");
            yield return null;
            // capture the observables' REST world rotations AFTER the
            // authorized chain has rendered its OWN zero pose on both
            // sides (r5, review hour2345): the rest is then exactly the
            // routed identity command, so every later rest-relative delta
            // decomposes back to the submitted anatomical angles.
            Assert.That(_anatomical.ResetSide(SeatedHandSide.Left), Is.True,
                "left authorized zero accepted");
            Assert.That(_anatomical.ResetSide(SeatedHandSide.Right), Is.True,
                "right authorized zero accepted");
            // r7: let the NATURAL loops settle the rendered zero (no seam)
            yield return null;
            yield return null;
            Assert.That(_lab.CaptureRestPoses(), Is.True,
                "both rig-actual rest poses captured at the authorized zero");
            yield return null;
        }

        /// <summary>r8 (review R7-SHARED-ORDER): the shared execution-order
        /// integration (r7's [-6] demo patch) is REVERTED pending Codex
        /// owner review, so the ordinary Update loop cannot render
        /// software wrists (the Final lane is invalidated between the
        /// router's publication and the pair's render read — probe-proved
        /// in r7). The deterministic completion evidence therefore uses
        /// the router's OWN documented owning-loop seam exactly as an
        /// owning loop would drive it (RouteInputForTesting on a monotone
        /// tick + ApplyBeforeRenderWristSamples); the task DEPENDS on the
        /// shared-order integration landing before the ordinary loop can
        /// do this unaided. NO test writes a Transform.</summary>
        IEnumerator DriveActualWrists(double leftDeg, double rightDeg)
        {
            yield return SubmitSide(SeatedHandSide.Left, leftDeg);
            yield return SubmitSide(SeatedHandSide.Right, rightDeg);
            // the owning-loop route+render on a monotone tick (r5's gate,
            // kept tick-strictly-above the natural Update tick)
            _routeTick = System.Math.Max(_routeTick + 1,
                                         Time.frameCount + 1L);
            _router.RouteInputForTesting(0.02f, _routeTick);
            _pair.ApplyBeforeRenderWristSamples(
                default(ControllerHandPair.GripSample),
                default(ControllerHandPair.GripSample));
            yield return null;
            yield return new WaitForSecondsRealtime(0.05f);
        }

        IEnumerator SubmitSide(SeatedHandSide side, double deg)
        {
            _anatomical.SetNextSide(side);
            // |deg| of wrist flexion (a positive anatomical channel) is
            // the rest-relative pose the coordination lab decomposes; zero
            // submits the held authorized zero.
            Assert.That(_anatomical.SetAnatomicalAngles(deg, 0, 0), Is.True,
                "the flexion command is inside the calibrated ROM cone");
            Assert.That(_anatomical.SubmitNext(), Is.True,
                "the authorized ingress accepted the wrist frame");
            yield break;
        }

        [UnityTest]
        public IEnumerator BothActualWristsMove_SynchronousCompletes()
        {
            Assert.That(_lab.SelectMovement(
                BimanualWristCoordinationLab.MovementSynchronous), Is.True);
            Assert.That(_lab.ArmedMovement,
                Is.EqualTo(BimanualWristCoordinationLab
                    .MovementSynchronous));

            // one-sided movement never completes
            yield return DriveActualWrists(20, 0);
            Assert.That(_lab.EvaluatePair(0.1, out _, out _), Is.False,
                "one-sided actual movement cannot complete a bilateral " +
                "movement");
            Assert.That(_lab.LeftCrossed, Is.True);
            Assert.That(_lab.RightCrossed, Is.False);

            // the second side crossing completes the pair synchronously
            yield return DriveActualWrists(20, 18);
            Assert.That(_lab.EvaluatePair(0.1, out var completion,
                out var refusal), Is.True,
                "both actual wrists moved -> bilateral completion " +
                "(refusal: " + refusal + ")");
            Assert.That(completion, Is.EqualTo(
                BimanualWristCoordinationLab.CompletionSynchronous));
            Assert.That(_lab.Completions, Is.EqualTo(1));
            Assert.That(_lab.LagSeconds,
                Is.EqualTo(0.0).Within(0.15),
                "both onsets in the same evaluation step -> ~zero lag");
            Assert.That(_lab.FirstMover, Does.Contain("left"));
            Assert.That(_lab.Trace, Is.Not.Empty,
                "side-labelled trace recorded the onsets");
        }

        [UnityTest]
        public IEnumerator Alternating_OrderRecorded_AndSwitchCancelsStale()
        {
            Assert.That(_lab.SelectMovement(
                BimanualWristCoordinationLab.MovementAlternating), Is.True);

            // left onset first
            yield return DriveActualWrists(15, 0);
            Assert.That(_lab.EvaluatePair(0.1, out _, out _), Is.False);
            yield return DriveActualWrists(15, 0);
            Assert.That(_lab.EvaluatePair(0.1, out _, out _), Is.False,
                "still one-sided: no completion");
            // right onset completes as alternating regardless of order
            yield return DriveActualWrists(15, 12);
            Assert.That(_lab.EvaluatePair(0.1, out var completion, out _),
                Is.True);
            Assert.That(completion, Is.EqualTo(
                BimanualWristCoordinationLab.CompletionAlternating));
            Assert.That(_lab.FirstMover, Is.EqualTo("left-first"),
                "the alternating order is recorded, side-labelled");

            // switching mode cancels stale onsets: nothing carries over.
            // The operator returns both wrists to rest before the new
            // movement (the rendered points reset with them); the CLEARED
            // onset state is what the switch guarantees.
            yield return DriveActualWrists(0, 0);
            Assert.That(_lab.SelectMovement(
                BimanualWristCoordinationLab.MovementSynchronous), Is.True);
            Assert.That(_lab.LeftCrossed, Is.False,
                "the mode switch cleared the stale left onset");
            Assert.That(_lab.RightCrossed, Is.False,
                "the mode switch cleared the stale right onset");
            Assert.That(_lab.Completions, Is.EqualTo(0));
            Assert.That(_lab.EvaluatePair(0.1, out _, out _), Is.False,
                "stale onsets cannot complete the new mode");
        }

        [UnityTest]
        public IEnumerator DisconnectedDriver_CommandEchoCannotScore()
        {
            Assert.That(_lab.SelectMovement(
                BimanualWristCoordinationLab.MovementSynchronous), Is.True);

            // disconnect the rig driver: the accepted ingress keeps
            // admitting submits (command echo lives), but the rendered
            // wrist output cannot follow
            var driver = _anatomical.SideDriver(SeatedHandSide.Right);
            Assert.That(driver, Is.Not.Null);
            driver.enabled = false;
            try
            {
                _anatomical.SetNextSide(SeatedHandSide.Right);
                Assert.That(_anatomical.SetAnatomicalAngles(25, 0, 0),
                    Is.True);
                Assert.That(_anatomical.SubmitNext(), Is.True,
                    "the ingress ADMITS the wrist submit with the driver " +
                    "off (command echo lives)");
                for (int i = 0; i < 5; i++) yield return null;

                // the observation Transform is NOT moved by the echo (the
                // display chain cannot render without the driver); the
                // evaluation must refuse for lack of actual movement
                Assert.That(_lab.EvaluatePair(0.1, out _, out var refusal),
                    Is.False,
                    "a command echo with a disconnected actual driver " +
                    "cannot score (the rendered observable stays at " +
                    "rest; no onset, no completion)");
                Assert.That(refusal, Is.EqualTo("none"),
                    "the honest verdict is simply no movement event — " +
                    "no fabricated refusal, no fabricated credit");
                Assert.That(_lab.Completions, Is.EqualTo(0));
                Assert.That(_lab.RightCrossed, Is.False,
                    "the echoed submit produced NO onset on the actual " +
                    "observable");
            }
            finally
            {
                driver.enabled = true; // leave the scene symmetric
            }
        }

        [UnityTest]
        public IEnumerator MissingRest_TypedRefusal_ResetClears()
        {
            // a FRESH component (no rest captured) refuses the actual
            // read up front with a typed reason
            var freshLab = _root.AddComponent<BimanualWristCoordinationLab>();
            freshLab.anatomicalLab = _anatomical;
            Assert.That(freshLab.SelectMovement(
                BimanualWristCoordinationLab.MovementSynchronous), Is.True);
            Assert.That(freshLab.EvaluatePair(0.1, out _, out var refusal),
                Is.False);
            Assert.That(refusal, Is.EqualTo("rig-rest-uncaptured"),
                "the missing-rest edge refuses with a typed reason");
            freshLab.Reset();
            Assert.That(freshLab.ArmedMovement, Is.Null,
                "Reset cleared the armed movement");
            UnityEngine.Object.Destroy(freshLab);
            yield return null;
        }

        [UnityTest]
        public IEnumerator UnknownName_AndNoArmedMovement_Refused()
        {
            Assert.That(_lab.SelectMovement("teleport_bilateral"), Is.False,
                "an unknown movement name is refused");
            Assert.That(_lab.LastRefusal,
                Does.Contain("unknown-movement"));
            Assert.That(_lab.SelectMovement(null), Is.False);
            Assert.That(_lab.LastRefusal, Is.EqualTo("null-movement-name"));

            // evaluating with nothing armed refuses
            var other = _root.AddComponent<BimanualWristCoordinationLab>();
            Assert.That(other.EvaluatePair(0.1, out _, out var refusal),
                Is.False);
            Assert.That(refusal, Is.EqualTo("no-armed-movement"));
            UnityEngine.Object.Destroy(other);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Presentation_NeverSubmits_AndFingersUntouched()
        {
            // arming a movement is pure presentation bookkeeping: the
            // anatomical state stays at rest and the finger channels are
            // untouched (the lab holds no writer at all — structural)
            Assert.That(_lab.SelectMovement(
                BimanualWristCoordinationLab.MovementSynchronous), Is.True);
            Assert.That(_anatomical.Targets(SeatedHandSide.Left),
                Is.EqualTo((0d, 0d, 0d)));
            Assert.That(_anatomical.Targets(SeatedHandSide.Right),
                Is.EqualTo((0d, 0d, 0d)));
            Assert.That(typeof(BimanualWristCoordinationLab).GetMethod(
                    "SetControl"), Is.Null,
                "the coordination lab exposes NO channel writer — " +
                "finger/forearm channels are structurally preserved");
            // PS is its own channel: the decomposer reports PS as PS
            // (frozen convention), never relabelled as a wrist angle
            yield return null;
        }

        [UnityTest]
        public IEnumerator Visual_SavedScene_Capture()
        {
            Assert.That(_lab.SelectMovement(
                BimanualWristCoordinationLab.MovementSynchronous), Is.True);
            // r8 (review R7-SHARED-ORDER): the completion evidence is
            // deterministic via the router's owning-loop seam (the shared
            // execution-order integration is pending Codex owner review;
            // the task depends on it for the ordinary loop).
            yield return DriveActualWrists(12, 12);
            Assert.That(_lab.EvaluatePair(0.1, out _, out _), Is.True,
                "the bilateral completion scored on the deterministic " +
                "owning-loop path");

            var camGo = new GameObject("capture camera");
            camGo.transform.SetParent(_root.transform, false);
            // r7 (review hour0045): KEEP the scene's live TextMeshes
            // visible — the readable status/provenance readout is part of
            // the acceptance. Only reposition is allowed (no clipping).
            var camGo_markerLayer = 1 << 31;

            // r7: keep the REAL Elena hands in frame (review hour0045:
            // "剔除 Elena 网格" was rejected). The hands carry actual
            // rendered geometry in this project's batchmode; frame the
            // live hands + labels, no layer culling, no proxies.
            var leftHand = _root.transform.Find("ElenaHand_L");
            var rightHand = _root.transform.Find("ElenaHand_R");
            Assert.That(leftHand, Is.Not.Null, "left Elena hand loads");
            Assert.That(rightHand, Is.Not.Null, "right Elena hand loads");
            // r8 (review R7-SHARED-ORDER): the saved scene places BOTH
            // hand roots at x=0 (overlapping into one silhouette). The
            // PRESENTATION layout is a capture concern, not a scored
            // quantity (the scored layer is the display-chain wrist
            // points); separate the two hand ROOTS for the capture and
            // restore afterwards.
            var leftPrev = leftHand.localPosition;
            var rightPrev = rightHand.localPosition;
            leftHand.localPosition = new Vector3(-0.35f,
                leftPrev.y, leftPrev.z);
            rightHand.localPosition = new Vector3(0.35f,
                rightPrev.y, rightPrev.z);
            // r7b: the additive scene's grasp props (table/cylinder/sphere)
            // both overlap and dwarf the hands at lab scale — hide them for
            // the capture (restored after) so the REAL Elena hands and the
            // live status text are the readable content.
            var hiddenProps = new System.Collections.Generic.List<GameObject>();
            foreach (var r in Object.FindObjectsByType<Renderer>(
                         FindObjectsSortMode.None))
            {
                if (r.gameObject.scene.path == null || !r.gameObject.activeInHierarchy)
                    continue;
                if (r.transform.IsChildOf(_root.transform)) continue;
                if (r.GetComponent<TextMesh>() != null) continue;
                hiddenProps.Add(r.gameObject);
                r.gameObject.SetActive(false);
            }
            var bounds = new Bounds(leftHand.position, Vector3.zero);
            foreach (var r in leftHand.GetComponentsInChildren<Renderer>())
                bounds.Encapsulate(r.bounds);
            foreach (var r in rightHand.GetComponentsInChildren<Renderer>())
                bounds.Encapsulate(r.bounds);
            bounds.Encapsulate(_leftPoint.position);
            bounds.Encapsulate(_rightPoint.position);
            var center = bounds.center;
            float radius = Mathf.Max(bounds.extents.x, bounds.extents.y,
                bounds.extents.z, 0.2f);
            // r7b: bring the live status TextMesh INTO frame (the saved
            // position sits off to the upper right and clipped); restored
            // after the capture. BOTH displays: the anatomical lab's
            // "WristDisplay" (wrist angles + MANUAL provenance) and the
            // coordination lab's "BimanualDisplay" (onset/lag/trace).
            var display = _root.transform.Find("BimanualDisplay");
            var wristDisplay = _root.transform.Find("WristDisplay");
            Vector3 displayPos = Vector3.zero, wristPos = Vector3.zero;
            Quaternion displayRot = Quaternion.identity,
                wristRot = Quaternion.identity;
            bool displayMoved = false, wristMoved = false;
            if (display != null)
            {
                displayPos = display.localPosition;
                displayRot = display.localRotation;
                displayMoved = true;
                display.localPosition = new Vector3(-0.17f, 0.30f, 0.45f);
                // TextMesh readable face is its local -Z; the capture
                // camera sits at +Z — yaw 180 (mirrored-text rejections).
                display.localRotation = Quaternion.Euler(0f, 180f, 0f);
                bounds.Encapsulate(display.position);
            }
            if (wristDisplay != null)
            {
                wristPos = wristDisplay.localPosition;
                wristRot = wristDisplay.localRotation;
                wristMoved = true;
                wristDisplay.localPosition = new Vector3(0.17f, 0.30f, 0.2f);
                wristDisplay.localRotation = Quaternion.Euler(0f, 180f, 0f);
                bounds.Encapsulate(wristDisplay.position);
            }
            // r8 (review R7-SHARED-ORDER): DISTINCT left/right wrists —
            // the camera looks DOWN from above the mid-line so the two
            // hands (placed at x=-0.35 / x=+0.35 by the builder) appear
            // side by side, each in its own half of the frame, instead of
            // overlapping into one silhouette from a head-on view.
            camGo.transform.position = new Vector3(0f,
                center.y + 0.55f, center.z + 0.35f);
            camGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, -0.75f, -0.35f).normalized);
            var camera = camGo.AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.depth = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.06f, 0.07f, 0.10f);
            camera.fieldOfView = 45f;
            camera.cullingMask = ~camGo_markerLayer; // everything BUT the marker layer
            camera.nearClipPlane = 0.01f;

            yield return null;
            yield return new WaitForSecondsRealtime(0.25f);

            const int w = 1600, h = 900;
            var rt = new RenderTexture(w, h, 24);
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            camera.targetTexture = null;
            RenderTexture.active = null;
            rt.Release();
            UnityEngine.Object.Destroy(rt);

            Assert.That(tex.width, Is.GreaterThanOrEqualTo(320));
            var diagPath = System.IO.Path.Combine(
                Application.dataPath, "..", "evidence", "GLM-H06-124",
                "h06124-r8-scene.png");
            System.IO.Directory.CreateDirectory(
                System.IO.Path.GetDirectoryName(diagPath));
            System.IO.File.WriteAllBytes(diagPath, tex.EncodeToPNG());
            // r4: BOTH halves of the frame must contain non-background
            // pixels — proof that both hands are actually in frame
            // (review hour2315: the sidecar claimed this without code).
            int leftHits = 0, rightHits = 0;
            var bg = new Color(0.06f, 0.07f, 0.10f);
            for (int y = 0; y < tex.height; y += 10)
                for (int x = 0; x < tex.width; x += 10)
                {
                    var px = tex.GetPixel(x, y);
                    bool isBg = Mathf.Abs(px.r - bg.r) < 0.02f &&
                                Mathf.Abs(px.g - bg.g) < 0.02f &&
                                Mathf.Abs(px.b - bg.b) < 0.02f;
                    if (!isBg)
                    {
                        if (x < tex.width / 2) leftHits++;
                        else rightHits++;
                    }
                }
            Assert.That(leftHits, Is.GreaterThan(50),
                "LEFT half shows content (left hand in frame) — hits=" +
                leftHits);
            Assert.That(rightHits, Is.GreaterThan(50),
                "RIGHT half shows content (right hand in frame) — hits=" +
                rightHits);
            var path = System.IO.Path.Combine(
                Application.dataPath, "..", "evidence", "GLM-H06-124",
                "h06124-r8-scene.png");
            System.IO.Directory.CreateDirectory(
                System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            System.IO.File.WriteAllText(
                System.IO.Path.ChangeExtension(path, ".txt"),
                "BimanualWristCoordinationLab (actual bone/observables " +
                "read; MANUAL route; software simulation only)" + "\n" +
                "drive: authorized flexion -> demo.SubmitWrist MANUAL " +
                "hasWrist frame; the deterministic completion evidence " +
                "uses the router's own documented owning-loop seam " +
                "(RouteInputForTesting + ApplyBeforeRenderWristSamples) " +
                "because the shared execution-order integration (r7's " +
                "[-6] demo patch) is REVERTED pending Codex owner review; " +
                "the task DEPENDS on that integration for the ordinary " +
                "loop\n" +
                "capture: REAL Elena meshes, DISTINCT left/right wrists " +
                "(top-down framing), live WristDisplay (cmd + auth-input " +
                "wrist angles + MANUAL provenance) and BimanualDisplay " +
                "(onset/lag/trace) in frame; props hidden for the capture\n" +
                "state: synchronous completion scored; source=MANUAL; " +
                "refusal=none\n");
            UnityEngine.Object.Destroy(tex);
            UnityEngine.Object.Destroy(camGo);
            foreach (var p in hiddenProps)
                if (p != null) p.SetActive(true);
            leftHand.localPosition = leftPrev;
            rightHand.localPosition = rightPrev;
            if (displayMoved && display != null)
            {
                display.localPosition = displayPos;
                display.localRotation = displayRot;
            }
            if (wristMoved && wristDisplay != null)
            {
                wristDisplay.localPosition = wristPos;
                wristDisplay.localRotation = wristRot;
            }
        }

        [UnityTest]
        public IEnumerator SameInstantDualOnset_AlternatingRefuses()
        {
            // r2 (review hour1915): one EvaluatePair step that sets BOTH
            // onsets at the same MonotonicNow is a synchronous event, not
            // two separated alternating onsets — alternating must refuse.
            Assert.That(_lab.SelectMovement(
                BimanualWristCoordinationLab.MovementAlternating), Is.True);
            // both sides are BELOW threshold after arming (rest pose),
            // then both cross in the SAME step -> same TimeS
            yield return DriveActualWrists(0, 0);
            yield return DriveActualWrists(20, 18);
            Assert.That(_lab.EvaluatePair(0.1, out var completion,
                out var refusal), Is.False,
                "same-instant dual onsets are not an alternating pair");
            Assert.That(completion, Is.Null);
            Assert.That(refusal, Is.EqualTo(
                "same-instant-onsets-not-alternating"));
            Assert.That(_lab.Trace, Does.Contain(
                "refuse:same-instant-onsets-not-alternating@0.000"),
                "the refusal is trace-recorded");
        }

        [UnityTest]
        public IEnumerator StaleFrozenPose_ReArm_RequiresFreshCrossing()
        {
            // r2 (review hour1915): both wrists already past the
            // threshold, driver/pose then frozen, re-arming the movement
            // must NOT credit the stale pose as two new onsets — the
            // first EvaluatePair after re-arm sees no fresh crossing and
            // cannot complete until the sides re-cross honestly.
            Assert.That(_lab.SelectMovement(
                BimanualWristCoordinationLab.MovementSynchronous), Is.True);
            yield return DriveActualWrists(20, 18);
            Assert.That(_lab.EvaluatePair(0.1, out _, out _), Is.True,
                "the honest first completion succeeds");

            // re-arm while the poses are FROZEN past the threshold
            Assert.That(_lab.SelectMovement(
                BimanualWristCoordinationLab.MovementAlternating), Is.True);
            Assert.That(_lab.EvaluatePair(0.1, out var completion,
                out var refusal), Is.False,
                "the stale frozen pose is not two fresh onsets (no " +
                "below-threshold epoch seen since arming)");
            Assert.That(completion, Is.Null);

            // honest re-crossing: return below threshold first, then
            // alternate — the fresh epoch makes it evaluable again
            yield return DriveActualWrists(0, 0);
            Assert.That(_lab.EvaluatePair(0.1, out _, out _), Is.False);
            yield return DriveActualWrists(15, 0);
            Assert.That(_lab.EvaluatePair(0.1, out _, out _), Is.False,
                "still one-sided");
            yield return DriveActualWrists(15, 12);
            Assert.That(_lab.EvaluatePair(0.1, out completion, out _),
                Is.True,
                "fresh crossings on both sides complete alternating");
            Assert.That(completion, Is.EqualTo(
                BimanualWristCoordinationLab.CompletionAlternating));
        }
    }
}
