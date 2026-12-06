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
using System.Globalization;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.H05;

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
            Assert.That(_bridge, Is.Not.Null, "saved scene carries the bridge");
            Assert.That(_runner, Is.Not.Null, "saved scene carries the runner");
            Assert.That(_router, Is.Not.Null, "saved scene carries the router");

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

        static float[] ControlsForDigitsAtBlend(
            GameObject handRoot, float blend, params int[] digits)
        {
            var driver = handRoot.GetComponentInChildren<HandRigDriver>(true);
            var profile = driver.nativeProfile;
            var controls = driver.LastControls != null
                ? (float[])driver.LastControls.Clone()
                : (float[])profile.openControls.Clone();
            foreach (int digit in digits)
                for (int withinDigit = 0; withinDigit < 3; withinDigit++)
                {
                    int channel = digit * 4 + withinDigit;
                    controls[channel] = Mathf.Lerp(
                        controls[channel], profile.fistControls[channel], blend);
                }
            return controls;
        }

        static Quaternion NativeExpectedLocalRotation(
            ElenaNativeRigProfile profile, string semanticBone, float weight)
        {
            foreach (var bone in profile.bones)
            {
                if (bone == null ||
                    !ElenaNativeRigProfile.MatchesBone(bone.name, semanticBone))
                    continue;
                Quaternion delta = Quaternion.Inverse(bone.openLocal) *
                                   bone.closedLocal;
                if (Quaternion.Dot(delta, Quaternion.identity) < 0f)
                    delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
                return bone.openLocal * Quaternion.SlerpUnclamped(
                    Quaternion.identity, delta.normalized, weight);
            }
            throw new InvalidOperationException(
                "native profile has no bone " + semanticBone);
        }

        static string LocalRigState(GameObject hand)
        {
            var text = new System.Text.StringBuilder();
            foreach (string semantic in new[]
                { "hand.R.001_011", "middle_base", "middle_01", "middle_02", "middle_03" })
            {
                Transform bone = FindBone(hand, semantic);
                if (bone == null) continue;
                text.Append(semantic).Append(" p=")
                    .Append(VectorInvariant(bone.localPosition)).Append(" s=")
                    .Append(VectorInvariant(bone.localScale)).Append("; ");
            }
            return text.ToString();
        }

        static string VectorInvariant(Vector3 value) => string.Format(
            CultureInfo.InvariantCulture, "({0:F5},{1:F5},{2:F5})",
            value.x, value.y, value.z);

        static FingertipIkPoseProvider BuildNativePredictionProvider(
            GameObject handRoot, string side)
        {
            var driver = handRoot.GetComponentInChildren<HandRigDriver>(true);
            return FingertipIkPoseProvider.BuildFromProfile(
                driver.nativeProfile, handRoot.transform, side, null,
                useNativeProfileControlSpace: true,
                solverFrameOverride: side == "L"
                    ? handRoot.transform.parent : null,
                mirrorAxesInSolverFrame: side == "L");
        }

        static Vector3 PredictNativeEndpointWorld(
            FingertipIkPoseProvider provider, int digit, float[] controls)
        {
            return provider.SolverFrame.TransformPoint(
                provider.PredictedEndpointPositionRoot(digit, controls));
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
                "GLM-H05-104-CodexB2-20261206", name);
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
        /// THE acceptance core, on the SAVED scene: simultaneous targets on
        /// two fingers of one hand plus a target on the other, applied through
        /// the real HANDLE components (the production
        /// OnMouseDrag entry point) move the ACTUAL bones through the router
        /// route. r12: convergence is PROVEN numerically — the IK residual
        /// passes the reached gate and the achieved world tip lands within
        /// tolerance of the target — and the labels the review demanded are
        /// the SCENE's own (runner-built), asserted, not test-built.
        /// </summary>
        [UnityTest]
        public IEnumerator SavedScene_HandleAppliedTwoTipCombos_MoveBonesThroughRouter()
        {
            Assert.That(_bridge.TargetInputSourceCategory, Is.EqualTo("manual"));
            Assert.That(_bridge.SourceCategory, Is.EqualTo("inferred"),
                "the Router receives an IK-derived pose, not the raw manual target");
            Transform rIndex = FindBone(_right, "index_01");
            Transform rIndexTip = FindBone(_right, "index_03.R_end");
            Transform rMiddle = FindBone(_right, "middle_01");
            Transform rMiddleTip = FindBone(_right, "middle_03.R_end");
            Transform rRing = FindBone(_right, "ring_01");
            Transform lThumb = FindBone(_left, "thumb_base");
            Transform lMiddle = FindBone(_left, "middle_01");
            Transform lMiddleTip = FindBone(_left, "middle_03.R_end");
            Assert.That(rIndex && rIndexTip && rMiddle && rMiddleTip && rRing &&
                lThumb && lMiddle && lMiddleTip, Is.True);
            Quaternion rIndexRotBefore = rIndex.localRotation;
            Quaternion rMiddleRotBefore = rMiddle.localRotation;
            Quaternion rRingRotBefore = rRing.localRotation;
            Quaternion lThumbRotBefore = lThumb.localRotation;
            Quaternion lMiddleRotBefore = lMiddle.localRotation;
            Vector3 rTipBefore = rIndexTip.position;
            Vector3 rMiddleTipBefore = rMiddleTip.position;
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
            FingertipTargetHandle rIndexHandle = null, rMiddleHandle = null,
                lMiddleHandle = null;
            var pairDump = new System.Text.StringBuilder();
            foreach (var h in handles)
            {
                pairDump.Append(h.Side).Append(':').Append(h.Digit)
                    .Append(h.gameObject.activeInHierarchy ? " on;" : " OFF;");
                if (h.Side == "R" && h.Digit == 1) rIndexHandle = h;
                if (h.Side == "R" && h.Digit == 2) rMiddleHandle = h;
                if (h.Side == "L" && h.Digit == 2) lMiddleHandle = h;
            }
            Assert.That(rIndexHandle, Is.Not.Null,
                "right index handle present; pairs: " + pairDump);
            Assert.That(rMiddleHandle, Is.Not.Null, "right middle handle present");
            Assert.That(lMiddleHandle, Is.Not.Null, "left middle handle present");

            // Sample both right-hand goals from one shared native control
            // pose. Independent per-digit curl probes can conflict through
            // hand.R.001's shared palm closure and are correctly refused at
            // the solver's 0.1 mm threshold. These goals are reachable as a
            // pair, then verified against the actual rig through the Router.
            const float flexBlend = 0.2f;
            var rightControls = ControlsForDigitsAtBlend(_right, flexBlend, 1, 2);
            var leftControls = ControlsForDigitsAtBlend(_left, flexBlend, 2);
            var rightPrediction = BuildNativePredictionProvider(_right, "R");
            var leftPrediction = BuildNativePredictionProvider(_left, "L");
            var leftOpenDriver = _left.GetComponentInChildren<HandRigDriver>(true);
            float[] leftOpenControls = (float[])leftOpenDriver.LastControls.Clone();
            Transform leftOpenOrigin = FindBone(_left, "middle_03");
            Vector3 leftOpenModelTip = leftPrediction.SolverFrame.TransformPoint(
                leftPrediction.PredictedTipPositionRoot(2, leftOpenControls));
            Vector3 leftOpenModelEnd = PredictNativeEndpointWorld(
                leftPrediction, 2, leftOpenControls);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[H05-104-DIAG] left_open_tip_error_m={0:F6} " +
                "left_open_end_error_m={1:F6} solver_frame={2} " +
                "solver_local_scale={3} driver_root={4} driver_local_scale={5}",
                Vector3.Distance(leftOpenModelTip, leftOpenOrigin.position),
                Vector3.Distance(leftOpenModelEnd, lMiddleTip.position),
                leftPrediction.SolverFrame.name,
                leftPrediction.SolverFrame.localScale,
                _left.name, _left.transform.localScale));
            Vector3 rTarget = PredictNativeEndpointWorld(
                rightPrediction, 1, rightControls);
            Vector3 rMiddleTarget = PredictNativeEndpointWorld(
                rightPrediction, 2, rightControls);
            Vector3 lTarget = PredictNativeEndpointWorld(
                leftPrediction, 2, leftControls);
            rIndexHandle.ApplyPosition(rTarget);
            rMiddleHandle.ApplyPosition(rMiddleTarget);
            lMiddleHandle.ApplyPosition(lTarget);
            Assert.That(Vector3.Distance(rIndexHandle.transform.position, rTarget),
                Is.LessThan(1e-6f), "the visible right target handle follows its accepted target");
            Assert.That(Vector3.Distance(rMiddleHandle.transform.position, rMiddleTarget),
                Is.LessThan(1e-6f), "the second right target handle follows its accepted target");
            Assert.That(Vector3.Distance(lMiddleHandle.transform.position, lTarget),
                Is.LessThan(1e-6f), "the visible left target handle follows its accepted target");
            var rightInput = _bridge.Right.LatestTargetInputs[1];
            var rightMiddleInput = _bridge.Right.LatestTargetInputs[2];
            var leftInput = _bridge.Left.LatestTargetInputs[2];
            Assert.That(rightInput.SourceId, Is.EqualTo("fingertip-target-manual-R-index"));
            Assert.That(rightInput.SourceCategory, Is.EqualTo("manual"));
            Assert.That(rightInput.AuthorizationScope, Is.EqualTo("scene-local-manual-control"));
            Assert.That(rightInput.Hand, Is.EqualTo(SeatedHandSide.Right));
            Assert.That(rightInput.Epoch, Is.GreaterThan(0));
            Assert.That(rightInput.Revision, Is.GreaterThan(0));
            Assert.That(rightInput.TimestampSeconds, Is.GreaterThan(0.0));
            Assert.That(rightMiddleInput.SourceId,
                Is.EqualTo("fingertip-target-manual-R-middle"));
            Assert.That(rightMiddleInput.Revision, Is.EqualTo(1));
            Assert.That(leftInput.SourceId, Is.EqualTo("fingertip-target-manual-L-middle"));
            Assert.That(leftInput.Hand, Is.EqualTo(SeatedHandSide.Left));
            Assert.That(_bridge.Right.InferenceSourceCategory, Is.EqualTo("inferred"));
            Assert.That(_bridge.Right.InferenceSourceId, Is.EqualTo("fingertip-ik-R"));
            Assert.That(_bridge.Right.InferenceAuthorizationScope,
                Is.EqualTo("router-registered-ik-proposal"));
            Assert.That(_bridge.Right.InferenceEpoch, Is.EqualTo(rightInput.Epoch));
            Assert.That(_bridge.Right.InferenceRevision, Is.GreaterThan(0));
            Assert.That(_bridge.Right.InferenceTimestampSeconds, Is.GreaterThan(0.0));
            var rightRingInput = new FingertipTargetInputSample(
                "fingertip-target-manual-R-ring", "manual",
                "scene-local-manual-control", SeatedHandSide.Right, 3,
                rightInput.WorldPositionM, false, rightInput.Epoch, 1,
                rightInput.TimestampSeconds);
            Assert.That(_bridge.Right.TryApplyTargetInput(rightRingInput,
                out var independentSourceRefusal), Is.True,
                "each digit source owns an independent revision and timestamp stream: " +
                independentSourceRefusal);
            Assert.That(_bridge.Right.LatestTargetInputs[1].Revision, Is.EqualTo(1));
            Assert.That(_bridge.Right.LatestTargetInputs[3].Revision, Is.EqualTo(1));
            long revisionBeforeSpoof = _bridge.Right.TargetRevision;
            var spoofedDeviceInput = new FingertipTargetInputSample(
                rightInput.SourceId, "device", rightInput.AuthorizationScope,
                rightInput.Hand, rightInput.Digit, rightInput.WorldPositionM, true,
                rightInput.Epoch, rightInput.Revision + 1,
                Time.realtimeSinceStartupAsDouble);
            Assert.That(_bridge.Right.TryApplyTargetInput(spoofedDeviceInput,
                out var spoofedDeviceRefusal), Is.False);
            Assert.That(spoofedDeviceRefusal,
                Is.EqualTo("source-identity-or-authorization-mismatch"),
                "manual input cannot relabel itself as a measured device source");
            var unauthorizedInput = new FingertipTargetInputSample(
                rightInput.SourceId, rightInput.SourceCategory, "other-session",
                rightInput.Hand, rightInput.Digit, rightInput.WorldPositionM, true,
                rightInput.Epoch, rightInput.Revision + 1,
                Time.realtimeSinceStartupAsDouble);
            Assert.That(_bridge.Right.TryApplyTargetInput(unauthorizedInput,
                out var unauthorizedRefusal), Is.False);
            Assert.That(unauthorizedRefusal,
                Is.EqualTo("source-identity-or-authorization-mismatch"));
            Assert.That(_bridge.Right.TargetRevision, Is.EqualTo(revisionBeforeSpoof));
            Assert.That(_bridge.Right.TryApplyTargetInput(rightInput, out var duplicateRefusal),
                Is.False);
            Assert.That(duplicateRefusal, Is.EqualTo("duplicate-or-out-of-order-revision"));
            long revisionBeforeStale = _bridge.Right.TargetRevision;
            Vector3 targetBeforeStale = _bridge.Right.Targets[1];
            var staleInput = new FingertipTargetInputSample(
                rightInput.SourceId, rightInput.SourceCategory,
                rightInput.AuthorizationScope, rightInput.Hand, rightInput.Digit,
                rightInput.WorldPositionM, true, rightInput.Epoch,
                rightInput.Revision + 1, Time.realtimeSinceStartupAsDouble - 1.0);
            Assert.That(_bridge.Right.TryApplyTargetInput(staleInput, out var staleRefusal),
                Is.False);
            Assert.That(staleRefusal, Is.EqualTo("stale-target-input"));
            Assert.That(_bridge.Right.TargetRevision, Is.EqualTo(revisionBeforeStale));
            Assert.That(_bridge.Right.Targets[1], Is.EqualTo(targetBeforeStale),
                "a stale target cannot pollute the accepted target cache");
            long revisionBeforeNaN = _bridge.Right.TargetRevision;
            Vector3 markerBeforeNaN = rIndexHandle.transform.position;
            Assert.Throws<ArgumentException>(() => rIndexHandle.ApplyPosition(
                new Vector3(float.NaN, 0f, 0f)));
            Assert.That(_bridge.Right.TargetRevision, Is.EqualTo(revisionBeforeNaN));
            Assert.That(rIndexHandle.transform.position, Is.EqualTo(markerBeforeNaN));
            Assert.That(_bridge.Right.LastResult, Is.Not.Null,
                "the handle application produced a fresh right proposal");
            Assert.That(_bridge.Left.LastResult, Is.Not.Null,
                "the handle application produced a fresh left proposal");
            Assert.That(_bridge.Right.LastResult.AllReached, Is.True,
                "both right-hand targets must be solver-reachable before the Router accepts them: " +
                Summarize(_bridge.Right));
            Assert.That(_bridge.Left.LastResult.AllReached, Is.True,
                "the left-hand target must be solver-reachable before the Router accepts it: " +
                Summarize(_bridge.Left));

            // Batchmode frame duration varies across a full suite. Wait for
            // the actual endpoints to converge, with a fixed frame ceiling,
            // rather than treating 30 unusually fast frames as elapsed time.
            for (int frame = 0; frame < 300; frame++)
            {
                yield return null;
                _bridge.Right.RefreshObservedStatus();
                _bridge.Left.RefreshObservedStatus();
                if (ResidualOf(_bridge.Right, 1) <= 0.002f &&
                    ResidualOf(_bridge.Right, 2) <= 0.002f &&
                    ResidualOf(_bridge.Left, 2) <= 0.002f)
                    break;
            }

            // Route consumed the bridge proposal for both sides.
            Assert.That(_router.ActiveProviderRight, Is.EqualTo((IHandPoseProvider)_bridge),
                "the router attributes the right frame to the lab bridge; writes=" +
                _router.ControlWrites(SeatedHandSide.Right) + "; right=" +
                Summarize(_bridge.Right));
            Assert.That(_router.ActiveProviderLeft, Is.EqualTo((IHandPoseProvider)_bridge),
                "the router attributes the left frame to the lab bridge");
            Assert.That(_router.ControlWrites(SeatedHandSide.Right), Is.GreaterThanOrEqualTo(1));
            Assert.That(_router.ControlWrites(SeatedHandSide.Left), Is.GreaterThanOrEqualTo(1));

            // ACTUAL BONES MOVED (joint rotation AND tip displacement).
            float rIndexRot = DegBetween(rIndexRotBefore, rIndex.localRotation);
            float rMiddleRot = DegBetween(rMiddleRotBefore, rMiddle.localRotation);
            float rNonTargetRot = DegBetween(rRingRotBefore, rRing.localRotation);
            float lThumbRot = DegBetween(lThumbRotBefore, lThumb.localRotation);
            float lMiddleRot = DegBetween(lMiddleRotBefore, lMiddle.localRotation);
            float rTipMoved = Vector3.Distance(rIndexTip.position, rTipBefore);
            float rMiddleTipMoved = Vector3.Distance(rMiddleTip.position,
                rMiddleTipBefore);
            float lTipMoved = Vector3.Distance(lMiddleTip.position, lTipBefore);
            Assert.That(rIndexRot, Is.GreaterThan(2f),
                "the right index joint visibly rotated (" + rIndexRot.ToString("F2") + " deg)");
            Assert.That(rTipMoved, Is.GreaterThan(0.002f),
                "the right index tip bone visibly moved (" + rTipMoved.ToString("F4") + " m)");
            Assert.That(rMiddleRot, Is.GreaterThan(2f),
                "the second right middle target visibly rotated its joint (" +
                rMiddleRot.ToString("F2") + " deg)");
            Assert.That(lMiddleRot, Is.GreaterThan(2f),
                "the left middle MCP visibly rotated (" + lMiddleRot.ToString("F2") + " deg)");
            Assert.That(rNonTargetRot, Is.LessThan(0.1f),
                "the non-target right ring finger stays at its accepted baseline (" +
                rNonTargetRot.ToString("F3") + " deg)");
            Assert.That(lThumbRot, Is.LessThan(0.1f),
                "the non-target left thumb stays at its accepted baseline (" +
                lThumbRot.ToString("F3") + " deg)");
            Assert.That(lTipMoved, Is.GreaterThan(0.002f),
                "the left middle tip bone visibly moved (" + lTipMoved.ToString("F4") + " m)");
            Assert.That(rMiddleTipMoved, Is.GreaterThan(0.002f),
                "the second right middle tip visibly moved (" +
                rMiddleTipMoved.ToString("F4") + " m)");

            // r12 (review): the residual is REACHED, not merely shown —
            // both sides' IK residuals sit inside the solver's own gate.
            float rResidual = ResidualOf(_bridge.Right, 1);
            float rMiddleResidual = ResidualOf(_bridge.Right, 2);
            float lResidual = ResidualOf(_bridge.Left, 2);
            float rIndexSolverResidual = SolverResidualOf(_bridge.Right, 1);
            float rMiddleSolverResidual = SolverResidualOf(_bridge.Right, 2);
            float lSolverResidual = SolverResidualOf(_bridge.Left, 2);
            var leftDriver = _left.GetComponentInChildren<HandRigDriver>(true);
            Vector3 leftModelAtAcceptedControls = PredictNativeEndpointWorld(
                leftPrediction, 2, leftDriver.LastControls);
            Transform lMiddleOrigin = FindBone(_left, "middle_03");
            Vector3 leftModelTipAtAcceptedControls = leftPrediction.SolverFrame.TransformPoint(
                leftPrediction.PredictedTipPositionRoot(2, leftDriver.LastControls));
            Transform lMiddleBase = FindBone(_left, "middle_base");
            Transform lMiddle01 = FindBone(_left, "middle_01");
            Transform lMiddle02 = FindBone(_left, "middle_02");
            Transform lMiddle03 = FindBone(_left, "middle_03");
            Transform lPalm = FindBone(_left, "hand.R.001_011");
            var leftProfile = leftDriver.nativeProfile;
            float expectedPalmWeight = (leftDriver.LastControls[4] +
                leftDriver.LastControls[8] + leftDriver.LastControls[12] +
                leftDriver.LastControls[16]) * 0.25f;
            float leftBaseRotationError = Quaternion.Angle(
                NativeExpectedLocalRotation(leftProfile, "middle_base",
                    leftDriver.LastControls[8]), lMiddleBase.localRotation);
            float leftMcpRotationError = Quaternion.Angle(
                NativeExpectedLocalRotation(leftProfile, "middle_01",
                    leftDriver.LastControls[8]), lMiddle01.localRotation);
            float leftPipRotationError = Quaternion.Angle(
                NativeExpectedLocalRotation(leftProfile, "middle_02",
                    leftDriver.LastControls[9]), lMiddle02.localRotation);
            float leftDipRotationError = Quaternion.Angle(
                NativeExpectedLocalRotation(leftProfile, "middle_03",
                    leftDriver.LastControls[10]), lMiddle03.localRotation);
            float leftPalmRotationError = Quaternion.Angle(
                NativeExpectedLocalRotation(leftProfile, "hand.R.001_011",
                    expectedPalmWeight), lPalm.localRotation);
            float leftModelActualError = Vector3.Distance(
                leftModelAtAcceptedControls, lMiddleTip.position);
            float leftModelTargetError = Vector3.Distance(
                leftModelAtAcceptedControls, lTarget);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[H05-104] scene=FingertipTargetLab " +
                "r_index_actual_error_m={0:F6} r_middle_actual_error_m={1:F6} " +
                "l_middle_actual_error_m={2:F6} r_index_solver_error_m={3:F6} " +
                "r_middle_solver_error_m={4:F6} l_middle_solver_error_m={5:F6} " +
                "r_index_tip_motion_m={6:F6} r_middle_tip_motion_m={7:F6} " +
                "l_middle_tip_motion_m={8:F6} r_index_rotation_deg={9:F3} " +
                "r_middle_rotation_deg={10:F3} l_middle_rotation_deg={11:F3} " +
                "right_router_writes={12} left_router_writes={13} " +
                "right_bridge_attributed={14} left_bridge_attributed={15} " +
                "l_middle_model_actual_error_m={16:F6} " +
                "l_middle_model_target_error_m={17:F6} " +
                "l_c8_expected={18:F6} l_c8_applied={19:F6} " +
                "l_c9_expected={20:F6} l_c9_applied={21:F6} " +
                "l_c10_expected={22:F6} l_c10_applied={23:F6}",
                rResidual, rMiddleResidual, lResidual, rIndexSolverResidual,
                rMiddleSolverResidual, lSolverResidual, rTipMoved, rMiddleTipMoved,
                lTipMoved, rIndexRot, rMiddleRot, lMiddleRot,
                _router.ControlWrites(SeatedHandSide.Right),
                _router.ControlWrites(SeatedHandSide.Left),
                _router.ActiveProviderRight == (IHandPoseProvider)_bridge,
                _router.ActiveProviderLeft == (IHandPoseProvider)_bridge,
                leftModelActualError, leftModelTargetError,
                leftControls[8], leftDriver.LastControls[8],
                leftControls[9], leftDriver.LastControls[9],
                leftControls[10], leftDriver.LastControls[10]));
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[H05-104-DIAG] left_tip_origin_error_m={0:F6} " +
                "left_end_marker_error_m={1:F6} " +
                "left_base_rotation_error_deg={2:F4} " +
                "left_mcp_rotation_error_deg={3:F4} " +
                "left_pip_rotation_error_deg={4:F4} " +
                "left_dip_rotation_error_deg={5:F4} " +
                "left_palm_rotation_error_deg={6:F4} " +
                "left_actual_origin_root={7} left_predicted_origin_root={8}",
                Vector3.Distance(leftModelTipAtAcceptedControls, lMiddleOrigin.position),
                leftModelActualError,
                leftBaseRotationError, leftMcpRotationError,
                leftPipRotationError, leftDipRotationError,
                leftPalmRotationError,
                leftPrediction.SolverFrame.InverseTransformPoint(lMiddleOrigin.position),
                leftPrediction.SolverFrame.InverseTransformPoint(
                    leftModelTipAtAcceptedControls)));
            Debug.Log("[H05-104-DIAG] right_local_rig=" + LocalRigState(_right) +
                " left_local_rig=" + LocalRigState(_left));
            Vector3[] predictedMiddleChain =
            {
                leftPrediction.PredictedChainBonePositionRoot(2, 0, leftDriver.LastControls),
                leftPrediction.PredictedChainBonePositionRoot(2, 1, leftDriver.LastControls),
                leftPrediction.PredictedChainBonePositionRoot(2, 2, leftDriver.LastControls),
            };
            Transform[] actualMiddleChain = { lMiddle01, lMiddle02, lMiddle03 };
            var chainErrors = new System.Text.StringBuilder();
            for (int chainIndex = 0; chainIndex < actualMiddleChain.Length; chainIndex++)
            {
                Vector3 actualRoot = leftPrediction.SolverFrame.InverseTransformPoint(
                    actualMiddleChain[chainIndex].position);
                chainErrors.Append("j").Append(chainIndex + 1)
                    .Append("_error_m=").Append(Vector3.Distance(
                        actualRoot, predictedMiddleChain[chainIndex]).ToString("F6",
                            CultureInfo.InvariantCulture))
                    .Append("_actual=").Append(VectorInvariant(actualRoot))
                    .Append("_predicted=").Append(VectorInvariant(
                        predictedMiddleChain[chainIndex])).Append(' ');
            }
            Debug.Log("[H05-104-KIN] " + chainErrors);
            Assert.That(rResidual, Is.LessThan(0.002f),
                "the right index target is REACHED by the solver (residual " +
                rResidual.ToString("F4") + " m; the r11 mismatch was the " +
                "world-vs-rig-root frame boundary, fixed in the lab); " +
                Summarize(_bridge.Right));
            Assert.That(lResidual, Is.LessThan(0.002f),
                "the left middle target is REACHED by the solver (residual " +
                lResidual.ToString("F4") + " m)");
            Assert.That(rMiddleResidual, Is.LessThan(0.002f),
                "the second same-hand target is REACHED by the solver (residual " +
                rMiddleResidual.ToString("F4") + " m)");
            Assert.That(Vector3.Distance(rIndexTip.position, rTarget), Is.LessThan(0.002f),
                "the real right index end node reaches the manual target");
            Assert.That(Vector3.Distance(rMiddleTip.position, rMiddleTarget), Is.LessThan(0.002f),
                "the real right middle end node reaches the second manual target");
            Assert.That(Vector3.Distance(lMiddleTip.position, lTarget), Is.LessThan(0.002f),
                "the real left middle end node reaches the manual target");

            // r12 (review): the labels are the SCENE's own — the runner
            // builds world-space TextMeshes per active target, carrying
            // identity + numeric residual + reached/refusal status.
            yield return null; // one frame for the runner to refresh labels
            TextMesh rLabel = RunnerLabel("R_index");
            TextMesh rMiddleLabel = RunnerLabel("R_middle");
            TextMesh lLabel = RunnerLabel("L_middle");
            Assert.That(rLabel, Is.Not.Null,
                "the runner's own R_index label exists in the unaugmented scene");
            Assert.That(rMiddleLabel, Is.Not.Null,
                "the runner's own R_middle label exists in the unaugmented scene");
            Assert.That(lLabel, Is.Not.Null,
                "the runner's own L_middle label exists in the unaugmented scene");
            Assert.That(rLabel.text, Does.Contain("R_index")
                , "the scene label carries the target identity");
            Assert.That(rLabel.text, Does.Contain("REACHED"),
                "the scene label carries actual end-node reach: " + rLabel.text);
            Assert.That(rLabel.text, Does.Contain("target="));
            Assert.That(rLabel.text, Does.Contain("actual="));
            Assert.That(rLabel.text, Does.Contain("err="));
            Assert.That(rMiddleLabel.text, Does.Contain("REACHED"),
                "the second same-hand fingertip label reports measured reach");
            Assert.That(lLabel.text, Does.Contain("L_middle"),
                "the scene label carries the target identity");

            Capture("h05104-r12-savedscene-handles.png",
                "H05-104 r12: SAVED FingertipTargetLab.unity; targets applied through " +
                "the real FingertipTargetHandle components; the labels are the " +
                "scene's own (runner-built world-space TextMeshes, no test overlay); " +
                "actual Elena bones driven through the production HandInputRouter; " +
                "R_index residual=" + rResidual.ToString("F4") + "m R_middle residual=" +
                rMiddleResidual.ToString("F4") + "m L_middle residual=" +
                lResidual.ToString("F4") + "m");

            // r12 (review): the honest unreachable status — an OUT-OF-PLANE
            // target (world +Z off the curl plane) is a legal input but the
            // planar curl chain stalls at its plane; the lab reports the
            // typed refusal and the scene's own label carries it.
            var runner = UnityEngine.Object.FindAnyObjectByType<FingertipTargetLabRunner>();
            Assert.That(runner, Is.Not.Null, "the saved scene contains the reset control");
            Assert.That(runner.ResetHand("R"), Is.True,
                "the right-hand reset clears only the right target epoch");
            Assert.That(_bridge.Right.Targets.Count, Is.EqualTo(0));
            Assert.That(_bridge.Left.Targets.ContainsKey(2), Is.True,
                "resetting the right hand preserves the left target");
            yield return RunRoute(2);
            Assert.That(_bridge.Left.LastResult, Is.Not.Null,
                "the left-hand proposal continues after a right-only reset");
            Vector3 outOfPlane = FindBone(_right, "index_03.R_end").position
                                 + new Vector3(0f, 0f, 0.01f);
            rIndexHandle.ApplyPosition(outOfPlane);
            Assert.That(_bridge.Right.LastResult, Is.Not.Null,
                "the out-of-plane target produces an explicit solver result");
            Vector3 rTipBeforeRefusedTarget = rIndexTip.position;
            yield return RunRoute(30);
            Assert.That(Vector3.Distance(rIndexTip.position, rTipBeforeRefusedTarget),
                Is.LessThan(1e-5f),
                "a nonconverged target does not apply a best-effort pose to the bones");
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

        static float SolverResidualOf(FingertipTargetLab lab, int digit)
        {
            foreach (var s in lab.LastStatuses)
                if (s.Digit == digit) return s.SolverResidualM;
            return float.NaN;
        }

        static string Summarize(FingertipTargetLab lab)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("allReached=").Append(lab.LastResult != null && lab.LastResult.AllReached);
            foreach (var status in lab.LastStatuses)
                sb.Append(" digit=").Append(status.Digit)
                    .Append(" actualErr=").Append(status.ResidualM.ToString("F5"))
                    .Append(" solverErr=").Append(status.SolverResidualM.ToString("F5"))
                    .Append(" refusal=").Append(status.Refusal ?? "none");
            return sb.ToString();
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
            Transform rIndexTip = FindBone(_right, "index_03.R_end");
            Assert.That(lIndex && rIndexTip, Is.True);
            Vector3 lIndexBefore = lIndex.position;

            // Right-side target THROUGH the right index handle.
            var rightLab = _bridge.Right;
            foreach (var h in SceneHandles())
                if (h.Side == "R" && h.Digit == 1)
                    h.ApplyPosition(rightLab.CurlPlaneTargetWorld(1, 0.02f));
            yield return RunRoute(30);

            float lDrift = Vector3.Distance(lIndex.position, lIndexBefore);
            Assert.That(lDrift, Is.LessThan(0.002f),
                "the untouched left hand stayed at its baseline (" +
                lDrift.ToString("F4") + " m drift)");
            Assert.That(_router.ControlWrites(SeatedHandSide.Left), Is.EqualTo(0),
                "no control writes for the side without targets");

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
            _bridge.Right.SetTarget(1, FindBone(_right, "index_03.R_end").position);
            var acceptedInput = _bridge.Right.LatestTargetInputs[1];
            long oldEpoch = _bridge.Right.TargetEpoch;
            // Warm-up tolerance: the first PlayMode frames after a scene
            // load may carry no route write yet (dt=0, first driver bind);
            // wait until the route consumed the proposal, up to 15 frames.
            for (int i = 0; i < 15 && _router.ControlWrites(SeatedHandSide.Right) < 1; i++)
                yield return null;
            Assert.That(_router.ControlWrites(SeatedHandSide.Right), Is.GreaterThanOrEqualTo(1));

            _bridge.Right.ClearAll();
            Assert.That(_bridge.Right.TargetEpoch, Is.EqualTo(oldEpoch + 1));
            Assert.That(_bridge.Right.LatestTargetInputs[1].Active, Is.False);
            Assert.That(_bridge.Right.TryApplyTargetInput(acceptedInput,
                out var oldEpochRefusal), Is.False);
            Assert.That(oldEpochRefusal, Is.EqualTo("stale-or-unrecognized-epoch"));
            yield return RunRoute(3);
            Assert.That(_bridge.Right.LastResult, Is.Null,
                "with no targets the lab contributes nothing");
            Assert.That(_router.ActiveProviderRight, Is.Null,
                "the router revoked the bridge when it stopped proposing");
            FingertipTargetHandle rightHandle = null;
            foreach (var handle in SceneHandles())
                if (handle.Side == "R" && handle.Digit == 1)
                    rightHandle = handle;
            Assert.That(rightHandle, Is.Not.Null);
            Assert.That(Vector3.Distance(rightHandle.transform.position,
                rightHandle.InitialWorldPosition), Is.LessThan(1e-6f),
                "clearing targets returns the visible marker to its saved-scene position");
            Capture("h05104-r12-cleared.png",
                "H05-104 r12: SAVED scene after ClearAll — the lab stops proposing " +
                "and the route falls back (no active provider on the right)");
            yield return null;
        }
    }
}
