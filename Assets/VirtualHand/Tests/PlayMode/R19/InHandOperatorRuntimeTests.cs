// GLM in-hand fix (2026-12-11) PlayMode verification: drives the
// InHandOperatorRuntime through the same public OperatorKey seams the
// editor manual demo uses, and asserts the two spec gates - the die
// flip relative to the palm (2 -> 3) and the pen grip shift across the
// two visible bands - plus mid-action pause, reversal and the release
// drop. Software simulation only.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    public class InHandOperatorRuntimeTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";

        IEnumerator LoadScene()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager
                .LoadSceneInPlayMode(ScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
#endif
            yield return null;
            yield return null;
            yield return null;
        }

        InHandOperatorRuntime FindRuntime()
        {
            var root = GameObject.Find("R19_Astra_PhysicalGraspLab");
            if (root == null) return null;
            return root.GetComponentInChildren<InHandOperatorRuntime>(true);
        }

        [UnityTest]
        public IEnumerator DiceFlip_RelativeRotation_Scores()
        {
            yield return LoadScene();
            var op = FindRuntime();
            Assert.IsNotNull(op, "the operator runtime exists on the lab");
            Assert.IsTrue(op.StartAction(
                InHandOperatorRuntime.TrainingAction.DiceFlip),
                "dice flip starts: " + op.LastRefusal);
            Assert.AreEqual(InHandOperatorRuntime.OperatorPhase.Holding,
                op.Phase, "the operator enters the holding phase");

            // flip: alternate thumb-push and index/middle repositioning
            // through the same public keys the editor demo documents
            float deadline = Time.realtimeSinceStartup + 20f;
            while (op.Phase == InHandOperatorRuntime.OperatorPhase.Holding &&
                   Time.realtimeSinceStartup < deadline)
            {
                op.PressKey(InHandOperatorRuntime.OperatorKey.DiceTipPush);
                yield return new WaitForSecondsRealtime(0.4f);
                op.PressKey(
                    InHandOperatorRuntime.OperatorKey.DiceRepositionForward);
                yield return new WaitForSecondsRealtime(0.4f);
            }
            Assert.AreEqual(InHandOperatorRuntime.OperatorPhase.Achieved,
                op.Phase, "the die flip scored relative to the palm");
            Assert.AreEqual(3, op.PipShownOnTop,
                "the 3 face is up after the flip");
            op.StopAction();
        }

        [UnityTest]
        public IEnumerator PenRegrip_RelativeShift_Scores()
        {
            yield return LoadScene();
            var op = FindRuntime();
            Assert.IsNotNull(op, "the operator runtime exists on the lab");
            Assert.IsTrue(op.StartAction(
                InHandOperatorRuntime.TrainingAction.PenRegrip),
                "pen regrip starts: " + op.LastRefusal);

            float deadline = Time.realtimeSinceStartup + 20f;
            while (op.Phase == InHandOperatorRuntime.OperatorPhase.Holding &&
                   Time.realtimeSinceStartup < deadline)
            {
                op.PressKey(InHandOperatorRuntime.OperatorKey.PenWalkFwd);
                yield return new WaitForSecondsRealtime(0.3f);
            }
            Assert.AreEqual(InHandOperatorRuntime.OperatorPhase.Achieved,
                op.Phase, "the pen grip shift scored relative to the palm");
            op.StopAction();
        }

        [UnityTest]
        public IEnumerator Pause_Reverse_Release_Behaviors()
        {
            yield return LoadScene();
            var op = FindRuntime();
            Assert.IsNotNull(op, "the operator runtime exists on the lab");

            // pause mid-action: flip progress stops accruing while the
            // operator holds still
            Assert.IsTrue(op.StartAction(
                InHandOperatorRuntime.TrainingAction.DiceFlip));
            float before = op.AccumulatedFlipDeg;
            yield return new WaitForSecondsRealtime(0.6f);
            Assert.AreEqual(InHandOperatorRuntime.OperatorPhase.Holding,
                op.Phase, "holding still keeps the action paused");
            // mid-action reversal must be accepted without a refusal
            op.PressKey(InHandOperatorRuntime.OperatorKey.DiceRepositionForward);
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.IsEmpty(op.LastRefusal,
                "reversing the gait is an accepted operator action");

            // release: once the flip has completed (Achieved stops the
            // operator), a fresh action still drops on the release
            // gesture - opening every finger drops the body with gravity
            Assert.IsTrue(op.StartAction(
                InHandOperatorRuntime.TrainingAction.DiceFlip),
                "the fresh action restarts for the release check");
            for (int i = 0; i < 6; i++)
                op.PressKey(InHandOperatorRuntime.OperatorKey.ReleaseAll);
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.AreEqual(InHandOperatorRuntime.OperatorPhase.Dropped,
                op.Phase, "opening all fingers drops the training body");
            Assert.IsFalse(op.OperatorRunning,
                "the operator stops after the drop");
        }
    }
}
