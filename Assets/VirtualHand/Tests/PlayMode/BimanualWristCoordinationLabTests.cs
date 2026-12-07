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
            RouteAndRender();
            yield return null;
            Assert.That(_lab.CaptureRestPoses(), Is.True,
                "both rig-actual rest poses captured at the authorized zero");
            yield return null;
        }

        /// <summary>r5: the demo's per-frame held stream invalidates the
        /// Final lane on EVERY accepted frame ("the sole rig write occurs
        /// on the next router tick"), so the pair's natural Update phase
        /// can never see a software wrist pose. Drive the ACCEPTED seams
        /// deterministically instead — route (publish the Final lane on a
        /// synthetic monotone tick) then render (write the
        /// FirstPersonWrist transforms) — exactly the owning-loop order
        /// the production BeforeRender phase performs.</summary>
        void RouteAndRender()
        {
            // the tick must stay STRICTLY ABOVE the router's natural
            // Update tick (Time.frameCount), or the natural route loop
            // advances _lastRouteTick past the synthetic tick and every
            // subsequent RouteInputForTesting becomes a no-op.
            _routeTick = System.Math.Max(_routeTick + 1,
                                         Time.frameCount + 1L);
            _router.RouteInputForTesting(0.02f, _routeTick);
            _pair.ApplyBeforeRenderWristSamples(
                default(ControllerHandPair.GripSample),
                default(ControllerHandPair.GripSample));
        }

        /// <summary>r5 (review hour2345): drives BOTH wrists through the
        /// AUTHORIZED input chain — no test writes a Transform. Each side's
        /// rest-relative yaw is translated to an anatomical flexion
        /// command submitted by the accepted lab ingress (mapper ROM cone
        /// -> demo.SubmitWrist MANUAL frame with hasWrist:true -> router
        /// tick publishes the Final lane -> ControllerHandPair.
        /// RenderMeasured -> FirstPersonWrist writes the observation
        /// point). The lab then measures the TRANSFORMS the chain moved.
        /// Returns the observed anatomical readings so callers can assert
        /// the chain actually rendered the command.</summary>
        IEnumerator DriveActualWrists(double leftDeg, double rightDeg)
        {
            yield return SubmitSide(SeatedHandSide.Left, leftDeg);
            yield return SubmitSide(SeatedHandSide.Right, rightDeg);
            // let the demo's held stream + natural renders happen first
            yield return null;
            yield return new WaitForSecondsRealtime(0.05f);
            // publish the Final lane + render the wrists LAST, with no
            // yields after: the caller's EvaluatePair then reads the
            // transforms in the SAME resumption, before the demo's next
            // held-stream frame can invalidate the lane again.
            RouteAndRender();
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

        /// <summary>r5: a small UNLIT palm block + fingertip sphere + a
        /// side-labelled tag, parented to the chain-driven observation
        /// point. Batchmode-safe (no skinned-mesh rasterization).</summary>
        GameObject MakeHandProxy(SeatedHandSide side, Transform point,
            Color tint)
        {
            var go = new GameObject(side + "Proxy");
            go.transform.SetParent(point, false);
            go.transform.localPosition = Vector3.zero;
            // the observation point is the WRIST: the palm extends +Z
            var palm = GameObject.CreatePrimitive(PrimitiveType.Cube);
            palm.name = "palm";
            palm.transform.SetParent(go.transform, false);
            palm.transform.localScale = new Vector3(0.06f, 0.016f, 0.08f);
            palm.transform.localPosition = new Vector3(0f, 0f, 0.05f);
            // five fingertip bumps = a HAND, not a generic block
            for (int i = 0; i < 5; i++)
            {
                var tip = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                tip.name = "finger" + i;
                tip.transform.SetParent(go.transform, false);
                tip.transform.localScale = new Vector3(0.009f, 0.009f,
                    0.022f);
                tip.transform.localPosition = new Vector3(
                    -0.024f + i * 0.012f, 0f, 0.095f);
            }
            var tag = new GameObject("tag").AddComponent<TextMesh>();
            tag.transform.SetParent(go.transform, false);
            tag.transform.localPosition = new Vector3(0f, 0.05f, 0f);
            tag.text = side == SeatedHandSide.Left ? "L" : "R";
            tag.fontSize = 48;
            tag.characterSize = 0.004f;
            tag.anchor = TextAnchor.MiddleCenter;
            tag.color = tint;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                r.sharedMaterial = new Material(Shader.Find(
                    "Unlit/Color")) { color = tint };
            }
            // the tag TextMesh renders with its own font material
            var tm = go.GetComponentInChildren<TextMesh>();
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            tm.font = font;
            tm.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            // the capture camera culls everything except layer 31
            foreach (var c in go.GetComponentsInChildren<Transform>(true))
                c.gameObject.layer = 31;
            return go;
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
            yield return DriveActualWrists(12, 12);
            Assert.That(_lab.EvaluatePair(0.1, out _, out _), Is.True,
                "the bilateral completion scored for the capture");

            var camGo = new GameObject("capture camera");
            camGo.transform.SetParent(_root.transform, false);
            // the lab status TextMeshes are huge at this framing — hide
            // them FIRST (restored after) so no clipped text
            var texts = _root.GetComponentsInChildren<TextMesh>(true);
            var hidden = new System.Collections.Generic.List<TextMesh>();
            foreach (var t in texts)
            {
                if (t.gameObject.activeSelf)
                {
                    t.gameObject.SetActive(false);
                    hidden.Add(t);
                }
            }
            // r5 (review hour2345): Elena's GLB skinned meshes do not
            // rasterize under batchmode, so the capture parents small
            // UNLIT proxy markers to the two chain-driven observation
            // transforms (the H17-125 accepted pattern) — the pose each
            // marker shows is the pose the authorized chain wrote.
            // (review hour2315's computed-bounds framing of the raw
            // renderers only ever framed the grasp props.)
            var leftMark = MakeHandProxy(SeatedHandSide.Left, _leftPoint,
                new Color(0.2f, 0.95f, 0.3f));
            var rightMark = MakeHandProxy(SeatedHandSide.Right,
                _rightPoint, new Color(0.1f, 0.85f, 1f));

            // frame the TWO CHAIN-DRIVEN points: cull everything EXCEPT
            // the proxy layer (31) — the grasp props (table/ghosts) share
            // the wrist area and would dwarf the markers otherwise.
            var mid = (_leftPoint.position + _rightPoint.position) * 0.5f;
            camGo.transform.position = mid + new Vector3(0f, 0.02f, 0.30f);
            camGo.transform.rotation = Quaternion.LookRotation(
                mid - camGo.transform.position);
            var camera = camGo.AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.depth = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.06f, 0.07f, 0.10f);
            camera.fieldOfView = 55f;
            camera.cullingMask = 1 << 31;
            // default near plane is 0.3 m — the markers sit AT the camera
            // distance, so pull the near plane in or they vanish.
            camera.nearClipPlane = 0.01f;

            yield return null;
            yield return new WaitForSecondsRealtime(0.25f);
            // re-publish + re-render right before the capture: the held
            // stream invalidates the Final lane every frame, so the pose
            // captured must be re-written by the chain in THIS frame.
            RouteAndRender();
            leftMark.transform.position = _leftPoint.position;
            rightMark.transform.position = _rightPoint.position;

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
                "h06124-r5-scene.png");
            System.IO.Directory.CreateDirectory(
                System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            System.IO.File.WriteAllText(
                System.IO.Path.ChangeExtension(path, ".txt"),
                "BimanualWristCoordinationLab (actual bone/observables " +
                "read; MANUAL route; software simulation only)" + "\n" +
                "drive: BOTH wrists submitted through the AUTHORIZED " +
                "ingress (anatomical flexion -> demo.SubmitWrist MANUAL " +
                "frame -> router Final lane -> FirstPersonWrist); the test " +
                "writes no Transform\n" +
                "markers: batchmode-safe UNLIT proxy hands parented to the " +
                "chain-driven wrist points (Elena GLB meshes do not " +
                "rasterize headlessly); scene props culled via layer mask; " +
                "each marker's pose = the authorized chain output\n" +
                "state: synchronous completion scored; status text hidden " +
                "for the capture (no clipping)\n");
            UnityEngine.Object.Destroy(tex);
            UnityEngine.Object.Destroy(camGo);
            foreach (var t in hidden)
                if (t != null) t.gameObject.SetActive(true);
            UnityEngine.Object.Destroy(leftMark);
            UnityEngine.Object.Destroy(rightMark);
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
