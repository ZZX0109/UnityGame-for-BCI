#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Experiments.ContactGrasp;
using Neuralife.VirtualHand.UpperLimb;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor.SceneManagement;
using UnityEngine.TestTools;
using NUnit.Framework;
using Side = Neuralife.VirtualHand.SeatedHandSide;

namespace Neuralife.VirtualHand.PlayTests
{
    // Only hardware-independent input commands go into the player surface.
    // The feedback controller never moves props, sets owners, or calls the scorer.
    public class HoiBilateralControlTests
    {
        PhysicalGraspLabDriver lab;
        BilateralTaskMenu menu;
        HoiRecorder rec;
        static readonly WaitForFixedUpdate Tick=new WaitForFixedUpdate();
        static readonly Vector3 mm=Vector3.one*.001f;
        static Vector3 V(float x,float y,float z)=>new Vector3(x,y,z)*.001f;

        [UnitySetUp] public IEnumerator Open()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            lab=Object.FindObjectOfType<PhysicalGraspLabDriver>();
            menu=Object.FindObjectOfType<BilateralTaskMenu>();

        }

        IEnumerator Begin(BilateralTaskId task,bool practice=false)
        {
            Assert.True(menu.BeginTask(task,practice:practice));
            yield return new WaitForSeconds(1);
            Assert.True(lab.ManualContactReady);
            Assert.False(menu.HasAnyBinding || menu.HasScored);
            rec=lab.GetComponent<HoiRecorder>();
            rec.Begin(System.IO.Path.GetFullPath("evidence/HOI/input-"+task+"-"+System.DateTime.UtcNow.ToString("HHmmss")),"SyntheticDesktop");
        }

        Transform Item(int id)=>lab.ManualTargets.Single(x=>x.objectId==id).transform;
        Transform Wrist(Side side)=>lab.ManualWrist(side);
        bool Bound(int id)=>lab.executor.TryGetBinding(id,out var b)&&b.Valid;
        static float[] Digits(params float[] inputs)
        {
            var all=new float[20];
            for(int j=3;j<20;j+=4) all[j]=.5f;
            inputs.CopyTo(all,0);
            return all;
        }

        void Pose(Side hand,float[] channels)
        {
            Assert.True(lab.ManualArms.TrySetHandControls(hand,channels));
        }

        void Aim(Side hand,Vector3 pos,Quaternion q)
        {
            Assert.True(lab.ManualArms.TrySetWristTargetWorld(hand,pos,q,
                UpperLimbInputProvenance.KinematicInference,"physical_grasp_lab_desktop",out var ik),
                "IK "+hand+" "+(pos*1000).ToString("F2")+" "+lab.ManualArms.LastAdmissionError);
        }

        void Sample(Side side,int id)
        {
            lab.contactDriver.TryGetManualGraspProximity(side==Side.Left?FingerContactHand.Left:FingerContactHand.Right,id,out var obs);
            var w=Wrist(side);
            var obj=Item(id);
            if(id==11 || id==12) Debug.Log("INPUT wrist "+w.eulerAngles.ToString("F3"));
            var g=string.Join(",",Enumerable.Range(0,3).Select(k=>(obs.DistanceM((FingerContactFinger)k)*1000).ToString("F2")));
            Debug.Log($"INPUT {id} {side} held={Bound(id)} pos={(obj.position*1000).ToString("F2")} angle={obj.eulerAngles.ToString("F1")} delta={((obj.position-w.position)*1000).ToString("F2")} mask={obs.SupportMask} gaps={g} min={obs.MinimumSkinDistanceM*1000:F2} {obs.RejectionReason} {menu.Status}");
        }

        IEnumerator Reach(Side side,int id,Vector3 delta,float[] controls,float above=.028f,float yaw=0,float pitch=0,float roll=0)
        {
            var w=Wrist(side);
            var body=Item(id);
            int hand=side==Side.Left?0:1;
            bool lateGrip=id==609||id==11||id==12;
            lab.contactDriver.ManualIntent[hand]=!lateGrip;
            Pose(side,Digits());
            yield return new WaitForSeconds(.2f);
            var initial=w.rotation;
            var attitude0=Quaternion.Euler(pitch,0,roll)*initial;
            if(id==11||id==12)
            {
                // Probe reachability through the same arm solver before sending
                // the first simulation step. No target or joint is moved by hand.
                bool possible=false;
                var home=w.position;
                var mid=new Vector3(home.x,home.y,-.245f);
                for(int index=0;index<=40;index++)
                {
                    float candidate=yaw+((index+1)/2)*(index%2==1?3:-3);
                    var heading=Quaternion.AngleAxis(candidate,Vector3.up);
                    var final=body.position-heading*delta;
                    var att=heading*attitude0;
                    bool Possible(Vector3 loc,Quaternion rot) =>
                        lab.ManualArms.TrySetWristTargetWorld(side,loc,rot,
                            UpperLimbInputProvenance.KinematicInference,"physical_grasp_lab_desktop",out _);
                    if(!Possible(final,att)||!Possible(final+above*Vector3.up,att)) continue;
                    if(!Enumerable.Range(1,10).All(k=>Possible(Vector3.Lerp(mid,final+above*Vector3.up,k*.1f),
                        Quaternion.Slerp(initial,att,k*.1f)))) continue;
                    possible=true;
                    yaw=candidate;
                    break;
                }
                Aim(side,home,initial);
                Debug.Log($"INPUT planned {id} {possible} yaw {yaw} center {body.position}");
                Assert.True(possible,"No feasible arm path");
            }
            var turn=Quaternion.AngleAxis(yaw,Vector3.up);
            var q=turn*attitude0;
            delta=turn*delta;
            var start=w.position;
            // Approach the vertical rod from the open side of the pinch.
            // A vertical approach with the palm over the shaft is obstructed.
            var approach=id==12?turn*V(43,0,15.65f):Vector3.up*above;
            var goal=body.position-delta+approach;
            bool tilted=pitch!=0 || roll!=0;
            foreach(var dest in new[]{new Vector3(id==12?goal.x:start.x,start.y,tilted?-.245f:Mathf.Min(-.245f,goal.z)),goal})
            {
                var attitude=tilted && dest!=goal?initial:q;
                int steps=Mathf.Max(1,Mathf.CeilToInt((dest-start).magnitude/.016f),
                    Mathf.CeilToInt(Quaternion.Angle(initial,attitude)/3));
                for(int k=1;k<=steps;k++)
                {
                    Aim(side,Vector3.Lerp(start,dest,k/(float)steps),Quaternion.Slerp(initial,attitude,k/(float)steps));
                    for(int n=0;n<4;n++) yield return Tick;
                }
                start=dest;
                initial=attitude;
            }
            if(id==608)
            {
                // A render-time delay can expire before the rate-limited arm
                // reaches the clearance pose. Closing early catches the shaft
                // on one side and correctly stops the wrist at the skin limit.
                int stable=0;
                for(int k=0;k<80 && stable<3;k++)
                {
                    yield return Tick;
                    stable=Vector3.Distance(w.position,goal)<.001f && Quaternion.Angle(w.rotation,q)<1f
                        ? stable+1 : 0;
                }
                Assert.AreEqual(3,stable,"Pen approach did not settle before closing");
            }
            else yield return new WaitForSeconds(.35f);
            if(id==11 || id==12)
            {
                var shape=id==11?ManualGripPose.Tripod:ManualGripPose.Pinch;
                Assert.False(lab.contactDriver.ManualIntent[hand]);
                Assert.True(lab.TrySetManualGripPose(side,id,shape));
                Assert.True(lab.TryGetManualPropAim(side,id,shape,out var correction));
                Assert.Less((correction+approach).magnitude,.002f,"displayed aim differs from operator grip");
            }
            else Pose(side,controls);
            yield return new WaitForSeconds(.45f);
            Sample(side,id);
            int descend=id==12?26:10;
            for(int k=1;k<=descend;k++)
            {
                Aim(side,goal-approach*(k/(float)descend),q);
                for(int n=0;n<3;n++) yield return Tick;
            }
            if(lateGrip)
            {
                yield return new WaitForSeconds(.16f);
                Sample(side,id);
                lab.contactDriver.ManualIntent[hand]=true;
            }
            yield return new WaitForSeconds(.25f);
            Sample(side,id);
        }

        IEnumerator Travel(Side hand,int id,Vector3 shift,int steps,int ticks=5)
        {
            var w=Wrist(hand);
            var pos=w.position;
            var rot=w.rotation;
            var center=Item(id).position;
            float yaw=0;
            for(int j=1;j<=steps;j++)
            {
                bool ok=false;
                for(int k=0;k<=48;k++)
                {
                    float angle=yaw+((k+1)/2)*(k%2==1?1:-1)*1.5f;
                    var d=Quaternion.AngleAxis(angle,Vector3.up);
                    if(!lab.ManualArms.TrySetWristTargetWorld(hand,center+shift*(j/(float)steps)+d*(pos-center),
                        d*rot,UpperLimbInputProvenance.KinematicInference,"physical_grasp_lab_desktop",out _)) continue;
                    if(k>0) Debug.Log("INPUT feasible yaw "+id+" at step "+j+" "+angle);
                    yaw=angle;
                    ok=true;
                    break;
                }
                Assert.True(ok,"no upright wrist pose "+id+" step "+j+" at "+((pos+shift*(j/(float)steps))*1000).ToString("F2"));
                for(int n=0;n<ticks;n++) yield return Tick;
                if(!Bound(id)) Sample(hand,id);
                Assert.True(Bound(id),"Lost "+id+" step "+j);
            }
            yield return new WaitForSeconds(.25f);
            Sample(hand,id);
        }

        static float[] Narrow()=>Digits(1,.22468f,.27399f,.91983f,.55802f,.48332f,.24166f,.03334f);

        [Test] public void PenScoringNeedsTwoBandsNewSupportAndStableLift()
        {
            for(int repeat=0;repeat<2;repeat++)
            {
                var progress=new InHandOperatorRuntime.TrainingProgress();
                for(int k=0;k<12;k++) Assert.False(progress.ObservePen(7,.03f,.06f,true));
                Assert.False(progress.First);
                Assert.False(progress.ObservePen(7,-.03f,.06f,true));
                Assert.True(progress.First);
                for(int k=0;k<12;k++)
                {
                    Assert.False(progress.ObservePen(7,-.03f,.06f,true));
                    Assert.False(progress.ObservePen(3,.03f,.06f,true));
                }
                Assert.False(progress.Alternated);
                for(int k=0;k<60;k++)
                    Assert.False(progress.ObservePen(11,-.03f+.001f*k,.06f,true));
                Assert.True(progress.Alternated);
                Assert.False(progress.ObservePen(9,.03f,.06f,false));
                for(int k=0;k<7;k++) Assert.False(progress.ObservePen(9,.03f,.06f,true));
                Assert.False(progress.ObservePen(1,.03f,.06f,true));
                Assert.Zero(progress.Stable);
                for(int k=0;k<8;k++) Assert.AreEqual(k==7,progress.ObservePen(9,.03f,.06f,true));
            }
        }

        [TestCase(0f)]
        [TestCase(37f)]
        [TestCase(-52f)]
        public void DieScoringSeparatesWholeWristEdgeAndRelativeTurn(float heading)
        {
            var progress=new InHandOperatorRuntime.TrainingProgress();
            var initialPalm=Quaternion.Euler(19,heading,-21);
            var start=Quaternion.Inverse(initialPalm);
            var target=Quaternion.Euler(-90,0,0);
            int top=InHandOperatorRuntime.TopFace(target,Physics.gravity);
            Assert.AreEqual(3,top);
            var wristOnly=InHandOperatorRuntime.RelativeAngle(start,target*initialPalm,target);
            var rotation=InHandOperatorRuntime.RelativeAngle(start,initialPalm,Quaternion.Euler(-95,0,0));
            for(int k=0;k<12;k++)
            {
                Assert.False(progress.ObserveDie(wristOnly,90,top,true));
                Assert.False(progress.ObserveDie(rotation,90,0,true));
                Assert.False(progress.ObserveDie(rotation,90,top,false));
            }
            for(int k=0;k<8;k++) Assert.AreEqual(k==7,progress.ObserveDie(rotation,90,top,true));
        }

        [TestCase(0f)]
        [TestCase(.008f)]
        [TestCase(-.009f)]
        public void PadFitRejectsCommonTravelAsTwist(float angle)
        {
            var fit = new InHandOperatorRuntime.PadAxisFit();
            var shift = new Vector3(.0001f, .00015f, -.00012f);
            foreach (var lever in new[] { Vector3.up * .015f, Vector3.forward * .012f,
                                          Vector3.down * .008f })
                fit.Add(lever, shift + lever * angle);
            Assert.True(fit.TrySolve(out float turn, out Vector3 delta));
            Assert.AreEqual(angle, turn, 1e-7f);
            Assert.Less(Vector3.Distance(delta, shift), 1e-8f);
        }

        [Test] public void PadFitRequiresDistinctLeversAndTripod()
        {
            var fit = new InHandOperatorRuntime.PadAxisFit();
            fit.Add(Vector3.up * .02f, Vector3.zero);
            fit.Add(Vector3.down * .02f, Vector3.zero);
            Assert.False(fit.TrySolve(out _, out _));
            fit = default;
            for (int i = 0; i < 3; i++)
                fit.Add(Vector3.up * .02f, Vector3.up * (.0001f * i));
            Assert.False(fit.TrySolve(out _, out _));
        }

        [Test] public void ActiveTrainingNeedsRealDigitSets()
        {
            Assert.False(InHandOperatorRuntime.StableSupport(2,false));
            Assert.False(InHandOperatorRuntime.StableSupport(3,true));
            Assert.False(InHandOperatorRuntime.StableSupport(35,false));
            Assert.True(InHandOperatorRuntime.StableSupport(13,true));
            Assert.True(InHandOperatorRuntime.StableSupport(9,false));
        }

        [UnityTest] public IEnumerator DieLiveTripodRelativeMotion()
        {
            yield return OperatorInput(false);
        }

        [UnityTest] public IEnumerator PenLiveSupportAtFirstBand()
        {
            yield return OperatorInput(true);
        }

        [UnityTest] public IEnumerator ContinuousDieRoll() => OperatorInput(false,true);
        [UnityTest] public IEnumerator ContinuousPenWalk() => OperatorInput(true,true);

        IEnumerator OperatorInput(bool pen,bool rolling=false)
        {
            var op=Object.FindObjectOfType<InHandOperatorRuntime>(true);
            Assert.True(op.StartAction(pen?InHandOperatorRuntime.TrainingAction.PenRegrip:
                InHandOperatorRuntime.TrainingAction.DiceFlip));
            yield return new WaitForSeconds(1);
            rec=lab.GetComponent<HoiRecorder>();
            rec.Begin(System.IO.Path.GetFullPath("evidence/HOI/input-"+(pen?"Pen":"Die")+"-"+System.DateTime.UtcNow.ToString("HHmmss")),"SyntheticDesktop");
            int id=pen?12:11;
            var right=Side.Right;
            if(pen)
                yield return Reach(right,id,V(-95.23f,-39.93f,119.82f),
                    null,.03f,0,25,-25);
            else
                yield return Reach(right,id,V(-82.12f,-113.94f,94.08f),
                    null,
                    .032f,-6,20,5);
            rec.Capture("contact");
            Assert.True(Bound(id),"No physical support");
            Assert.True(lab.executor.TryGetBinding(id, out var acquired));
            var joint = acquired.Joint;
            Assert.True(joint != null);
            int observed = 0, broken = 0;
            var body = Item(id).GetComponent<Rigidbody>();
            using var meshStream = rolling && System.Environment.GetEnvironmentVariable("NL_EXPORT_SKIN") == "1"
                ? new System.IO.BinaryWriter(System.IO.File.Open(
                    System.IO.Path.Combine(rec.Folder, "right.skin-metres.bin"), System.IO.FileMode.CreateNew))
                : null;
            void ObserveSupport(PhysicalGraspLabDriver frame)
            {
                observed++;
                if (meshStream != null)
                {
                    meshStream.Write(frame.ManualStep);
                    if (frame.contactDriver.TryGetLatestAuthorizedPalm(FingerContactHand.Right,
                            out var key, out _, out _) && frame.ManualSampler(right)
                            .TryReadAcceptedSkin(key.Epoch, key.Revision, out var vertices))
                    {
                        meshStream.Write(vertices.Count);
                        for (int i = 0; i < vertices.Count; i++)
                        {
                            var v = vertices[i];
                            meshStream.Write(v.x); meshStream.Write(v.y); meshStream.Write(v.z);
                        }
                    }
                    else meshStream.Write(0);
                }
                if (!body.useGravity || body.isKinematic || frame.executor.ActiveBindingCount != 1 ||
                    !frame.executor.TryGetBinding(id, out var live) || !live.Valid ||
                    live.Joint == null || live.Joint != joint || live.OwnerHand != acquired.OwnerHand)
                    broken++;
            }
            if (rolling) lab.ManualStepCompleted += ObserveSupport;
            Assert.AreEqual(InHandOperatorRuntime.OperatorPhase.Holding,op.Phase);
            if(pen) Assert.True(op.FirstBandSeen,"No first band");
            yield return Travel(right,id,V(0,rolling && pen?85:20,0),rolling && pen?28:9,6);
            Assert.AreNotEqual(InHandOperatorRuntime.OperatorPhase.Achieved,op.Phase,"Whole hand motion must not score");
            if(rolling)
            {
                int stroke=0;
                int pulls=0;
                for(int j=0;j<1250 && op.Phase==InHandOperatorRuntime.OperatorPhase.Holding;j++)
                {
                    if(!pen)
                    {
                        // Once the pads run out of travel, unload each in
                        // turn. The tests issue the same M/N and ] commands.
                        int phase=(j+54)%260;
                        if(op.AccumulatedFlipDeg<90.5f)
                        {
                            if(j>=206 && phase<110) op.NudgePads(phase<55?1:-1,true);
                            else op.NudgePads(1);
                        }
                    }
                    else
                    {
                        if(stroke==0 && op.SupportChanged) stroke=1;
                        if(stroke==67 && (op.ActiveMask&4)!=0) stroke=1;
                        if(stroke==1 && pulls<2 && op.RelativeSlide>(pulls==0?.025f:.048f))
                        { stroke=2; pulls++; }
                        if(stroke>=2 && stroke<67) { op.NudgePads(-1,true); stroke++; }
                        else if(stroke==0 || (stroke==67 && (op.ActiveMask&4)==0)) op.NudgePads(1,true);
                        else if(op.RelativeSlide<.064f) op.NudgePads(1);
                        else if((op.ActiveMask&4)!=0) op.NudgePads(-1,true);
                        else if(op.CurrentGripM<.0302f && op.RelativeSlide<.066f) op.NudgePads(1);
                    }
                    yield return Tick;
                    if(j%16==0)
                    {
                        Sample(right,id);
                        Debug.Log($"PAD {id} frame {j} angle {op.AccumulatedFlipDeg:F1} face {op.PipShownOnTop} shift {op.RelativeSlide*1000:F1} projection {op.CurrentGripM*1000:F1} mask {op.ActiveMask} targets {op.TargetUpdates} {op.LastRefusal}");
                    }
                }
                for(int j=0;j<14;j++) yield return Tick;
                lab.ManualStepCompleted -= ObserveSupport;
                Debug.Log($"BIND21 {id} samples={observed} discontinuities={broken}");
                rec.Capture("result");
                Debug.Log($"FINAL21 {id} phase={op.Phase} flip={op.AccumulatedFlipDeg:F2} face={op.PipShownOnTop} palm={op.PalmTurn:F2} stable={op.StableSteps} shiftMm={op.RelativeSlide*1000:F2}");
                rec.End();
                Assert.AreEqual(InHandOperatorRuntime.OperatorPhase.Achieved,op.Phase,op.LastRefusal);
                Assert.Greater(observed, 0);
                Assert.Zero(broken, "Gravity, owner and the physical joint must remain continuous");
                yield break;
            }
            var initialAngle=op.AccumulatedFlipDeg;
            int before=op.TargetUpdates;
            for(int k=0;k<10;k++)
            {
                op.ApplyFinger(pen?1:0,.003f);
                if(!pen) op.ApplyFinger(1,-.002f);
                for(int j=0;j<6;j++) yield return Tick;
                Sample(right,id);
                Debug.Log($"INPUT training {id} step={k} angle={op.AccumulatedFlipDeg} axial={op.CurrentGripM*1000} first={op.FirstBandSeen} shifted={op.GripShiftM*1000} applied={op.TargetUpdates} {op.LastRefusal}");
                Assert.True(Bound(id));
            }
            rec.Capture("finger-adjustment");
            rec.End();
            Assert.Greater(op.TargetUpdates,before,"Finger motion must reach the constraint");
            if(!pen) Assert.Greater(Mathf.Abs(op.AccumulatedFlipDeg-initialAngle),.1f);
        }

        [UnityTest] public IEnumerator WrongSideTwoPadsOnSmallSphereDoNotBind()
        {
            Assert.True(lab.StartManualMode());
            yield return new WaitForSeconds(1);
            rec=lab.GetComponent<HoiRecorder>();
            rec.Begin(System.IO.Path.GetFullPath("evidence/HOI/input-WrongSide-"+System.DateTime.UtcNow.ToString("HHmmss")),"SyntheticDesktop");
            var pose=Digits(.99933f,.04593f,.01089f,1,.59937f,.54594f,.41850f,.00782f);
            // Render the actual diagnostic overlay for every observed fixed step in
            // this one profiling trial. This measures CPU draw submission, not display.
            var camera=lab.experimentCamera;
            var original=camera.targetTexture;
            var target=RenderTexture.GetTemporary(640,400,16);
            var previous=RenderTexture.active;
            void Draw(PhysicalGraspLabDriver source) { camera.Render(); }
            rec.Overlay=true;
            camera.targetTexture=target;
            lab.ManualStepCompleted+=Draw;
            try
            {
                yield return Reach(Side.Left,404,V(90.17f,-60.82f,131.97f),pose);
            }
            finally
            {
                lab.ManualStepCompleted-=Draw;
                rec.Overlay=false;
                camera.targetTexture=original;
                RenderTexture.active=previous;
                RenderTexture.ReleaseTemporary(target);
            }
            Assert.True(lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,404,out var obs));
            float dot=Vector3.Dot(obs.Sample(0).Surface.SurfaceNormalWorld,obs.Sample(1).Surface.SurfaceNormalWorld);
            Debug.Log("INPUT 404 same hemisphere dot="+dot);
            rec.Capture("same-side");
            Assert.Greater(dot,0);
            Assert.GreaterOrEqual(obs.MinimumSkinDistanceM,-.002f);
            for(int k=0;k<2;k++) Assert.LessOrEqual(obs.DistanceM((FingerContactFinger)k),.001f);
            Assert.Zero(obs.SupportMask);
            Assert.False(Bound(404));
            // Move the same fingertips into the surface along the sampled normal.
            // The point must remain visible, but can never authorize a binding.
            var w=Wrist(Side.Left);
            var origin=w.position;
            var q=w.rotation;
            var normal=obs.Sample(0).Surface.SurfaceNormalWorld.normalized;
            Debug.Log("INPUT deep normal "+normal.ToString("F3"));
            for(int step=1;step<=14;step++)
            {
                Aim(Side.Left,origin-normal*(step*.001f),q);
                for(int n=0;n<4;n++)
                {
                    yield return Tick;
                    Assert.False(Bound(404));
                }
            }
            for(int n=0;n<14;n++) yield return Tick;
            Sample(Side.Left,404);
            Assert.True(lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,404,out obs));
            // Desktop depenetration limits actual motion to a 0.35 mm overlap.
            // Keep that guard active, and test the raw ingress threshold separately.
            Assert.GreaterOrEqual(obs.MinimumSkinDistanceM,-.00036f);
            Assert.Less(obs.MinimumSkinDistanceM,0);
            Assert.Zero(obs.SupportMask);
            rec.Capture("deep-command-limited");
            rec.End();
        }

        [Test] public void InvalidAndDeepSkinNeverAuthorizeSupport()
        {
            Assert.AreEqual("skin_penetration_over_2mm",ContactGraspLabDriver.ManualSkinRefusal(true,-.00201f));
            Assert.AreEqual("",ContactGraspLabDriver.ManualSkinRefusal(true,-.002f));
            foreach(float v in new[]{float.PositiveInfinity,float.NegativeInfinity,float.NaN})
                Assert.AreEqual("invalid_skin_sample",ContactGraspLabDriver.ManualSkinRefusal(true,v));
            Assert.AreEqual("invalid_skin_sample",ContactGraspLabDriver.ManualSkinRefusal(false,0));
        }

        [UnityTest] public IEnumerator CarryByTwoHandles()
        {
            yield return Begin(BilateralTaskId.CarryTray);
            yield return Reach(Side.Left,610,V(195,-66.56f,139.38f),Narrow());
            Assert.False(menu.HasScored);
            yield return Reach(Side.Right,610,V(-195,-66.56f,139.38f),Narrow());
            rec.Capture("paired");
            Assert.True(Bound(610) && menu.TwoSupports);
            lab.contactDriver.ManualIntent[1]=false;
            for(int k=0;k<8;k++) yield return Tick;
            Assert.False(menu.TwoSupports || menu.HasScored);
            lab.contactDriver.ManualIntent[1]=true;
            for(int k=0;k<12;k++) yield return Tick;
            Assert.True(menu.TwoSupports);
            var l=Wrist(Side.Left);
            var r=Wrist(Side.Right);
            var a=l.position;
            var b=r.position;
            var q=l.rotation;
            var u=r.rotation;
            for(int j=1;j<=46;j++)
            {
                var shift=V(0,Mathf.Min(j*2,21),Mathf.Max(0,j-8)*3);
                Aim(Side.Left,a+shift,q);
                Aim(Side.Right,b+shift+V(0,2*Mathf.Sin(j*.1f),0),u);
                for(int n=0;n<5;n++) yield return Tick;
                if(j%8==0 || !Bound(610)) { Sample(Side.Left,610); Sample(Side.Right,610); }
                Assert.True(Bound(610),"Tray step "+j);
            }
            yield return new WaitForSeconds(.6f);
            rec.Capture("arrived");
            rec.End();
            Assert.True(menu.HasScored,menu.Status);
        }

        IEnumerator Stabilise(int id)
        {
            var grip=Digits(.742f,.42f,.871f,.25f,.55f,.468f,.659f,0,.6888f,.4936f,.346f,.187f);
            for(int i=0;i<12;i++) if(i%4!=3) grip[i]=Mathf.Max(0,grip[i]-.045f);
            yield return Reach(Side.Left,id,V(64.6f,-96.66f,103.84f),grip,0,28);
            for(int k=0;k<20&&!Bound(id);k++)
            {
                lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,id,out var obs);
                for(int j=0;j<3;j++)
                {
                    float gap=obs.DistanceM((FingerContactFinger)j);
                    for(int m=0;m<3;m++) grip[4*j+m]=Mathf.Clamp01(grip[4*j+m]+(gap>.00065f?.005f:gap<-.0001f?-.002f:0));
                }
                Pose(Side.Left,grip);
                yield return new WaitForSeconds(.16f);
            }
            Sample(Side.Left,id);
            foreach(var prop in lab.ManualTargets) Sample(Side.Left,prop.objectId);
            Assert.True(Bound(id),menu.Status);
        }

        [UnityTest] public IEnumerator ControlledVolumeCycles() => Cycles(true);
        [UnityTest] public IEnumerator BilateralCycles() => Cycles(false);
        IEnumerator Cycles(bool practice)
        {
            yield return Begin(BilateralTaskId.CutPotato,practice);
            yield return Reach(Side.Right,605,V(-133,-45.56f,139.38f),Narrow());
            rec.Capture("acquired");
            Assert.True(Bound(605));
            yield return Travel(Side.Right,605,V(0,93,0),22);
            yield return Travel(Side.Right,605,Item(603).position+V(19,65,0)-Item(605).position,49,4);
            if(!practice) yield return Stabilise(613);
            for(int k=1;k<=3;k++)
            {
                // The workpiece is solid now. Stop at measured surface contact;
                // pushing another 60 mm would wrench the tool out of the grip.
                var separation=Item(605).position.y-Item(603).position.y;
                yield return Travel(Side.Right,605,Vector3.up*(.0475f-separation),18);
                yield return new WaitForSeconds(.2f);
                if(!practice) { Sample(Side.Left,613); Sample(Side.Right,605); rec.Capture("stroke-"+k); }
                Assert.That(menu.Status,Does.StartWith(k+" /"));
                Assert.True(Bound(605));
                if(k!=3) yield return Travel(Side.Right,605,V(0,18,0),18);
            }
            rec.Capture("cycles");
            rec.End();
            Assert.True(menu.HasScored);
        }

        [UnityTest, Timeout(900000)] public IEnumerator TwistInHandAndLift()
        {
            yield return Begin(BilateralTaskId.UnscrewLid);
            var twist=Digits(.77237f,.58646f,.78194f,.07837f,.62072f,.6485f,.63192f,0,.6888f,.4936f,.346f,.187f);
            // Reverse the same reachable arc (-8 to -30) for a counterclockwise turn.
            // Reset above the lid. Keep the actual contact, IK and lift gates intact.
            const float startYaw=-8, arc=22;
            yield return Reach(Side.Right,607,V(-79,-85.85f,107.4f),twist,0,startYaw-arc);
            var approach=Wrist(Side.Right).position;
            var attitude=Wrist(Side.Right).rotation;
            yield return Stabilise(612);
            var lid=Item(607);
            // Set the grip heading while still above the rim. An open-hand
            // diagonal approach from the other side clips the jar.
            var reach=approach-lid.position;
            for(int j=1;j<=10;j++)
            {
                var heading=Quaternion.AngleAxis(j*arc/10f,Vector3.up);
                Aim(Side.Right,lid.position+heading*reach,heading*attitude);
                for(int k=0;k<7;k++) yield return Tick;
            }
            approach=lid.position+Quaternion.AngleAxis(arc,Vector3.up)*reach;
            attitude=Quaternion.AngleAxis(arc,Vector3.up)*attitude;
            // With a constrained cap, approach the two lateral faces instead
            // of relying on a loose lid to settle into the index pad.
            var seatOffset=Quaternion.AngleAxis(startYaw,Vector3.up)*V(-79,-69.15f,107.8f);
            var seated=lid.position-seatOffset;
            for(int j=1;j<=10;j++)
            {
                Aim(Side.Right,Vector3.Lerp(approach,seated,j*.1f),attitude);
                for(int k=0;k<4;k++) yield return Tick;
            }
            for(int n=0;n<12;n++) yield return Tick;
            Sample(Side.Right,607);
            rec.Capture("seated");
            Assert.True(Bound(612)&&Bound(607));
            var w=Wrist(Side.Right);
            var initial=w.rotation;
            var delta=lid.position-w.position;
            yield return Travel(Side.Right,607,V(0,.8f,0),2,8);
            for(int cycle=0;cycle<65 && menu.Turns<3;cycle++)
            {
                // Stay in the current grasp frame while steering the centre
                // gradually back over the jar. Never teleport the free body.
                var center=lid.position;
                var drift=Vector3.ProjectOnPlane(Item(606).position-center,Vector3.up);
                var steer=Vector3.ClampMagnitude(drift*.5f,.0008f);
                delta=lid.position-w.position;
                var baseline=menu.Turns;
                for(int j=1;j<=10;j++)
                {
                    var turn=Quaternion.AngleAxis(-j*arc/10f,Vector3.up);
                    Aim(Side.Right,center+steer*(j*.1f)-turn*delta,turn*initial);
                    for(int n=0;n<7;n++) yield return Tick;
                    if(!Bound(607)||!Bound(612)) { Sample(Side.Left,612); Sample(Side.Right,607); }
                    Assert.True(Bound(612)&&Bound(607),"lost during turn "+cycle+" step "+j);
                }
                for(int n=0;n<6;n++) yield return Tick;
                Sample(Side.Right,607);
                if(cycle>=1) Assert.Greater(menu.Turns,baseline+.001f,"No physical rotation in this grip");
                if(menu.Turns>=3) break;
                lab.contactDriver.ManualIntent[1]=false;
                for(int n=0;n<5;n++) yield return Tick;
                Assert.False(Bound(607));
                var raised=lid.position+V(0,12,0);
                for(int j=10;j>=0;j--)
                {
                    var reset=Quaternion.AngleAxis(-j*arc/10f,Vector3.up);
                    Aim(Side.Right,raised-reset*delta,reset*initial);
                    for(int n=0;n<(j==10||j==0?21:6);n++) yield return Tick;
                }
                lab.contactDriver.ManualIntent[1]=true;
                var aim=lid.position-seatOffset;
                for(int k=1;k<=6;k++)
                {
                    Aim(Side.Right,aim+V(0,(6-k)*2,0),initial);
                    for(int n=0;n<4;n++) yield return Tick;
                }
                for(int n=0;n<14;n++) yield return Tick;
                if(!Bound(607)) Sample(Side.Right,607);
                Assert.True(Bound(607),"failed to regrip "+cycle);
                // Leave axial headroom for the wobble of the loaded cap.
                yield return Travel(Side.Right,607,V(0,.8f,0),2,7);
            }
            Assert.GreaterOrEqual(menu.Turns,3);
            Assert.False(menu.HasScored);
            rec.Capture("unlocked");
            // Lift vertically from the actual unlocked wrist pose. Unwinding
            // here moves the raised elbow beyond its reachable workspace.
            var unlockedPosition=w.position;
            var unlockedRotation=w.rotation;
            for(int j=1;j<=24;j++)
            {
                Aim(Side.Right,unlockedPosition+V(0,2*j,0),unlockedRotation);
                for(int n=0;n<7;n++) yield return Tick;
                Assert.True(Bound(612)&&Bound(607));
            }
            for(int n=0;n<28;n++) yield return Tick;
            Sample(Side.Right,607);
            rec.Capture("removed");
            rec.End();
            Assert.True(menu.HasScored);
        }

        [UnityTest] public IEnumerator InsertCapByBothWrists()=>FitCap(false);
        [UnityTest] public IEnumerator ReleaseAfterInsertion()=>FitCap(true);
        [UnityTest] public IEnumerator SeatBeforeRelease()=>FitCap(true,true);
        IEnumerator FitCap(bool release,bool lower=false)
        {
            yield return Begin(BilateralTaskId.CapPen);
            var pen=Item(608);
            var cap=Item(609);
            var left=Digits(1,.17971f,.16168f,.86448f,.55512f,.48397f,.42481f,.14851f);
            var right=Digits(.83076f,0,.33375f,1,.39966f,.56468f,.49555f,.38557f);
            yield return Reach(Side.Left,609,V(97.05f,-50.06f,127.57f),left,.029f,0,20,25);
            yield return Reach(Side.Right,608,V(-81.61f,-101.3f,144.32f),right);
            rec.Capture("attempt");
            Assert.True(Bound(608)&&Bound(609));
            yield return Travel(Side.Right,608,V(0,96,0),24);
            yield return Travel(Side.Left,609,V(0,12,0),6,8);
            yield return Travel(Side.Left,609,V(110,0,0),37);
            yield return Travel(Side.Right,608,cap.position+V(0,135,0)-pen.position,40);
            yield return new WaitForSeconds(2);
            Assert.False(menu.HasScored);
            Sample(Side.Left,608);
            Assert.True(lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,608,out var shaft));
            Assert.True(BilateralTaskSuite.ShaftClear(shaft.MinimumSkinDistanceM),"Pen intersects the other hand");
            rec.Capture("aligned");
            Vector3 center=cap.position+V(0,95,0);
            yield return Travel(Side.Right,608,center+V(0,6,0)-pen.position,24,7);
            yield return Travel(Side.Right,608,center-V(0,26,0)-pen.position,64,2);
            Sample(Side.Left,608);
            Assert.True(lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,608,out shaft));
            Assert.True(BilateralTaskSuite.ShaftClear(shaft.MinimumSkinDistanceM));
            rec.Capture("seated");
            Assert.True(menu.HasScored);
            if(!release){rec.End();yield break;}
            if(lower)
            {
                // Bring the pen tip close to the bottom before releasing the load.
                // Route the wrist through the original contact and IK path.
                yield return Travel(Side.Right,608,cap.position+V(0,47,0)-pen.position,50,3);
                for(int n=0;n<12;n++)yield return Tick;
                Assert.True(Bound(608)&&Bound(609));
                rec.Capture("bottom");
            }
            bool stillHeld=false;
            string lostFit=null;
            // A latched insertion event is not evidence that the parts stay
            // together on release. Measure the endpoints after removing each grip.
            for(int h=1;h>=0;h--){
                lab.contactDriver.ManualIntent[h]=false;
                var releaseSide=h==1?Side.Right:Side.Left;
                Assert.True(lab.TrySetManualGripPose(releaseSide,h==1?608:609,null));
                for(int n=0;n<30;n++)yield return Tick;
                Assert.False(Bound(h==1?608:609));
                if(h==1) stillHeld=Bound(609);
                float Height(int id)=>lab.ManualTargets.Single(t=>t.objectId==id).cylinderHeightM;
                var tip=cap.InverseTransformDirection(pen.position-pen.up*(Height(608)*.5f)-cap.position);
                var offset=new Vector2(tip.x,tip.z).magnitude;
                float depth=Height(609)*.5f-tip.y;
                Debug.Log($"CAP21 released={releaseSide} lateral={offset*1000:F3} depth={depth*1000:F3} tilt={Vector3.Angle(cap.up,pen.up):F2} latched={menu.HasScored} retained={menu.CapRetained}");
                rec.Capture(h==1?"release-pen":"release-both");
                float clearance=lab.ManualTargets.Single(t=>t.objectId==609).cylinderRadiusM-
                    lab.ManualTargets.Single(t=>t.objectId==608).cylinderRadiusM-.001f;
                // Finish both releases and save the second observation even
                // if the first has already failed.
                if(!(menu.CapRetained && offset<=clearance && depth>=.024f))
                    lostFit+=$"{releaseSide}: {menu.Status} gap={clearance-offset} depth={depth}\n";
            }
            rec.End();
            Assert.False(menu.HasAnyBinding);
            Assert.True(stillHeld,"Support lost when releasing pen");
            Assert.IsNull(lostFit,lostFit);
        }
    }
}
#endif
