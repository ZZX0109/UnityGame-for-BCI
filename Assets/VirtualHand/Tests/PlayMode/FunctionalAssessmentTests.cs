#if UNITY_EDITOR
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    public class FunctionalAssessmentTests
    {
        readonly List<AssessmentTrial.Row> rows=new List<AssessmentTrial.Row>();
        AssessmentTrial Begin(FunctionTask task=FunctionTask.Touch,TestLane lane=TestLane.Unassisted)
        {
            rows.Clear();
            var a=new AssessmentTrial(task,lane,0,0,0,"unit",1,TrialSource.Simulation,0,
                line=>rows.Add(JsonUtility.FromJson<AssessmentTrial.Row>(line)));
            a.Cue(1,"fixture");
            return a;
        }
        [Test] public void ReturnAndMissingLook()
        {
            var a=Begin();
            a.Touch(2,.02f,false,false); a.Touch(3,.13f,true,false);
            Assert.False(a.Done);
            a.Touch(4,0,false,false);
            Assert.True(a.Success);
            Assert.IsTrue(rows.All(r=>!r.autonomous));
            CollectionAssert.AreEqual(new[]{"Ready","Cue","Reach","Contact","Return","LookMissing","End"},rows.Select(r=>r.phase));
            Assert.AreEqual(6,Enumerable.Range(0,18).Select(i=>AssessmentTrial.Offset(i,.2f)).Distinct().Count());
        }
        [Test] public void InterruptedRecoveryAndWrongHand()
        {
            var a=Begin(); a.Tick(2,false); a.Touch(3,.1f,true,false); a.Touch(4,0,false,false);
            Assert.True(a.Interrupted && !a.Success);
            Assert.True(rows.Any(r=>r.phase=="TrackingRecovered"));
            a=Begin(); a.Touch(2,.12f,true,true); Assert.AreEqual("WrongHand",a.Result);
        }
        [Test] public void TransferRequiresStableCrossingActiveReleaseAndSettling()
        {
            var a=Begin(FunctionTask.Blocks);
            var s=new TransferObservation{id=601,owner=0,contact=true,mask=3,aligned=true,
                commanded=true,fromSource=true,nearEdge=-.11f,farEdge=-.07f,inCorridor=true};
            void Carry(bool low=false)
            {
                a.Transfer(2,s); a.Transfer(2.2,s);
                s.nearEdge=-.02f;s.farEdge=.02f;s.bottom=low?.01f:.08f;
                a.Transfer(2.3,s);
                s.nearEdge=.08f;s.farEdge=.12f;s.overGoal=true;s.displacement=.2f;
                a.Transfer(2.4,s);
                s.owner=-1;s.commanded=false;s.bottom=0;
                a.Transfer(2.5,s); a.Transfer(2.6,s); a.Transfer(2.9,s);
            }
            var initial=s;
            Carry(); Assert.AreEqual(1,a.ValidCount);
            a.Transfer(3,initial); Assert.AreEqual(1,a.ValidCount);
            a.Tick(61,true); Assert.True(a.Success);
            a=Begin(FunctionTask.Blocks); s=initial; Carry(true);
            Assert.AreEqual(0,a.ValidCount); Assert.True(rows.Any(r=>r.phase=="Divider"));
        }
        [Test] public void CylinderValidAndSlipped()
        {
            foreach(var slip in new[]{false,true})
            {
                var a=Begin(FunctionTask.Cylinder);
                var s=new TransferObservation{id=601,owner=0,mask=7,fromSource=true,contact=true,
                    commanded=true,aligned=true};
                a.Transfer(2,s);a.Transfer(2.2,s);s.bottom=.05f;a.Transfer(2.3,s);
                s.displacement=.15f;s.overGoal=true;a.Transfer(2.5,s);
                s.bottom=.002f;a.Transfer(2.6,s);
                s.owner=-1;s.commanded=slip;a.Transfer(2.7,s);a.Transfer(2.8,s);a.Transfer(3,s);
                Assert.AreEqual(!slip,a.Success);
            }
        }
        [UnityTest] public IEnumerator ManualTransportScenes()
        {
            yield return Load();
            var lab=UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            var a=lab.GetComponent<FunctionalAssessment>()??lab.gameObject.AddComponent<FunctionalAssessment>();
            Assert.False(a.StartAttempt(FunctionTask.Blocks,TestLane.Unassisted,1));
            foreach(var index in new[]{-1,0,5,10})
            {
                var kind=index<0?FunctionTask.Blocks:FunctionTask.Cylinder;
                Assert.True(a.StartAttempt(kind,TestLane.Practice,index==0?0:1,Math.Max(0,index)));
                for(int i=0;i<90&&!a.Trial.Cued;i++) yield return new WaitForFixedUpdate();
                Assert.True(a.Trial.Cued);
                Assert.AreEqual(index<0?6:1,lab.ManualTargets.Count);
                var body=lab.ManualTargets[0].GetComponent<Rigidbody>();
                Assert.True(body.useGravity&&!body.isKinematic);
                if(index>=0) Assert.AreEqual(AssessmentTrial.DiameterMm(index),lab.ManualTargets[0].cylinderRadiusM*2000,.01f);
                Capture(lab.experimentCamera,"desk"+index);
                a.StopAttempt();
                yield return null;
            }
        }
        static void Capture(Camera view,string name)
        {
            if(string.IsNullOrEmpty(Root))return;
            var target=RenderTexture.GetTemporary(960,540,24);
            var prev=view.targetTexture;
            var old=RenderTexture.active;
            var frame=new Texture2D(960,540,TextureFormat.RGB24,false);
            try
            {
                view.targetTexture=target; view.Render(); RenderTexture.active=target;
                frame.ReadPixels(new Rect(0,0,960,540),0,0);frame.Apply();
                File.WriteAllBytes(Path.Combine(Root,name+".png"),frame.EncodeToPNG());
            }
            finally{view.targetTexture=prev; RenderTexture.active=old; RenderTexture.ReleaseTemporary(target); UnityEngine.Object.Destroy(frame);}
        }
        static IEnumerator Load()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode("Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
        }
        static string Root=>Environment.GetEnvironmentVariable("NL06_EVIDENCE");
        [UnityTest] public IEnumerator ManualTouchScene()
        {
            yield return Load();
            var lab=UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            var a=lab.GetComponent<FunctionalAssessment>()??lab.gameObject.AddComponent<FunctionalAssessment>();
            Assert.True(a.StartAttempt(FunctionTask.Touch,TestLane.Unassisted,0,1,0,.12f));
            for(int i=0;i<100&&!a.Trial.Cued;i++)yield return new WaitForFixedUpdate();
            Assert.True(a.Trial.Cued);
            Debug.Log("06 Home "+a.Home.ToString("F4")+" Goal "+a.Goal.ToString("F4"));
            Assert.True(lab.ManualContactReady);

            for(int i=0;i<180&&!a.Trial.Done;i++)
            {
                if(i%20==0 && lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,lab.ManualTargets[0].objectId,out var hit))
                {
                    var p=hit.Sample(1);
                    Debug.Log($"06 scene {i} valid={p.Valid} gap={p.Surface.SignedDistanceM*1000:F2} min={hit.MinimumSkinDistanceM*1000:F2} skin={p.HandSurfaceWorldM:F3} pos={lab.ManualTargets[0].transform.position:F3}");
                    if(i==60) Capture(lab.experimentCamera,"touch");
                }
                if(i%4==0)lab.TryNudgeManualWrist(SeatedHandSide.Left,Vector3.forward*(a.Trial.Touched?-.004f:.004f));
                yield return new WaitForFixedUpdate();
            }
            Debug.Log("06 contact "+a.Trial.Touched+" result "+a.Trial.Result+" log "+a.Folder);
            Assert.True(a.Trial.Success);
            a.StopAttempt();
        }
    }
}
#endif
