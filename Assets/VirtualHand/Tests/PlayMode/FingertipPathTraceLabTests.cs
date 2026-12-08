// Task-owned GLM-H17-141 PlayMode acceptance: the fingertip path-trace
// lab scores an operator-defined 2-3 waypoint path on the ACTUAL Elena
// fingertip, gated on the authorized router's snapshot (typed MANUAL,
// stable epoch, RoutedEpoch/Revision causal match, strictly advancing
// per-epoch revision ledger) with the lab's own receipt clock. The
// scored Elena drivers are claimed by the router through the
// production ControllerHandPair wiring at the first admitted frame;
// the serialized scene wiring is asserted. Negatives (fail closed):
// unrouted frames, replayed revisions, wrong side, missing path.
// Software simulation only — no patient measurement.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class FingertipPathTraceLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/FingertipPathTraceLab.unity";

        [Test]
        public void InvalidConfigurations_TypedRefusals()
        {
            var root = new GameObject("PathLabProbe");
            var pathLab = root.AddComponent<FingertipPathTraceLab>();
            // no path armed
            Assert.IsFalse(pathLab.ObserveActual(1.0));
            StringAssert.Contains("path-not-armed", pathLab.LastRefusal);
            // illegal shapes refuse typed
            Assert.IsFalse(pathLab.ConfigurePath(new Vector3[] { }));
            StringAssert.Contains("path-needs-2-or-3-waypoints",
                pathLab.LastRefusal);
            Assert.IsFalse(pathLab.ConfigurePath(new[]
            {
                Vector3.zero, Vector3.one, Vector3.right, Vector3.up,
            }));
            StringAssert.Contains("path-needs-2-or-3-waypoints",
                pathLab.LastRefusal);
            Assert.IsFalse(pathLab.SelectSide((HandSide)99));
            StringAssert.Contains("invalid-side", pathLab.LastRefusal);
            UnityEngine.Object.DestroyImmediate(root);
        }

        [UnityTest]
        public IEnumerator SavedScene_TracesTwoWaypointPath_Causally()
        {
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingertipPathTraceLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var pathLab = rootGo.GetComponent<FingertipPathTraceLab>();
            Assert.IsNotNull(pathLab, "the saved scene carries the lab");
            Assert.IsNotNull(pathLab.authorizedRouter,
                "the saved scene wires the authorized router");
            var host = rootGo.GetComponentInChildren<VirtualHandHost>();
            Assert.IsNotNull(host, "the saved scene wires the host");
            if (!pathLab.lab.IsBound) pathLab.lab.Bind();
            Assert.IsTrue(pathLab.lab.IsBound, "the saved lab binds");

            // the serialized pair wiring equals the SCORED drivers
            var pair = rootGo.GetComponentInChildren<ControllerHandPair>();
            Assert.IsNotNull(pair,
                "the saved scene carries the pair wiring");
            Assert.AreEqual(pathLab.lab.leftDriver, pair.leftHand,
                "the serialized LEFT wiring equals the scored driver");
            Assert.AreEqual(pathLab.lab.rightDriver, pair.rightHand,
                "the serialized RIGHT wiring equals the scored driver");

            // arm a 2-waypoint path near the RIGHT fingertip's reach:
            // the operator moves the fingertip by ROUTED intent frames
            var target = new Vector3[2]
            {
                new Vector3(0.3f, 0.1f, 0f),
                new Vector3(0.3f, 0.15f, 0f),
            };
            Assert.IsTrue(pathLab.ConfigurePath(target),
                "configure refuses: " + pathLab.LastRefusal);

            // causal positive: drive the fingertip intent through
            // routed frames and observe; the first observation lands
            bool observed = false;
            double t = 100.0;
            for (int i = 0; i < 12 && !observed; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                Assert.IsTrue(pathLab.AdmitOperatorFrame(host),
                    "the operator frame admits");
                yield return null;
                t += 0.01;
                observed = pathLab.ObserveActual(t);
            }
            Assert.IsTrue(observed,
                "the routed sample observes: " + pathLab.LastRefusal);
            StringAssert.StartsWith("authorized:",
                pathLab.LastTraceSource);
            StringAssert.Contains("Manual", pathLab.LastTraceSource);

            // a re-observation without a fresh routed frame refuses
            t += 0.01;
            Assert.IsFalse(pathLab.ObserveActual(t),
                "a replayed revision refuses");
            StringAssert.Contains("did not advance", pathLab.LastRefusal);

            // and an admitted-but-unrouted frame refuses as well
            Assert.IsTrue(pathLab.AdmitOperatorFrame(host));
            t += 0.01;
            Assert.IsFalse(pathLab.ObserveActual(t),
                "an admitted-but-unrouted frame refuses");
            StringAssert.Contains("routed onto", pathLab.LastRefusal);
        }

        IEnumerator LoadSavedScene()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager
                .LoadSceneInPlayMode(ScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(ScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            yield return null;
            yield return null;
        }
    }
}
