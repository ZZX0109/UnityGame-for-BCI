using Neuralife.VirtualHand.Interaction.Geometry;
using System.Linq;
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

        [UnityTest] public IEnumerator DiceRequiresBindingAndStableRelativeFace()
        {
            yield return LoadScene();
            var op=FindRuntime();
            Assert.True(op.StartAction(InHandOperatorRuntime.TrainingAction.DiceFlip));
            yield return new WaitForSeconds(.3f);
            Assert.AreEqual(InHandOperatorRuntime.OperatorPhase.Ready,op.Phase);
            Assert.AreEqual(Vector3.one,op.die.transform.localScale);
            Assert.AreEqual(1,op.die.GetComponentsInChildren<Collider>().Length);
            var pips=op.die.GetComponentsInChildren<Transform>().Where(c=>c.name.StartsWith("Pip ")).ToArray();
            Assert.AreEqual(21,pips.Length);
            foreach(var pip in pips) Assert.That(pip.localPosition.magnitude,Is.GreaterThanOrEqualTo(.025f));
            Assert.True(op.die.GetComponent<GraspGeometryTarget>().TryValidate(out var reason),reason);
            var q=Quaternion.Euler(-90,0,0);
            Assert.AreEqual(3,InHandOperatorRuntime.TopFace(q,Vector3.down));
            Assert.AreEqual(0,InHandOperatorRuntime.TopFace(Quaternion.Euler(45,0,0),Vector3.down));
            Assert.Less(InHandOperatorRuntime.RelativeAngle(Quaternion.identity,q,q),.01f);
            Assert.AreEqual(90,InHandOperatorRuntime.RelativeAngle(Quaternion.identity,Quaternion.identity,q),.001);
            op.PressKey(InHandOperatorRuntime.OperatorKey.DiceTipPush);
            Assert.True(op.OperatorActed);
            yield return new WaitForSeconds(.2f);
            Assert.AreEqual(InHandOperatorRuntime.OperatorPhase.Ready,op.Phase);
            op.StopAction();
        }

        [UnityTest] public IEnumerator InHandSweepRejectsCrossingEvenWhenBothEndsClear()
        {
            yield return LoadScene();
            var op=FindRuntime();
            Assert.True(op.StartAction(InHandOperatorRuntime.TrainingAction.PenRegrip));
            var pen=op.pen.GetComponent<GraspGeometryTarget>();
            var t=pen.transform;
            Pose Shift(float metres)=>new Pose(t.position+t.right*metres,t.rotation);
            var near=t.TransformPoint(Vector3.right*.005f);
            Assert.False(ElenaSkinContactSampler.ClearsInHandMotion(pen,new[]{near},Shift(.01f)));
            Assert.True(ElenaSkinContactSampler.ClearsInHandMotion(pen,new[]{near},Shift(-.001f)));
            var inside=t.TransformPoint(Vector3.right*.0039f);
            Assert.True(ElenaSkinContactSampler.ClearsInHandMotion(pen,new[]{inside},Shift(-.001f)));
            Assert.False(ElenaSkinContactSampler.ClearsInHandMotion(pen,new[]{inside},Shift(.001f)));
            op.StopAction();
            Assert.True(op.StartAction(InHandOperatorRuntime.TrainingAction.DiceFlip));
            var die=op.die.GetComponent<GraspGeometryTarget>();
            t=die.transform;
            var side=t.TransformPoint(new Vector3(.5f*die.boxSizeM.x+.0001f,0,.018f));
            bool Clear(float degrees)=>ElenaSkinContactSampler.ClearsInHandMotion(die,new[]{side},
                new Pose(t.position,t.rotation*Quaternion.AngleAxis(degrees,Vector3.up)));
            Assert.False(Clear(3));
            Assert.True(Clear(-3));
            op.StopAction();
        }

        [UnityTest] public IEnumerator PenBandsAndNoAirWalk()
        {
            yield return LoadScene();
            var op=FindRuntime();
            Assert.True(op.StartAction(InHandOperatorRuntime.TrainingAction.PenRegrip));
            yield return new WaitForSeconds(.3f);
            Assert.AreEqual(1,op.pen.GetComponentsInChildren<Collider>().Length);
            var root=op.pen.transform;
            Assert.That(Vector3.Distance(root.Find("Band A").position,root.Find("Band B").position),Is.EqualTo(.06f).Within(.000001f));
            var geo=op.pen.GetComponent<GraspGeometryTarget>();
            Assert.True(geo.TryValidate(out var reason),reason);
            Assert.AreEqual(.16f,geo.cylinderHeightM);
            Assert.AreEqual(.004f,geo.cylinderRadiusM);
            op.PressKey(InHandOperatorRuntime.OperatorKey.PenWalkFwd);
            op.PressKey(InHandOperatorRuntime.OperatorKey.PenWalkBack);
            yield return new WaitForSeconds(.2f);
            Assert.Zero(op.GripShiftM);
            Assert.AreEqual(InHandOperatorRuntime.OperatorPhase.Ready,op.Phase);
            op.StopAction();
        }

        [UnityTest] public IEnumerator ReleaseStopsIntentAndTrainingRegistration()
        {
            yield return LoadScene();
            var op=FindRuntime();
            Assert.True(op.StartAction(InHandOperatorRuntime.TrainingAction.DiceFlip));
            yield return new WaitForSeconds(.3f);
            op.ApplyFinger(0,.25f);
            Assert.True(op.OperatorActed);
            op.PressKey(InHandOperatorRuntime.OperatorKey.ReleaseAll);
            Assert.AreEqual(InHandOperatorRuntime.OperatorPhase.Released,op.Phase);
            Assert.False(op.OperatorRunning);
            op.StopAction();
            Assert.False(op.die.gameObject.activeSelf);
            Assert.False(op.pen.gameObject.activeSelf);
            CollectionAssert.AreEquivalent(new[]{101,202,303},op.physicalLab.physicalBodies.Select(b=>b.objectId));
        }
    }
}
