// Task-owned H05-104: the built lab scene must exist, carry both hands,
// draggable handles and a bridge whose proposals reach the production
// Router/Host route. Builder-side test (editor assembly).
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.H05;
using Neuralife.VirtualHand.EditorTools;

namespace Neuralife.VirtualHand.Tests
{
    public class FingertipTargetLabBuilderTests
    {
        [Test]
        public void Build_CreatesDeterministicTwoHandLab_WithHandlesAndBridge()
        {
            var root = FingertipTargetLabBuilder.Build();
            try
            {
                Assert.That(root, Is.Not.Null);
                Assert.That(root.name, Is.EqualTo(FingertipTargetLabBuilder.RootName));

                var bridge = root.GetComponent<FingertipTargetLabBridge>();
                Assert.That(bridge, Is.Not.Null, "the bridge is present");
                Assert.That(bridge.Left, Is.Not.Null, "the left lab is bound");
                Assert.That(bridge.Right, Is.Not.Null, "the right lab is bound");

                // r7: the PRODUCTION router is in the scene and the bridge
                // is a registered provider (the review's headline finding).
                var router = root.GetComponent<HandInputRouter>();
                Assert.That(router, Is.Not.Null,
                    "the production HandInputRouter is present in the scene");
                Assert.That(router.providers,
                    Does.Contain((IHandPoseProvider)bridge),
                    "the bridge is registered as a router provider");
                var runner = root.GetComponent<FingertipTargetLabRunner>();
                Assert.That(runner, Is.Not.Null, "the runner is present");
                Assert.That(runner.Router, Is.EqualTo(router),
                    "the runner drives the production router");
                Assert.That(runner.Bridge, Is.EqualTo(bridge));

                // 5 draggable handles per hand
                Assert.That(
                    root.transform.childCount, Is.GreaterThanOrEqualTo(10),
                    "five target handles per hand are present");

                // handles carry the handle component and start on the tip
                int handles = 0;
                foreach (Transform child in root.transform)
                {
                    var handle = child.GetComponent<FingertipTargetHandle>();
                    if (handle == null) continue;
                    handles++;

                    var hitCollider = handle.GetComponent<SphereCollider>();
                    Assert.That(hitCollider, Is.Not.Null,
                        child.name + " owns the pointer collider with its drag handler");
                    Assert.That(handle.GetComponentsInChildren<Collider>(true),
                        Has.Length.EqualTo(1),
                        child.name + " has no primitive child collider to intercept OnMouseDrag");
                    Assert.That(hitCollider.radius,
                        Is.EqualTo(FingertipTargetHandle.MarkerColliderRadius).Within(0.000001f));

                    Vector3 markerOffset = FingertipTargetHandle.MarkerOffset(
                        handle.Side, handle.Digit);
                    Assert.That(Vector3.Distance(hitCollider.center, markerOffset),
                        Is.LessThan(0.000001f),
                        child.name + " collider sits on the visible marker");
                    var body = child.Find("body");
                    Assert.That(body, Is.Not.Null,
                        child.name + " has a visible digit marker");
                    Assert.That(body.GetComponent<Collider>(), Is.Null,
                        child.name + " visible primitive does not intercept the parent drag script");
                    Assert.That(Vector3.Distance(body.localPosition, markerOffset),
                        Is.LessThan(0.000001f));
                    Assert.That(body.localScale.x,
                        Is.EqualTo(FingertipTargetHandle.MarkerVisualScale).Within(0.000001f));
                }
                Assert.That(handles, Is.EqualTo(10),
                    "10 handles (5 digits x 2 hands)");

                var rightHand = root.transform.Find("Hand_R").gameObject;
                var rightIndex = root.transform.Find("Target_R_Index").gameObject;
                var rebuilt = FingertipTargetLabBuilder.Build();
                Assert.That(rebuilt, Is.SameAs(root),
                    "building an already loaded lab reuses its scene root");
                Assert.That(root.transform.Find("Hand_R").gameObject,
                    Is.SameAs(rightHand),
                    "a rebuild preserves the hand prefab instance and scene IDs");
                Assert.That(root.transform.Find("Target_R_Index").gameObject,
                    Is.SameAs(rightIndex),
                    "a rebuild preserves target handle objects and scene IDs");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                // close an additively-opened lab scene so leftover prefab
                // instances don't leak into the run; if the lab IS the
                // active scene (first build reuses the runner's untitled
                // scene) it cannot be closed — an empty scene is harmless
                var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                for (int i = UnityEngine.SceneManagement.SceneManager.sceneCount - 1;
                     i >= 0; i--)
                {
                    var s = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                    if (s.path == FingertipTargetLabBuilder.ScenePath
                        && s.handle != active.handle)
                        UnityEditor.SceneManagement.EditorSceneManager.CloseScene(s, true);
                }
            }
        }

        [Test]
        public void Bridge_ServesManualCategory_AndNullWithoutTargets()
        {
            var monitorGo = new GameObject("bridge-only");
            try
            {
                var bridge = monitorGo.AddComponent<FingertipTargetLabBridge>();
                Assert.That(bridge.SourceCategory, Is.EqualTo("manual"),
                    "dragged targets are manual input, never device/measured");
                Assert.That(bridge.GetPose(SeatedHandSide.Left), Is.Null,
                    "no targets: the bridge contributes nothing");
                Assert.That(bridge.GetPose(SeatedHandSide.Right), Is.Null);
            }
            finally { UnityEngine.Object.DestroyImmediate(monitorGo); }
        }

        [Test]
        public void RebuiltBridge_SelfHealsAfterFreshInstance()
        {
            // r6 reopened-scene regression: a FRESH bridge component (what a
            // reopened FingertipTargetLab.unity delivers: non-serialized
            // labs are null) rebuilds its labs from the serialized anchors
            // on first access, serves the Router contract, and lazily
            // resolved handles drive the rebuilt labs.
            var root = FingertipTargetLabBuilder.Build();
            try
            {
                // capture the built wiring for the fresh-instance probe
                var wired = root.GetComponent<FingertipTargetLabBridge>();
                Assert.That(wired.Left, Is.Not.Null);
                Assert.That(wired.Right, Is.Not.Null);

                // A fresh instance = exactly what a scene reopen deserializes:
                // serialized fields only, labs null. The HAND ROOTS are the
                // real prefab instances the builder produced (a reopened
                // scene keeps them; only the non-serialized labs vanish).
                var fresh = new GameObject("H05-104 fresh bridge");
                try
                {
                    var bridge = fresh.AddComponent<FingertipTargetLabBridge>();
                    Assert.That(bridge.Left, Is.Null,
                        "a fresh bridge has no labs until the anchors resolve");

                    // Give it the SAME real hand roots the builder produced
                    // (the provider needs the actual bone chains).
                    var handL = root.transform.Find("Hand_L");
                    var handR = root.transform.Find("Hand_R");
                    Assert.That(handL, Is.Not.Null);
                    Assert.That(handR, Is.Not.Null);
                    handL.transform.SetParent(fresh.transform, false);
                    handR.transform.SetParent(fresh.transform, false);
                    handL.transform.SetParent(root.transform, false);
                    handR.transform.SetParent(root.transform, false);
                    handL.transform.SetParent(fresh.transform, false);
                    handR.transform.SetParent(fresh.transform, false);

                    // Lazy rebuild happens at the Router poll point
                    // (GetPose) — the serialized anchors resolve there.
                    Assert.That(bridge.GetPose(SeatedHandSide.Left), Is.Null,
                        "no targets: no proposal, but the labs are rebuilt now");
                    Assert.That(bridge.GetPose(SeatedHandSide.Right), Is.Null);
                    Assert.That(bridge.Left, Is.Not.Null,
                        "the reopened scene must self-heal the left lab");
                    Assert.That(bridge.Right, Is.Not.Null,
                        "the reopened scene must self-heal the right lab");
                    Assert.That(bridge.SourceCategory, Is.EqualTo("manual"));

                    // Handles resolve their lab lazily through the bridge:
                    // a fresh handle with only side/digit serialized still
                    // drives the rebuilt lab.
                    var handleGo = new GameObject("probe handle");
                    handleGo.transform.SetParent(fresh.transform, false);
                    var handle = handleGo.AddComponent<FingertipTargetHandle>();
                    handle.Side = "R";
                    handle.Digit = 1;
                    handle.ApplyPosition(new Vector3(0.1f, 0.2f, 0.3f));
                    Assert.That(bridge.Right.Targets.ContainsKey(1),
                        "the lazily-resolved handle must reach its rebuilt lab");
                    Assert.That(bridge.GetPose(SeatedHandSide.Right), Is.Not.Null,
                        "a set target must emit a proposal through the route");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(fresh);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                for (int i = UnityEngine.SceneManagement.SceneManager.sceneCount - 1;
                     i >= 0; i--)
                {
                    var s = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                    if (s.path == FingertipTargetLabBuilder.ScenePath
                        && s.handle != active.handle)
                        UnityEditor.SceneManagement.EditorSceneManager.CloseScene(s, true);
                }
            }
        }
    }
}
