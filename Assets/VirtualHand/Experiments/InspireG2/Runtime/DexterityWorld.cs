using System;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    public enum Arena { None, Palm, Roll, Drum, Impact, Box, PalmDrum, PalmBox, Transfer, Spool, Bead }

    [Serializable] public sealed class SolidFrame
    {
        public SolidPose item,other;
        public Vector3 v,omega,otherV,otherOmega,impulse,twist,wrist;
        public Quaternion wristQ;
        public float[] loads=new float[8];
        public int mask,triangleChecks,meshContacts;
        public float pen;
        public bool ground,wall,peer;
        public bool Valid(Setup cfg)
        {
            bool PoseValid(SolidPose s)=>Retarget.Finite(s.p)&&s.p.sqrMagnitude<100&&
                Abs(Quaternion.Dot(s.q,s.q)-1)<.0001f&&Retarget.Finite(s.half)&&
                s.half.x>0&&s.half.y>0&&s.half.z>0&&s.half.magnitude<.2f;
            if(!PoseValid(item)||!Retarget.Finite(v)||!Retarget.Finite(omega)||!Retarget.Finite(impulse)||
                !Retarget.Finite(twist)||!(pen>=0&&pen<.1f)||loads?.Length!=8||
                !Retarget.Finite(wrist)||!(Abs(Quaternion.Dot(wristQ,wristQ)-1)<.0001f))return false;
            if(FingerWalk.Active(cfg.arena))
            {
                var target=wrist+wristQ*FingerWalk.Center;
                Vector3 extent=cfg.arena==Arena.Spool?new Vector3(MeshWorkpiece.Rim,MeshWorkpiece.Rim,MeshWorkpiece.HalfHeight):
                    new Vector3(FingerWalk.BallRadius,FingerWalk.BallRadius,FingerWalk.Height(cfg.arena));
                if((item.half-extent).sqrMagnitude>1e-14f||!DexterityWorld.Workspace(target)||triangleChecks<meshContacts||meshContacts<0||
                    cfg.arena==Arena.Transfer&&(triangleChecks!=0||meshContacts!=0)||
                    item.shape==SolidShape.Mesh&&mask!=0&&meshContacts==0)return false;
            }
            else if(!wrist.Equals(Vector3.zero)||!(wristQ.x==0&&wristQ.y==0&&wristQ.z==0&&Abs(wristQ.w)==1))return false;
            if(cfg.arena==Arena.Impact&&(!PoseValid(other)||other.shape!=SolidShape.Ball||
                !Retarget.Finite(otherV)||!Retarget.Finite(otherOmega)))return false;
            if(cfg.arena!=Arena.Impact&&peer)return false;
            int active=0;
            for(int j=0;j<8;j++)
            {
                if(!float.IsFinite(loads[j])||loads[j]<0)return false;
                if(loads[j]>0)active|=1<<j;
            }
            return mask==active&&(DexterityWorld.HandScene(cfg.arena)||mask==0)&&
                item.shape==DexterityWorld.Shape(cfg.arena);
        }
    }

    // A single fixed-step world for the manipulation and impact experiments. The scene
    // and the tests receive snapshots, never a handle to the simulated objects.
    public sealed class DexterityWorld
    {
        public const float Deck=.032f;
        public static float TableHeight(Arena mode)=>FingerWalk.Active(mode)?0:HandScene(mode)?.004f:Deck;
        readonly ContactDynamics solver=new ContactDynamics();
        readonly MovingSolid item,other;
        readonly SolidPose[] room;
        readonly FK fk;
        readonly Vector3[] old=new Vector3[38],end=new Vector3[38];
        readonly Setup start;
        readonly bool palm,transfer;
        readonly Quaternion wristQ=Quaternion.identity;
        Vector3 hand,handSpeed;
        readonly MeshWorkpiece workpiece;
        readonly TriangleSurface surface;
        readonly SurfaceHit[] meshHits=new SurfaceHit[4];
        public static bool HandScene(Arena mode)=>FingerWalk.Active(mode)||mode==Arena.Palm||mode==Arena.PalmDrum||mode==Arena.PalmBox;
        public static SolidShape Shape(Arena mode)=>mode==Arena.Spool||mode==Arena.Bead?SolidShape.Mesh:mode==Arena.Drum||mode==Arena.PalmDrum?SolidShape.Drum:
            mode==Arena.Box||mode==Arena.PalmBox?SolidShape.Box:SolidShape.Ball;
        public static Setup Config(Arena mode)=>new Setup{arena=mode,mass=.024f,friction=FingerWalk.Active(mode)?1.1f:.8f,rate=3,delay=0,
            handGoal=FingerWalk.Active(mode)?new Vector3(.01f,-.02f,FingerWalk.Height(mode)+.068f):Vector3.zero,
            launch=mode==Arena.Impact?.54f:mode==Arena.Box?.115f:HandScene(mode)?0:.30f,
            spin=mode==Arena.Box?3:0};
        public static bool Workspace(Vector3 v)=>Abs(v.x)<=.121f&&Abs(v.y)<=.205f&&v.z>=.010f&&v.z<=.19f;
        public static bool Legal(Setup s)=>s.arena>Arena.None&&s.arena<=Arena.Bead&&
            !s.movable&&!s.selfTest&&!s.wrap&&s.fixture==Fixture.Air&&
            (FingerWalk.Active(s.arena)?Workspace(s.handGoal)&&Abs(s.spawn.x)<=.07f&&Abs(s.spawn.y)<=.12f&&s.spawn.z==0:
            s.handGoal.Equals(Vector3.zero))&&
            s.friction>=0&&s.friction<=1.5f&&s.mass>=.01f&&s.mass<=.15f&&
            s.launch>=0&&s.launch<=.8f&&Abs(s.spin)<=25&&(!HandScene(s.arena)||s.launch==0&&s.spin==0);
        public static SolidPose Sphere(Vector3 p,float radius)=>new SolidPose{
            p=p,half=Vector3.one*radius,q=Quaternion.identity,shape=SolidShape.Ball};
        public static SolidPose[] Environment(Arena mode)
        {
            SolidPose Rail(float x,float y,float w,float l,float angle=0)=>new SolidPose{
                p=new Vector3(.105f+x,y,TableHeight(mode)+.025f),shape=SolidShape.Box,
                half=new Vector3(w,l,.025f),q=Quaternion.AngleAxis(angle,Vector3.forward)};
            var deck=new SolidPose{shape=SolidShape.Box,p=new Vector3(.105f,0,TableHeight(mode)-.006f),
                half=new Vector3(.135f,.29f,.006f),q=Quaternion.identity};
            if(FingerWalk.Active(mode))
            {
                deck.p.x=0;deck.half=new Vector3(.24f,.34f,.006f);
                return new[]{deck};
            }
            var left=Rail(0,-.282f,.135f,.008f);
            var right=Rail(0,.282f,.135f,.008f);
            var back=Rail(-.127f,0,.008f,.28f);
            var front=Rail(.127f,0,.008f,.28f);
            if(mode==Arena.Impact)return new[]{deck,left,right,back,front,
                Rail(.035f,.165f,.082f,.007f,23),Rail(-.065f,.159f,.028f,.007f,-34)};
            return new[]{deck,left,right,back,front};
        }
        public DexterityWorld(Mechanism model,Setup config)
        {
            if(!Legal(config))throw new ArgumentException("Invalid solid setup");
            start=config.Copy();palm=HandScene(start.arena);fk=new FK(model);
            room=Environment(start.arena);
            var p=Sphere(new Vector3(.105f,-.18f,Deck+.018f),.018f);
            transfer=FingerWalk.Active(start.arena);
            if(transfer)
            {
                hand=FingerWalk.Park(start);
                wristQ=new FingerWalk(model,start.arena).wrist;
                p=Sphere(FingerWalk.Start(start),FingerWalk.BallRadius);
                if(Shape(start.arena)==SolidShape.Mesh)
                {
                    bool bead=start.arena==Arena.Bead;
                    p.shape=SolidShape.Mesh;
                    p.half=bead?new Vector3(MeshWorkpiece.Waist,MeshWorkpiece.Waist,MeshWorkpiece.BeadHalfHeight):
                        new Vector3(MeshWorkpiece.Rim,MeshWorkpiece.Rim,MeshWorkpiece.HalfHeight);
                    workpiece=new MeshWorkpiece(bead);surface=new TriangleSurface(workpiece.vertices,workpiece.indices);
                }
            }
            else if(palm)
            {
                fk.Set(DexterousPose.Neutral());
                p=Sphere(DexterousPose.Origin,DexterousPose.Radius);
                var a=fk.pad[0]-p.p;var b=fk.pad[1]-p.p;var c=fk.pad[2]-p.p;
                Vector3 plane=Vector3.Cross(b-a,c-a).normalized;
                if(start.arena==Arena.PalmDrum)
                {
                    p.shape=SolidShape.Drum;p.half.y=.021f;
                    p.q=Quaternion.FromToRotation(Vector3.up,plane);
                }
                if(start.arena==Arena.PalmBox)
                {
                    var n=Vector3.Cross(plane,b-c).normalized;
                    if(Vector3.Dot(a,n)<0)n=-n;
                    float high=Vector3.Dot(a,n),low=Vector3.Dot(b,n);
                    p.shape=SolidShape.Box;p.p+=n*((high+low)*.5f);
                    p.q=Quaternion.LookRotation(n,plane);
                    p.half=new Vector3(.021f,.016f,(high-low)*.5f-FK.Radius+.00049f);
                }
            }
            if(start.arena==Arena.Drum)
            {
                p.shape=SolidShape.Drum;p.half.y=.032f;
                p.q=Quaternion.AngleAxis(90,Vector3.forward);
            }
            if(start.arena==Arena.Box)
            {
                p.shape=SolidShape.Box;p.p.z=Deck+.115f;
                p.half=new Vector3(.024f,.017f,.014f);p.q=Quaternion.Euler(25,14,-17);
            }
            if(start.arena==Arena.Impact)
                other=new MovingSolid(Sphere(new Vector3(.108f,-.018f,Deck+.018f),.018f),.026f);
            item=new MovingSolid(p,start.mass,workpiece?.inertia);
            item.v=Vector3.up*start.launch;
            Vector3 axis=Vector3.right;
            item.angularMomentum=axis*(start.spin/Vector3.Dot(axis,item.InverseInertia(axis)));
        }
        static int Finger(int i)=>i<8?i:(i-8)/6;
        static float Radius(int i)=>i<8?FK.Radius:Bench.SegmentRadius;
        void Locations(float[] q,Vector3[] dst)
        {
            fk.Set(q);Array.Copy(fk.pad,dst,8);
            for(int i=8;i<dst.Length;i++)dst[i]=Bench.Joint(fk,Finger(i),(i-8)%6);
        }
        public SolidFrame Advance(float[] before,float[] after,Setup s,float dt,bool online)
        {
            if(!Legal(s)||s.arena!=start.arena||s.mass!=start.mass||s.launch!=start.launch||s.spin!=start.spin||!s.spawn.Equals(start.spawn)||
               !(dt>0&&dt<=.05f)||!fk.m.Legal(before)||!fk.m.Legal(after))
                throw new ArgumentException("Start a new trial for a different solid or launch");
            var frame=new SolidFrame{wrist=fk.m.nodes[0].p,wristQ=fk.m.nodes[0].r};
            int steps=CeilToInt(dt*1000);
            float h=dt/steps;
            if(palm){Locations(before,old);Locations(after,end);}
            if(transfer)
            {
                var origin=hand-wristQ*FingerWalk.Center;
                var diff=s.handGoal-hand;
                // Brake over the final centimetres. Never use a payload target.
                var want=Vector3.ClampMagnitude(diff*15f,.16f);
                handSpeed=online?Vector3.MoveTowards(handSpeed,want,dt*2):Vector3.zero;
                var delta=handSpeed*dt;
                if(!online)delta=Vector3.zero;
                else if((diff-delta).sqrMagnitude<1e-12f||Vector3.Dot(diff,diff-delta)<=0)
                {delta=diff;handSpeed=Vector3.zero;}
                hand+=delta;
                frame.wrist=hand-wristQ*FingerWalk.Center;frame.wristQ=wristQ;
                for(int j=0;j<old.Length;j++)
                {
                    old[j]=origin+wristQ*old[j];
                    end[j]=frame.wrist+wristQ*end[j];
                }
            }
            void Obstacles(MovingSolid body)
            {
                body.v.z-=9.81f*h;
                if(surface!=null)
                {
                    int k=workpiece.Plane(body.pose.p,body.pose.q,Vector3.zero,Vector3.forward,.00003f,meshHits);
                    for(int i=0;i<k;i++)solver.AddPoint(body,room[0],meshHits[i],ContactDynamics.Floor,s.friction,h);
                    return;
                }
                for(int i=0;i<room.Length;i++)
                    solver.Add(body,room[i],i==0?ContactDynamics.Floor:ContactDynamics.Rail,s.friction,h,patch:transfer?.00018f:0);
            }
            for(int i=0;i<steps;i++)
            {
                solver.Begin();
                Obstacles(item);
                if(other!=null)
                {
                    Obstacles(other);
                    solver.Add(item,other.pose,ContactDynamics.Peer,s.friction,h,other);
                }
                if(palm&&online)
                {
                    for(int j=0;j<old.Length;j++)
                    {
                        var pos=Vector3.LerpUnclamped(old[j],end[j],(float)i/steps);
                        if((pos-item.pose.p).sqrMagnitude>.0025f)continue;
                        var proxy=Sphere(pos,Radius(j));
                        var velocity=(end[j]-old[j])/dt;
                        if(surface!=null)
                        {
                            var p=item.pose;
                            int n=surface.Contacts(Quaternion.Inverse(p.q)*(pos-p.p),Radius(j),0,meshHits,out int tested);
                            frame.triangleChecks+=tested;frame.meshContacts+=n;
                            for(int k=0;k<n;k++)
                            {
                                var hit=meshHits[k];
                                hit.point=p.p+p.q*hit.point;hit.normal=-(p.q*hit.normal);
                                solver.AddPoint(item,proxy,hit,ContactDynamics.Hand,s.friction,h,
                                    digit:Finger(j),external:velocity,patch:.00055f);
                            }
                        }
                        else solver.Add(item,proxy,ContactDynamics.Hand,s.friction,h,
                            digit:Finger(j),external:velocity,patch:transfer?.00055f:0);
                    }
                }
                solver.Solve(frame,item);
                item.Integrate(h);other?.Integrate(h);
            }
            frame.item=item.pose;frame.v=item.v;frame.omega=item.Omega;
            if(other!=null){frame.other=other.pose;frame.otherV=other.v;frame.otherOmega=other.Omega;}
            return frame;
        }

        readonly SurfaceHit[] sample=new SurfaceHit[1];
        public void Feedback(SolidFrame frame,Feedback f,float[] durations,float dt,bool live)
        {
            f.contacts=new ContactSample[8];f.supported=frame.ground;
            for(int i=0;i<8;i++)
            {
                bool valid=palm&&live;
                Vector3 p=valid?end[i]:Vector3.zero;
                if(valid&&surface!=null)
                {
                    var obj=item.pose;
                    int count=surface.Contacts(Quaternion.Inverse(obj.q)*(p-obj.p),FK.Radius,.005f,sample);
                    if(count==0)valid=false;
                    else{sample[0].normal=obj.q*sample[0].normal;sample[0].point=obj.p+obj.q*sample[0].point;}
                }
                else if(valid)SolidGeometry.Contacts(Sphere(p,FK.Radius),item.pose,100,sample);
                var hit=valid?sample[0]:default;
                f.contacts[i]=new ContactSample{finger=i,part=i<5?"pad":"palm",valid=valid,center=p,radius=FK.Radius,
                    gap=hit.gap,candidateGap=hit.gap,compression=Max(0,-hit.gap),normal=hit.normal,
                    point=hit.point,facing=valid?Vector3.Dot(-hit.normal,wristQ*fk.normal[i]):0,
                    touching=valid&&hit.gap<=ContactGeometry.Touch};
                f.zones[i]=Bench.Measure(palm&&live,frame.loads[i]/(dt*2),dt,ref durations[i]);
            }
            f.bilateral=live&&(frame.mask&3)==3&&Vector3.Dot(f.contacts[0].normal,f.contacts[1].normal)<-.4f;
            f.tripod=f.bilateral&&(frame.mask&4)!=0&&Vector3.Dot(f.contacts[0].normal,f.contacts[2].normal)<-.4f;
        }
    }
}
