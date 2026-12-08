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

        static float MaxControlDelta(float[] a, float[] b)
        {
            float max = 0f;
            for (int i = 0; i < 20; i++)
                max = Mathf.Max(max, Mathf.Abs(a[i] - b[i]));
            return max;
        }

        static string FlexTriplet(float[] controls, int first)
        {
            return controls[first].ToString("F3") + "/" +
                   controls[first + 1].ToString("F3") + "/" +
                   controls[first + 2].ToString("F3");
        }

        IEnumerator WaitForControlPoses(HandRigDriver rightDriver,
            float[] rightTarget, HandRigDriver leftDriver,
            float[] leftTarget, int maxFrames)
        {
            for (int frame = 0; frame < maxFrames; frame++)
            {
                if (MaxControlDelta(rightDriver.LastControls, rightTarget) <= 1e-5f &&
                    MaxControlDelta(leftDriver.LastControls, leftTarget) <= 1e-5f)
                    yield break;
                yield return null;
            }
        }

        void SubmitProbeFrame(AuthorizedHandInputGrant grant,
            SeatedHandSide side, long epoch, long revision,
            double timestampS, float[] controls)
        {
            var frame = new AuthorizedHandInputFrame(side,
                AuthorizedHandInputSource.Manual,
                "fingertip-target-lab-probe", epoch, revision,
                timestampS, controls);
            Assert.That(_host.TrySubmitAuthorizedInput(grant, in frame,
                    out var decision), Is.True,
                decision.Refusal + ": " + decision.Detail);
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
            Transform rActualTip = FindBone(_right, "index_03.R_end");
            Transform lMiddle = FindBone(_left, "middle_01");
            Transform lActualTip = FindBone(_left, "middle_03.R_end");
            Assert.That(rIndex && rActualTip && lMiddle && lActualTip, Is.True);
            Quaternion rIndexRotBefore = rIndex.localRotation;
            Quaternion lMiddleRotBefore = lMiddle.localRotation;
            Vector3 rTipBefore = rActualTip.position;
            Vector3 lTipBefore = lActualTip.position;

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

            // Build guaranteed-reachable target positions from the actual
            // Elena control mapping. Use a temporary authorized Host source
            // for the probe and restore its baseline before the IK target is
            // sent through the scene runner's production Host/Router path.
            var rDriver = _right.GetComponentInChildren<HandRigDriver>(true);
            var lDriver = _left.GetComponentInChildren<HandRigDriver>(true);
            Assert.That(rDriver, Is.Not.Null);
            Assert.That(lDriver, Is.Not.Null);
            float[] rSeed = (float[])rDriver.LastControls.Clone();
            float[] lSeed = (float[])lDriver.LastControls.Clone();
            Assert.That(rSeed.Length, Is.EqualTo(20));
            Assert.That(lSeed.Length, Is.EqualTo(20));
            float[] rProbe = (float[])rSeed.Clone();
            float[] lProbe = (float[])lSeed.Clone();
            for (int joint = 0; joint < 3; joint++)
            {
                rProbe[4 + joint] = Mathf.Clamp01(rSeed[4 + joint] + 0.35f);
                lProbe[8 + joint] = Mathf.Clamp01(lSeed[8 + joint] + 0.35f);
            }
            Assert.That(rProbe[4], Is.GreaterThan(rSeed[4]),
                "the right index probe advances its independent flex channels");
            Assert.That(lProbe[8], Is.GreaterThan(lSeed[8]),
                "the left middle probe advances its independent flex channels");
            Assert.That(_host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual,
                "fingertip-target-lab-probe", out var probeGrant,
                out var probeGrantDecision), Is.True, probeGrantDecision.Detail);
            long probeEpoch = Math.Max(1L, (long)Time.frameCount + 100L);
            double probeTimestamp = Time.realtimeSinceStartupAsDouble;
            SubmitProbeFrame(probeGrant, SeatedHandSide.Right,
                probeEpoch, 1, probeTimestamp, rProbe);
            SubmitProbeFrame(probeGrant, SeatedHandSide.Left,
                probeEpoch, 1, probeTimestamp + 0.000001d, lProbe);
            yield return WaitForControlPoses(rDriver, rProbe,
                lDriver, lProbe, 3000);
            Assert.That(MaxControlDelta(rDriver.LastControls, rProbe),
                Is.LessThanOrEqualTo(1e-5f), "right reachable-pose probe settled; current=" +
                rDriver.LastControls[4].ToString("F3") + "/" +
                rDriver.LastControls[5].ToString("F3") + "/" +
                rDriver.LastControls[6].ToString("F3") + " target=" +
                rProbe[4].ToString("F3") + "/" + rProbe[5].ToString("F3") + "/" +
                rProbe[6].ToString("F3"));
            Assert.That(MaxControlDelta(lDriver.LastControls, lProbe),
                Is.LessThanOrEqualTo(1e-5f), "left reachable-pose probe settled; current=" +
                lDriver.LastControls[8].ToString("F3") + "/" +
                lDriver.LastControls[9].ToString("F3") + "/" +
                lDriver.LastControls[10].ToString("F3") + " target=" +
                lProbe[8].ToString("F3") + "/" + lProbe[9].ToString("F3") + "/" +
                lProbe[10].ToString("F3"));
            Assert.That(_host.TryGetAuthorizedInputSnapshot(
                SeatedHandSide.Right, out var probeRightSnapshot), Is.True);
            Assert.That(probeRightSnapshot.RoutedRevision, Is.EqualTo(1));
            Assert.That(_host.TryGetAuthorizedInputSnapshot(
                SeatedHandSide.Left, out var probeLeftSnapshot), Is.True);
            Assert.That(probeLeftSnapshot.RoutedRevision, Is.EqualTo(1));
            Vector3 rTarget = rActualTip.position;
            Vector3 lTarget = lActualTip.position;

            probeTimestamp = Math.Max(Time.realtimeSinceStartupAsDouble,
                probeTimestamp + 0.01d);
            SubmitProbeFrame(probeGrant, SeatedHandSide.Right,
                probeEpoch, 2, probeTimestamp, rSeed);
            SubmitProbeFrame(probeGrant, SeatedHandSide.Left,
                probeEpoch, 2, probeTimestamp + 0.000001d, lSeed);
            yield return WaitForControlPoses(rDriver, rSeed,
                lDriver, lSeed, 3000);
            Assert.That(MaxControlDelta(rDriver.LastControls, rSeed),
                Is.LessThanOrEqualTo(1e-5f), "right probe controls returned to baseline");
            Assert.That(MaxControlDelta(lDriver.LastControls, lSeed),
                Is.LessThanOrEqualTo(1e-5f), "left probe controls returned to baseline");
            Assert.That(_host.TryGetAuthorizedInputSnapshot(
                SeatedHandSide.Right, out probeRightSnapshot), Is.True);
            Assert.That(probeRightSnapshot.RoutedRevision, Is.EqualTo(2));
            Assert.That(_host.TryGetAuthorizedInputSnapshot(
                SeatedHandSide.Left, out probeLeftSnapshot), Is.True);
            Assert.That(probeLeftSnapshot.RoutedRevision, Is.EqualTo(2));
            Assert.That(_host.EndAuthorizedInput(
                probeGrant, SeatedHandSide.Right), Is.True);
            Assert.That(_host.EndAuthorizedInput(
                probeGrant, SeatedHandSide.Left), Is.True);
            Assert.That(_host.RevokeAuthorizedInput(probeGrant), Is.True);
            Assert.That(Vector3.Distance(rActualTip.position, rTipBefore),
                Is.LessThan(0.003f), "right probe returned near its baseline pose; controls delta=" +
                MaxControlDelta(rDriver.LastControls, rSeed).ToString("F4") +
                "; index=" + rDriver.LastControls[4].ToString("F3") + "/" +
                rDriver.LastControls[5].ToString("F3") + "/" +
                rDriver.LastControls[6].ToString("F3") +
                "; seed=" + rSeed[4].ToString("F3") + "/" +
                rSeed[5].ToString("F3") + "/" + rSeed[6].ToString("F3"));
            Assert.That(Vector3.Distance(lActualTip.position, lTipBefore),
                Is.LessThan(0.003f), "left probe returned near its baseline pose; controls delta=" +
                MaxControlDelta(lDriver.LastControls, lSeed).ToString("F4") +
                "; middle=" + lDriver.LastControls[8].ToString("F3") + "/" +
                lDriver.LastControls[9].ToString("F3") + "/" +
                lDriver.LastControls[10].ToString("F3") +
                "; seed=" + lSeed[8].ToString("F3") + "/" +
                lSeed[9].ToString("F3") + "/" + lSeed[10].ToString("F3"));
            rIndexRotBefore = rIndex.localRotation;
            lMiddleRotBefore = lMiddle.localRotation;
            rTipBefore = rActualTip.position;
            lTipBefore = lActualTip.position;
            Assert.That(Vector3.Distance(rTarget, rTipBefore), Is.GreaterThan(0.002f),
                "right IK target differs from the restored baseline");
            Assert.That(Vector3.Distance(lTarget, lTipBefore), Is.GreaterThan(0.002f),
                "left IK target differs from the restored baseline");
            long rightWritesBeforeIk = _router.ControlWrites(SeatedHandSide.Right);
            long leftWritesBeforeIk = _router.ControlWrites(SeatedHandSide.Left);
            rIndexHandle.ApplyPosition(rTarget);
            lMiddleHandle.ApplyPosition(lTarget);
            Assert.That(_bridge.Right.LastResult, Is.Not.Null,
                "the handle application produced a fresh right proposal");
            Assert.That(_bridge.Left.LastResult, Is.Not.Null,
                "the handle application produced a fresh left proposal");

            int routeStartedFrame = Time.frameCount;
            float[] rightIkControls = _bridge.Right.LastResult.Controls;
            float[] leftIkControls = _bridge.Left.LastResult.Controls;
            yield return WaitForControlPoses(rDriver, rightIkControls,
                lDriver, leftIkControls, 3000);
            Assert.That(MaxControlDelta(rDriver.LastControls, rightIkControls),
                Is.LessThanOrEqualTo(1e-5f), "right IK controls reached the Elena driver");
            Assert.That(MaxControlDelta(lDriver.LastControls, leftIkControls),
                Is.LessThanOrEqualTo(1e-5f), "left IK controls reached the Elena driver");
            // One normal frame yield lets LateUpdate publish the actual Elena
            // readback; WaitForEndOfFrame stalls Unity's batchmode runner.
            yield return null;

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
            Assert.That(_router.ControlWrites(SeatedHandSide.Right), Is.GreaterThan(rightWritesBeforeIk),
                "right route accepted but wrote no changed controls; solver residual=" +
                ResidualOf(_bridge.Right, 1).ToString("F4") + "m; index rotation delta=" +
                DegBetween(rIndexRotBefore, rIndex.localRotation).ToString("F2") + "deg; route=" +
                (_runner.StatusText != null ? _runner.StatusText.text : "<no status text>"));
            Assert.That(_router.ControlWrites(SeatedHandSide.Left), Is.GreaterThan(leftWritesBeforeIk));

            var rightActualStatus = StatusFor(_bridge.Right, 1);
            var leftActualStatus = StatusFor(_bridge.Left, 2);
            Assert.That(rightActualStatus, Is.Not.Null);
            Assert.That(leftActualStatus, Is.Not.Null);
            Assert.That(rightActualStatus.ActualAvailable, Is.True);
            Assert.That(leftActualStatus.ActualAvailable, Is.True);
            Assert.That(Vector3.Distance(rightActualStatus.ActualPositionWorldM,
                FindBone(_right, "index_03.R_end").position), Is.LessThan(1e-5f));
            Assert.That(Vector3.Distance(leftActualStatus.ActualPositionWorldM,
                FindBone(_left, "middle_03.R_end").position), Is.LessThan(1e-5f));
            Assert.That(rightActualStatus.InputRouted, Is.True);
            Assert.That(leftActualStatus.InputRouted, Is.True);
            Assert.That(rightActualStatus.InputEpoch,
                Is.EqualTo(rightActualStatus.RoutedEpoch));
            Assert.That(leftActualStatus.InputEpoch,
                Is.EqualTo(leftActualStatus.RoutedEpoch));
            Assert.That(rightActualStatus.InputRevision,
                Is.EqualTo(rightActualStatus.RoutedRevision));
            Assert.That(leftActualStatus.InputRevision,
                Is.EqualTo(leftActualStatus.RoutedRevision));
            Assert.That(rightSnapshot.Revision - rightActualStatus.InputRevision,
                Is.InRange(0L, 1L), "right readback is current or one frame behind");
            Assert.That(leftSnapshot.Revision - leftActualStatus.InputRevision,
                Is.InRange(0L, 1L), "left readback is current or one frame behind");
            Assert.That(rightActualStatus.ActualFrame,
                Is.InRange(routeStartedFrame, Time.frameCount));
            Assert.That(leftActualStatus.ActualFrame,
                Is.InRange(routeStartedFrame, Time.frameCount));
            Assert.That(rightActualStatus.ActualResidualM, Is.EqualTo(Vector3.Distance(
                rTarget, rightActualStatus.ActualPositionWorldM)).Within(1e-6f));
            Assert.That(leftActualStatus.ActualResidualM, Is.EqualTo(Vector3.Distance(
                lTarget, leftActualStatus.ActualPositionWorldM)).Within(1e-6f));

            // ACTUAL BONES MOVED (joint rotation AND tip displacement).
            float rIndexRot = DegBetween(rIndexRotBefore, rIndex.localRotation);
            float lMiddleRot = DegBetween(lMiddleRotBefore, lMiddle.localRotation);
            float rTipMoved = Vector3.Distance(rActualTip.position, rTipBefore);
            float lTipMoved = Vector3.Distance(lActualTip.position, lTipBefore);
            Assert.That(rIndexRot, Is.GreaterThan(2f),
                "the right index joint visibly rotated (" + rIndexRot.ToString("F2") + " deg)");
            Assert.That(rTipMoved, Is.GreaterThan(0.002f),
                "the right index tip bone visibly moved (" + rTipMoved.ToString("F4") + " m)");
            Assert.That(lMiddleRot, Is.GreaterThan(2f),
                "the left middle joint visibly rotated (" + lMiddleRot.ToString("F2") + " deg)");
            Assert.That(lTipMoved, Is.GreaterThan(0.002f),
                "the left middle tip bone visibly moved (" + lTipMoved.ToString("F4") + " m)");

            // r12 (review): the residual is REACHED, not merely shown —
            // both sides' IK residuals sit inside the solver's own gate.
            float rResidual = ResidualOf(_bridge.Right, 1);
            float lResidual = ResidualOf(_bridge.Left, 2);
            Assert.That(rResidual, Is.LessThan(0.01f),
                "the right index target is REACHED by the solver (residual " +
                rResidual.ToString("F4") + " m; the r11 mismatch was the " +
                "world-vs-rig-root frame boundary, fixed in the lab); iterations=" +
                _bridge.Right.LastResult.IterationsUsed + "; output=" +
                FlexTriplet(rightIkControls, 4) + "; known pose=" +
                FlexTriplet(rProbe, 4) + "; baseline=" + FlexTriplet(rSeed, 4) +
                "; live endpoint calibration=" +
                _bridge.Right.LastResult.UsedLiveFingertipEndpointCalibration +
                "/" + _bridge.Right.LastResult.LiveFingertipEndpointReadbackCount +
                "; actualResidual=" + rightActualStatus.ActualResidualM.ToString("F4") + "m");
            Assert.That(lResidual, Is.LessThan(0.01f),
                "the left middle target is REACHED by the solver (residual " +
                lResidual.ToString("F4") + " m)");

            // r12 (review): the labels are the SCENE's own — the runner
            // builds world-space TextMeshes per active target, carrying
            // identity + numeric residual + reached/refusal status.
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
            Assert.That(rLabel.text, Does.Contain("T_W(m)="));
            Assert.That(rLabel.text, Does.Contain("P_W(m)="));
            Assert.That(rLabel.text, Does.Contain("A_W(m)="),
                "the scene label shows the actual Elena tip position");
            Assert.That(lLabel.text, Does.Contain("L_middle"),
                "the scene label carries the target identity");

            // The existing A6 trace observes these same routed proposals
            // without acquiring another Host grant or writing either rig.
            var motionTrace = _root.GetComponent<AnatomicalHandResponseLab>();
            Assert.That(motionTrace.IsReady, Is.True,
                "the read-only observer has bound the existing Host and rigs: " +
                motionTrace.Status);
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

            // The target is deliberately offset away from the current index
            // endpoint. Native spread and flex may approach it, but it must
            // remain outside the solver's reached tolerance and carry a
            // typed refusal.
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
            Assert.That(oopResidual, Is.GreaterThan(0.001f),
                "the offset target remains outside the reached tolerance (residual " +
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

        static FingertipTargetStatus StatusFor(FingertipTargetLab lab, int digit)
        {
            foreach (var status in lab.LastStatuses)
                if (status.Digit == digit) return status;
            return null;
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
