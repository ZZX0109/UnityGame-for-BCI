using System;
using System.Numerics;

namespace Neuralife.Rehab
{
    // Unity XR Hands 1.4 ToIndex order: wrist, palm, thumb[4], index..little[5 each]. The wrist pose
    // is body-local. The other poses are relative to their anatomical parent.
    public sealed class HandRetarget
    {
        public const int Wrist=0,Palm=1,Count=26;
        public const uint All=(1u<<Count)-1;
        public static int Parent(int i)
        {
            if(i<0 || i>=Count) throw new ArgumentOutOfRangeException(nameof(i));
            if(i==Wrist) return -1;
            if(i==Palm || i==2 || (i>=6 && (i-6)%5==0)) return Wrist;
            return i-1;
        }

        readonly Pose[] from,to;
        readonly Pose[] local=new Pose[Count],previous=new Pose[Count];
        readonly float[] speeds=new float[Count];
        readonly int sourceSide;
        readonly float plane;
        int last=-1;
        public readonly Pose[] World=new Pose[Count];
        public uint Available {get;private set;}
        public uint Ready {get;private set;}
        public string Stopped {get;private set;}
        public bool CanScore=>Ready==All && Stopped==null;

        static bool Valid(Pose p)=>p.P.Length()<3 && Math.Abs(p.Q.LengthSquared()-1)<.001;
        // Convert a body-space frame to the parent-local representation required by Push.
        // Source and destination may alias. Validate in parent order before rewriting in reverse.
        public static uint Localize(Pose[] body,uint tracked,Pose[] output)
        {
            if(body==null || output==null || body.Length!=Count || output.Length!=Count)
                throw new ArgumentException("joint_count");
            tracked&=All;
            for(int i=0;i<Count;i++)
            {
                int parent=Parent(i);
                if(!Valid(body[i]) || parent>=0 && (tracked&(1u<<parent))==0)tracked&=~(1u<<i);
            }
            for(int i=Count-1;i>=0;i--)
            {
                if((tracked&(1u<<i))==0) {output[i]=default;continue;}
                if(i==Wrist){output[i]=body[i];continue;}
                var parent=body[Parent(i)];
                var inv=Quaternion.Inverse(parent.Q);
                output[i]=new Pose(Vector3.Transform(body[i].P-parent.P,inv),inv*body[i].Q);
            }
            return tracked;
        }
        static Pose[] Bind(Pose[] poses)
        {
            if(poses==null || poses.Length!=Count || Array.Exists(poses,p=>!Valid(p)))
                throw new ArgumentException("bind");
            return (Pose[])poses.Clone();
        }
        public HandRetarget(int side,float planeX,Pose[] sourceBind,Pose[] targetBind)
        {
            if((side!=-1 && side!=1) || !(Math.Abs(planeX)<1)) throw new ArgumentException("body_frame");
            sourceSide=side;plane=planeX;from=Bind(sourceBind);to=Bind(targetBind);
        }
        public void Stop(string reason="stop")
        {
            Stopped=Stopped??reason??"stop";Ready=Available=0;
            Array.Clear(World,0,Count);
        }

        // Joint excursion limits are simulation rig limits, not measured human ROM.
        static float Limit(int i)
        {
            if(i==Palm || i==5 || i>=10 && (i-10)%5==0) return 0;
            if(i<=4) return i==2?50:65;
            switch((i-6)%5) { case 0:return 18; case 1:return 90; case 2:return 100; default:return 75; }
        }
        Pose Retarget(int i,Pose p)
        {
            if(i==Wrist)return p.Reflect(plane);
            var q=Mirror.Bone(p.Q,from[i].Q,to[i].Q,i>=2 && i<=5);
            float max=Limit(i);
            float t=(float)Math.Min(1,max/Math.Max(1e-6,Pose.Angle(to[i].Q,q)));
            return new Pose(to[i].P,Quaternion.Slerp(to[i].Q,q,t));
        }
        static float Alpha(float dt,float hz)=>1-1/(1+6.2831853f*hz*dt);

        public void Push(int ms,int side,Pose[] sample,uint tracked)
        {
            if(Stopped!=null)return;
            if(side!=sourceSide) {Stop("side_changed");return;}
            if(ms<0 || ms<=last || last>=0 && ms-last>120) {Stop("clock_or_gap");return;}
            if(sample==null || sample.Length!=Count || (tracked&(1u<<Wrist))==0 || !Valid(sample[Wrist]))
            {Stop("wrist_lost");return;}
            var dt=(ms-last)*.001f;
            last=ms;uint prior=Available;
            Available=0;
            for(int i=0;i<Count;i++)
            {
                int parent=Parent(i);uint bit=1u<<i;
                if((tracked&bit)==0 || !Valid(sample[i]) || parent>=0 && (Available&(1u<<parent))==0)
                {
                    World[i]=default;
                    continue;
                }
                var current=Retarget(i,sample[i]);
                if((prior&bit)==0) { local[i]=current;speeds[i]=0; }
                else
                {
                    // Angular rate contributes an equivalent tangential speed at a 6 cm radius.
                    var rate=(Vector3.Distance(current.P,previous[i].P)+
                        .0010472f*(float)Pose.Angle(current.Q,previous[i].Q))/dt;
                    speeds[i]+=Alpha(dt,1.5f)*(rate-speeds[i]);
                    local[i]=Pose.Blend(local[i],current,Alpha(dt,Math.Min(25,1.6f+7*speeds[i])));
                }
                previous[i]=current;
                if(parent<0) World[i]=local[i];
                else
                {
                    var root=World[parent];
                    World[i]=new Pose(root.P+Vector3.Transform(local[i].P,root.Q),root.Q*local[i].Q);
                }
                Available|=bit;
            }
            // A recovered joint needs two fresh frames. No interpolation across loss.
            Ready=prior&Available;
        }
    }
}
