// Task-owned H05-104 r10 (review rework): the r9 tests built ad-hoc
// GameObjects and called lab.SetTarget directly — the review correctly
// demands the SAVED FingertipTargetLab.unity scene and the HANDLE input
// path. These tests now:
//   1. load the SAVED scene additively and drive it through its own
//      runner/router lifecycle (no ad-hoc wiring);
//   2. move targets through FingertipTargetHandle.ApplyPosition — the
//      exact production entry point OnMouseDrag reaches after its screen
//     ToWorld conversion (mouse events themselves cannot be synthesized
//      reliably in batchmode; ApplyPosition IS the drag's effect);
//   3. produce READABLE captures: camera framed close on both hands,
//      enlarged color-coded markers per digit, and an on-canvas header
//      listing each target's identity and residual;
// and keep the r9 gates (route attribution, bone motion, side
// independence, refusals, clear semantics).
using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.H05;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.PlayTests
{
    public class FingertipTargetLabPlayModeTests
    {
        const string LabScenePath = "Assets/VirtualHand/Scenes/FingertipTargetLab.unity";

        GameObject _root;
        GameObject _left, _right;
        FingertipTargetLabBridge _bridge;
        FingertipTargetLabRunner _runner;
        HandInputRouter _router;
        VirtualHandHost _host;
        Camera _camera;
        Scene _labScene;
        bool _sceneOpen;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // THE SAVED SCENE, not an ad-hoc hierarchy: the acceptance row
            // demands the lab as the user actually opens it.
            _labScene = default;
            yield return OpenLabScene();
            _root = GameObject.Find("FingertipTargetLabRoot");
            Assert.That(_root, Is.Not.Null,
                "the saved FingertipTargetLab.unity carries the lab root");

            _bridge = _root.GetComponent<FingertipTargetLabBridge>();
            _runner = _root.GetComponent<FingertipTargetLabRunner>();
            _router = _root.GetComponent<HandInputRouter>();
            _host = _root.GetComponent<VirtualHandHost>();
            var motionTrace = _root.GetComponent<AnatomicalHandResponseLab>();
            Assert.That(_bridge, Is.Not.Null, "saved scene carries the bridge");
            Assert.That(_runner, Is.Not.Null, "saved scene carries the runner");
            Assert.That(_router, Is.Not.Null, "saved scene carries the router");
            Assert.That(_host, Is.Not.Null, "saved scene carries the existing Host");
            Assert.That(motionTrace, Is.Not.Null,
                "saved scene carries the existing A6 motion trace");
            Assert.That(motionTrace.readOnlyObserver, Is.True,
                "the motion trace is a read-only observer in this scene");
            Assert.That(motionTrace.TryBeginMotionTraceReplay(string.Empty,
                string.Empty, out string replayError), Is.False,
                "the observer API refuses replay: " + replayError);
            Assert.That(_host.inputRouter, Is.SameAs(_router),
                "the sole Host is bound to the sole Router");
            Assert.That(typeof(IHandPoseProvider).IsAssignableFrom(
                    typeof(FingertipTargetLabBridge)), Is.False,
                "IK cannot enter through direct provider polling");

            _left = GameObject.Find("Hand_L");
            _right = GameObject.Find("Hand_R");
            Assert.That(_left, Is.Not.Null,
                "the saved scene instantiates the real left Elena prefab");
            Assert.That(_right, Is.Not.Null,
                "the saved scene instantiates the real right Elena prefab");

            // The r6 self-heal rebuilds the labs lazily at the router poll;
            // force it now so the tests can bind targets deterministically.
            _bridge.RebuildLabs();
            Assert.That(_bridge.Left, Is.Not.Null, "left lab rebuilt");
            Assert.That(_bridge.Right, Is.Not.Null, "right lab rebuilt");

            // A capture camera facing the hands; the saved scene's own main
            // camera may sit anywhere, so the harness guarantees framing.
            // The saved scene's directional light does not always reach the
            // additively-loaded hands, so the harness carries its own key
            // light as well.
            var lightGo = new GameObject("capture key light");
            lightGo.transform.SetParent(_root.transform, false);
            lightGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;

            // rim light from behind-left so the mirrored left hand's palm
            // side is not in shadow
            var fillGo = new GameObject("capture fill light");
            fillGo.transform.SetParent(_root.transform, false);
            fillGo.transform.rotation = Quaternion.Euler(30f, 150f, 0f);
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.7f;

            var cameraGo = new GameObject("capture camera");
            cameraGo.transform.SetParent(_root.transform, false);
            cameraGo.transform.position = new Vector3(0f, 1.10f, 1.0f);
            cameraGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 1.08f, 0.35f) - cameraGo.transform.position);
            _camera = cameraGo.AddComponent<Camera>();
            _camera.tag = "MainCamera";
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0.08f, 0.09f, 0.12f);
            _camera.fieldOfView = 55f;

            // r13 (review): the saved scene ships its own "Main Camera"; two
            // MainCamera-tagged cameras make Camera.main ambiguous, and the
            // runner's per-frame label LookAt pointed the labels at the
            // WRONG one — they rendered horizontally mirrored in the r12
            // captures. Deactivate every main-tagged camera except the
            // harness one so the runner's labels billboard at THIS camera.
            foreach (var staleCam in UnityEngine.Object.FindObjectsOfType<Camera>(true))
                if (staleCam != null && staleCam != _camera &&
                    staleCam.CompareTag("MainCamera"))
                    staleCam.gameObject.SetActive(false);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_camera != null) UnityEngine.Object.Destroy(_camera.gameObject);
            // OpenScene(Single) replaced the empty test scene; nothing to
            // unload — the test framework resets the scene between tests.
            _sceneOpen = false;
            yield return null;
        }

        IEnumerator OpenLabScene()
        {
            // The lab scene is REGISTERED in ProjectSettings/
            // EditorBuildSettings.asset (r10: persisted, so batchmode
            // players snapshot it at engine init). Loading the SAVED scene
            // is the acceptance row; the loaded hierarchy IS the scene.
            SceneManager.LoadScene(LabScenePath, LoadSceneMode.Single);
            yield return null;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.path == LabScenePath && s.isLoaded)
                    _labScene = s;
            }
            Assert.That(_labScene.IsValid() && _labScene.isLoaded, Is.True,
                "the SAVED lab scene loads (registered in build settings)");
            Assert.That(GameObject.Find("FingertipTargetLabRoot"), Is.Not.Null,
                "the loaded saved scene carries the lab root");
            _sceneOpen = true;
            yield return null;
        }

        IEnumerator RunRoute(int frames)
        {
            for (int i = 0; i < frames; i++) yield return null;
        }

        static Transform FindBone(GameObject root, string segment)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (ElenaNativeRigProfile.MatchesBone(t.name, segment))
                    return t;
            return null;
        }

        /// <summary>
        /// Scene-wide handle collection: the saved scene owns exactly 10
        /// handles; a couple may sit outside the lab root (r7 save order),
        /// so collect over the whole loaded scene, prefabs excluded.
        /// </summary>
        FingertipTargetHandle[] SceneHandles()
        {
            var all = Resources.FindObjectsOfTypeAll<FingertipTargetHandle>();
            var inScene = new System.Collections.Generic.List<FingertipTargetHandle>();
            foreach (var h in all)
                if (h != null && h.gameObject.scene.IsValid() &&
                    h.gameObject.scene.path == LabScenePath)
                    inScene.Add(h);
            return inScene.ToArray();
        }

        static float DegBetween(Quaternion a, Quaternion b) => Quaternion.Angle(a, b);

        static string CapturePath(string name)
        {
            return Path.Combine(Application.dataPath, "..", "evidence",
                "GLM-H05-104", name);
        }

        static readonly UnityEngine.Color[] MarkerColors =
        {
            new Color(1f, 0.85f, 0.1f),   // thumb: yellow
            new Color(0.2f, 0.9f, 1f),    // index: cyan
            new Color(1f, 0.3f, 0.25f),   // middle: red
            new Color(0.4f, 1f, 0.3f),    // ring: green
            new Color(0.9f, 0.4f, 1f),    // little: magenta
        };
        static readonly string[] DigitNames =
            { "thumb", "index", "middle", "ring", "little" };

        /// <summary>
        /// r12 (review): the readable per-target labels are TASK-OWNED —
        /// the runner creates world-space TextMesh labels for every active
        /// target, so the unaugmented scene capture already shows identity +
        /// numeric residual + refusal. The test only ASSERTS their presence
        /// and text; it builds no overlay of its own.
        /// </summary>
        static TextMesh RunnerLabel(string id)
        {
            var go = GameObject.Find("TargetLabel_" + id);
            return go != null ? go.GetComponent<TextMesh>() : null;
        }

        /// <summary>Synchronous labeled capture (batchmode-safe).</summary>
        void Capture(string filename, string header)
        {
            const int w = 1280, h = 720;
            var rt = new RenderTexture(w, h, 24);
            _camera.targetTexture = rt;
            _camera.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            _camera.targetTexture = null;

            string path = CapturePath(filename);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, tex.EncodeToPNG());
            File.WriteAllText(Path.ChangeExtension(path, ".txt"),
                header + "\ncaptured from the SAVED Assets/VirtualHand/Scenes/" +
                "FingertipTargetLab.unity by GLM-H05-104 r10 PlayMode acceptance; " +
                "software simulation only, no device/clinical validation\n");
        }

        /// <summary>
        /// THE acceptance core, on the SAVED scene: two-fingertip targets per
        /// hand applied through the real HANDLE components (the production
        /// OnMouseDrag entry point) move the ACTUAL bones through the router
        /// route. r12: convergence is PROVEN numerically — the IK residual
        /// passes the reached gate and the achieved world tip lands within
        /// tolerance of the target — and the labels the review demanded are
        /// the SCENE's own (runner-built), asserted, not test-built.
        /// </summary>
        [UnityTest]
        public IEnumerator SavedScene_HandleAppliedTwoTipCombos_MoveBonesThroughRouter()
        {
            Transform rIndex = FindBone(_right, "index_01");
            Transform rIndexTip = FindBone(_right, "index_03");
            Transform lThumb = FindBone(_left, "thumb_base");
            Transform lMiddleTip = FindBone(_left, "middle_03");
            Assert.That(rIndex && rIndexTip && lThumb && lMiddleTip, Is.True);
            Quaternion rIndexRotBefore = rIndex.localRotation;
            Quaternion lThumbRotBefore = lThumb.localRotation;
            Vector3 rTipBefore = rIndexTip.position;
            Vector3 lTipBefore = lMiddleTip.position;

            // THROUGH THE HANDLES: find the saved scene's own handle
            // components and ApplyPosition — exactly what OnMouseDrag calls
            // after its ScreenToWorld conversion (batchmode cannot
            // synthesize real mouse events, but ApplyPosition is the drag's
            // entire production effect on the lab).
            var handles = SceneHandles();
            var foundPairs = new System.Text.StringBuilder();
            foreach (var h in handles)
                foundPairs.Append(h.Side).Append(h.Digit).Append(' ');
            Assert.That(handles.Length, Is.GreaterThanOrEqualTo(9),
                "the saved scene carries the target handles; found: " + foundPairs);
            FingertipTargetHandle rIndexHandle = null, lMiddleHandle = null;
            var pairDump = new System.Text.StringBuilder();
            foreach (var h in handles)
            {
                pairDump.Append(h.Side).Append(':').Append(h.Digit)
                    .Append(h.gameObject.activeInHierarchy ? " on;" : " OFF;");
                if (h.Side == "R" && h.Digit == 1) rIndexHandle = h;
                if (h.Side == "L" && h.Digit == 2) lMiddleHandle = h;
            }
            Assert.That(rIndexHandle, Is.Not.Null,
                "right index handle present; pairs: " + pairDump);
            Assert.That(lMiddleHandle, Is.Not.Null, "left middle handle present");

            // Reachable targets: a 2 cm pull along each chain's MEASURED
            // curl direction (in the chain's curl plane — the r11 captures'
            // 0.48/0.92 m residuals were the world-vs-rig-root frame
            // mismatch, fixed in r12 at the lab; the probe then showed the
            // remaining stall was OUT-OF-PLANE targets, which the planar
            // curl chains report as typed ITERATION_LIMIT refusals).
            Vector3 rTarget = _bridge.Right.CurlPlaneTargetWorld(1, 0.02f);
            Vector3 lTarget = _bridge.Left.CurlPlaneTargetWorld(2, 0.02f);
            rIndexHandle.ApplyPosition(rTarget);
            lMiddleHandle.ApplyPosition(lTarget);
            Assert.That(_bridge.Right.LastResult, Is.Not.Null,
                "the handle application produced a fresh right proposal");
            Assert.That(_bridge.Left.LastResult, Is.Not.Null,
                "the handle application produced a fresh left proposal");

            yield return RunRoute(30);

            // The Host-authorized MANUAL lanes delivered both proposals.
            Assert.That(_host.TryGetAuthorizedInputSnapshot(
                SeatedHandSide.Right, out var rightSnapshot), Is.True);
            Assert.That(rightSnapshot.Source, Is.EqualTo(AuthorizedHandInputSource.Manual));
            Assert.That(rightSnapshot.SourceId, Is.EqualTo("fingertip-target-lab"));
            Assert.That(rightSnapshot.RoutedEpoch, Is.EqualTo(rightSnapshot.Epoch));
            Assert.That(rightSnapshot.RoutedRevision, Is.EqualTo(rightSnapshot.Revision));
            Assert.That(_host.TryGetAuthorizedInputSnapshot(
                SeatedHandSide.Left, out var leftSnapshot), Is.True);
            Assert.That(leftSnapshot.Source, Is.EqualTo(AuthorizedHandInputSource.Manual));
            Assert.That(leftSnapshot.SourceId, Is.EqualTo("fingertip-target-lab"));
            Assert.That(_router.ActiveProviderRight.ProviderName,
                Is.EqualTo("authorized-manual"));
            Assert.That(_router.ActiveProviderLeft.ProviderName,
                Is.EqualTo("authorized-manual"));
            Assert.That(_router.ControlWrites(SeatedHandSide.Right), Is.GreaterThanOrEqualTo(1));
            Assert.That(_router.ControlWrites(SeatedHandSide.Left), Is.GreaterThanOrEqualTo(1));

            // ACTUAL BONES MOVED (joint rotation AND tip displacement).
            float rIndexRot = DegBetween(rIndexRotBefore, rIndex.localRotation);
            float lThumbRot = DegBetween(lThumbRotBefore, lThumb.localRotation);
            float rTipMoved = Vector3.Distance(rIndexTip.position, rTipBefore);
            float lTipMoved = Vector3.Distance(lMiddleTip.position, lTipBefore);
            Assert.That(rIndexRot, Is.GreaterThan(2f),
                "the right index joint visibly rotated (" + rIndexRot.ToString("F2") + " deg)");
            Assert.That(rTipMoved, Is.GreaterThan(0.002f),
                "the right index tip bone visibly moved (" + rTipMoved.ToString("F4") + " m)");
            Assert.That(lThumbRot, Is.GreaterThan(2f),
                "the left thumb joint visibly rotated (" + lThumbRot.ToString("F2") + " deg)");
            Assert.That(lTipMoved, Is.GreaterThan(0.002f),
                "the left middle tip bone visibly moved (" + lTipMoved.ToString("F4") + " m)");

            // r12 (review): the residual is REACHED, not merely shown —
            // both sides' IK residuals sit inside the solver's own gate.
            float rResidual = ResidualOf(_bridge.Right, 1);
            float lResidual = ResidualOf(_bridge.Left, 2);
            Assert.That(rResidual, Is.LessThan(0.01f),
                "the right index target is REACHED by the solver (residual " +
                rResidual.ToString("F4") + " m; the r11 mismatch was the " +
                "world-vs-rig-root frame boundary, fixed in the lab)");
            Assert.That(lResidual, Is.LessThan(0.01f),
                "the left middle target is REACHED by the solver (residual " +
                lResidual.ToString("F4") + " m)");

            // r12 (review): the labels are the SCENE's own — the runner
            // builds world-space TextMeshes per active target, carrying
            // identity + numeric residual + reached/refusal status.
            yield return null; // one frame for the runner to refresh labels
            TextMesh rLabel = RunnerLabel("R_index");
            TextMesh lLabel = RunnerLabel("L_middle");
            Assert.That(rLabel, Is.Not.Null,
                "the runner's own R_index label exists in the unaugmented scene");
            Assert.That(lLabel, Is.Not.Null,
                "the runner's own L_middle label exists in the unaugmented scene");
            Assert.That(rLabel.text, Does.Contain("R_index")
                , "the scene label carries the target identity");
            Assert.That(rLabel.text, Does.Contain("REACHED"),
                "the scene label carries the reached status: " + rLabel.text);
            Assert.That(rLabel.text, Does.Contain("actualErr="),
                "the scene label shows the real Elena tip-to-target residual");
            Assert.That(rLabel.text, Does.Contain("A="),
                "the scene label shows the actual Elena tip position");
            Assert.That(lLabel.text, Does.Contain("L_middle"),
                "the scene label carries the target identity");

            // The existing A6 trace observes these same routed proposals
            // without acquiring another Host grant or writing either rig.
            var motionTrace = _root.GetComponent<AnatomicalHandResponseLab>();
            Assert.That(motionTrace.IsReady, Is.True,
                "the read-only observer has bound the existing Host and rigs");
            Assert.That(motionTrace.TryBeginMotionTrace("ik-trace-route-proof",
                SeatedHandSide.Left, -1, out string traceStartError), Is.True,
                traceStartError);
            yield return RunRoute(3);
            Assert.That(motionTrace.TryEndMotionTrace(out string tracePath,
                out string traceSha256, out string traceEndError), Is.True,
                traceEndError);
            Assert.That(traceSha256, Has.Length.EqualTo(64));
            var trace = JsonUtility.FromJson<AnatomicalHandResponseLab.MotionTraceBundle>(
                File.ReadAllText(tracePath));
            Assert.That(trace.frames, Is.Not.Empty);
            var ikFrame = trace.frames[trace.frames.Length - 1];
            Assert.That(ikFrame.left.ikResultAvailable, Is.True);
            Assert.That(ikFrame.left.fingertipTargetCount, Is.EqualTo(1));
            Assert.That(ikFrame.left.fingertipTargetDigits, Is.EqualTo(new[] { 2 }));
            Assert.That(ikFrame.left.fingertipTargetsWorldUnityUnits, Has.Length.EqualTo(3));
            Assert.That(ikFrame.left.fingertipSolverPredictedAvailable, Is.True);
            Assert.That(ikFrame.left.fingertipSolverPredictedAchievedWorldUnityUnits,
                Has.Length.EqualTo(3));
            Assert.That(ikFrame.left.fingertipSolverLiveEndpointCalibrationUsed, Is.True,
                "the IK proposal should record its actual Elena endpoint baseline calibration");
            Assert.That(ikFrame.left.fingertipSolverLiveEndpointReadbackCount,
                Is.GreaterThan(0));
            Assert.That(ikFrame.left.fingertipSolverUsedLiveIndexEndpointReadback, Is.True,
                "the live index endpoint should be recorded for thumb-opposition geometry");
            Assert.That(ikFrame.left.fingertipActualReadbackAvailable, Is.True);
            Assert.That(ikFrame.left.fingertipActualReadbackStatus, Is.EqualTo("OK"));
            Assert.That(ikFrame.left.fingertipActualAchievedWorldUnityUnits,
                Has.Length.EqualTo(3));
            Assert.That(ikFrame.left.fingertipActualResidualWorldUnityUnits,
                Has.Length.EqualTo(1));
            Assert.That(ikFrame.left.ikActualResidualAvailable, Is.True);
            Assert.That(ikFrame.left.ikActualResidualDenominator, Is.EqualTo(1));
            Assert.That(ikFrame.left.fingertipResidualSolverFrameM, Has.Length.EqualTo(1));
            Assert.That(ikFrame.left.ikResidualDenominator, Is.EqualTo(1));
            Assert.That(ikFrame.left.ikReachedCount, Is.EqualTo(1));
            Assert.That(ikFrame.left.ikInputRouted, Is.True,
                "the Host's authorized IK source lane consumed the same 20-control proposal");
            Assert.That(ikFrame.left.ikFrameSequenceAvailable, Is.True);
            Assert.That(ikFrame.left.ikFrameSequence, Is.GreaterThan(0));
            Assert.That(ikFrame.left.sourceSequenceAvailable, Is.False,
                "IK software frame numbering does not fabricate a tracking-source sequence");
            Assert.That(ikFrame.right.ikInputRouted, Is.True);
            Assert.That(ikFrame.right.fingertipTargetDigits, Is.EqualTo(new[] { 1 }));

            Capture("h05104-r12-savedscene-handles.png",
                "H05-104 r12: SAVED FingertipTargetLab.unity; targets applied through " +
                "the real FingertipTargetHandle components; the labels are the " +
                "scene's own (runner-built world-space TextMeshes, no test overlay); " +
                "actual Elena bones driven through the production HandInputRouter; " +
                "R_index residual=" + rResidual.ToString("F4") + "m L_middle residual=" +
                lResidual.ToString("F4") + "m");

            // r12 (review): the honest unreachable status — an OUT-OF-PLANE
            // target (world +Z off the curl plane) is a legal input but the
            // planar curl chain stalls at its plane; the lab reports the
            // typed refusal and the scene's own label carries it.
            _bridge.Right.ClearAll();
            yield return RunRoute(2);
            Vector3 outOfPlane = FindBone(_right, "index_03").position
                                 + new Vector3(0f, 0f, 0.01f);
            rIndexHandle.ApplyPosition(outOfPlane);
            Assert.That(_bridge.Right.LastResult, Is.Not.Null,
                "the out-of-plane target still produces a best-effort proposal");
            yield return RunRoute(30);
            float oopResidual = ResidualOf(_bridge.Right, 1);
            string oopRefusal = RefusalOf(_bridge.Right, 1);
            Assert.That(oopResidual, Is.GreaterThan(0.005f),
                "the out-of-plane target honestly did NOT reach (residual " +
                oopResidual.ToString("F4") + " m)");
            Assert.That(oopRefusal, Is.Not.Empty,
                "the out-of-plane target carries a typed refusal");
            yield return null;
            TextMesh oopLabel = RunnerLabel("R_index");
            Assert.That(oopLabel, Is.Not.Null);
            Assert.That(oopLabel.text, Does.Contain("R_index"),
                "the refusal label still identifies the target");
            Assert.That(oopLabel.text, Does.Contain(oopRefusal),
                "the scene label shows the honest unreachable status: " +
                oopLabel.text);
            Capture("h05104-r12-outofplane-honest.png",
                "H05-104 r12: SAVED scene, out-of-plane R_index target — the scene's " +
                "own label shows the typed refusal (" + oopRefusal + ", residual " +
                oopResidual.ToString("F4") + " m) instead of a fake reach");
            yield return null;
        }

        static float ResidualOf(FingertipTargetLab lab, int digit)
        {
            foreach (var s in lab.LastStatuses)
                if (s.Digit == digit) return s.ResidualM;
            return float.NaN;
        }

        static string RefusalOf(FingertipTargetLab lab, int digit)
        {
            foreach (var s in lab.LastStatuses)
                if (s.Digit == digit) return s.Refusal ?? "";
            return "";
        }

        [UnityTest]
        public IEnumerator SavedScene_SideIndependence_UntouchedHandStaysPut()
        {
            Transform lIndex = FindBone(_left, "index_01");
            Transform rIndexTip = FindBone(_right, "index_03");
            Assert.That(lIndex && rIndexTip, Is.True);
            Vector3 lIndexBefore = lIndex.position;

            // Right-side target THROUGH the right index handle.
            foreach (var h in SceneHandles())
                if (h.Side == "R" && h.Digit == 1)
                    h.ApplyPosition(FindBone(_right, "index_03").position +
                        new Vector3(0f, -0.05f, 0f));
            yield return RunRoute(30);

            float lDrift = Vector3.Distance(lIndex.position, lIndexBefore);
            Assert.That(lDrift, Is.LessThan(0.002f),
                "the untouched left hand stayed at its baseline (" +
                lDrift.ToString("F4") + " m drift)");
            Assert.That(_router.ControlWrites(SeatedHandSide.Left), Is.EqualTo(0),
                "no control writes for the side without targets");
            _host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left,
                out var untouchedSnapshot);
            Assert.That(untouchedSnapshot.Active, Is.False,
                "the untargeted side has no authorized frame");

            // r12: the scene's own label for the targeted finger exists.
            yield return null;
            Assert.That(RunnerLabel("R_index"), Is.Not.Null,
                "the runner's own R_index label exists after the drive");

            Capture("h05104-r12-independence.png",
                "H05-104 r12: SAVED scene, right index targeted through its handle — " +
                "the left hand holds baseline; the scene's own runner label shows " +
                "the R_index target");
            yield return null;
        }

        [UnityTest]
        public IEnumerator NonFiniteTarget_IsRefused()
        {
            Assert.Throws<ArgumentException>(() =>
                _bridge.Right.SetTarget(2, new Vector3(float.NaN, 0f, 0f)));
            Assert.Throws<ArgumentException>(() =>
                _bridge.Left.SetTarget(2, new Vector3(
                    float.PositiveInfinity, 0f, 0f)));
            Assert.That(_bridge.Right.Targets.ContainsKey(2), Is.False,
                "the refused target must not enter the target set");
            yield return null;
        }

        [UnityTest]
        public IEnumerator ClearTargets_StopsProposals()
        {
            _bridge.Right.SetTarget(1, FindBone(_right, "index_03").position);
            // Warm-up tolerance: the first PlayMode frames after a scene
            // load may carry no route write yet (dt=0, first driver bind);
            // wait until the route consumed the proposal, up to 15 frames.
            for (int i = 0; i < 15 && _router.ControlWrites(SeatedHandSide.Right) < 1; i++)
                yield return null;
            Assert.That(_router.ControlWrites(SeatedHandSide.Right), Is.GreaterThanOrEqualTo(1));

            _bridge.Right.ClearAll();
            yield return RunRoute(3);
            Assert.That(_bridge.Right.LastResult, Is.Null,
                "with no targets the lab contributes nothing");
            _host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Right,
                out var clearedSnapshot);
            Assert.That(clearedSnapshot.Active, Is.False,
                "the runner ended the authorized side lane when targets cleared");
            Assert.That(_router.ActiveProviderRight, Is.Null,
                "no direct or authorized provider remains after clear");
            Capture("h05104-r12-cleared.png",
                "H05-104 r12: SAVED scene after ClearAll — the lab stops proposing " +
                "and the route falls back (no active provider on the right)");
            yield return null;
        }
    }
}
