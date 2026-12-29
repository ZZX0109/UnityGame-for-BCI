#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.UpperLimb;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor.SceneManagement;
using UnityEngine.TestTools;
using NUnit.Framework;

namespace Neuralife.VirtualHand.PlayTests
{
    public class HoiAdlInputTests
    {
        // Offline reachability survey for synthetic inputs. No target or scoring access.
        [UnityTest, Explicit("Local calibration only")]
        public IEnumerator SurveyReachablePads()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var lab=Object.FindObjectOfType<PhysicalGraspLabDriver>();
            Assert.True(lab.StartManualMode());
            yield return new WaitForSeconds(1);
            using(var stream=new System.IO.BinaryWriter(System.IO.File.Create("Temp/hoi-pads.bin")))
            {
                float[] goal={.957f,.188f,.171f,.908f,.474f,.339f,.283f,.213f,0,0,0,.5f,0,0,0,.5f,0,0,0,.5f};
                float[] cup={.742f,.42f,.871f,.25f,.55f,.468f,.659f,0,.6888f,.4936f,.346f,.187f,0,0,0,.5f,0,0,0,.5f};
                var random=new System.Random(572);
                for(int n=0;n<54;n++)
                {
                    var controls=(float[])(n%5==4?cup:goal).Clone();
                    if(n>0 && n!=4)
                        for(int j=0;j<8;j++) controls[j]=Mathf.Clamp01(controls[j]+(float)(random.NextDouble()-.5)*.46f);
                    foreach(var side in new[]{SeatedHandSide.Right,SeatedHandSide.Left})
                        Assert.True(lab.ManualArms.TrySetHandControls(side,controls));
                    yield return new WaitForSeconds(.28f);
                    foreach(var side in new[]{SeatedHandSide.Right,SeatedHandSide.Left})
                    {
                        var w=lab.ManualWrist(side);
                        var sampler=lab.ManualSampler(side);
                        Assert.True(sampler.TryReadBakedSkin(out var v,out var d));
                        stream.Write(v.Count);
                        foreach(float val in controls) stream.Write(val);
                        var q=w.rotation;
                        foreach(float val in new[]{w.position.x,w.position.y,w.position.z,q.x,q.y,q.z,q.w}) stream.Write(val);
                        for(int j=0;j<v.Count;j++)
                        {
                            var a=v[j]-w.position;
                            stream.Write((float)d[j]);stream.Write(a.x);stream.Write(a.y);stream.Write(a.z);
                        }
                    }
                }
            }
        }

        // Closed-loop software input, never a device success or an object pose writer.
        [UnityTest] public IEnumerator PourWithWristAndFingerInput()=>Pour(true);
        [UnityTest] public IEnumerator SimultaneousCupAndJug()=>Pour(false);
        [UnityTest] public IEnumerator FormalPourTraceOnly()=>Pour(false,traceOnly:true);
        [UnityTest] public IEnumerator PourCrossingOtherHand()=>Pour(false,true);
        [UnityTest] public IEnumerator ExcessiveTiltCannotScore()=>Pour(false,excess:true);
        [UnityTest] public IEnumerator HoldingHandOverMouthBlocksPour()=>Pour(false,obstructed:true);
        [UnityTest] public IEnumerator HigherStreamStillHitsHand()=>Pour(false,obstructed:true,mouthHeightMm:12);
        [UnityTest] public IEnumerator JugBottomAgainstKnucklesStopsBeforeFlow()=>Pour(false,obstructed:true,mouthHeightMm:-15);
        [UnityTest] public IEnumerator AssessmentPourManual()=>Pour(false,lane:TestLane.Unassisted);
        [UnityTest] public IEnumerator AssessmentPourCued()=>Pour(false,lane:TestLane.Highlight);

        internal IEnumerator RecordFormalPour(System.Action<string> saved) =>
            Pour(false,traceOnly:true,saveForReplay:saved);

        IEnumerator Pour(bool practice,bool crossing=false,bool excess=false,bool obstructed=false,int mouthHeightMm=0,bool traceOnly=false,TestLane? lane=null,System.Action<string> saveForReplay=null)
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var lab=Object.FindObjectOfType<PhysicalGraspLabDriver>();
            var menu=Object.FindObjectOfType<BilateralTaskMenu>();
            FunctionalAssessment assessment=null;
            if(lane.HasValue)
            {
                assessment=lab.GetComponent<FunctionalAssessment>()??lab.gameObject.AddComponent<FunctionalAssessment>();
                Assert.True(assessment.StartAttempt(FunctionTask.Pour,lane.Value,0));
            }
            else Assert.True(menu.BeginClassicTask(BilateralTaskId.PourMilk,practice:practice));
            yield return new WaitForSeconds(1.2f);
            Assert.True(lab.ManualContactReady);
            var rec=lab.GetComponent<HoiRecorder>();
            rec.TraceOnly=traceOnly;
            rec.Begin(System.IO.Path.GetFullPath("evidence/HOI/pour-"+System.DateTime.UtcNow.ToString("HHmmss")),"SyntheticDesktop");
            const SeatedHandSide side=SeatedHandSide.Right;
            var wrist=lab.ManualWrist(side);
            var jug=lab.ManualTargets.Single(x=>x.objectId==602).transform;
            var cup=lab.ManualTargets.Single(x=>x.objectId==601).transform;
            if(assessment) assessment.PreviewRay(new Ray(cup.position+new Vector3(.036f,.32f,0),Vector3.down));
            // The left hand brings the cup within comfortable reach before
            // the right hand lifts the jug. Both travel through the arm IK.
            const SeatedHandSide helper=SeatedHandSide.Left;
            var rest=lab.ManualArms.leftTarget;
            var hand=lab.ManualWrist(helper);
            lab.contactDriver.ManualIntent[0]=true;
            var controls=new float[20];
            yield return HoiDeskPlayTests.ApproachCup(lab,rec,controls);
            Assert.True(lab.executor.TryGetBinding(601,out var held) && held.Valid,"No left cup binding");
            var cupStart=cup.position;
            var handStart=hand.rotation;
            var grip=Quaternion.Inverse(handStart)*(cupStart-hand.position);
            for(int k=1;k<=41;k++)
            {
                float progress=Mathf.Clamp01((k-6)/30f);
                float rise=Mathf.Min(.026f,Mathf.Min(k*.0045f,.014f+(41-k)*.0024f));
                var q=Quaternion.Euler(0,26*progress,14*progress)*handStart;
                var pos=cupStart+new Vector3(.13f*progress,rise,-.03f*progress)-q*grip;
                bool ok=lab.ManualArms.TrySetWristTargetWorld(helper,pos,q,
                    UpperLimbInputProvenance.KinematicInference,"physical_grasp_lab_desktop",out var res);
                if(!ok) Debug.Log("HOI left IK "+JsonUtility.ToJson(res));
                yield return new WaitForSeconds(.10f);
                if(!ok || !menu.HasAnyBinding)
                {
                    rec.Capture("cup-stop");
                    Assert.Fail("Left transfer stopped at "+k);
                }
            }
            yield return new WaitForSeconds(.45f);
            rec.Capture("cup-arrived");
            Assert.True(lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,601,out var arrival));
            Assert.GreaterOrEqual(arrival.MinimumSkinDistanceM,-.00035f,"Sustained rim intrusion after settling");
            if(practice)
            {
                for(int k=0;k<20;k++) controls[k]=k%4==3?.5f:0;
                lab.ManualArms.TrySetHandControls(helper,controls);
                yield return new WaitForSeconds(.4f);
                lab.contactDriver.ManualIntent[0]=false;
                Assert.False(menu.HasAnyBinding);
                // Clear the rim before returning. The straight path to rest can
                // stop with the left hand still inside the jug's approach.
                var away=lab.ManualArms.leftTarget;
                away.shoulderAbductionDeg+=20;
                away.wristFlexionDeg-=12;
                Assert.True(lab.ManualArms.TrySetJointAngles(helper,away,out _,out _));
                yield return new WaitForSeconds(.75f);
                // Park laterally as well. In the neutral pose the extended
                // digits can reach the jug during the final practice hold.
                rest.shoulderAbductionDeg=20;
                Assert.True(lab.ManualArms.TrySetJointAngles(helper,rest,out _,out _));
                yield return new WaitForSeconds(1.2f);
                Assert.True(lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,601,out var release));
                Assert.Greater(release.MinimumSkinDistanceM,0,"Left hand did not clear the cup");
            }
            Debug.Log("HOI cup moved "+((cup.position-cupStart)*1000).ToString("F1")+" mm, tilt "+Vector3.Angle(cup.up,Vector3.up));
            var offset=new Vector3(.076106f,.104639f,.093561f);
            var command=new float[20];
            for(int i=3;i<20;i+=4) command[i]=.5f;
            lab.ManualArms.TrySetHandControls(side,command);
            lab.contactDriver.ManualIntent[1]=true;
            yield return new WaitForSeconds(.3f);
            foreach(var axis in new[]{Vector3.right,Vector3.up,Vector3.forward,Vector3.up,Vector3.right})
                for(int i=0;i<16;i++)
                {
                    float remaining=Vector3.Dot(jug.position-Vector3.up*.011f-wrist.position-wrist.rotation*offset,axis);
                    if(Mathf.Abs(remaining)<.00025f) break;
                    if(!lab.TryNudgeManualWrist(side,axis*Mathf.Clamp(remaining,-.02f,.02f))) break;
                    yield return new WaitForSeconds(.30f);
                }
            Debug.Log("HOI jug wrist residual mm "+((jug.position-Vector3.up*.011f-wrist.position-wrist.rotation*offset)*1000).ToString("F2"));
            float[] goal={.742f,.42f,.871f,.25f,.55f,.468f,.659f,0,.6888f,.4936f,.346f,.187f,0,0,0,.5f};
            for(int i=0;i<16;i++) command[i]=Mathf.Clamp01(goal[i]-(i%4==3?0:.045f));
            for(int k=0;k<26&&!lab.executor.TryGetBinding(602,out _);k++)
            {
                lab.ManualArms.TrySetHandControls(side,command);
                yield return new WaitForSeconds(.2f);
                lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Right,602,out var contact);
                var gaps=Enumerable.Range(0,5).Select(j=>contact.DistanceM((FingerContactFinger)j)*1000).ToArray();
                Debug.Log("HOI jug "+string.Join(" ",gaps.Select(x=>x.ToString("F2")))+" "+contact.SupportMask+" "+contact.RejectionReason);
                for(int j=0;j<3;j++) for(int n=0;n<3;n++)
                    command[j*4+n]=Mathf.Clamp01(command[j*4+n]+(gaps[j]>.65f?.005f:gaps[j]<-.1f?-.002f:0));
            }
            rec.Capture("grasp");
            Assert.True(lab.executor.TryGetBinding(602,out var bind)&&bind.Valid,"No jug binding");
            Assert.False(menu.HasScored);
            var initial=wrist.rotation;
            Vector3 local=Quaternion.Inverse(initial)*(jug.position-wrist.position);
            Quaternion rel=Quaternion.Inverse(initial)*jug.rotation;
            void AdjustGrip()
            {
                if(!lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Right,602,out var contact)) return;
                for(int j=0;j<3;j++)
                {
                    float gap=contact.DistanceM((FingerContactFinger)j)*1000;
                    float adjustment=gap>1.25f ? .003f : gap<-.3f ? -.0025f : 0;
                    for(int n=0;n<3;n++)
                        command[4*j+n]=Mathf.Clamp01(command[4*j+n]+adjustment);
                }
                lab.ManualArms.TrySetHandControls(side,command);
            }
            int blockedSteps=0;
            IEnumerator Move(Vector3 destination,Quaternion target,int steps,int ticks=6,bool checkPath=false)
            {
                var start=wrist.position+wrist.rotation*local;
                var orient=wrist.rotation*rel;
                for(int i=1;i<=steps;i++)
                {
                    float progress=i/(float)steps;
                    var desired=Quaternion.Slerp(orient,target,progress);
                    var rotation=desired*Quaternion.Inverse(rel);
                    var position=Vector3.Lerp(start,destination,progress)-rotation*local;
                    bool accepted=lab.ManualArms.TrySetWristTargetWorld(side,position,rotation,
                        UpperLimbInputProvenance.KinematicInference,"physical_grasp_lab_desktop",out var ik);
                    if(!accepted) Debug.Log("HOI IK "+JsonUtility.ToJson(ik)+" "+lab.ManualArms.LastAdmissionError);
                    AdjustGrip();
                    for(int k=0;k<ticks;k++)
                    {
                        yield return new WaitForFixedUpdate();
                        if(lab.ManualArms.CarryLimited) blockedSteps++;
                        if(!practice && !crossing && !excess && !obstructed)
                        {
                            // 0.15 mm carry budget plus 10 microns for sampling precision.
                            Assert.True(lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Right,602,out var own));
                            Assert.GreaterOrEqual(own.MinimumSkinDistanceM,-.00016f,"Grip entered the jug wall");
                            Assert.True(lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,601,out var cupGap));
                            Assert.GreaterOrEqual(cupGap.MinimumSkinDistanceM,-.00016f,"Support entered the cup wall");
                        }
                        if(!checkPath && !crossing) continue;
                        Assert.True(lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,602,out var clearance));
                        Assert.GreaterOrEqual(clearance.MinimumSkinDistanceM,0,"Jug swept through the supporting hand");
                    }
                    if(i%5==0 || !accepted || !menu.HasAnyBinding)
                        Debug.Log($"HOI pour {i}/{steps} accepted={accepted} tilt={Vector3.Angle(jug.up,Vector3.up):F1} err={1000*Vector3.Distance(jug.position,destination):F1} mm {lab.ManualArms.LastAdmissionError}");
                    if(!accepted){rec.Capture("unreachable");Assert.Fail("Wrist command refused "+lab.ManualArms.LastAdmissionError);}
                    if(!menu.HasAnyBinding){rec.Capture("lost");Assert.Fail("Support lost in transfer at step "+i);}
                    // A stopped carry must not keep accumulating impossible
                    // IK commands beyond the obstruction.
                    if(crossing && blockedSteps>=12) yield break;
                }
            }
            yield return Move(jug.position+Vector3.up*.106f,Quaternion.identity,22);
            rec.Capture("lift");
            // With the left hand stabilising the cup, lift above its knuckles.
            // Roll around the jug's own axis to remain inside the wrist limits.
            // Keep the original low trajectory for the negative control.
            bool high=!practice && !crossing;
            var roll=Quaternion.Euler(0,high ? -12 : 0,0);
            // The vessels now track the applied wrist tilt more closely.
            // Keep the former 74-degree input as a distinct overpour control.
            bool steep=crossing || excess;
            int tiltSteps=steep ? 29 : 16;
            var goalRotation=Quaternion.Euler(0,-26,steep ? -74f : -59f)*roll;
            var approach=Quaternion.Euler(0,-26,-42)*roll;
            Vector3 Aim(Quaternion orientation)
            {
                var centre=cup.position+Vector3.right*.011f+Vector3.up*(high ? .197f : .137f)-orientation*Vector3.up*.0375f;
                if(crossing) return centre;
                var lip=Vector3.ProjectOnPlane(Vector3.down,orientation*Vector3.up).normalized*.045f;
                centre+=Vector3.ProjectOnPlane(cup.up*.05f-lip,Vector3.up);
                if(!practice) centre+=Vector3.back*.015f;
                return centre;
            }
            var aim=Aim(goalRotation);
            // Approach from the open side first, then move over the cup.
            // Preserve the low crossing and the obscured mouth controls.
            // Use the same horizontal offset to distinguish a blocked stream
            // from the jug bottom itself meeting the supporting knuckles.
            if(obstructed) aim+=Vector3.left*.020f+Vector3.forward*.015f+Vector3.up*(mouthHeightMm*.001f);
            if(high && !excess)
            {
                yield return Move(Aim(Quaternion.Euler(0,-26,-74f)*roll),approach,50,checkPath:true);
                yield return Move(aim,approach,12,checkPath:true);
            }
            else yield return Move(aim,approach,50);
            Assert.False(menu.HasScored);
            if(!crossing || blockedSteps==0)
                yield return Move(aim,goalRotation,tiltSteps);
            for(int k=0;k<20 && menu.ReceivedL==0;k++) yield return new WaitForFixedUpdate();
            if(obstructed)
            {
                bool lowMouth=mouthHeightMm<0;
                rec.Capture(lowMouth?"knuckles":"occluded");
                if(lowMouth)
                {
                    Assert.True(lab.ManualArms.CarryLimited,menu.Status);
                    Assert.Less(Vector3.Angle(jug.up,Vector3.up),55);
                    Assert.False(menu.StreamBlocked);
                }
                else Assert.True(menu.StreamBlocked,menu.Status);
                Assert.True(lab.executor.TryGetBinding(601,out var left) && left.Valid);
                Assert.True(lab.executor.TryGetBinding(602,out var right) && right.Valid);
                Assert.False(menu.ShowingMilk);
                Assert.Zero(menu.ReceivedL);
                Assert.False(menu.HasScored);
                rec.End();
                yield break;
            }
            if(crossing)
            {
                rec.Capture("crossing");
                Assert.False(menu.ShowingMilk);
                Assert.True(lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,602,out var gap));
                Assert.GreaterOrEqual(gap.MinimumSkinDistanceM,0);
                Assert.GreaterOrEqual(blockedSteps,12,"The low approach never stopped at the supporting hand");
                Assert.True(lab.ManualArms.CarryLimited);
                // The old path reached pouring tilt by crossing the other hand.
                // Stop before flow, then retreat using the actual desktop control.
                Assert.Less(Vector3.Angle(jug.up,Vector3.up),55);
                Assert.Zero(menu.ReceivedL,menu.Status);
                Assert.False(menu.HasScored);
                Vector3 before=jug.position;
                Assert.True(lab.TryNudgeManualWrist(side,Vector3.right*.015f));
                for(int i=0;i<32;i++) yield return new WaitForFixedUpdate();
                Assert.False(lab.ManualArms.CarryLimited);
                Assert.Greater(jug.position.x-before.x,.010f);
                Assert.True(lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,602,out var after));
                Assert.Greater(after.MinimumSkinDistanceM,gap.MinimumSkinDistanceM);
                rec.Capture("retreat");
                Assert.True(lab.executor.TryGetBinding(601,out var heldCup) && heldCup.Valid);
                Assert.True(lab.executor.TryGetBinding(602,out var heldJug) && heldJug.Valid);
                Assert.Zero(menu.ReceivedL,menu.Status);
                Assert.False(menu.HasScored);
                rec.End();
                yield break;
            }
            Debug.Log("HOI start "+menu.Status+" tilt "+Vector3.Angle(jug.up,Vector3.up));
            Assert.Greater(menu.ReceivedL,0);
            Assert.False(menu.HasScored);
            if(!practice)
            {
                if(saveForReplay!=null)
                {
                    // Both hands remain loaded. Interrupt flow by wrist tilt,
                    // then resume and return upright before the explicit release.
                    var pause=Quaternion.Euler(0,-26,-50f)*roll;
                    yield return Move(aim,pause,4,3);
                    for(int n=0;n<6;n++) yield return new WaitForFixedUpdate();
                    Assert.True(menu.PausedMidway && !menu.ShowingMilk && !menu.HasScored,menu.Status);
                    yield return Move(aim,goalRotation,4,3);
                }
                for(int n=0;n<85&&menu.ReceivedL<.18f;n++) yield return new WaitForFixedUpdate();
                Debug.Log("Bilateral final "+menu.Status);
                rec.Capture("both");
                Assert.True(menu.ShowingMilk);
                Assert.False(menu.HasScored,menu.Status);
                yield return Move(aim,approach,tiltSteps);
                Assert.False(menu.ShowingMilk);
                if(excess)
                {
                    Assert.Greater(menu.ReceivedL,.300f,menu.Status);
                    Assert.False(menu.HasScored,menu.Status);
                    Assert.LessOrEqual(Vector3.Angle(jug.up,Vector3.up),45);
                    rec.End();
                    yield break;
                }
                Assert.True(menu.HasScored,menu.Status);
                if(assessment)
                {
                    Debug.Log($"06 pour {lane} {assessment.Folder} {menu.Status}");
                    Assert.True(assessment.Trial.Success,assessment.Trial.Result);
                    Assert.AreEqual(lane==TestLane.Highlight,assessment.Trial.HighlightShown);
                }
                Assert.True(lab.executor.TryGetBinding(601,out var cupGrip) && cupGrip.Valid);
                Assert.True(lab.executor.TryGetBinding(602,out var jugGrip) && jugGrip.Valid);
                Assert.LessOrEqual(Vector3.Angle(jug.up,Vector3.up),45);
                Assert.True(lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,601,out var steady));
                Assert.GreaterOrEqual(steady.MinimumSkinDistanceM,-.00035f,"Cup wall clipped the supporting hand");
                if(saveForReplay!=null)
                {
                    for(int n=0;n<8;n++) yield return new WaitForFixedUpdate();
                    lab.contactDriver.ManualIntent[0]=false;
                    lab.contactDriver.ManualIntent[1]=false;
                    for(int n=0;n<8;n++) yield return new WaitForFixedUpdate();
                    Assert.False(menu.HasAnyBinding);
                    rec.End();
                    saveForReplay(System.IO.Path.Combine(rec.Folder,"events.ndjson"));
                    yield break;
                }
                rec.End();
                yield break;
            }
            yield return Move(aim+Vector3.right*.044f,goalRotation,9,3);
            for(int k=0;k<12;k++) yield return new WaitForFixedUpdate();
            Debug.Log("HOI outside "+menu.Status);
            rec.Capture("outside");
            Assert.True(menu.PausedMidway && !menu.HasScored);
            float paused=menu.ReceivedL;
            for(int k=0;k<6;k++) yield return new WaitForFixedUpdate();
            Assert.AreEqual(paused,menu.ReceivedL);
            yield return Move(aim-Vector3.right*.014f,goalRotation,12,3);
            for(int k=0;k<90 && !menu.HasScored;k++) yield return new WaitForFixedUpdate();
            Debug.Log("HOI final "+menu.Status+" tilt "+Vector3.Angle(jug.up,Vector3.up));
            rec.Capture("pour");
            // Preserve the actual steady command after reaching the window.
            // A replay must not have to finish on the very last input step.
            for(int j=0;j<48;j++) yield return new WaitForFixedUpdate();
            Assert.True(lab.executor.TryGetBinding(602,out var last) && last.Valid);
            Assert.True(lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,602,out var clear));
            Assert.Greater(clear.MinimumSkinDistanceM,0,"Resting hand overlaps the jug");
            rec.Capture("settled");
            rec.End();
            Assert.True(menu.HasScored,"No forward hit or insufficient volume");
        }
    }
}
#endif
