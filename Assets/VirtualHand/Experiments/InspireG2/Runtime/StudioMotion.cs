using System;
using System.Linq;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.UpperLimb;
using Neuralife.Sdk;

namespace Neuralife.G2
{
    [Serializable] public class SignalRow
    {
        public string session,kind,channel,command,reason;
        public string[] channels;
        public int first,end,seq,epoch,fs;
        public float mu,score,ms;
        public float[] wave,spectrum;
    }
    [Serializable] public class AppliedIntent
    {
        public string sdk,result,command,route,axis,units,reason;
        public int seq,epoch;
        public double due,received,apply,feedback;
        public float[] actual,target,followers;
        public float gap;
        public Vector3 tcp,goal;
    }
    public sealed class StudioMotion : IDisposable
    {
        public readonly Mechanism model=Mechanism.Load();
        public readonly Setup setup=new Setup{diameter=.044f};
        public readonly ArmDrive drive;
        public readonly FK fk;
        public ArmState arm;
        public float[] q,goal;
        public string limit="";
        readonly BilateralUpperLimbController body;
        public readonly int route,axis,side;
        readonly LocalLab lab=new LocalLab();
        readonly string hand,id;
        readonly int epoch;
        Frame pending;
        bool received,disposed;
        int last,sign;
        double expiry;
        public AppliedIntent current;
        public static double Now=>System.Diagnostics.Stopwatch.GetTimestamp()/(double)System.Diagnostics.Stopwatch.Frequency;
        public Vector3 Tcp=>drive.chain.palm.position+drive.chain.palm.rotation*AdaptiveGrip.Center(setup);
        public StudioMotion(int route,int axis,int side,BilateralUpperLimbController body,string id,int epoch,StudioMotion previous=null)
        {
            this.body=body;this.id=id;this.epoch=epoch;this.route=route;this.axis=axis;this.side=side;
            hand=route==0&&side==0?"left":"right";
            setup.arm=route==2;drive=previous?.drive??new ArmDrive(setup);drive.chain.FK(drive.actual);
            setup.handGoal=Tcp;arm=new ArmState{actual=(float[])drive.actual.Clone(),goal=drive.chain.palm.position,rotation=drive.chain.palm.rotation};
            fk=new FK(model);q=previous?.q??Map(.32f);goal=q;fk.Set(q);
            var err=lab.Start(id);if(err!="")throw new ArgumentException(err);
            lab.Received+=OnFrame;
        }
        float[] Map(float bend)
        {
            var c=Enumerable.Range(0,20).Select(i=>i%4==3?.5f:bend).ToArray();
            return HandSyncTrial.Map(model,SeatedHandSide.Right,HandSyncTrial.Channels,c);
        }
        void OnFrame(Frame f)
        {
            received=pending!=null && f.sessionId==pending.sessionId && f.seq==pending.seq && f.hand==hand &&
                     f.command==pending.command && f.layer=="intent" && f.nature=="preset" && f.source=="simulated";
        }
        public void Halt(string why)
        {
            if(route==0&&body&&body.IsReady){body.CancelMotion();body.PauseMotion();}
            sign=0;expiry=0;drive.Halt();setup.handGoal=Tcp;goal=q;limit=why;
        }
        public AppliedIntent Accept(SignalRow row,double due,bool reject=false,bool mute=false)
        {
            double now=Now;
            var a=new AppliedIntent{seq=row.seq,epoch=epoch,command=row.command,route=new[]{"Human","RH5","DEX"}[route]+(side==2?" mirror":hand),axis=Axis,received=now,due=due,result="stale"};
            if(disposed||!double.IsFinite(due)||row.session!=id||row.epoch!=epoch||row.seq<=last||now<due||now-due>.25){Halt("窗口过期或错序");return a;}
            last=row.seq;pending=lab.Simulation(last,hand,row.command);a.sdk=pending.sessionId;
            if(reject)pending.validity="invalid";
            received=false;if(mute)lab.Received-=OnFrame;
            a.result=lab.Submit(pending);pending=null;if(mute)lab.Received+=OnFrame;
            if(a.result=="")a.result=received?"Received":"no callback";
            a.apply=Now;current=a;
            if(a.result!="Received"||a.apply-due>.25){Halt(a.result=="Received"?"超时":a.result);return a;}
            int direction=row.command=="CLOSE"?1:row.command=="OPEN"?-1:0;
            if(direction==0||direction!=sign)Halt(row.reason??"");
            sign=direction;expiry=due+(row.fs==512?.50:.20);
            return a;
        }
        public string Axis=>route==0?(axis==0?"肘屈伸":"手指"):route==1?"握合":new[]{"X","Y","Z","夹手"}[axis];
        public void Tick(float dt)
        {
            if(sign==0||dt==0)return;
            if(!float.IsFinite(dt)||dt<0){Halt("无效时间步");return;}
            if(Now>=expiry){Halt("续期超时");return;}
            dt=Mathf.Min(dt,.035f);limit="";
            if(route==0)
            {
                if(!body.IsReady){Halt("未授权");return;}
                if(body.MotionPaused)body.ResumeMotion();
                if(side!=1)MoveBody(SeatedHandSide.Left,dt);
                if(side!=0)MoveBody(SeatedHandSide.Right,dt);
            }
            else if(route==1||axis==3)
            {
                goal=Map(sign>0?1:0);var next=(float[])q.Clone();
                for(int i=0;i<q.Length;i++)next[i]=Mathf.MoveTowards(q[i],goal[i],dt*1.35f);
                if(!model.Legal(next)){limit="关节限位";return;}
                if(next.SequenceEqual(q))limit="到达限位";
                fk.Set(next);
                if(route==2){var f=new ArmState();ArmClearance.Check(drive.chain,setup,f,ContactPoints());if(f.distance<=0){fk.Set(q);limit="collision "+f.nearest;return;}}
                q=next;
            }
            else
            {
                var dir=axis==0?Vector3.right:axis==1?Vector3.up:Vector3.forward;
                setup.handGoal=Tcp+Vector3.ClampMagnitude(setup.handGoal+dir*(dt*.055f*sign)-Tcp,.027f);
                arm=drive.Tick(setup,dt,true,ContactPoints());limit=arm.stop;
            }
        }
        // Exactly the 38 samples used by DexterityWorld.Locations, avoiding the mounting seam.
        readonly Vector3[] pads=new Vector3[38];
        Vector3[] ContactPoints()
        {
            Array.Copy(fk.pad,pads,8);
            for(int i=8;i<38;i++)pads[i]=Bench.Joint(fk,(i-8)/6,(i-8)%6);
            return pads;
        }
        float Finger(SeatedHandSide side)
        {
            return body.handHost.TryGetAuthorizedInputSnapshot(side,out var snapshot)&&snapshot.ComposedControls20?.Length==20?snapshot.ComposedControls20[4]:-1;
        }
        void MoveBody(SeatedHandSide s,float dt)
        {
            var pose=s==SeatedHandSide.Left?body.LeftCurrent:body.RightCurrent;
            if(axis==0)
            {
                pose.elbowFlexionDeg+=sign*dt*42;
                if(!body.TrySetJointAngles(s,pose,out _,out var clamped))limit=body.LastAdmissionError;
                else if(clamped||body.CollisionMotionLimited)limit="活动范围受限";
            }
            else
            {
                var controls=new float[20];
                for(int i=0;i<20;i++)controls[i]=i%4==3?.5f:Mathf.Clamp01(body.GetHandControlValue(s,i)+sign*dt*.68f);
                if(!body.TrySetHandControls(s,controls))limit=body.LastAdmissionError;
            }
        }
        public AppliedIntent Read()
        {
            var a=current??new AppliedIntent();a.feedback=Now;a.reason=limit;
            if(route==0)
            {
                a.units=axis==0?"deg":"normalized";
                a.actual=axis==0?new[]{body.LeftCurrent.elbowFlexionDeg,body.RightCurrent.elbowFlexionDeg}:new[]{Finger(SeatedHandSide.Left),Finger(SeatedHandSide.Right)};
                a.target=axis==0?new[]{body.leftTarget.elbowFlexionDeg,body.rightTarget.elbowFlexionDeg}:new[]{side==1||sign==0?a.actual[0]:sign>0?1f:0f,side==0||sign==0?a.actual[1]:sign>0?1f:0f};
            }
            else
            {
                a.units="rad / m";a.actual=route==2&&axis!=3?arm.actual:q;a.target=route==2&&axis!=3?arm.desired??arm.actual:goal;
                a.followers=model.nodes.Where(n=>n.follower).Select(n=>n.Read(q)).ToArray();a.gap=fk.Gap;a.tcp=Tcp;a.goal=setup.handGoal;
            }
            return a;
        }
        public void Dispose(){if(disposed)return;Halt("");lab.Received-=OnFrame;lab.Stop();disposed=true;}
    }
}
