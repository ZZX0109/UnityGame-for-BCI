using System;
using UnityEngine;
using static UnityEngine.Mathf;
using UFrame=UnityEngine.Pose;

namespace Neuralife.G2
{
    [Serializable] public sealed class ArmState
    {
        public float[] actual,desired,velocity;
        public Vector3 goal,closest,basePosition;
        public Quaternion rotation;
        public Matrix4x4 installation;
        public string digest,nearest="",stop="";
        public float distance=10,positionError,angleError,ikMetres,ikDegrees,reachExcessM;
        public int iterations;
    }

    // Conservative link capsules. Sample overlap with a half-spacing allowance.
    public static class ArmClearance
    {
        public static readonly float[] Radius={.046f,.045f,.044f,.04f,.037f,.03f,.029f};
        public static readonly Vector3 Plate=new Vector3(-.21f,.053f,.197f),Half=new Vector3(.055f,.006f,.082f);
        public static Vector3 End(DexArm a,int i)=>i==6?a.palm.position:a.links[i+1].position;
        static float Box(Vector3 p,Vector3 h)
        {
            var d=new Vector3(Abs(p.x),Abs(p.y),Abs(p.z))-h;
            return Vector3.Max(Vector3.zero,d).magnitude+Min(Max(d.x,Max(d.y,d.z)),0);
        }
        static float Gate(Vector3 p)
        {
            p.y-=MeshGate.Front+MeshGate.Depth/2;
            p.x=Abs(p.x);
            var side=Box(p-new Vector3(.099f,0,.096f),new Vector3(.056f,.0035f,.096f));
            var top=Box(p-new Vector3(0,0,.1665f),new Vector3(.043f,.0035f,.0255f));
            var foot=Box(p-new Vector3(0,0,.0295f),new Vector3(.043f,.0035f,.0295f));
            return Min(side,Min(top,foot));
        }
        public static void Check(DexArm a,Setup s,ArmState f,Vector3[] hand)
        {
            void Test(float d,Vector3 p,string name,int i,int other=-1)
            {
                if(d>=f.distance)return;
                f.distance=d;f.closest=p;f.nearest=name+" J"+(i+1)+(other<0?"":" / J"+(other+1));
            }
            for(int i=0;i<7;i++)
            {
                var u=a.links[i].position;var v=End(a,i);
                int n=CeilToInt((v-u).magnitude/.009f);
                float radius=Radius[i]+.0045f;
                for(int k=0;k<=n;k++)
                {
                    var p=Vector3.Lerp(u,v,(float)k/n);
                    Test(Box(p+Vector3.forward*.006f,new Vector3(.24f,.34f,.006f))-radius,p,"table",i);
                    if(s.armPlate)Test(Box(p-Plate,Half)-radius,p,"stop plate",i);
                    if(s.barrier)Test(Gate(p)-radius,p,"aperture",i);
                    // Adjacent housings share a joint. The short wrist pair J5/J7
                    // shares a knuckle; exclude only the 20 mm seam at both ends.
                    for(int j=i+2;j<7;j++)
                    {
                        var w=a.links[j].position;
                        var t=End(a,j)-w;
                        if(i==4&&j==6)
                        {
                            if((v-p).magnitude<.020f)continue;
                            var trim=t.normalized*.020f;w+=trim;t-=trim;
                        }
                        var c=w+t*Clamp01(Vector3.Dot(t,p-w)/t.sqrMagnitude);
                        Test((p-c).magnitude-radius-Radius[j],p,"links",i,j);
                    }
                    if(hand!=null&&i<6)foreach(var h in hand)
                        Test((a.palm.position+a.palm.rotation*h-p).magnitude-radius-.006f,p,"hand",i);
                }
            }
            if(hand==null)return;
            foreach(var h in hand)
            {
                var p=a.palm.position+a.palm.rotation*h;
                if(s.barrier)Test(Gate(p)-.006f,p,"hand/aperture",6);
                if(s.armPlate)Test(Box(p-Plate,Half)-.006f,p,"hand/plate",6);
            }
        }
    }

    public sealed class ArmDrive
    {
        public const float Acceleration=32;
        public readonly DexArm chain=new DexArm();
        public readonly float[] actual=DexArm.Seed();
        readonly float[] velocity=new float[7];
        readonly Vector3 offset;
        Vector3 speed;
        float spin;
        int interrupted=-1;
        string init="";
        float initialExcess;
        public ArmDrive(Setup s)
        {
            offset=AdaptiveGrip.Center(s);
            var start=AdaptiveGrip.Park(s);
            var trial=DexArm.Seed();
            // Initialization alone sets a starting configuration. Continuation avoids
            // discontinuities when the test fixture is rotated through large headings.
            for(int k=0;k<=16;k++)
            {
                var rot=AdaptiveGrip.Yaw(s.heading*k/16)*AdaptiveGrip.Basis;
                if(!chain.Solve(new UFrame(start-rot*offset,rot),trial)){init="start IK";break;}
            }
            if(init!=""||Abs(s.heading)>22)
            {
                // Search redundant starting postures only before the trial. Prefer
                // limit margin without moving the bench or changing workpiece yaw.
                var target=AdaptiveGrip.Yaw(s.heading)*AdaptiveGrip.Basis;
                float best=-1;
                var original=trial;
                for(int n=-1;n<40;n++)
                {
                    var q=n<0?original:DexArm.Seed();
                    if(n>=0)
                    {
                        q[0]+=.45f*Sin(n*1.7f);q[1]+=.88f*Cos(n*1.4f);
                        q[2]+=1.2f*Sin(n*.7f);q[4]+=1.35f*Cos(n*2.3f);
                        q[5]=Sin(n*1.9f);
                    }
                    if(!chain.Solve(new UFrame(start-target*offset,target),q))
                    {
                        // A geometric rejection is independent of the seed.
                        if (chain.iterations == 0 && chain.ReachExcessM > 0f)
                        {
                            initialExcess = chain.ReachExcessM;
                            init = "start IK";
                            break;
                        }
                        continue;
                    }
                    var probe=new ArmState();ArmClearance.Check(chain,s,probe,null);
                    if(probe.distance<=0)continue;
                    float score=1;
                    for(int i=0;i<7;i++)
                    {
                        var joint=chain.model.joints[i];
                        score=Min(score,Min(joint.hi-q[i],q[i]-joint.lo));
                    }
                    if(score<=best)continue;
                    trial=q;init="";best=score;
                }
                chain.FK(trial);
            }
            if(s.planSweep && initialExcess<=0 && PlanStart(s,trial,init=="",out var planned))
            {
                trial=planned;init="";
                chain.FK(trial);
            }
            if(init=="")
            {
                var margin=new ArmState();
                ArmClearance.Check(chain,s,margin,null);
                if(margin.distance<=0)init="start "+margin.nearest;
                else Array.Copy(trial,actual,7);
            }
            chain.FK(actual);
        }
        // Optional offline multi-start. Rank complete approach, transfer, the
        // three original rotations and retreat before setting an initial posture.
        // Tick still checks the live mesh samples, rates, locks and actual support.
        bool PlanStart(Setup s,float[] original,bool valid,out float[] winner)
        {
            var pick=AdaptiveGrip.Position(s);
            var place=pick+new Vector3(pick.x>0?-.036f:.036f,pick.y>0?-.089f:.089f,0);
            var up=Vector3.forward*.082f;
            var start=AdaptiveGrip.Park(s);
            var basis=AdaptiveGrip.Yaw(s.heading)*AdaptiveGrip.Basis;
            var path=new[]{start,pick+.55f*up,pick,pick+up,new Vector3(place.x,pick.y,pick.z)+up,
                place+up,place+up,place+up,place+up,place+up,place-Vector3.forward*.0014f,place+up};
            Quaternion Rot(int i)=>i>=6&&i<=8?Quaternion.AngleAxis(26,
                i==6?Vector3.right:i==7?Vector3.up:Vector3.forward)*basis:basis;
            var rng=new System.Random(92013);
            winner=null;
            float best=-1;
            for(int n=-1;n<192;n++)
            {
                if(n<0&&!valid)continue;
                var q=(float[])original.Clone();
                if(n>=0)
                {
                    for(int j=0;j<7;j++)
                    {
                        var bounds=chain.model.joints[j];
                        q[j]=Lerp(bounds.lo,bounds.hi,(float)rng.NextDouble());
                    }
                    if(!chain.Solve(new UFrame(start-basis*offset,basis),q))continue;
                }
                chain.FK(q);
                var probe=new ArmState();
                ArmClearance.Check(chain,s,probe,null);
                if(probe.distance<=0)continue;
                var initial=(float[])q.Clone();
                float margin=1;
                int progress=0;
                for(int k=1;k<path.Length;k++)
                {
                    bool feasible=true;
                    for(int i=1;i<=5;i++)
                    {
                        float t=i*.2f;
                        var rot=Quaternion.Slerp(Rot(k-1),Rot(k),t);
                        var frame=new UFrame(Vector3.Lerp(path[k-1],path[k],t)-rot*offset,rot);
                        var next=(float[])q.Clone();
                        if(!chain.Solve(frame,next)){feasible=false;break;}
                        ArmClearance.Check(chain,s,probe,null);
                        if(probe.distance<=0){feasible=false;break;}
                        for(int j=0;j<7;j++)
                        {
                            var b=chain.model.joints[j];
                            margin=Min(margin,Min(next[j]-b.lo,b.hi-next[j]));
                            if(Abs(next[j]-q[j])>Limit(j)*.2f)feasible=false;
                        }
                        if(!feasible)break;
                        q=next;progress++;
                    }
                    if(!feasible)break;
                }
                var score=progress+Min(.99f,margin);
                if(score>best){winner=initial;best=score;}
                if(n==-1&&progress==55)break;
            }
            return winner!=null;
        }

        public static float Limit(int i)=>Min(ArmModel.Config.joints[i].speed,2.8f);
        public void Halt(){speed=Vector3.zero;spin=0;Array.Clear(velocity,0,7);}
        public ArmState Tick(Setup s,float dt,bool online,Vector3[] localHand,bool tracking=false)
        {
            var palm=chain.FK(actual);
            var r=(s.attitude*AdaptiveGrip.Basis).normalized;
            var goal=s.aboutWrist?s.wristGoal:s.handGoal-r*offset;
            var f=new ArmState{goal=goal,rotation=r,digest=chain.model.digest,basePosition=chain.root.position,
                installation=Matrix4x4.TRS(chain.mount.position,chain.mount.rotation,Vector3.one),desired=(float[])actual.Clone()};
            if(!online)interrupted=s.armEpoch;
            if(init!="") { f.stop=init; f.reachExcessM=initialExcess; }
            else if(interrupted==s.armEpoch)f.stop="input gap";
            else if(s.armLocks==127)f.stop="all locked";
            else if(s.armJoint)
            {
                f.desired=(float[])s.armQ.Clone();
                if(!chain.model.Legal(f.desired))f.stop="joint limit";
                else
                {
                    var target=chain.FK(f.desired);f.goal=target.position;f.rotation=target.rotation;
                    speed=Vector3.zero;spin=0;
                    for(int i=0;i<7;i++)if((s.armLocks&(1<<i))!=0&&Abs(actual[i]-s.armQ[i])>1e-6f)f.stop="joint locked";
                }
            }
            else
            {
                // Reject an impossible destination before taking even the first step.
                var full=(float[])actual.Clone();
                if(!chain.Solve(new UFrame(goal,r),full,s.armLocks))
                {
                    f.stop=s.armLocks!=0?"locked IK":"IK unreachable / limit";
                    f.reachExcessM=chain.ReachExcessM;
                    f.ikMetres=chain.residual;f.ikDegrees=chain.angular;
                }
                else
                {
                    var current=palm.position+(s.aboutWrist?Vector3.zero:palm.rotation*offset);
                    var diff=(s.aboutWrist?goal:s.handGoal)-current;
                    speed=Vector3.MoveTowards(speed,Vector3.ClampMagnitude(diff*15,.16f),dt*2);
                    var step=speed*dt;
                    if(Vector3.Dot(diff,diff-step)<=0){step=diff;speed=Vector3.zero;}
                    var degrees=DexArm.Angle(r,palm.rotation);
                    spin=MoveTowards(spin,Min(48,degrees*15),300*dt);
                    var rot=degrees<=spin*dt+.0001f?r:Quaternion.Slerp(palm.rotation,r,spin*dt/degrees);
                    if(degrees<=spin*dt)spin=0;
                    var next=new UFrame(current+step-(s.aboutWrist?Vector3.zero:rot*offset),rot);
                    if(tracking)f.desired=full;
                    else if(!chain.Solve(next,f.desired,s.armLocks))f.stop="IK step";
                    f.ikMetres=chain.residual;f.ikDegrees=chain.angular;
                }
                f.iterations=chain.iterations;
            }
            var candidate=new float[7];float sweep=0;
            if(f.stop=="")
            {
                for(int i=0;i<7;i++)
                {
                    var diff=f.desired[i]-actual[i];
                    float cap=Limit(i);
                    if(s.armJoint)cap=Min(.65f,Sqrt(2*Acceleration*Abs(diff)+Pow(.5f*Acceleration*dt,2))-.5f*Acceleration*dt);
                    float want=Clamp(diff/dt,-cap,cap);
                    velocity[i]=MoveTowards(velocity[i],want,Acceleration*dt);
                    if((s.armLocks&(1<<i))!=0)velocity[i]=0;
                    candidate[i]=actual[i]+velocity[i]*dt;
                    sweep+=Abs(velocity[i])*dt;
                }
                if(!chain.model.Legal(candidate))f.stop="joint limit";
                int steps=Max(1,CeilToInt(sweep/.004f));
                var sample=new float[7];
                for(int n=1;n<=steps&&f.stop=="";n++)
                {
                    for(int i=0;i<7;i++)sample[i]=Lerp(actual[i],candidate[i],(float)n/steps);
                    chain.FK(sample);
                    ArmClearance.Check(chain,s,f,localHand);
                    if(f.distance<=0)f.stop="collision "+f.nearest;
                }
            }
            if(f.stop=="")Array.Copy(candidate,actual,7);
            else
            {
                speed=Vector3.zero;spin=0;Array.Clear(velocity,0,7);
            }
            palm=chain.FK(actual);
            if(f.distance==10)ArmClearance.Check(chain,s,f,localHand);
            f.actual=(float[])actual.Clone();f.velocity=(float[])velocity.Clone();
            f.positionError=Vector3.Distance(palm.position+palm.rotation*offset,f.goal+f.rotation*offset);
            f.angleError=DexArm.Angle(palm.rotation,f.rotation);
            return f;
        }
    }
}
