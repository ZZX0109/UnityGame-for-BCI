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

        IEnumerator Begin(BilateralTaskId task)
        {
            Assert.True(menu.BeginTask(task));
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
            var g=string.Join(",",Enumerable.Range(0,3).Select(k=>(obs.DistanceM((FingerContactFinger)k)*1000).ToString("F2")));
            Debug.Log($"INPUT {id} {side} held={Bound(id)} pos={(obj.position*1000).ToString("F2")} angle={obj.eulerAngles.ToString("F1")} delta={((obj.position-w.position)*1000).ToString("F2")} mask={obs.SupportMask} gaps={g} min={obs.MinimumSkinDistanceM*1000:F2} {obs.RejectionReason} {menu.Status}");
        }

        IEnumerator Reach(Side side,int id,Vector3 delta,float[] controls,float above=.028f,float yaw=0)
        {
            var w=Wrist(side);
            var body=Item(id);
            lab.contactDriver.ManualIntent[side==Side.Left?0:1]=true;
            Pose(side,Digits());
            yield return new WaitForSeconds(.2f);
            var initial=w.rotation;
            var turn=Quaternion.AngleAxis(yaw,Vector3.up);
            var q=turn*initial;
            delta=turn*delta;
            var start=w.position;
            var goal=body.position-delta+Vector3.up*above;
            foreach(var dest in new[]{new Vector3(start.x,start.y,Mathf.Min(-.245f,goal.z)),goal})
            {
                int steps=Mathf.CeilToInt((dest-start).magnitude/.016f);
                for(int k=1;k<=steps;k++)
                {
                    Aim(side,Vector3.Lerp(start,dest,k/(float)steps),Quaternion.Slerp(initial,q,k/(float)steps));
                    for(int n=0;n<4;n++) yield return Tick;
                }
                start=dest;
                initial=q;
            }
            yield return new WaitForSeconds(.35f);
            Pose(side,controls);
            yield return new WaitForSeconds(.45f);
            Sample(side,id);
            for(int k=1;k<=10;k++)
            {
                Aim(side,goal-Vector3.up*(above*k/10),q);
                for(int n=0;n<3;n++) yield return Tick;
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

        [UnityTest] public IEnumerator WrongSideTwoPadsOnSmallSphereDoNotBind()
        {
            Assert.True(lab.StartManualMode());
            yield return new WaitForSeconds(1);
            rec=lab.GetComponent<HoiRecorder>();
            rec.Begin(System.IO.Path.GetFullPath("evidence/HOI/input-WrongSide-"+System.DateTime.UtcNow.ToString("HHmmss")),"SyntheticDesktop");
            var pose=Digits(.99933f,.04593f,.01089f,1,.59937f,.54594f,.41850f,.00782f);
            yield return Reach(Side.Left,404,V(90.17f,-60.82f,131.97f),pose);
            Assert.True(lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,404,out var obs));
            float dot=Vector3.Dot(obs.Sample(0).Surface.SurfaceNormalWorld,obs.Sample(1).Surface.SurfaceNormalWorld);
            Debug.Log("INPUT 404 same hemisphere dot="+dot);
            rec.Capture("same-side");
            rec.End();
            Assert.Greater(dot,0);
            Assert.GreaterOrEqual(obs.MinimumSkinDistanceM,-.002f);
            for(int k=0;k<2;k++) Assert.LessOrEqual(obs.DistanceM((FingerContactFinger)k),.001f);
            Assert.Zero(obs.SupportMask);
            Assert.False(Bound(404));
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

        [UnityTest] public IEnumerator ControlledVolumeCycles()
        {
            yield return Begin(BilateralTaskId.CutPotato);
            yield return Reach(Side.Right,605,V(-133,-45.56f,139.38f),Narrow());
            rec.Capture("acquired");
            Assert.True(Bound(605));
            yield return Travel(Side.Right,605,V(0,93,0),22);
            yield return Travel(Side.Right,605,Item(603).position+V(19,65,0)-Item(605).position,49,4);
            for(int k=1;k<=3;k++)
            {
                yield return Travel(Side.Right,605,V(0,-80,0),20);
                yield return new WaitForSeconds(.2f);
                Assert.That(menu.Status,Does.StartWith(k+" /"));
                if(k!=3) yield return Travel(Side.Right,605,V(0,80,0),20);
            }
            rec.Capture("cycles");
            rec.End();
            Assert.True(menu.HasScored);
        }

        [UnityTest] public IEnumerator TwistInHandAndLift()
        {
            yield return Begin(BilateralTaskId.UnscrewLid);
            var grip=Digits(.742f,.42f,.871f,.25f,.55f,.468f,.659f,0,.6888f,.4936f,.346f,.187f);
            var twist=Digits(.77237f,.58646f,.78194f,.07837f,.62072f,.6485f,.63192f,0,.6888f,.4936f,.346f,.187f);
            for(int i=0;i<12;i++) if(i%4!=3) grip[i]=Mathf.Max(0,grip[i]-.045f);
            yield return Reach(Side.Left,606,V(64.6f,-80.66f,103.84f),grip,0,28);
            for(int k=0;k<20&&!Bound(606);k++)
            {
                lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,606,out var obs);
                for(int j=0;j<3;j++)
                {
                    float gap=obs.DistanceM((FingerContactFinger)j);
                    for(int m=0;m<3;m++) grip[4*j+m]=Mathf.Clamp01(grip[4*j+m]+(gap>.00065f?.005f:gap<-.0001f?-.002f:0));
                }
                Pose(Side.Left,grip);
                yield return new WaitForSeconds(.16f);
            }
            Sample(Side.Left,606);
            var lid=Item(607);
            yield return Reach(Side.Right,607,V(-79,-67.85f,107.4f),twist,.018f,-30);
            rec.Capture("seated");
            Assert.True(Bound(606)&&Bound(607));
            var w=Wrist(Side.Right);
            var initial=w.rotation;
            var delta=lid.position-w.position;
            for(int cycle=0;cycle<50 && menu.Turns<3;cycle++)
            {
                var center=lid.position;
                for(int j=1;j<=10;j++)
                {
                    var turn=Quaternion.AngleAxis(j*3,Vector3.up);
                    Aim(Side.Right,center-turn*delta,turn*initial);
                    for(int n=0;n<4;n++) yield return Tick;
                    if(!Bound(607)||!Bound(606)) { Sample(Side.Left,606); Sample(Side.Right,607); }
                    Assert.True(Bound(606)&&Bound(607),"lost during turn "+cycle+" step "+j);
                }
                for(int n=0;n<6;n++) yield return Tick;
                Sample(Side.Right,607);
                if(menu.Turns>=3) break;
                lab.contactDriver.ManualIntent[1]=false;
                for(int n=0;n<5;n++) yield return Tick;
                Assert.False(Bound(607));
                for(int j=0;j<=12;j++)
                {
                    var reset=Quaternion.AngleAxis(Mathf.Clamp(11-j,0,10)*3,Vector3.up);
                    var rise=V(0,Mathf.Min(1,Mathf.Min(j,12-j))*17,0);
                    Aim(Side.Right,lid.position-reset*delta+rise,reset*initial);
                    for(int n=0;n<4;n++) yield return Tick;
                }
                lab.contactDriver.ManualIntent[1]=true;
                for(int n=0;n<12;n++) yield return Tick;
                if(!Bound(607)) Sample(Side.Right,607);
                Assert.True(Bound(607),"failed to regrip "+cycle);
            }
            Assert.GreaterOrEqual(menu.Turns,3);
            Assert.False(menu.HasScored);
            rec.Capture("unlocked");
            yield return Travel(Side.Right,607,V(0,48,0),20);
            rec.Capture("removed");
            rec.End();
            Assert.True(menu.HasScored);
        }

        [UnityTest] public IEnumerator InsertCapByBothWrists()
        {
            yield return Begin(BilateralTaskId.CapPen);
            var pen=Item(608);
            var cap=Item(609);
            var left=Digits(1,.17971f,.16168f,.86448f,.55512f,.48397f,.42481f,.14851f);
            var right=Digits(.83076f,0,.33375f,1,.39966f,.56468f,.49555f,.38557f);
            yield return Reach(Side.Left,609,V(86.44f,-65.2f,136.88f),left);
            yield return Reach(Side.Right,608,V(-81.61f,-101.3f,144.32f),right);
            rec.Capture("attempt");
            Assert.True(Bound(608)&&Bound(609));
            yield return Travel(Side.Right,608,V(0,96,0),24);
            yield return Travel(Side.Left,609,V(110,12,0),37);
            yield return Travel(Side.Right,608,cap.position+V(0,135,0)-pen.position,40);
            yield return new WaitForSeconds(2);
            Assert.False(menu.HasScored);
            rec.Capture("aligned");
            yield return Travel(Side.Right,608,cap.position+V(0,69,0)-pen.position,22);
            rec.Capture("seated");
            rec.End();
            Assert.True(menu.HasScored);
        }
    }
}
#endif
