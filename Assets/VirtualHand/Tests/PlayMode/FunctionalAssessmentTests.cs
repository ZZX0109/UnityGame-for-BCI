#if UNITY_EDITOR
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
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
        [TestCase("speed")]
        [TestCase("bottom")]
        [TestCase("tilt")]
        [TestCase("displacement")]
        public void InvalidMotionCannotEarnPlacement(string field)
        {
            var a=Begin(FunctionTask.Cylinder);
            var s=new TransferObservation{id=601,owner=0,mask=7,fromSource=true,contact=true,
                commanded=true,aligned=true};
            a.Transfer(2,s);a.Transfer(2.2,s);
            s.bottom=.05f;a.Transfer(2.3,s);
            s.displacement=field=="displacement"?float.PositiveInfinity:.15f;
            s.overGoal=true;a.Transfer(2.5,s);
            s.bottom=.002f;a.Transfer(2.6,s);
            s.owner=-1;s.commanded=false;a.Transfer(2.7,s);
            a.Transfer(2.8,s);
            if(field=="speed")s.speed=float.NaN;
            if(field=="bottom")s.bottom=float.NaN;
            if(field=="tilt")s.tilt=float.NaN;
            a.Transfer(3,s);
            Assert.False(a.Success);
            Assert.Zero(a.ValidCount);
            Assert.True(rows.Any(r=>r.phase=="InvalidMotion" && r.quality=="Invalid"));
        }

        [Test]
        public void MissingLiquidReadingsCannotCertifyAPour()
        {
            var a=Begin(FunctionTask.Pour);
            a.Pour(2,float.NaN,0,true,false,true);
            Assert.False(a.Success);
            Assert.Zero(a.ValidCount);
        }

        [Test]
        public void InterruptedPourCannotResumeForCredit()
        {
            var a=Begin(FunctionTask.Pour);
            a.Pour(2,10,0,true,true,false);
            a.Pour(2.1,250,0,true,false,true);
            Assert.True(a.Interrupted);
            Assert.False(a.Success);
            Assert.Zero(a.ValidCount);
        }

        [Test]
        public void RimMotionResetsQuietPeriodEvenAtZeroCentreSpeed()
        {
            var a=Begin(FunctionTask.Cylinder);
            var s=new TransferObservation{id=601,owner=0,mask=7,fromSource=true,contact=true,
                commanded=true,aligned=true};
            a.Transfer(2,s);a.Transfer(2.2,s);
            s.bottom=.05f;s.displacement=.1f;s.overGoal=true;a.Transfer(2.3,s);
            s.bottom=.002f;s.owner=-1;s.commanded=false;a.Transfer(2.4,s);a.Transfer(2.5,s);
            s.surfaceMoving=!ManualGraspFeedback.WithinCylinderSpeed(Vector3.zero,
                Vector3.up*1.2f,Vector3.up,.03f,.05f,.035f);
            Assert.True(s.surfaceMoving);
            a.Transfer(2.7,s);
            Assert.False(a.Success);
            s.surfaceMoving=false;
            a.Transfer(2.8,s);
            Assert.False(a.Success);
            a.Transfer(3,s);
            Assert.True(a.Success);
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
        [Test] public void ObservationWithoutBindingAndMissingTracking()
        {
            var a=Begin(FunctionTask.Cup,TestLane.Highlight);
            a.Look(1.1,false,602,"OpenXREye");
            a.Look(1.2,true,601,"OpenXREye"); // synthetic event, not device validation
            a.Tick(1.4,false); a.Tick(1.7,true);
            a.Tick(61,true);
            Assert.True(rows.Any(r=>r.phase=="LookWithoutHold"));
            Assert.True(rows.Any(r=>r.phase=="WrongLook"));
            Assert.True(rows.All(r=>r.source=="Simulation"&&!r.autonomous));
            Assert.False(a.Success);
            a=Begin(FunctionTask.Blocks); a.CloseInput(2,true,false); a.CloseInput(3,false,false);
            Assert.True(rows.Any(r=>r.phase=="EmptyGrip"));
            a.Transfer(4,new TransferObservation{id=601,owner=1});
            Assert.True(rows.Any(r=>r.phase=="WrongHand"));
            a.Transfer(5,new TransferObservation{id=603,owner=0,fromSource=true,aligned=true});
            a.Transfer(6,new TransferObservation{id=604,owner=0,fromSource=true,aligned=true});
            Assert.True(rows.Any(r=>r.phase=="MultiGrip"));
            a.Tick(61,true);
            Assert.AreEqual(0,a.ValidCount);
        }
        [Test] public void LookingIsNotGrasping()
        {
            var a=Begin(FunctionTask.Cup,TestLane.Highlight);
            a.Look(1.1,false,602,"SimulatedMouse");a.Look(1.2,true,601,"SimulatedMouse");
            Assert.False(a.HasLook);a.Tick(61,true);
            Assert.False(a.Success); Assert.AreEqual("Timeout",a.Result);
            Assert.True(rows.All(r=>!r.autonomous));
            Assert.True(rows.Any(r=>r.phase=="LookMissing"));
        }
        [UnityTest] public IEnumerator CupAndPourModes()
        {
            yield return Load();
            var lab=UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            var a=lab.GetComponent<FunctionalAssessment>()??lab.gameObject.AddComponent<FunctionalAssessment>();
            foreach(var kind in new[]{FunctionTask.Cup,FunctionTask.Pour})
            foreach(var lane in new[]{TestLane.Unassisted,TestLane.Highlight})
            {
                Assert.True(a.StartAttempt(kind,lane,0));
                for(int i=0;i<90&&!a.Trial.Cued;i++) yield return new WaitForFixedUpdate();
                Assert.True(a.Trial.Cued);
                Assert.AreEqual(kind==FunctionTask.Cup?3:2,lab.ManualTargets.Count);
                var cup=lab.ManualTargets.Single(x=>x.objectId==601);
                Assert.True(cup.GetComponent<Rigidbody>().useGravity);
                foreach(var p in lab.ManualTargets) Assert.Less(Vector3.Angle(p.transform.up,Vector3.up),3f,p.name);
                var start=cup.transform.position;
                var ray=new Ray(start+new Vector3(.036f,.32f,0),Vector3.down);
                a.PreviewRay(ray);
                Assert.AreEqual(lane==TestLane.Highlight,a.Trial.HighlightShown);
                Assert.False(a.Trial.HasLook);
                Assert.AreEqual(start,cup.transform.position);
                Assert.AreEqual(0,lab.executor.ActiveBindingCount);
                Capture(lab.experimentCamera,kind.ToString()+lane);
                Assert.False(a.Trial.Success);
                a.StopAttempt();
                Assert.True(File.Exists(Path.Combine(a.Folder,"attempts.csv")));
                yield return null;
            }
            Debug.Log("06 scene session "+a.Folder);
        }
        [UnityTest] public IEnumerator GraspOnAssessmentDesk()=>Carry(FunctionTask.Cylinder,TestLane.Unassisted);
        [UnityTest] public IEnumerator AssessmentCupManual()=>Carry(FunctionTask.Cup,TestLane.Unassisted);
        [UnityTest] public IEnumerator AssessmentCupCued()=>Carry(FunctionTask.Cup,TestLane.Highlight);

        [Test]
        public void LoadBottomIncludesRotatedBoxExtentAndSphereRadius()
        {
            var box = new Vector3(.225f,.042f,.039f);
            float Bottom(Vector3 n) => BilateralUpperLimbController.LoadBottom(
                GraspGeometryTarget.SurfaceShape.Box,box,.025f,n);
            Assert.AreEqual(.004f,Bottom(Vector3.up),1e-6f);
            Assert.AreEqual(-.0875f,Bottom(Vector3.left),1e-6f);
            Assert.Less(Bottom((Vector3.up + Vector3.right).normalized),-.06f);
            Assert.AreEqual(-.005f,BilateralUpperLimbController.LoadBottom(
                GraspGeometryTarget.SurfaceShape.Sphere,Vector3.one*.03f,.01f,Vector3.forward),1e-6f);
        }

        [Test]
        public void RimClearanceAccountsForTiltAndRadius()
        {
            Assert.AreEqual(.006f,FunctionalAssessment.RimClearance(.056f,.04f,.1f,1),1e-6f);
            Assert.AreEqual(.016f,FunctionalAssessment.RimClearance(.056f,.04f,.1f,0),1e-6f);
            float up=Mathf.Cos(14*Mathf.Deg2Rad);
            Assert.Less(FunctionalAssessment.RimClearance(.056f,.04f,.1f,up),-.002f);
            Assert.Greater(FunctionalAssessment.RimClearance(.056f,.02f,.1f,up),.002f);
        }

        static bool TransferTick(PhysicalGraspLabDriver lab,SeatedHandSide side,Vector3 start,Vector3 travel,
                                 Quaternion rest,Vector3 grip,int k,float minLift=0)
        {
            float t=Mathf.Clamp01((k-9)/40f);
            float lift=Mathf.Min(.032f,Mathf.Min(k*.004f,.006f+(59-k)*.0026f));
            float sign=side==SeatedHandSide.Left?1:-1;
            var turn=Quaternion.Euler(0,26*t*sign,14*t*sign)*rest;
            // The optional practice input stops lowering before the tilted rim
            // crosses the table. This never drives or constrains the rigidbody.
            if(k>49)lift=Mathf.Max(lift,minLift);
            var pos=start+travel*t+Vector3.up*lift-turn*grip;
            bool ok=lab.ManualArms.TrySetWristTargetWorld(side,pos,turn,
                UpperLimbInputProvenance.KinematicInference,"physical_grasp_lab_desktop",out var res);
            if(!ok)Debug.Log("06 scene IK rejection "+k+" "+JsonUtility.ToJson(res));
            return ok;
        }

        // Keep the original arm controller, speed caps, five-finger proximity and
        // placement classifier. Crossing the end of the scripted input is not a pass.
        [UnityTest, Timeout(2400000)]
        public IEnumerator CylinderMatrix()=>Sweep(false);

        [UnityTest, Timeout(600000)]
        public IEnumerator CylinderOriginalNineInputs()=>Sweep(false,originalNine:true);

        [Test]
        public void ManualFlexionRequiresAnInputChange()
        {
            foreach (float anchor in new[] { .02f, .25f, .6f, .98f })
            {
                Assert.AreEqual(anchor, BilateralUpperLimbController.DeskFlexion(anchor,anchor));
                float last = -1f;
                for (int i = 0; i <= 1000; i++)
                {
                    float x = i / 1000f;
                    float y = BilateralUpperLimbController.DeskFlexion(x,anchor);
                    Assert.That(y, Is.InRange(x, Math.Min(1f, x + .10f)));
                    Assert.Greater(y,last);
                    if (x <= anchor) Assert.AreEqual(x,y);
                    last = y;
                }
            }
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator CylinderPracticeProbe()=>Sweep(true);

        // Separate diagnostic input. No production grip preset, sensor,
        // proximity feedback or practice controller supplies these increments.
        [UnityTest, Timeout(600000)]
        public IEnumerator CylinderFixedFingerInput()=>Sweep(false,true);

        [Test] public void CylinderMissRequiresMeasuredGapAndNoOwner()
        {
            var t=Begin(FunctionTask.Cylinder);
            var s=new TransferObservation{id=601,owner=-1,commanded=true};
            t.Transfer(1.1,s);
            s.skinGapM=float.NaN;
            t.Transfer(1.2,s);
            s.commanded=false; s.skinGapM=0;
            t.Transfer(1.3,s);
            Assert.Null(t.MissedCylinderGapM);
            s.commanded=true;s.skinGapM=.0125f;
            t.Transfer(1.4,s);
            s.skinGapM=.02f;
            t.Transfer(1.5,s);
            t.End(2,"Stopped",false);
            Assert.AreEqual(.0125f,t.MissedCylinderGapM);
            Assert.False(t.Success);
            var sample=rows.Single(r=>r.phase=="CylinderApproach");
            Assert.AreEqual(601,sample.objectId);
            StringAssert.Contains("minSkinMm=12.500",sample.detail);
            Assert.AreEqual("End",rows.Last().phase);
            t=Begin(FunctionTask.Cylinder);
            s.skinGapM=-.0003f;
            t.Transfer(1.1,s);
            s.owner=0;s.aligned=s.fromSource=s.contact=true;s.mask=7;
            t.Transfer(1.2,s);
            t.End(2,"Stopped",false);
            Assert.Null(t.MissedCylinderGapM);
            Assert.False(rows.Any(r=>r.phase=="CylinderApproach"));
        }

        [Test]
        public void AdaptiveCurlUsesClearanceAndRetainsFineLimit()
        {
            foreach(var gap in new[]{float.NaN,float.PositiveInfinity,-.001f,0f,.00065f,.035f,.12f})
                Assert.AreEqual(0f,FunctionalAssessment.PracticeCurlStep(gap,true));
            Assert.AreEqual(.005f,FunctionalAssessment.PracticeCurlStep(.0007f,true));
            Assert.AreEqual(.010f,FunctionalAssessment.PracticeCurlStep(.00252f,true));
            Assert.AreEqual(.020f,FunctionalAssessment.PracticeCurlStep(.01252f,true));
            Assert.AreEqual(.005f,FunctionalAssessment.PracticeCurlStep(.01252f,false));
        }

        [UnityTest]
        public IEnumerator PracticeControlDeniedInBaseline()
        {
            yield return Load();
            var lab=UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            var a=lab.GetComponent<FunctionalAssessment>()??lab.gameObject.AddComponent<FunctionalAssessment>();
            // Preserve the original empty-grip negative control in linear mode.
            a.LinearManualInput=true;
            Assert.True(a.StartAttempt(FunctionTask.Cylinder,TestLane.Unassisted,0));
            yield return new WaitForSeconds(1.2f);
            lab.contactDriver.ManualIntent[0]=true;
            yield return HoiDeskPlayTests.ApproachCup(lab,lab.GetComponent<HoiRecorder>(),new float[20]);
            Assert.True(a.Trial.Cued && !a.Trial.Done);
            Assert.False(a.TryPracticeCurl());
            Assert.False(a.TryPracticeCurl(false));
            Assert.False(lab.executor.TryGetBinding(601,out _));
            a.StopAttempt();
            Assert.True(a.Trial.MissedCylinderGapM>0 && !a.Trial.Success);
            Debug.Log($"CYL06 empty grip {a.Trial.MissedCylinderGapM*1000:F3} mm {a.Folder}");
        }

        static IEnumerator Sweep(bool practice,bool fixedInput=false,bool originalNine=false)
        {
            int reps=practice||fixedInput||originalNine?1:5;
            string requested=originalNine?"nine":fixedInput?"compare":practice?"probe":"30";
            if(Environment.GetEnvironmentVariable("NL06_MATRIX")!=requested || string.IsNullOrEmpty(Root))
                Assert.Ignore($"Set NL06_MATRIX={requested} and NL06_EVIDENCE to a new local results directory.");
            using var summary=new StreamWriter(new FileStream(Path.Combine(Root,"matrix.csv"),FileMode.CreateNew));
            summary.WriteLine("hand,diameter,repeat,folder,steps,p95CoreMs,observedLift,ikRejected,result,success,interrupted");
            int attempted=0;
            foreach(int slotBase in originalNine ? new[]{5,0} : new[]{10,5,0})
            for(int h=0;h<2;h++)
            for(int rep=0;rep<reps;rep++){
                yield return Load();
                var lab=UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
                var a=lab.GetComponent<FunctionalAssessment>()??lab.gameObject.AddComponent<FunctionalAssessment>();
                var side=h==0?SeatedHandSide.Left:SeatedHandSide.Right;
                int slot=slotBase+rep;
                var key=$"{side}-{AssessmentTrial.DiameterMm(slot)}-{rep+1}";
                var times=new List<double>();
                void Record(PhysicalGraspLabDriver driver)=>times.Add(driver.LastManualMs);
                if(!a.StartAttempt(FunctionTask.Cylinder,practice?TestLane.Practice:TestLane.Unassisted,h,slot)){
                    summary.WriteLine($"{side},{AssessmentTrial.DiameterMm(slot)},{rep+1},,0,,,,SetupFailed,false,true");
                    summary.Flush();continue;
                }
                attempted++;
                lab.ManualStepCompleted+=Record;
                yield return new WaitForSeconds(1.2f);
                lab.contactDriver.ManualIntent[h]=true;
                var controls=new float[20];
                yield return HoiDeskPlayTests.ApproachCup(lab,lab.GetComponent<HoiRecorder>(),controls,side,originalNine);
                if(!practice)
                {
                    Assert.False(a.TryPracticeCurl());
                    Assert.False(a.TryPracticeCurl(false));
                }
                if(fixedInput){
                    // Open-loop replay of an additional thumb-through-ring
                    // flexion, based on the previous separate practice probe.
                    // Do not stop on contact, sample a gap or inject ownership.
                    int increments=slotBase==0?17:slotBase==5?4:0;
                    a.Trial.Event(Time.realtimeSinceStartupAsDouble,"ScriptedFingerInput",
                        $"steps={increments};delta=0.005;periodS=0.17",601,"Simulation");
                    for(int n=0;n<increments;n++){
                        for(int j=0;j<16;j++)
                            if(j%4!=3) controls[j]=Mathf.Min(1,controls[j]+.005f);
                        Assert.True(lab.ManualArms.TrySetHandControls(side,controls));
                        yield return new WaitForSeconds(.17f);
                    }
                    if(increments>0)yield return new WaitForSeconds(.3f);
                }
                if(practice){
                    int changes=0;
                    for(int i=0;i<40 && !lab.executor.TryGetBinding(601,out _) && a.TryPracticeCurl();i++){
                        changes++;
                        yield return new WaitForSeconds(.17f);
                    }
                    yield return new WaitForSeconds(.3f);
                    lab.contactDriver.TryGetManualGraspProximity((FingerContactHand)h,601,out var gap);
                    Debug.Log($"PRACTICE {key} increments={changes} mask={gap.SupportMask} gap="+
                        string.Join("/",Enumerable.Range(0,5).Select(d=>(gap.DistanceM((FingerContactFinger)d)*1000).ToString("F2"))));
                }
                bool lifted=false, rejected=false;
                if(rep==0)Capture(lab.experimentCamera,key+"-approach");
                if(!a.Trial.Done && lab.executor.TryGetBinding(601,out var binding)&&binding.Valid)
                {
                    var wrist=lab.ManualWrist(side);
                    var start=lab.ManualTargets[0].transform.position;
                    var rest=wrist.rotation;
                    var grip=Quaternion.Inverse(rest)*(start-wrist.position);
                    var travel=a.Goal-start;travel.y=0;
                    float lower=practice?.0005f-FunctionalAssessment.RimClearance(.05f,
                        .0005f*AssessmentTrial.DiameterMm(slot),.1f,Mathf.Cos(14*Mathf.Deg2Rad)):0;
                    for(int k=1;k<=59&&!a.Trial.Done;k++){
                        if(!TransferTick(lab,side,start,travel,rest,grip,k,lower)){
                            rejected=true;break;
                        }
                        yield return new WaitForSeconds(.10f);
                        if(lab.TryGetManualGraspFeedback(601,out var held)&&held.State==ManualGraspState.Lifted)lifted=true;
                        if(rep==0 && k==27)Capture(lab.experimentCamera,key+"-mid");
                    }
                }
                lab.contactDriver.ManualIntent[h]=false;
                lab.TrySetManualGripPose(side,601,null);
                yield return new WaitForSeconds(1);
                if(rep==0)Capture(lab.experimentCamera,key+"-after");
                lab.ManualStepCompleted-=Record;
                a.StopAttempt();
                times.Sort();
                string p95=times.Count==0?"":times[(int)Math.Ceiling(times.Count*.95)-1].ToString("F5",System.Globalization.CultureInfo.InvariantCulture);
                summary.WriteLine($"{side},{AssessmentTrial.DiameterMm(slot)},{rep+1},{a.Folder},{times.Count},{p95},{lifted},{rejected},{a.Trial.Result},{a.Trial.Success},{a.Trial.Interrupted}");
                summary.Flush();
                Debug.Log($"S21 {key} {a.Trial.Result} {a.Folder}");
                Assert.False(a.Trial.Success && (!lifted || a.Trial.Interrupted));
            }
            Assert.AreEqual((originalNine?4:6)*reps,attempted,"Not all physical inputs could be started");
        }

        static IEnumerator Carry(FunctionTask task,TestLane lane)
        {
            yield return Load();
            var lab=UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            var a=lab.GetComponent<FunctionalAssessment>()??lab.gameObject.AddComponent<FunctionalAssessment>();
            Assert.True(a.StartAttempt(task,lane,0,task==FunctionTask.Cylinder?10:0));
            yield return new WaitForSeconds(1.2f);
            var prefix=task==FunctionTask.Cylinder?"cylinder":"cup"+lane;
            if(task==FunctionTask.Cup)
            {
                var cup=lab.ManualTargets[0].transform;
                a.PreviewRay(new Ray(cup.position+new Vector3(.036f,.32f,0),Vector3.down));
                Assert.AreEqual(lane==TestLane.Highlight,a.Trial.HighlightShown);
            }
            lab.contactDriver.ManualIntent[0]=true;
            yield return HoiDeskPlayTests.ApproachCup(lab,lab.GetComponent<HoiRecorder>(),new float[20]);
            Capture(lab.experimentCamera,prefix+"-contact");
            Debug.Log("06 scene physical "+a.Folder);
            Assert.True(lab.executor.TryGetBinding(601,out var binding)&&binding.Valid,"No physical binding");
            var body=lab.ManualTargets[0].transform;
            var wrist=lab.ManualWrist(SeatedHandSide.Left);
            var start=body.position;
            var rest=wrist.rotation;
            var grip=Quaternion.Inverse(rest)*(start-wrist.position);
            var travel=a.Goal-start; travel.y=0;
            for(int k=1;k<=59&&!a.Trial.Done;k++)
            {
                bool ok=TransferTick(lab,SeatedHandSide.Left,start,travel,rest,grip,k);
                yield return new WaitForSeconds(.10f);
                if(k==9)
                {
                    Assert.True(lab.TryGetManualGraspFeedback(601,out var held)&&held.State==ManualGraspState.Lifted);
                    Capture(lab.experimentCamera,prefix+"-lift");
                }
                if(task==FunctionTask.Cylinder&&k%2==1) Capture(lab.experimentCamera,"rotate"+((k-1)/2).ToString("D3"));
                if(!ok) break;
            }
            Debug.Log($"06 scene release delta={a.Goal-body.position:F4} result={a.Trial.Result}");
            lab.contactDriver.ManualIntent[0]=false;
            lab.TrySetManualGripPose(SeatedHandSide.Left,601,null);
            yield return new WaitForSeconds(1);
            Capture(lab.experimentCamera,prefix+"-release");
            Assert.True(a.Trial.Success,a.Trial.Result);
            a.StopAttempt();
        }
        [UnityTest] public IEnumerator PhysicalBlockPickup()
        {
            yield return Load();
            var lab=UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            var a=lab.GetComponent<FunctionalAssessment>()??lab.gameObject.AddComponent<FunctionalAssessment>();
            Assert.True(a.StartAttempt(FunctionTask.Blocks,TestLane.Practice,0));
            while(!a.Trial.Done) yield return null;
            Assert.AreEqual(0,a.Trial.ValidCount);
            yield return null;
            Assert.True(a.StartAttempt(FunctionTask.Blocks,TestLane.Unassisted,0));
            yield return new WaitForSeconds(1);
            const SeatedHandSide side=SeatedHandSide.Left;
            const int id=602;
            Assert.True(lab.TrySetManualGripPose(side,id,null));
            yield return R19.PhysicalGraspLabScenePlayModeTests.AlignDeskHand(lab,side,id);
            lab.contactDriver.ManualIntent[0]=true;
            Assert.True(lab.TrySetManualGripPose(side,id,ManualGripPose.Pinch));
            yield return new WaitForSeconds(.62f);
            Capture(lab.experimentCamera,"block-contact");
            Assert.True(lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,id,out var c));
            Debug.Log($"06 scene block gap {c.DistanceM(FingerContactFinger.Thumb)} {c.DistanceM(FingerContactFinger.Index)} mask {c.SupportMask} {c.RejectionReason} {a.Folder}");
            Assert.True(lab.executor.TryGetBinding(id,out var binding)&&binding.Valid);
            var cube=lab.ManualTargets.Single(p=>p.objectId==id).transform;
            var wrist=lab.ManualWrist(side);
            var start=cube.position;
            var rest=wrist.rotation;
            var grip=Quaternion.Inverse(rest)*(start-wrist.position);
            for(int k=1;k<=92 && !a.Trial.Done;k++)
            {
                float t=Mathf.Clamp01((k-18)/56f);
                float lift=Mathf.Min(.09f,Mathf.Min(k*.005f,.01f+(92-k)*.005f));
                var turn=Quaternion.Euler(0,44*t,0)*rest;
                var pos=start+new Vector3(.24f*t,lift,.05f*t)-turn*grip;
                bool ok=lab.ManualArms.TrySetWristTargetWorld(side,pos,turn,UpperLimbInputProvenance.KinematicInference,"physical_grasp_lab_desktop",out _);
                yield return new WaitForSeconds(.1f);
                if(k%4==1) Capture(lab.experimentCamera,"block"+((k-1)/4).ToString("D3"));
                if(!ok||!lab.executor.TryGetBinding(id,out var bound)||!bound.Valid)
                {
                    Debug.Log($"06 scene block stop {k} IK={ok} pos={cube.position:F4}");break;
                }
            }
            lab.contactDriver.ManualIntent[0]=false;
            lab.TrySetManualGripPose(side,id,null);
            yield return new WaitForSeconds(1);
            Capture(lab.experimentCamera,"block-release");
            Debug.Log($"06 scene block final {cube.position:F4} count={a.Trial.ValidCount} {a.Trial.LastEvent}");
            Assert.AreEqual(1,a.Trial.ValidCount);
            while(!a.Trial.Done) yield return null;
            Assert.True(a.Trial.Success);
            Assert.AreEqual(1,a.Trial.ValidCount);
            a.StopAttempt();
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
        [UnityTest] public IEnumerator RightTouchMustReturn()
        {
            yield return Load();
            var lab=UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            var a=lab.GetComponent<FunctionalAssessment>()??lab.gameObject.AddComponent<FunctionalAssessment>();
            foreach(bool returnHome in new[]{true,false})
            {
                Assert.True(a.StartAttempt(FunctionTask.Touch,TestLane.Unassisted,1,1,returnHome?0:1,.12f));
                for(int i=0;i<100&&!a.Trial.Cued;i++) yield return new WaitForFixedUpdate();
                Assert.True(a.Trial.Cued);
                string prefix=returnHome?"rightReturn":"rightStay";
                int frame=0;
                for(int i=0;i<1800&&!a.Trial.Done;i++)
                {
                    if(i%4==0 && (i<120 || i%100==0))
                        Capture(lab.experimentCamera,prefix+(frame++).ToString("D3"));
                    if(i%4==0 && (!a.Trial.Touched||returnHome))
                        lab.TryNudgeManualWrist(SeatedHandSide.Right,Vector3.forward*(a.Trial.Touched?-.004f:.004f));
                    yield return new WaitForFixedUpdate();
                }
                Capture(lab.experimentCamera,prefix+frame.ToString("D3"));
                Debug.Log("06 right touch "+a.Folder+" "+a.Trial.Result);
                Assert.True(a.Trial.Touched);
                Assert.AreEqual(returnHome,a.Trial.Success);
                Assert.AreEqual(returnHome?"Returned":"Timeout",a.Trial.Result);
                a.StopAttempt();
                yield return null;
            }
        }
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
                if(i%4==0) Capture(lab.experimentCamera,"touch"+(i/4).ToString("D3"));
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
