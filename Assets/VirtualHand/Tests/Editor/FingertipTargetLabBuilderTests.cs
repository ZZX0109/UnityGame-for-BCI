// Task-owned H05-104: the built lab scene must exist, carry both hands,
// draggable handles and a runner that publishes through the authorized
// Host seam. Builder-side test (editor assembly).
using NUnit.Framework;
using System.Reflection;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.H05;
using Neuralife.VirtualHand.Diagnostics;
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

                foreach (string side in new[] { "L", "R" })
                {
                    Transform forearm = root.transform.Find(
                        "Hand_" + side + "/" +
                        FirstPersonBareForearmVisual.VisualObjectName);
                    Assert.That(forearm, Is.Not.Null,
                        side + " Elena hand has a bare forearm visual");
                    Assert.That(forearm.GetComponent<MeshFilter>()?.sharedMesh,
                        Is.Not.Null, side + " bare forearm has persistent geometry");
                    var renderer = forearm.GetComponent<MeshRenderer>();
                    Assert.That(renderer, Is.Not.Null,
                        side + " bare forearm has a renderer");
                    Assert.That(renderer.sharedMaterial, Is.Not.Null,
                        side + " bare forearm uses the Elena skin material");
                }

                foreach (Transform part in root.GetComponentsInChildren<Transform>(true))
                    if (part.name == "Woven wrist cuff")
                        Assert.That(part.gameObject.activeInHierarchy, Is.False,
                            "legacy wrist cuffs stay hidden in the bare-wrist lab");
                foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                    if (renderer != null && renderer.gameObject.name.IndexOf(
                            "sleeve", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        Assert.That(renderer.enabled && renderer.gameObject.activeInHierarchy,
                            Is.False, "no sleeve renderer is active in the lab");

                // The production Router and Host form one authorized route.
                var router = root.GetComponent<HandInputRouter>();
                Assert.That(router, Is.Not.Null,
                    "the production HandInputRouter is present in the scene");
                var host = root.GetComponent<VirtualHandHost>();
                Assert.That(host, Is.Not.Null,
                    "the existing VirtualHandHost is present in the scene");
                Assert.That(host.inputRouter, Is.SameAs(router),
                    "the sole Host is bound to the sole Router");
                Assert.That(root.GetComponentsInChildren<VirtualHandHost>(true),
                    Has.Length.EqualTo(1), "no second Host is created");
                Assert.That(typeof(IHandPoseProvider).IsAssignableFrom(
                        typeof(FingertipTargetLabBridge)), Is.False,
                    "the IK bridge cannot enter through direct provider polling");
                var runner = root.GetComponent<FingertipTargetLabRunner>();
                Assert.That(runner, Is.Not.Null, "the runner is present");
                Assert.That(runner.Router, Is.EqualTo(router),
                    "the runner references the production router");
                Assert.That(runner.Host, Is.SameAs(host),
                    "the runner submits through the existing Host");
                Assert.That(runner.Bridge, Is.EqualTo(bridge));

                var motionTrace = root.GetComponent<AnatomicalHandResponseLab>();
                Assert.That(motionTrace, Is.Not.Null,
                    "the existing A6 motion trace is attached to the IK lab");
                Assert.That(motionTrace.readOnlyObserver, Is.True,
                    "the IK lab observer cannot authorize or submit input");

                // 5 draggable handles per hand
                Assert.That(
                    root.transform.childCount, Is.GreaterThanOrEqualTo(10),
                    "five target handles per hand are present");

                // handles carry the handle component and start on the tip
                int handles = 0;
                foreach (Transform child in root.transform)
                {
                    var handle = child.GetComponent<FingertipTargetHandle>();
                    if (handle != null) handles++;
                }
                Assert.That(handles, Is.EqualTo(10),
                    "10 handles (5 digits x 2 hands)");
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
        public void Bridge_CannotBePolledAsDirectProvider()
        {
            var monitorGo = new GameObject("bridge-only");
            try
            {
                monitorGo.AddComponent<FingertipTargetLabBridge>();
                Assert.That(typeof(IHandPoseProvider).IsAssignableFrom(
                        typeof(FingertipTargetLabBridge)), Is.False,
                    "manual IK must be forwarded with a Host grant, not polled");
            }
            finally { UnityEngine.Object.DestroyImmediate(monitorGo); }
        }

        [Test]
        public void Runner_RebuildsFreshBridgeFromSerializedAnchors()
        {
            // r6 reopened-scene regression: a FRESH bridge component (what a
            // reopened FingertipTargetLab.unity delivers: non-serialized
            // labs are null) rebuilds from the serialized anchors; the
            // runner owns this reconstruction before publishing frames.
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
                    var runner = fresh.AddComponent<FingertipTargetLabRunner>();
                    runner.Bridge = bridge;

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

                    typeof(FingertipTargetLabRunner).GetMethod(
                        "Awake", BindingFlags.NonPublic | BindingFlags.Instance)
                        .Invoke(runner, null);
                    Assert.That(bridge.Left, Is.Not.Null,
                        "the scene runner rebuilds the left lab from serialized anchors");
                    Assert.That(bridge.Right, Is.Not.Null,
                        "the scene runner rebuilds the right lab from serialized anchors");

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
                    Assert.That(bridge.Right.LastResult, Is.Not.Null,
                        "a set target must produce a proposal for the authorized runner");

                    var liveResult = bridge.Right.LastResult;
                    var liveTip = liveResult.Tips[0];
                    var liveStatus = bridge.Right.LastStatuses[0];
                    var movedTarget = new Vector3(0.11f, 0.22f, 0.33f);
                    handle.ApplyPosition(movedTarget);
                    Assert.That(bridge.Right.LastResult, Is.SameAs(liveResult),
                        "drag updates should reuse the hand's live solve result");
                    Assert.That(bridge.Right.LastResult.Tips[0], Is.SameAs(liveTip),
                        "drag updates should reuse per-tip result storage");
                    Assert.That(bridge.Right.LastStatuses[0], Is.SameAs(liveStatus),
                        "drag updates should reuse target-status rows");
                    Assert.That(bridge.Right.Targets[1], Is.EqualTo(movedTarget));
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
