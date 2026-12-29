#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Experiments.ContactGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.UpperLimb;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor.SceneManagement;
using UnityEngine.TestTools;
using NUnit.Framework;

namespace Neuralife.VirtualHand.PlayTests
{
    public class HoiDeskPlayTests
    {
        const string Scene="Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";
        PhysicalGraspLabDriver lab;
        BilateralTaskMenu menu;
        [UnitySetUp] public IEnumerator Load()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(Scene,new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            lab=UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            menu=UnityEngine.Object.FindObjectOfType<BilateralTaskMenu>();
            Assert.That(menu && lab && menu.deskTable);
        }

        IEnumerator Ready()
        {
            for(int i=0;i<120 && !lab.ManualContactReady;i++) yield return new WaitForFixedUpdate();
            Assert.True(lab.ManualContactReady);
            yield return new WaitForSeconds(.24f);
        }

        [UnityTest] public IEnumerator InvalidSurfaceStopsWristUntilFreshSample()
        {
            Assert.True(menu.BeginTask(BilateralTaskId.CutPotato));
            yield return Ready();
            yield return new WaitForSeconds(1f);
            var tick = new WaitForFixedUpdate();
            foreach (var side in new[]{SeatedHandSide.Left,SeatedHandSide.Right})
            {
                var wrist=lab.ManualWrist(side);
                var sample=lab.ManualSampler(side);
                var measure=sample.ExtraClearance;
                Assert.NotNull(measure);
                var start=wrist.position;
                int invalid=0, proposals=0;
                float peak=0;
                try
                {
                    // Same scene and motion command. Leave all colliders and
                    // transforms intact, inject only the invalid measurement.
                    sample.ExtraClearance=(sweep,delta)=>{
                        if(side==SeatedHandSide.Left){invalid++;return float.NegativeInfinity;}
                        if(!delta.Equals(Matrix4x4.identity)){proposals++;return float.PositiveInfinity;}
                        return measure(sweep,delta);
                    };
                    Assert.True(lab.TryNudgeManualWrist(side,Vector3.up*.005f));
                    for(int i=0;i<12;i++)
                    {
                        yield return tick;
                        peak=Mathf.Max(peak,Vector3.Distance(start,wrist.position));
                        Assert.False(menu.HasAnyBinding || menu.HasScored);
                    }
                }
                finally { sample.ExtraClearance=measure; }
                Debug.Log($"[SurfaceStop] {side} invalid={invalid} proposals={proposals} peakMm={1000*peak:F6}");
                Assert.Positive(invalid+proposals,"The bad sample was not observed");
                Assert.LessOrEqual(peak,.000001f,"Wrist advanced without surface evidence");
                Assert.True(lab.TryNudgeManualWrist(side,Vector3.up*.005f));
                for(int i=0;i<30;i++)yield return tick;
                float rise=wrist.position.y-start.y;
                Debug.Log($"[SurfaceResume] {side} riseMm={1000*rise:F6}");
                Assert.Greater(rise,.001f);
                Assert.False(menu.HasAnyBinding || menu.HasScored);
            }
        }

        [UnityTest] public IEnumerator CuttingPracticeAndFormalTaskKeepSeparateToolsOnRestart()
        {
            foreach(bool practice in new[]{false,true,false})
            {
                Assert.True(menu.BeginTask(BilateralTaskId.CutPotato,false,practice));
                for(int pass=0;pass<2;pass++)
                {
                    if(pass==1)menu.RestartTask();
                    yield return Ready();
                    Assert.AreEqual(BilateralTaskId.CutPotato,menu.Selected);
                    Assert.False(menu.FreeCup || menu.HasAnyBinding || menu.HasScored);
                    Assert.False(lab.contactDriver.ManualIntent[0] || lab.contactDriver.ManualIntent[1]);
                    var targets=lab.ManualTargets;
                    CollectionAssert.AreEquivalent(new[]{603,604,605},targets.Select(t=>t.objectId));
                    var tool=targets.Single(t=>t.objectId==605);
                    var board=targets.Single(t=>t.objectId==604);
                    // Practice uses the solid rectangular tool. Only the formal
                    // task has the separate blade and the cylindrical handle.
                    Assert.AreEqual(practice?GraspGeometryTarget.SurfaceShape.Box:
                        GraspGeometryTarget.SurfaceShape.Cylinder,tool.shape);
                    Assert.AreEqual(practice?.22f:.54f,board.boxSizeM.x,.00001f);
                    Assert.True(tool.sceneCollider.enabled && board.sceneCollider.enabled);
                    if(!practice)
                    {
                        var body=board.GetComponent<Rigidbody>();
                        Assert.AreEqual(RigidbodyConstraints.FreezeAll,body.constraints);
                        Assert.AreEqual(1.5552f,body.mass,.0001f);
                    }
                    if(pass==0)lab.contactDriver.ManualIntent[1]=true;
                }
            }
            lab.UsePresetMode();
            yield return null;
        }

        // Only CupInputOnlyAdl can opt in. Do not sample again, apply another pose, or write during a probe.
        sealed class CupFingerTrace
        {
            [Serializable] sealed class Row
            {
                public int step=-1, priorStep, render, digit, firstChannel, singleChannel, objectId, vertex=-1, distal=-1;
                public string hand, reason, joint, measuredStatus, shape, weightedBones;
                public double fixedTime;
                public float fraction, floorM, measuredM, signedM, reserveM, radiusM, heightM, wallM;
                public bool freeWrapJoints;
                public Vector2 archStartAndTrial;
                public Vector4 before, request, attempted;
                public Vector3 localM, closestM, normal;
            }
            readonly PhysicalGraspLabDriver lab;
            readonly string path;
            readonly System.Collections.Generic.List<Row> rows=new System.Collections.Generic.List<Row>(30);
            readonly bool[] isolated=new bool[20];
            readonly float[] firstFraction=new float[5];
            readonly bool[] second=new bool[5];
            ElenaSkinContactSampler sampler;
            HandRigDriver hand;
            BoneWeight[] weights;
            Transform[] bones;
            public CupFingerTrace(PhysicalGraspLabDriver driver,string folder)
            {
                lab=driver; path=System.IO.Path.Combine(folder,"finger-refusal.ndjson");
            }

            public void Start()
            {
                sampler=lab.ManualSampler(SeatedHandSide.Left);
                weights=sampler.skinRenderer.sharedMesh.boneWeights;
                bones=sampler.skinRenderer.bones;
                hand=sampler.handDriver;
                sampler.FingerTrace=new ElenaSkinContactSampler.FingerWitness();
                hand.FingerRefused+=Observe;
                lab.ManualStepCompleted+=Completed;
            }

            void Completed(PhysicalGraspLabDriver driver)
            {
                // A cancelled step stays -1. Never infer it from the last successful revision.
                for(int i=rows.Count-1;i>=0 && rows[i].step<0;i--)
                    if(rows[i].fixedTime==Time.fixedTimeAsDouble) rows[i].step=driver.ManualStep;
            }

            void Observe(int first,int k,float amount,float floor,float measured,Vector4 prior,Vector4 request,Vector4 candidate)
            {
                int digit=first/4;
                if(k>=0)
                {
                    if(isolated[k]) return;
                    isolated[k]=true;
                }
                else if(firstFraction[digit]==0f) firstFraction[digit]=amount;
                else if(!second[digit] && amount<firstFraction[digit]) second[digit]=true;
                else return;
                var witness=sampler.FingerTrace;
                var prop=witness.stage=="prop" ? witness.prop : null;
                string[] channels=digit==0 ? new[]{"CMC","MCP","IP","opposition"} : new[]{"MCP","PIP","DIP","spread"};
                var row=new Row {
                    fixedTime=Time.fixedTimeAsDouble,priorStep=lab.ManualStep,render=Time.frameCount,
                    hand=sampler.hand.ToString(),digit=digit,firstChannel=first,singleChannel=k,
                    joint=k<0 ? string.Join("+",channels) : channels[k-first],reason=witness.stage,
                    fraction=amount,before=prior,request=request,attempted=candidate,floorM=floor,
                    archStartAndTrial=hand.ProbeArch,freeWrapJoints=hand.FreeWrapJoints,
                    measuredStatus=float.IsFinite(measured)?"finite":measured.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    measuredM=float.IsFinite(measured)?measured:0f
                };
                if(prop)
                {
                    row.objectId=prop.objectId; row.shape=prop.shape.ToString();
                    row.radiusM=prop.cylinderRadiusM; row.heightM=prop.cylinderHeightM;
                    row.wallM=prop.wallM; row.reserveM=prop.FingerStopOffsetM;
                    int v=row.vertex=witness.vertex;
                    if(v>=0)
                    {
                        row.signedM=witness.signed; row.localM=witness.local;
                        row.closestM=witness.surface; row.normal=witness.normal;
                        row.distal=sampler.DistalFingerByVertex[v];
                        var w=weights[v];
                        string Bone(int i,float weight) => weight>0f && i<bones.Length && bones[i]
                            ? bones[i].name+"="+weight.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" " : "";
                        row.weightedBones=(Bone(w.boneIndex0,w.weight0)+Bone(w.boneIndex1,w.weight1)+
                            Bone(w.boneIndex2,w.weight2)+Bone(w.boneIndex3,w.weight3)).Trim();
                    }
                }
                rows.Add(row);
            }

            public void Stop()
            {
                if(lab) lab.ManualStepCompleted-=Completed;
                if(hand) hand.FingerRefused-=Observe;
                if(sampler) sampler.FingerTrace=null;
                System.IO.File.WriteAllLines(path,rows.Select(r=>JsonUtility.ToJson(r)));
            }
        }

        [UnityTest] public IEnumerator CupInputOnlyFree() => CupInputOnly(true);
        [UnityTest] public IEnumerator CupInputOnlyAdl() => CupInputOnly(false);
        IEnumerator CupInputOnly(bool free)
        {
            Assert.True(menu.BeginTask(BilateralTaskId.PourMilk,free));
            yield return Ready();
            var rec=lab.GetComponent<HoiRecorder>();
            string path=System.IO.Path.GetFullPath("evidence/HOI/"+(menu.FreeCup?"free":"adl")+"-"+DateTime.UtcNow.ToString("HHmmss"));
            if(System.IO.Directory.Exists(path))path+="-"+Guid.NewGuid().ToString("N");
            rec.Begin(path,"SyntheticDesktop");
            const SeatedHandSide side=SeatedHandSide.Left;
            var wrist=lab.ManualWrist(side);
            lab.contactDriver.ManualIntent[0]=true;
            bool first=false;
            void FirstTouch(PhysicalGraspLabDriver d)
            {
                if(!first && lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,601,out var o) &&
                    Enumerable.Range(0,5).Any(j=>o.DistanceM((FingerContactFinger)j)<=.001f && o.DistanceM((FingerContactFinger)j)>=-.002f))
                {
                    first=true;
                    rec.Capture("touch");
                }
            }
            lab.ManualStepCompleted+=FirstTouch;
            var controls=new float[20];
            var trace=!free && Environment.GetEnvironmentVariable("NEURALIFE_HOI_FINGER_TRACE")=="1"
                ? new CupFingerTrace(lab,path) : null;
            try { yield return ApproachCup(lab,rec,controls,wristTrace:path,beforeClose:trace==null ? null : (Action)trace.Start); }
            finally { trace?.Stop(); }
            Assert.True(lab.executor.TryGetBinding(601,out var grasp) && grasp.Valid);
            Debug.Log("HOI scale "+lab.ManualSampler(side).skinRenderer.transform.lossyScale.ToString("F5"));
            Debug.Log("HOI binding "+JsonUtility.ToJson(grasp));
            rec.Capture("bound");
            for(int i=0;i<4;i++)
            {
                Assert.True(lab.TryNudgeManualWrist(side,Vector3.up*.005f));
                yield return new WaitForSeconds(.3f);
            }
            Assert.True(lab.TryGetManualGraspFeedback(601,out var fb)&&fb.State==ManualGraspState.Lifted);
            rec.Capture("lifted");
            var joints=lab.ManualArms.leftTarget;
            Assert.True(lab.ManualArms.TrySetJointAngles(side,joints.With(4,joints.Get(4)-4),out _,out _));
            yield return new WaitForSeconds(.5f);
            rec.Capture("wrist");
            Assert.True(lab.executor.TryGetBinding(601,out var moved) && moved.Valid);
            Debug.Log("HOI rotated "+JsonUtility.ToJson(moved));
            Assert.Greater(Quaternion.Angle(grasp.ActualWorldRotationXyzw,moved.ActualWorldRotationXyzw),1f);
            for(int j=0;j<20;j++) controls[j]=j%4==3?.5f:0;
            lab.ManualArms.TrySetHandControls(side,controls);
            yield return new WaitForSeconds(.3f);
            lab.contactDriver.ManualIntent[0]=false;
            rec.Capture("release");
            lab.ManualStepCompleted-=FirstTouch;
            rec.End();
            Assert.True(first);
            Assert.False(lab.executor.TryGetBinding(601,out _));
        }

        [Serializable] struct CupWristSample
        {
            public int render,step,mask;
            public double fixedTime;
            public Pose wrist,cup;
            public UpperLimbJointAngles joints,target;
            public bool hasContact,bound;
            public float[] gapsM;
            public string contactReason;
        }

        [Serializable] sealed class CupWristRequest
        {
            public int ordinal,indexOnAxis;
            public float errorOnAxisM;
            public Vector3 axis,nudgeM,localOffsetM,goalWorldM;
            public bool commandKnown,accepted,hasSettled;
            public Pose commandBase,requested;
            public CupWristSample before,immediate,settled;
            public string ikRefusal;

            public void ObserveLog(string message,string stack,LogType type)
            {
                if(message.StartsWith("Wrist refusal ",StringComparison.Ordinal)) ikRefusal=message;
            }
        }

        internal static IEnumerator ApproachCup(PhysicalGraspLabDriver lab,HoiRecorder rec,float[] controls,SeatedHandSide side=SeatedHandSide.Left,bool originalNine=false,string wristTrace=null,Action beforeClose=null)
        {
            var wrist=lab.ManualWrist(side);
            var prop=lab.ManualTargets.Single(x=>x.objectId==601);
            for(int i=3;i<20;i+=4) controls[i]=.5f;
            lab.ManualArms.TrySetHandControls(side,controls);
            yield return new WaitForSeconds(.3f);
            rec.Capture("empty");
            IEnumerator SettleArm()
            {
                int quiet=0;
                for(int i=0;i<55 && quiet<5;i++)
                {
                    var a=wrist.position;
                    var q=wrist.rotation;
                    yield return new WaitForFixedUpdate();
                    quiet=(wrist.position-a).sqrMagnitude<1e-11f && Quaternion.Angle(q,wrist.rotation)<.01f?quiet+1:0;
                }
            }
            yield return SettleArm();
            var offset=new Vector3(side==SeatedHandSide.Left?-.076106f:.076106f,.104639f,.093561f);
            // Only the paired 601 tests opt in. Read cached contacts without sampling or solving again.
            var requests=wristTrace==null?null:new System.Collections.Generic.List<CupWristRequest>(68);
            const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var desk=requests==null?null:typeof(PhysicalGraspLabDriver).GetField("_manualDesk",flags)?.GetValue(lab);
            var command=desk?.GetType().GetMethod("WristCommandPose",flags);
            CupWristSample Observe()
            {
                bool left=side==SeatedHandSide.Left;
                var s=new CupWristSample {
                    render=Time.frameCount,step=lab.ManualStep,fixedTime=Time.fixedTimeAsDouble,
                    wrist=new Pose(wrist.position,wrist.rotation),
                    cup=new Pose(prop.transform.position,prop.transform.rotation),
                    joints=left?lab.ManualArms.LeftCurrent:lab.ManualArms.RightCurrent,
                    target=left?lab.ManualArms.leftTarget:lab.ManualArms.rightTarget,
                    bound=lab.executor.TryGetBinding(601,out var b) && b.Valid
                };
                s.hasContact=lab.contactDriver.TryGetManualGraspProximity(
                    left?FingerContactHand.Left:FingerContactHand.Right,601,out var c);
                if(s.hasContact)
                {
                    s.mask=c.SupportMask;
                    s.contactReason=c.RejectionReason;
                    s.gapsM=new float[5];
                    for(int j=0;j<5;j++) s.gapsM[j]=c.DistanceM((FingerContactFinger)j);
                }
                return s;
            }
            foreach(var axis in new[]{Vector3.right,Vector3.up,Vector3.forward,Vector3.up})
                for(int i=0;i<17;i++)
                {
                    float d=Vector3.Dot(prop.transform.position-(wrist.position+wrist.rotation*offset),axis);
                    if(Mathf.Abs(d)<.00025f) break;
                    var nudge=axis*Mathf.Clamp(d,-.02f,.02f);
                    CupWristRequest row=null;
                    if(requests!=null)
                    {
                        row=new CupWristRequest { ordinal=requests.Count+1,indexOnAxis=i,axis=axis,
                            errorOnAxisM=d,nudgeM=nudge,localOffsetM=offset,before=Observe() };
                        row.goalWorldM=row.before.cup.position-row.before.wrist.rotation*offset;
                        // The unloaded controller may retain its previous sub-mm target.
                        // Never claim to know a carried cup's post-correction command.
                        if(!row.before.bound && command!=null && lab.ManualContactReady)
                        {
                            row.commandBase=(Pose)command.Invoke(desk,new object[]{side});
                            row.requested=new Pose(row.commandBase.position+nudge,row.commandBase.rotation);
                            row.commandKnown=true;
                        }
                        requests.Add(row);
                        Application.logMessageReceived+=row.ObserveLog;
                    }
                    bool accepted;
                    try { accepted=lab.TryNudgeManualWrist(side,nudge); }
                    finally { if(row!=null)Application.logMessageReceived-=row.ObserveLog; }
                    if(row!=null)
                    {
                        if(row.commandKnown)
                            row.requested=(Pose)desk.GetType().GetProperty("LastWristRequest",flags).GetValue(desk);
                        row.accepted=accepted;
                        row.immediate=Observe();
                    }
                    if(!accepted) break;
                    yield return new WaitForSeconds(.22f);
                    yield return SettleArm();
                    if(row!=null) { row.settled=Observe();row.hasSettled=true; }
                }
            beforeClose?.Invoke();
            var goal=new float[]{.742f,.42f,.871f,.25f,.55f,.468f,.659f,0,.6888f,.4936f,.346f,.187f,.779f,.699f,.515f,0,0,0,0,.5f};
            for(int i=0;i<4;i++)
            {
                Array.Copy(goal,4*i,controls,4*i,4);
                lab.ManualArms.TrySetHandControls(side,controls);
                yield return new WaitForSeconds(.28f);
                Report();
            }
            void Report()
            {
                lab.contactDriver.TryGetManualGraspProximity((side==SeatedHandSide.Left?FingerContactHand.Left:FingerContactHand.Right),601,out var contact);
                var gaps=string.Join(" ",Enumerable.Range(0,5).Select(d=>(contact.DistanceM((FingerContactFinger)d)*1000).ToString("F2")));
                Debug.Log($"HOI input err={((prop.transform.position-wrist.position-wrist.rotation*offset)*1000).ToString("F2")} gap={gaps} min={contact.MinimumSkinDistanceM*1000:F2} mask={contact.SupportMask} {contact.RejectionReason}");
            }
            yield return new WaitForSeconds(.35f);
            Report();
            // Archived 40/60 mm failures had all four gaps above threshold throughout.
            // Reissue all nine commands even if a repaired grip acquires earlier.
            for(int k=1;k<=9 && (originalNine || !lab.executor.TryGetBinding(601,out _));k++)
            {
                lab.contactDriver.TryGetManualGraspProximity((side==SeatedHandSide.Left?FingerContactHand.Left:FingerContactHand.Right),601,out var gap);
                for(int i=0;i<16;i++)
                    if(i%4!=3)
                    {
                        float g=gap.DistanceM((FingerContactFinger)(i/4));
                        if(originalNine || g>.00065f) controls[i]+=.005f;
                        else if(g<0) controls[i]-=.0025f;
                    }
                lab.ManualArms.TrySetHandControls(side,controls);
                yield return new WaitForSeconds(.17f);
                Report();

            }
            // Flush before the caller's original binding assertion, even on an unbound approach.
            if(requests!=null)
                System.IO.File.WriteAllLines(System.IO.Path.Combine(wristTrace,"approach-wrist.ndjson"),
                    requests.Select(row=>JsonUtility.ToJson(row)));
        }

        [UnityTest] public IEnumerator RecordedCupReplayHasOneBindingAndTerminalRelease()
        {
            Assert.True(menu.BeginTask(BilateralTaskId.PourMilk,true));
            yield return Ready();
            var rec=lab.GetComponent<HoiRecorder>();
            const string input="evidence/HOI/free-032319/events.ndjson.gz";
            using(var raw=System.IO.File.OpenRead(input))
            using(var zip=new System.IO.Compression.GZipStream(raw,System.IO.Compression.CompressionMode.Decompress))
            using(var output=System.IO.File.Create("Temp/HOI-controls.ndjson")) zip.CopyTo(output);
            rec.Replay("Temp/HOI-controls.ndjson");
            int starts=0,ends=0;
            bool previous=false,lifted=false;
            for(int n=0;n<800 && (rec.Replaying || previous);n++)
            {
                yield return new WaitForFixedUpdate();
                bool bound=lab.executor.TryGetBinding(601,out var b) && b.Valid;
                if(bound && !previous) starts++;
                if(previous && !bound) ends++;
                previous=bound;
                if(lab.TryGetManualGraspFeedback(601,out var fb) && fb.State==ManualGraspState.Lifted) lifted=true;
            }
            Debug.Log($"HOI playback acquire={starts} lifted={lifted} release={ends}");
            Assert.AreEqual(1,starts);
            Assert.IsTrue(lifted);
            Assert.AreEqual(1,ends);
        }

        [UnityTest] public IEnumerator ReplayRejectsStaleOrReplacedInputBeforeNewContacts()
        {
            Assert.True(menu.BeginTask(BilateralTaskId.PourMilk,true));
            yield return Ready();
            var rec=lab.GetComponent<HoiRecorder>();
            var first=new HoiRecorder.Frame{source="SyntheticDesktop",session="test",step=1,
                fixedS=1,dt=Time.fixedDeltaTime,targets=new[]{601},left=true,
                origin=lab.ManualArms.trackingOrigin.localToWorldMatrix,
                input=lab.ManualArms.CapturePoseSnapshot()};
            const string path="Temp/HOI-invalid.ndjson";
            string line=JsonUtility.ToJson(first);
            foreach(string expected in new[]{"discontinuous_input","origin_changed","target_changed","source_changed","invalid_pose"})
            {
                var next=JsonUtility.FromJson<HoiRecorder.Frame>(line);
                next.step=2;
                next.fixedS+=next.dt;
                if(expected=="discontinuous_input") next.step=1;
                if(expected=="origin_changed") next.origin.m03+=.1f;
                if(expected=="target_changed") next.targets[0]=602;
                if(expected=="source_changed") next.source="another";
                if(expected=="invalid_pose") next.input.rightHandControls20[2]=2;
                System.IO.File.WriteAllLines(path,new[]{line,JsonUtility.ToJson(next)});
                rec.Replay(path);
                for(int j=0;j<6 && rec.Replaying;j++) yield return new WaitForFixedUpdate();
                Assert.AreEqual(expected,rec.ReplayEndReason);
                Assert.False(menu.HasAnyBinding || menu.HasScored);
                Assert.False(lab.contactDriver.ManualIntent.Any(x=>x));
            }
        }

        [Serializable] sealed class ReplayHeader
        {
            public string kind="initial",units="m";
            public int id;
            public Vector3 dimensions,gripSize,position;
            public float wall,gripSpacing;
            public Quaternion rotation;
        }

        [UnityTest] public IEnumerator ReplayChecksOrderedStaticGeometryBeforeAuthorizingInput()
        {
            Assert.True(menu.BeginTask(BilateralTaskId.PourMilk));
            yield return Ready();
            var rec=lab.GetComponent<HoiRecorder>();
            var items=lab.ManualTargets;
            Assert.AreEqual(2,items.Count);
            ReplayHeader Header(int i) => new ReplayHeader{
                id=items[i].objectId,dimensions=items[i].DimensionsM,wall=items[i].wallM,
                gripSize=items[i].gripSizeM,gripSpacing=items[i].gripSpacingM,
                // Mid-action observations can legitimately have other poses.
                position=items[i].transform.position+Vector3.forward,
                rotation=Quaternion.Euler(55,15,10)};
            string Row(int i,Action<ReplayHeader> edit=null)
            {
                var h=Header(i);
                edit?.Invoke(h);
                return JsonUtility.ToJson(h);
            }
            var start=items[0].transform.position;
            string cup=Row(0),jug=Row(1);
            var frame=new HoiRecorder.Frame{source="SyntheticDesktop",session="geometry",step=1,
                fixedS=1,dt=Time.fixedDeltaTime,targets=items.Select(x=>x.objectId).ToArray(),
                left=true,right=true,origin=lab.ManualArms.trackingOrigin.localToWorldMatrix,
                input=lab.ManualArms.CapturePoseSnapshot()};
            string input=JsonUtility.ToJson(frame);
            string path="Temp/HOI-geometry-"+Guid.NewGuid().ToString("N")+".ndjson";
            IEnumerator Check(string reason,params string[] lines)
            {
                System.IO.File.WriteAllLines(path,lines);
                rec.Replay(path);
                bool intent=false;
                for(int k=0;k<6 && rec.Replaying;k++)
                {
                    yield return new WaitForFixedUpdate();
                    intent|=lab.contactDriver.ManualIntent.Any(x=>x);
                }
                Assert.AreEqual(reason,rec.ReplayEndReason);
                Assert.AreEqual(reason=="finished",intent,"Replay must validate before submitting the first command");
                Assert.False(menu.HasAnyBinding || menu.HasScored || lab.contactDriver.ManualIntent.Any(x=>x));
            }
            const string reject="geometry_changed";
            yield return Check(reject,Row(0,x=>x.dimensions.y+=.044f),jug,input);
            yield return Check(reject,cup,Row(1,x=>x.wall+=.001f),input);
            yield return Check(reject,Row(0,x=>x.gripSize.z+=.01f),jug,input);
            yield return Check(reject,Row(0,x=>x.gripSpacing=.12f),jug,input);
            yield return Check(reject,Row(0,x=>x.units="mm"),jug,input);
            yield return Check(reject,jug,cup,input);
            yield return Check(reject,cup,input);
            yield return Check(reject,cup,cup,input);
            yield return Check(reject,cup,jug,cup,input);
            yield return Check("missing_input",cup,jug);
            yield return Check("finished",cup,jug,input);
            yield return Check("finished",input);
            Assert.Less(Vector3.Distance(items[0].transform.position,start),.001f);
        }

        [UnityTest] public IEnumerator IndependentPinchAirOneDigitLiftAndSupportLoss()
        {
            Assert.True(lab.StartManualMode());
            yield return new WaitForSeconds(1.1f);
            const SeatedHandSide side=SeatedHandSide.Left;
            var rec=lab.GetComponent<HoiRecorder>();
            rec.Begin(System.IO.Path.GetFullPath("evidence/HOI/pinch-"+DateTime.UtcNow.ToString("HHmmss")),"SyntheticDesktop");
            var rig=lab.contactDriver.ActiveGraspHost.GetHand(side);
            var open=PoseLibrary.OpenPose(rig);
            Assert.True(lab.ManualArms.TrySetHandControls(side,open));
            var offset=new Vector3(-.043878f,.162566f,.0571f);
            var wrist=lab.ManualWrist(side);
            var body=lab.ManualTargets.Single(t=>t.objectId==404);
            foreach(var axis in new[]{Vector3.right,Vector3.forward,Vector3.up})
                for(int i=0;i<16;i++)
                {
                    float d=Vector3.Dot(body.transform.position-wrist.position-wrist.rotation*offset,axis);
                    if(Mathf.Abs(d)<.0004f) break;
                    float amount=Mathf.Abs(d);
                    float step=amount>=.018f?.020f:amount>=.0045f?.005f:amount>=.0008f?.001f:.0005f;
                    Assert.True(lab.TryNudgeManualWrist(side,axis*(step*Mathf.Sign(d))));
                    yield return new WaitForSeconds(step>=.005f?.26f:.1f);
                }
            var channels=(float[])open.Clone();
            // Independent finger channel inputs. No grip preset is applied.
            float[] index={.861f*.55f,.617f*.55f,.515f*.55f,.213f};
            Array.Copy(index,0,channels,4,4);
            Assert.True(lab.ManualArms.TrySetHandControls(side,channels));
            yield return new WaitForSeconds(.36f);
            Assert.False(lab.executor.TryGetBinding(404,out _));
            var thumb=new[]{.957f,.188f,.171f,.908f};
            Array.Copy(thumb,channels,4);
            Assert.True(lab.ManualArms.TrySetHandControls(side,channels));
            yield return new WaitForSeconds(.62f);
            lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,404,out var obs);
            Debug.Log($"HOI pinch gaps={obs.DistanceM(FingerContactFinger.Thumb)*1000:F2} {obs.DistanceM(FingerContactFinger.Index)*1000:F2} mask={obs.SupportMask} {obs.RejectionReason}");
            for(int k=0;k<15 && !lab.executor.TryGetBinding(404,out _);k++)
            {
                for(int finger=0;finger<=1;finger++)
                    if(obs.DistanceM((FingerContactFinger)finger)>.00065f)
                        for(int joint=0;joint<3;joint++)
                            channels[finger*4+joint]=Mathf.Clamp01(channels[finger*4+joint]+.004f);
                Assert.True(lab.ManualArms.TrySetHandControls(side,channels));
                yield return new WaitForSeconds(.15f);
                lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,404,out obs);
                Debug.Log($"HOI pinch {k} {obs.DistanceM(FingerContactFinger.Thumb)*1000:F2} {obs.DistanceM(FingerContactFinger.Index)*1000:F2} mask={obs.SupportMask}");
            }
            Assert.True(lab.executor.TryGetBinding(404,out var b) && b.Valid);
            rec.Capture("opposed");
            Debug.Log("HOI 404 normals "+obs.Sample(0).Surface.SurfaceNormalWorld+" "+obs.Sample(1).Surface.SurfaceNormalWorld);
            Assert.True(lab.TryNudgeManualWrist(side,.020f*Vector3.up));
            yield return new WaitForSeconds(.65f);
            Assert.True(lab.TryGetManualGraspFeedback(404,out var fb) && fb.State==ManualGraspState.Lifted);
            Array.Copy(open,4,channels,4,4);
            lab.ManualArms.TrySetHandControls(side,channels);
            yield return new WaitForSeconds(.5f);
            Assert.True(lab.contactDriver.ManualIntent[0]);
            Assert.False(lab.executor.TryGetBinding(404,out _));
            Debug.Log("HOI 404 support lost while grip input remained active");
            rec.Capture("drop");
            Assert.True(lab.ManualArms.TrySetHandControls(side,open));
            yield return new WaitForSeconds(.5f);
            foreach(var axis in new[]{Vector3.up,Vector3.right,Vector3.forward,Vector3.up})
                for(int k=0;k<8;k++)
                {
                    float d=Vector3.Dot(body.transform.position-wrist.position-wrist.rotation*offset,axis);
                    if(Mathf.Abs(d)<.0002f) break;
                    Assert.True(lab.TryNudgeManualWrist(side,axis*Mathf.Clamp(d,-.008f,.008f)));
                    yield return new WaitForSeconds(.25f);
                }
            Assert.False(lab.executor.TryGetBinding(404,out _));
            Array.Copy(index,0,channels,4,4);
            Array.Copy(thumb,channels,4);
            Assert.True(lab.ManualArms.TrySetHandControls(side,channels));
            yield return new WaitForSeconds(.55f);
            for(int k=0;k<18 && !lab.executor.TryGetBinding(404,out _);k++)
            {
                Assert.True(lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,404,out obs));
                Debug.Log($"HOI regrip {k} thumb={obs.DistanceM(FingerContactFinger.Thumb)*1000:F2} index={obs.DistanceM(FingerContactFinger.Index)*1000:F2} mask={obs.SupportMask} {obs.RejectionReason}");
                for(int j=0;j<2;j++)
                {
                    float gap=obs.DistanceM((FingerContactFinger)j);
                    float delta=gap>.0007f?.0035f:gap<-.0003f?-.002f:0;
                    for(int n=0;n<3;n++) channels[j*4+n]=Mathf.Clamp01(channels[j*4+n]+delta);
                }
                Assert.True(lab.ManualArms.TrySetHandControls(side,channels));
                yield return new WaitForSeconds(.16f);
            }
            Assert.True(lab.executor.TryGetBinding(404,out var second) && second.Valid,"404 did not rebind after drop");
            Assert.Greater(second.BindingGeneration,b.BindingGeneration);
            rec.Capture("regrasp");
            lab.contactDriver.ManualIntent[0]=false;
            Assert.True(lab.ManualArms.TrySetHandControls(side,open));
            yield return new WaitForSeconds(.45f);
            Assert.False(lab.executor.TryGetBinding(404,out _));
            rec.Capture("release");
            rec.End();
        }

        [UnityTest] public IEnumerator SweepContinuityAndCompetitionAcrossTwoLiveTargets()
        {
            Assert.True(menu.BeginTask(BilateralTaskId.PourMilk));
            yield return Ready();
            var a=lab.ManualTargets.Single(x=>x.objectId==601);
            var b=lab.ManualTargets.Single(x=>x.objectId==602);
            var history=new ContactGraspLabDriver.SurfaceHistory{
                Epoch=3,Revision=8,Step=21,Stamp=1,Instance=a.GetInstanceID(),ObjectId=a.objectId
            };
            Assert.True(history.Continues(a,3,9,22,1.02));
            Assert.False(history.Continues(b,3,9,22,1.02));
            Assert.False(history.Continues(a,4,9,22,1.02));
            Assert.False(history.Continues(a,3,10,22,1.02));
            Assert.False(history.Continues(a,3,9,23,1.04));
            Assert.False(history.Continues(a,3,9,22,1.3));
            Assert.False(history.Continues(a,3,9,22,1));
            // Geometry-only counterexample on actual scene shapes. A swept
            // observation has no authority to become a grasp on either prop.
            Vector3 start=a.transform.position+Vector3.left*.08f;
            Vector3 finish=b.transform.position+Vector3.right*.08f;
            foreach(var target in new[]{a,b})
            {
                Assert.True(target.SweptTouch(target.transform.InverseTransformPoint(start),
                    target.transform.InverseTransformPoint(finish),.001f));
                Assert.False(lab.executor.TryGetBinding(target.objectId,out _));
            }
            Assert.True(ContactGraspLabDriver.PreferManualCandidate(true,0,.005f,601,false,3,0,602));
            Assert.False(ContactGraspLabDriver.PreferManualCandidate(false,3,0,602,true,0,.005f,601));
            Assert.True(ContactGraspLabDriver.PreferManualCandidate(false,3,.001f,601,false,0,0,602));
            Assert.True(ContactGraspLabDriver.PreferManualCandidate(false,3,.001f,601,false,3,.001f,602));
            Assert.False(ContactGraspLabDriver.PreferManualCandidate(false,3,.001f,602,false,3,.001f,601));
            Assert.False(menu.HasScored);
        }

        // Keep the legacy fixed-height fixture intact. This trial explicitly
        // checks which vessel the current desktop loads before testing reset.
        [UnityTest] public IEnumerator FreeAndFormalCupHeightsSurviveTaskSwitches()
        {
            foreach(int k in new[]{-1,0,1,2,3,4,-1})
            {
                Assert.True(menu.BeginTask((BilateralTaskId)Math.Max(k,0),k<0));
                var targets=lab.ManualTargets;
                Assert.AreEqual(k<0?1:k==1?3:2,targets.Count);
                Assert.False(lab.contactDriver.ManualIntent[0] || lab.contactDriver.ManualIntent[1]);
                void CheckCup(float tolerance)
                {
                    if(k>0)return;
                    var cup=lab.ManualTargets[0];
                    Assert.AreEqual(601,cup.objectId);
                    float expected=k<0?.05f:.094f;
                    Assert.AreEqual(expected*2,cup.cylinderHeightM,.00001f);
                    float gap=cup.transform.position.y-expected-menu.deskTable.bounds.max.y;
                    Assert.Less(Mathf.Abs(gap),tolerance);
                }
                CheckCup(.00001f);
                yield return Ready();
                Assert.False(UnityEngine.Object.FindObjectsOfType<GraspGeometryTarget>().Any(t=>t.objectId==406));
                CheckCup(.002f);
                lab.contactDriver.ManualIntent[0]=true;
                Assert.True(lab.ManualArms.TrySetHandControls(SeatedHandSide.Left,Enumerable.Repeat(.55f,20).ToArray()));
                yield return new WaitForSeconds(.22f);
                foreach(var item in targets)
                {
                    Assert.True(item.TryValidate(out string why),why);
                    Assert.False(lab.executor.TryGetBinding(item.objectId,out _));
                }
                Assert.False(menu.HasAnyBinding || menu.HasScored);
                menu.RestartTask();
                yield return Ready();
                Assert.False(lab.contactDriver.ManualIntent[0] || lab.contactDriver.ManualIntent[1]);
                Assert.False(menu.HasAnyBinding || menu.HasScored);
                CheckCup(.002f);
            }
            lab.UsePresetMode();
            yield return null;
            Assert.False(lab.ManualMode);
        }

        [UnityTest] public IEnumerator EmptyCloseSwitchResetAndOpen()
        {
            foreach(int k in new[]{-1,0,1,2,3,4,-1})
            {
                Assert.True(menu.BeginTask((BilateralTaskId)Math.Max(0,k),k<0));
                var targets=lab.ManualTargets;
                Assert.That(targets.Count,Is.EqualTo(k<0?1:k==1?3:2));
                Assert.False(lab.contactDriver.ManualIntent[0]||lab.contactDriver.ManualIntent[1]);
                if(k<=0)
                    Assert.That(targets[0].transform.position.y-.05f-menu.deskTable.bounds.max.y,Is.EqualTo(0).Within(.00001f));
                yield return Ready();
                Assert.False(UnityEngine.Object.FindObjectsOfType<GraspGeometryTarget>().Any(x=>x.objectId==406));
                if(k<=0)
                {
                    float gap=targets[0].transform.position.y-.05f-menu.deskTable.bounds.max.y;
                    Debug.Log($"HOI 601 settled gap={gap*1000:F3} mm step={lab.ManualStep}");
                    Assert.That(Mathf.Abs(gap),Is.LessThan(.002f));
                }
                lab.contactDriver.ManualIntent[0]=true;
                var controls=Enumerable.Repeat(.55f,20).ToArray();
                Assert.True(lab.ManualArms.TrySetHandControls(SeatedHandSide.Left,controls));
                yield return new WaitForSeconds(.22f);
                foreach(var item in targets)
                {
                    Assert.True(item.TryValidate(out string why),why);
                    Assert.False(lab.executor.TryGetBinding(item.objectId,out _));
                    Assert.False(menu.HasScored);
                    Assert.False(menu.HasAnyBinding);
                }
                if(k>=0)
                {
                    var rec=lab.GetComponent<HoiRecorder>();
                    rec.Begin(System.IO.Path.GetFullPath("evidence/HOI/negatives/"+menu.Selected+"/"+System.DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")),"SyntheticDesktop");
                    yield return new WaitForFixedUpdate();
                    rec.Capture("empty");
                    rec.End();
                }
                menu.RestartTask();
                yield return Ready();
                Assert.False(lab.contactDriver.ManualIntent[0]);
            }
            lab.UsePresetMode();
            yield return null;
            Assert.False(lab.ManualMode);
        }
    }
}
#endif
