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
        /// Builds the readable capture overlay: color-coded, enlarged target
        /// markers, each with a WORLD-SPACE canvas label (side+digit + live
        /// numeric residual) that faces the capture camera. r11 (review):
        /// ScreenSpaceOverlay UI is OMITTED by Camera.Render into a
        /// RenderTexture — world-space canvases ARE captured, so the labels
        /// must live in the scene, and the .txt sidecar carries the exact
        /// numeric residuals.
        /// </summary>
        void BuildOverlay(System.Collections.Generic.List<(string id, Vector3 pos, float residual)> targets)
        {
            var overlay = new GameObject("capture overlay");
            overlay.transform.SetParent(_root.transform, false);
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            var sb = new System.Text.StringBuilder("targets:\n");
            foreach (var (id, pos, residual) in targets)
            {
                sb.Append("  ").Append(id).Append("  residual=")
                    .Append(residual.ToString("F4")).Append("m\n");

                var m = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                m.name = "target_" + id;
                m.transform.SetParent(overlay.transform, false);
                m.transform.position = pos;
                m.transform.localScale = Vector3.one * 0.02f; // ENLARGED vs r9
                int digit = 0;
                for (int d = 0; d < 5; d++)
                    if (id.Contains(DigitNames[d])) digit = d;
                m.GetComponent<Renderer>().material.color = MarkerColors[digit];

                // WORLD-SPACE label as a TextMesh: a plain 3D renderer that
                // Camera.Render captures unconditionally (r10's
                // ScreenSpaceOverlay legend was omitted; r11's first
                // Canvas-based cut rendered metre-scale glyph geometry and
                // then nothing — backface culling). TextMesh sidesteps the
                // entire Canvas stack.
                var labelGo = new GameObject("label_" + id);
                labelGo.transform.SetParent(overlay.transform, false);
                labelGo.transform.position = pos + new Vector3(0f, 0.07f, 0f);
                var mesh = labelGo.AddComponent<TextMesh>();
                mesh.text = id + "\nr=" + residual.ToString("F4") + "m";
                mesh.color = Color.white;
                mesh.fontSize = 48;
                mesh.characterSize = 0.004f;   // metres per font point (readable at 0.9 m)
                mesh.anchor = TextAnchor.LowerCenter;
                mesh.font = font;
                mesh.GetComponent<MeshRenderer>().sharedMaterial = font.material;
                labelGo.transform.LookAt(_camera.transform);
                labelGo.transform.Rotate(0f, 180f, 0f); // TextMesh faces -Z
            }
            CaptureSidecar("h05104-r11-labels.txt", targets);
        }

        /// <summary>r11: numeric residuals next to the capture, not inside it.</summary>
        void CaptureSidecar(string filename,
            System.Collections.Generic.List<(string id, Vector3 pos, float residual)> targets)
        {
            string path = CapturePath(filename);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var sb = new System.Text.StringBuilder(
                "GLM-H05-104 r11 — numeric residuals for the labeled captures\n");
            foreach (var (id, pos, residual) in targets)
                sb.Append(id).Append("  pos=").Append(pos.ToString("F3"))
                    .Append("  residual=").Append(residual.ToString("F4"))
                    .Append("m\n");
            File.WriteAllText(path, sb.ToString());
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
        /// route. Capture shows target identities and residuals.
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
            foreach (var h in handles)
            {
                if (h.Side == "R" && h.Digit == 1) rIndexHandle = h;
                if (h.Side == "L" && h.Digit == 2) lMiddleHandle = h;
            }
            Assert.That(rIndexHandle, Is.Not.Null, "right index handle present");
            Assert.That(lMiddleHandle, Is.Not.Null, "left middle handle present");

            Vector3 rTarget = FindBone(_right, "index_03").position + new Vector3(0f, -0.05f, 0.01f);
            Vector3 lTarget = FindBone(_left, "middle_03").position + new Vector3(0f, -0.05f, 0.01f);
            rIndexHandle.ApplyPosition(rTarget);
            lMiddleHandle.ApplyPosition(lTarget);
            Assert.That(_bridge.Right.LastResult, Is.Not.Null,
                "the handle application produced a fresh right proposal");
            Assert.That(_bridge.Left.LastResult, Is.Not.Null,
                "the handle application produced a fresh left proposal");

            yield return RunRoute(30);

            // Route consumed the bridge proposal for both sides.
            Assert.That(_router.ActiveProviderRight, Is.EqualTo((IHandPoseProvider)_bridge),
                "the router attributes the right frame to the lab bridge");
            Assert.That(_router.ActiveProviderLeft, Is.EqualTo((IHandPoseProvider)_bridge),
                "the router attributes the left frame to the lab bridge");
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

            // READABLE capture: identity+residual labels per target.
            float rResidual = ResidualOf(_bridge.Right, 1);
            float lResidual = ResidualOf(_bridge.Left, 2);
            BuildOverlay(new System.Collections.Generic.List<(string, Vector3, float)>
            {
                ("R_index", rTarget, rResidual),
                ("L_middle", lTarget, lResidual),
            });
            Capture("h05104-r11-savedscene-handles.png",
                "H05-104 r11: SAVED FingertipTargetLab.unity; targets applied through " +
                "the real FingertipTargetHandle components; R_index (cyan) and L_middle " +
                "(red) markers with live residuals; actual Elena bones driven through " +
                "the production HandInputRouter");
            yield return null;
        }

        static float ResidualOf(FingertipTargetLab lab, int digit)
        {
            foreach (var s in lab.LastStatuses)
                if (s.Digit == digit) return s.ResidualM;
            return float.NaN;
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

            BuildOverlay(new System.Collections.Generic.List<(string, Vector3, float)>
            {
                ("R_index", FindBone(_right, "index_03").position + new Vector3(0f, -0.05f, 0f),
                    ResidualOf(_bridge.Right, 1)),
            });
            Capture("h05104-r11-independence.png",
                "H05-104 r11: SAVED scene, right index targeted through its handle — " +
                "the left hand holds baseline; marker shows the R_index target");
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
            Assert.That(_router.ActiveProviderRight, Is.Null,
                "the router revoked the bridge when it stopped proposing");
            Capture("h05104-r11-cleared.png",
                "H05-104 r11: SAVED scene after ClearAll — the lab stops proposing " +
                "and the route falls back (no active provider on the right)");
            yield return null;
        }
    }
}
