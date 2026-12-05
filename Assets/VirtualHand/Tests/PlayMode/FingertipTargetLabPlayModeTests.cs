// Task-owned H05-104 r9 (review rework): the REAL-Elena PlayMode gate the
// v1 spec acceptance demands — actual Elena L/R prefabs in PlayMode,
// ARBITRARY two-fingertip target combinations routed through the existing
// production HandInputRouter path (no test-side Transform writes, no second
// router), visibly moving the ACTUAL bones; left/right and non-target
// channels stay independent; a refusal case; and a desktop capture with
// labels. Wiring mirrors the accepted H05-101 real-Elena pattern and the
// r7/r8 route-proof harness (bridge as the router's provider, the router's
// own Update as the single per-frame drive). Captures render synchronously
// through a RenderTexture — WaitForEndOfFrame never fires under batchmode.
using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.H05;

namespace Neuralife.VirtualHand.PlayTests
{
    public class FingertipTargetLabPlayModeTests
    {
        const string PrefabL = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab";
        const string PrefabR = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";
        const string RigR = "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset";

        /// <summary>Frames the route is run to settle a target.</summary>
        const int SettleFrames = 25;

        GameObject _root;
        GameObject _left, _right;
        FingertipTargetLabBridge _bridge;
        FingertipTargetLabRunner _runner;
        HandInputRouter _router;
        FingertipIkPoseProvider _providerL, _providerR;
        HandRigDriver _driverL, _driverR;
        Camera _camera;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _root = new GameObject("H05-104 playmode root");

            // A real camera FIRST: the runner's status canvas resolves
            // Camera.main at Awake, and the captures need rendered pixels.
            var cameraGo = new GameObject("lab camera");
            cameraGo.transform.SetParent(_root.transform, false);
            cameraGo.transform.position = new Vector3(0f, 1.05f, 1.35f);
            cameraGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 1f, 0.35f) - cameraGo.transform.position);
            _camera = cameraGo.AddComponent<Camera>();
            _camera.tag = "MainCamera";
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0.08f, 0.09f, 0.12f);
            _camera.fieldOfView = 55f;

            var prefabL = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabL);
            var prefabR = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabR);
            Assert.That(prefabL, Is.Not.Null, "real left Elena prefab exists");
            Assert.That(prefabR, Is.Not.Null, "real right Elena prefab exists");

            _left = UnityEngine.Object.Instantiate(prefabL, _root.transform);
            _left.name = "Hand_L";
            _left.transform.localPosition = new Vector3(0.25f, 1f, 0.35f);
            _right = UnityEngine.Object.Instantiate(prefabR, _root.transform);
            _right.name = "Hand_R";
            _right.transform.localPosition = new Vector3(-0.25f, 1f, 0.35f);

            // Real rig profile: the RIGHT profile drives both sides exactly
            // as the accepted builder does (the mirrored left instance is
            // still the REAL left prefab bones; the builder binds the right
            // geometry to the left rig when no left profile exists).
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(RigR);
            Assert.That(profile, Is.Not.Null);
            Assert.That(profile.IsValid, Is.True);
            _providerR = FingertipIkPoseProvider.BuildFromProfile(
                profile, _right.transform, "R", null);
            _providerL = FingertipIkPoseProvider.BuildFromProfile(
                profile, _left.transform, "L", null);

            _bridge = _root.AddComponent<FingertipTargetLabBridge>();
            _bridge.Bind(new FingertipTargetLab(_providerL, "L"),
                         new FingertipTargetLab(_providerR, "R"));

            _router = _root.AddComponent<HandInputRouter>();
            _router.providers = new IHandPoseProvider[] { _bridge };

            _runner = _root.AddComponent<FingertipTargetLabRunner>();
            _runner.Bridge = _bridge;
            _runner.Router = _router;

            _driverL = _left.GetComponentInChildren<HandRigDriver>(true);
            _driverR = _right.GetComponentInChildren<HandRigDriver>(true);
            Assert.That(_driverL, Is.Not.Null, "left prefab carries the production driver");
            Assert.That(_driverR, Is.Not.Null, "right prefab carries the production driver");

            yield return null; // let PlayMode lifecycle run Awake/OnEnable
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            UnityEngine.Object.Destroy(_root);
            yield return null;
        }

        /// <summary>Drives the natural route for N frames (router's own
        /// Update is the single per-frame drive since r8).</summary>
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

        static float DegBetween(Quaternion a, Quaternion b) => Quaternion.Angle(a, b);

        /// <summary>
        /// Synchronous labeled capture: render the lab camera into a
        /// RenderTexture and encode PNG — no WaitForEndOfFrame (that event
        /// never fires under batchmode and hangs the test). Yellow marker
        /// spheres show where the targets sit; the runner's status canvas
        /// shows residual/reached per target.
        /// </summary>
        void Capture(string filename, string label,
            System.Collections.Generic.List<Vector3> markers)
        {
            var markerParent = new GameObject("target markers");
            markerParent.transform.SetParent(_root.transform, false);
            if (markers != null)
                foreach (var p in markers)
                {
                    var m = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    m.name = "target";
                    m.transform.SetParent(markerParent.transform, false);
                    m.transform.position = p;
                    m.transform.localScale = Vector3.one * 0.008f;
                    m.GetComponent<Renderer>().material.color =
                        new Color(1f, 0.85f, 0.1f);
                }

            const int w = 1024, h = 768;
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
                label + "\ncaptured by GLM-H05-104 r9 PlayMode acceptance; " +
                "software simulation only, no device/clinical validation\n");
        }

        static string CapturePath(string name)
        {
            // deterministic: <worktree>/evidence/GLM-H05-104/<name>
            // (Application.dataPath is <worktree>/Assets in the editor)
            return Path.Combine(Application.dataPath, "..", "evidence",
                "GLM-H05-104", name);
        }

        /// <summary>
        /// THE acceptance core: arbitrary two-fingertip combinations on BOTH
        /// hands through the production route move the ACTUAL bones —
        /// asserted as BOTH a joint-rotation delta AND a tip-bone
        /// world-position delta through the driver endpoint.
        /// </summary>
        [UnityTest]
        public IEnumerator TwoTipCombos_BothHands_BonesMoveThroughRouter()
        {
            // Baseline bone poses before any target is set.
            Transform rIndex = FindBone(_right, "index_01");
            Transform rIndexTip = FindBone(_right, "index_03");
            Transform lThumb = FindBone(_left, "thumb_base");
            Transform lMiddleTip = FindBone(_left, "middle_03");
            Assert.That(rIndex, Is.Not.Null);
            Assert.That(rIndexTip, Is.Not.Null);
            Assert.That(lThumb, Is.Not.Null);
            Assert.That(lMiddleTip, Is.Not.Null);
            Quaternion rIndexRotBefore = rIndex.localRotation;
            Quaternion lThumbRotBefore = lThumb.localRotation;
            Vector3 rTipBefore = rIndexTip.position;
            Vector3 lTipBefore = lMiddleTip.position;

            // ARBITRARY combinations: right = index+little pinch, left =
            // thumb+middle. The combos are deliberately asymmetric to prove
            // no channel is hardcoded. Offsets are ~0.06 m: a clearly
            // visible fingertip displacement the IK must reach.
            _bridge.Right.SetTarget(1, _providerR.TipBindPosition(1) +
                new Vector3(0.00f, -0.06f, 0.02f));                       // index
            _bridge.Right.SetTarget(4, _providerR.TipBindPosition(4) +
                new Vector3(0.02f, 0.00f, -0.03f));                       // little
            _bridge.Left.SetTarget(0, _providerL.TipBindPosition(0) +
                new Vector3(0.02f, -0.04f, 0f));                          // thumb
            _bridge.Left.SetTarget(2, _providerL.TipBindPosition(2) +
                new Vector3(0f, -0.06f, 0.02f));                          // middle
            Assert.That(_bridge.Right.LastResult, Is.Not.Null);
            Assert.That(_bridge.Left.LastResult, Is.Not.Null);

            yield return RunRoute(SettleFrames);

            // The route CONSUMED the bridge proposal for both sides.
            Assert.That(_router.ActiveProviderRight, Is.EqualTo((IHandPoseProvider)_bridge),
                "the router attributes the right frame to the lab bridge");
            Assert.That(_router.ActiveProviderLeft, Is.EqualTo((IHandPoseProvider)_bridge),
                "the router attributes the left frame to the lab bridge");
            Assert.That(_router.ControlWrites(SeatedHandSide.Right), Is.GreaterThanOrEqualTo(1));
            Assert.That(_router.ControlWrites(SeatedHandSide.Left), Is.GreaterThanOrEqualTo(1));

            // ACTUAL BONES MOVED through the driver endpoint: the proximal
            // joint rotated AND the tip bone displaced in world space.
            float rIndexRot = DegBetween(rIndexRotBefore, rIndex.localRotation);
            float lThumbRot = DegBetween(lThumbRotBefore, lThumb.localRotation);
            float rTipMoved = Vector3.Distance(rIndexTip.position, rTipBefore);
            float lTipMoved = Vector3.Distance(lMiddleTip.position, lTipBefore);
            Assert.That(rIndexRot, Is.GreaterThan(2f),
                "the right index joint visibly rotated (" + rIndexRot.ToString("F2") + " deg)");
            Assert.That(rTipMoved, Is.GreaterThan(0.002f),
                "the right index TIP bone visibly moved (" + rTipMoved.ToString("F4") + " m)");
            Assert.That(lThumbRot, Is.GreaterThan(2f),
                "the left thumb joint visibly rotated (" + lThumbRot.ToString("F2") + " deg)");
            Assert.That(lTipMoved, Is.GreaterThan(0.002f),
                "the left middle TIP bone visibly moved (" + lTipMoved.ToString("F4") + " m)");

            var markers = new System.Collections.Generic.List<Vector3>
            {
                _providerR.TipBindPosition(1) + new Vector3(0.00f, -0.06f, 0.02f),
                _providerR.TipBindPosition(4) + new Vector3(0.02f, 0.00f, -0.03f),
                _providerL.TipBindPosition(0) + new Vector3(0.02f, -0.04f, 0f),
                _providerL.TipBindPosition(2) + new Vector3(0f, -0.06f, 0.02f),
            };
            Capture("h05104-twotip-bones.png",
                "H05-104: two-fingertip combos (R: index+little, L: thumb+middle) " +
                "routed through HandInputRouter; actual Elena bones driven; " +
                "yellow spheres = fingertip targets", markers);
            yield return null;
        }

        [UnityTest]
        public IEnumerator SidesAndNonTargetChannels_StayIndependent()
        {
            // Only the RIGHT index gets a target: the LEFT hand must not move.
            Transform lIndex = FindBone(_left, "index_01");
            Transform rIndex = FindBone(_right, "index_01");
            Transform rIndexTip = FindBone(_right, "index_03");
            Assert.That(lIndex && rIndex && rIndexTip, Is.True);
            Quaternion rIndexRotBefore = rIndex.localRotation;
            Vector3 rTipBefore = rIndexTip.position;
            Vector3 lIndexBefore = lIndex.position;

            _bridge.Right.SetTarget(1, _providerR.TipBindPosition(1) +
                new Vector3(0f, -0.05f, 0f));
            yield return RunRoute(SettleFrames);

            float lDrift = Vector3.Distance(lIndex.position, lIndexBefore);
            Assert.That(lDrift, Is.LessThan(0.002f),
                "the untouched left hand stayed at its baseline (" +
                lDrift.ToString("F4") + " m drift)");
            Assert.That(_router.ControlWrites(SeatedHandSide.Left), Is.EqualTo(0),
                "no control writes for the side without targets");

            // The targeted side moved (rotation + tip displacement). The
            // 25-frame smoothing window leaves the index MCP at ~1.8 deg
            // (measured); the TIP displacement is the primary evidence.
            float rIndexRot = DegBetween(rIndexRotBefore, rIndex.localRotation);
            float rTipMoved = Vector3.Distance(rIndexTip.position, rTipBefore);
            Assert.That(rIndexRot, Is.GreaterThan(1.5f),
                "the targeted index joint rotated (" + rIndexRot.ToString("F2") + " deg)");
            Assert.That(rTipMoved, Is.GreaterThan(0.002f),
                "the targeted index TIP bone moved (" + rTipMoved.ToString("F4") + " m)");

            Capture("h05104-independence.png",
                "H05-104: only the right index targeted — the left hand stays at " +
                "baseline (side independence); yellow sphere = target",
                new System.Collections.Generic.List<Vector3>
                {
                    _providerR.TipBindPosition(1) + new Vector3(0f, -0.05f, 0f),
                });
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
            _bridge.Right.SetTarget(1, _providerR.TipBindPosition(1));
            yield return RunRoute(2);
            Assert.That(_router.ControlWrites(SeatedHandSide.Right), Is.GreaterThanOrEqualTo(1));

            _bridge.Right.ClearAll();
            yield return RunRoute(2);
            Assert.That(_bridge.Right.LastResult, Is.Null,
                "with no targets the lab contributes nothing");
            Assert.That(_router.ActiveProviderRight, Is.Null,
                "the router revoked the bridge when it stopped proposing");
            Capture("h05104-cleared.png",
                "H05-104: targets cleared — the lab stops proposing, the route falls back",
                null);
            yield return null;
        }
    }
}
