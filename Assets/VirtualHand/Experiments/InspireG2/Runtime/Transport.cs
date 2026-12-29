using System;
using System.IO;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    // All positions are translations from the initial rest pose, URDF axes, metres.
    // The body has three translation degrees of freedom; its orientation stays fixed.
    [Serializable] public sealed class MotionFrame
    {
        public Vector3 hand,position,velocity,wristVelocity;
        public bool grip,supported,slipping,released,dropped;
        public float limitN,slip,normalN;
        // Simulated free wrist only. Restoring translation may require a nonzero pitch.
        // 25 degree search cone for an unmounted desktop hand only.
        internal const float FreePitchLimit=25f*Deg2Rad;
        public float pitchRad;
        public Quaternion Attitude=>Quaternion.AngleAxis(pitchRad*Rad2Deg,Vector3.up);
        public int contacts,supportFrames;
        public string state;
        public Vector3 Relative=>position-hand;

        public static bool Legal(Setup s)=>s.movable&&!s.selfTest&&
            ((!s.wrap&&s.fixture==Fixture.Foam)||(s.wrap&&s.fixture==Fixture.Cylinder))&&
            s.mass>=.01f&&s.mass<=1f&&s.friction>=0&&s.friction<=1.5f&&
            (!s.freeReturn||(s.wrap&&s.wrapYaw==0f&&!s.arm))&&
            Abs(s.handGoal.x)<=.08f&&Abs(s.handGoal.y)<=.18f&&s.handGoal.z>=0&&s.handGoal.z<=.16f&&
            s.thickness>0&&s.thickness<=.5f&&s.diameter>0&&s.diameter<=.5f&&float.IsFinite(s.eccentricity);

        public bool Valid(Feedback y,Target x,Setup s)=>
            Retarget.Finite(hand)&&Retarget.Finite(position)&&Retarget.Finite(velocity)&&position.z>=0&&
            float.IsFinite(pitchRad)&&pitchRad>=-FreePitchLimit&&pitchRad<=0f&&(pitchRad==0f||s.freeReturn)&&
            supported==y.supported&&supported==(position.z<=1e-6f)&&
            limitN>=0&&float.IsFinite(limitN)&&slip>=0&&float.IsFinite(slip)&&
            normalN>=0&&normalN<=5.0001f&&Abs(normalN*s.friction-limitN)<1e-5f&&
            contacts>=0&&contacts<=38&&!(released&&dropped)&&
            (!grip||!released&&!dropped&&contacts>=2&&normalN>0&&x.valid&&y.valid);
    }

    // A local offline, fixed-orientation Coulomb constraint. No hierarchy parenting,
    // object target pose, timeline or success command. Only the hand has a motion goal.
    internal sealed class Transport
    {
        const float Gravity=9.81f, MaxSlip=.012f;
        Vector3 hand,handVelocity,position,velocity;
        float slip;
        bool held,interlock,discontinuity;
        int stable;
        string terminal;
        readonly float[] pressure=new float[5];
        readonly float[] initial=new float[5];
        readonly Setup body;

        // The cylinder pose stays as requested. On a tilted fixture the old
        // zero wrist starts inside the load. Back the initial open hand away
        // along its normal only until clear. Never close a positive gap.
        readonly Vector3 rest;
        public Transport(Setup setup,Vector3? wearerPalm=null)
        {
            body=setup.Copy();
            if(!setup.wrap || setup.wrapYaw==0)return;
            var axis=ContactGeometry.Axis(body);
            var center=ContactGeometry.Center(body);
            if(axis.y<.5f)return;
            float retreat=0;
            for(int i=-1;i<=1;i++){
                var pad=wearerPalm??new Vector3(.026f,i*.023f,.111f);
                float r=ContactGeometry.Radius(body)+FK.Radius;
                float z=pad.z-center.z;
                if(Abs(z)>=r)continue;
                float distance=ContactGeometry.Distance(pad,body,center,FK.Radius,out _,out _);
                if(distance>=0)continue;
                float minX=(Sqrt(r*r-z*z)+(pad.y-center.y)*(-axis.x))/axis.y;
                retreat=Max(retreat,minX-(center.x-pad.x));
            }
            hand=rest=Vector3.left*retreat;
        }
        public bool SameBody(Setup s)=>body.fixture==s.fixture&&body.thickness==s.thickness&&
            body.diameter==s.diameter&&body.eccentricity==s.eccentricity&&body.freeReturn==s.freeReturn&&body.wrapYaw==s.wrapYaw;
        float pitch;
        Quaternion Attitude=>Quaternion.AngleAxis(pitch*Rad2Deg,Vector3.up);
        // Pitch is about the cylinder axis. Signed distances, normals and pad
        // centres stay in the moving hand frame. The released body never rotates.
        public Vector3 Center=>Quaternion.Inverse(Attitude)*(ContactGeometry.Center(body)+position-hand);
        float ReturnAngle(Setup s,Feedback f,Vector3 goal)
        {
            var c=ContactGeometry.Center(s)+position;
            bool Clear(float angle)
            {
                var q=Quaternion.AngleAxis(angle*Rad2Deg,Vector3.up);
                foreach(var pad in f.contacts)
                {
                    if(pad==null||!pad.valid||!Retarget.Finite(pad.center))return false;
                    if(ContactGeometry.Distance(goal+q*pad.center,s,c,pad.radius,out _,out _)<.001f)return false;
                }
                return true;
            }
            // Choose the smallest clear pitch at the requested endpoint. If
            // none fits, retain the surface stop instead of forcing a return.
            if(pitch==0f && (goal-hand).sqrMagnitude<1e-10f)return 0f;
            for(int degree=0;degree<=25;degree++)
            {
                float angle=-degree*Deg2Rad;
                if(Clear(angle))return angle;
            }
            return pitch;
        }
        void TurnOpenWrist(Setup s,Feedback f,float target,float h)
        {
            float next=MoveTowards(pitch,target,1.2f*h);
            if(next==pitch)return;
            var c=ContactGeometry.Center(s)+position;
            var now=Attitude;
            var turn=Quaternion.AngleAxis(next*Rad2Deg,Vector3.up);
            foreach(var pad in f.contacts)
            {
                if(pad==null||!pad.valid)return;
                float after=ContactGeometry.Distance(hand+turn*pad.center,s,c,pad.radius,out _,out _);
                if(after>=0)continue;
                float before=ContactGeometry.Distance(hand+now*pad.center,s,c,pad.radius,out _,out _);
                if(after<before)return;
            }
            pitch=next;
        }
        public void Interrupt(){discontinuity=true;stable=0;}

        static bool Near(ContactSample c,Setup s,Vector3 c0,float margin)
        {
            if(!c.valid)return false;
            float gap=ContactGeometry.Distance(c.center,s,c0,c.radius,out _,out _);
            return gap<=margin&&gap>=-.003f;
        }
        // One pressure value per digit, never one force per sample sphere.
        float Squeeze(Feedback f,Setup s,out int count)
        {
            Array.Clear(pressure,0,5);
            count=0;
            foreach(var c in f.contacts)
            {
                if(!c.valid||!c.touching)continue;
                count++;
                if(c.finger<5)
                {
                    float p=Clamp01(c.compression/.003f-s.baseline);
                    pressure[c.finger]=Max(pressure[c.finger],p);
                }
            }
            if(s.wrap)
            {
                if(!f.wrapContact)return 0;
                int n=0;float sum=0;
                for(int i=1;i<5;i++)if(pressure[i]>0){n++;sum+=pressure[i];}
                return n>=3?Min(5f,2f*sum):0;
            }
            return f.bilateral?4*Min(pressure[0],pressure[1]+(f.tripod?pressure[2]:0)):0;
        }

        // Slip can move a curved surface a fraction of a millimetre away from the
        // sampled pads. Keep only the existing patch within the compliance envelope.
        bool Patch(Feedback y,Setup s,out int count)
        {
            int mask=0;count=0;
            Vector3 center=Center;
            foreach(var c in y.contacts)
            {
                if(!Near(c,s,center,.0012f))continue;
                count++;mask|=1<<c.finger;
            }
            if(!s.wrap)return (mask&3)==3;
            int others=0;
            for(int i=1;i<5;i++)others+=(mask>>i)&1;
            return (mask&1)!=0&&others>=3&&(mask&224)!=0;
        }
        void YieldAtSurface(Feedback f,Setup s,float response)
        {
            for(int pass=0;pass<32;pass++)
            {
                bool clear=true;
                foreach(var pad in f.contacts)
                {
                    if(pad==null||!pad.valid)continue;
                    float gap=ContactGeometry.Distance(pad.center,s,Center,pad.radius,out _,out var normal);
                    // The deformable palm yields at the wrist servo rate.
                    // Rigid contacts have zero travel. Reuse only the unspent
                    // part of this tick's compression budget across substeps.
                    gap+=pad.remainingTravel*response;
                    if(gap>=-1e-7f)continue;
                    hand-=gap*(Attitude*normal);
                    clear=false;
                }
                if(clear)break;
            }
        }
        float memoryLoad;
        public MotionFrame Advance(Setup s,Feedback f,bool live,float dt,float[] drive,float[] actual)
        {
            var result=new MotionFrame();
            bool online=live&&f.valid&&drive!=null&&!discontinuity;
            discontinuity=false;
            float normal=Squeeze(f,s,out int count);
            bool opening=false;
            if(online)for(int i=0;i<5;i++)
            {
                int j=i==0?11:Bench.Drives[i][0];
                if(initial[i]>0&&drive[j]+.035f<actual[j])opening=true;
            }
            if(!online||normal==0)stable=0;
            else if(!interlock&&!held)stable++;
            if(interlock&&online&&normal==0&&!Array.Exists(f.contacts,c=>c.finger<5&&c.touching))
            {
                bool open=true;
                for(int i=0;i<5;i++)if(drive[i==0?11:Bench.Drives[i][0]]>.25f)open=false;
                if(open){interlock=false;stable=0;}
            }
            result.supportFrames=held?3:stable;
            if(stable>=3&&!held&&online&&!interlock)
            {
                stable=0;held=true;slip=0;terminal=null;
                Array.Copy(pressure,initial,5);
                memoryLoad=normal;
            }
            void Detach(bool drop)
            {
                if(!held)return;
                held=false;stable=0;interlock=true;
                result.dropped=drop;result.released=!drop;
                terminal=drop?"Dropped":"Released";
            }
            if(held)
            {
                if(!online)Detach(true);
                else if(normal>0)memoryLoad=normal;
                else if(slip<=.000001f||opening||!Patch(f,s,out count))Detach(!opening);
            }
            // Slew-limit the wrist independently of the load. On input loss, freeze
            // the hand, remove traction, keep integrating gravity and floor contact.
            var startHand=hand;
            var goal=rest+s.handGoal;
            const float servoRate=12f;
            float response=1f-Exp(-servoRate*dt);
            Vector3 want=Vector3.ClampMagnitude((goal-hand)*servoRate,.16f);
            handVelocity=online?Vector3.MoveTowards(handVelocity,want,2.2f*dt):Vector3.zero;
            if(online&&Vector3.Dot(want,handVelocity)>0&&(goal-hand).sqrMagnitude<handVelocity.sqrMagnitude*dt*dt)
                handVelocity=(goal-hand)/dt;
            // The lateral surface presses against the palm above the row
            // of palm pads. Use that normal, not the global horizontal axis.
            var axis=s.wrap?(ContactGeometry.Center(s)-new Vector3(.026f,0,.111f)).normalized:ContactGeometry.Axis(s);
            int sub=Max(1,CeilToInt(dt/.0025f-.00001f));
            float h=dt/sub;
            bool canTurn=online&&body.freeReturn&&s.freeReturn&&s.wrap&&s.wrapYaw==0f&&
                !held&&terminal=="Released"&&s.request=="Release"&&position.z<=1e-6f&&
                velocity.sqrMagnitude<=1e-12f&&Array.TrueForAll(drive,a=>Abs(a)<.001f)&&
                Array.TrueForAll(actual,a=>Abs(a)<.005f);
            float desiredPitch=canTurn?ReturnAngle(s,f,goal):pitch;
            // Clear the palm and thumb at the landing side before traversing.
            // If the turn is obstructed the translation stays blocked.
            if(canTurn && desiredPitch<pitch)handVelocity=Vector3.zero;
            for(int i=0;i<sub;i++)
            {
                Vector3 free=velocity-Vector3.forward*(Gravity*h);
                if(held)
                {
                    // Impulse needed to prevent relative translation, including gravity.
                    // Resolve it into an opposed normal reaction and static/kinetic friction.
                    Vector3 demand=(handVelocity-free)*(s.mass/h);
                    Vector3 axial=Vector3.Dot(demand,axis)*axis;
                    Vector3 tangent=demand-axial;
                    float capacity=s.friction*memoryLoad;
                    bool sliding=tangent.magnitude>capacity+1e-5f||axial.magnitude>memoryLoad+1e-5f;
                    result.limitN=capacity;result.normalN=memoryLoad;
                    if(!sliding)velocity=free+(axial+tangent)*(h/s.mass);
                    else
                    {
                        Vector3 support=Vector3.ClampMagnitude(axial,memoryLoad)+
                            Vector3.ClampMagnitude(tangent,.78f*capacity);
                        velocity=free+support*(h/s.mass);
                    }
                }
                else velocity=free;
                if(canTurn)TurnOpenWrist(s,f,desiredPitch,h);
                var relative=position-hand;
                hand+=handVelocity*h;
                position+=velocity*h;
                if(position.z<=0)
                {
                    position.z=0;velocity.z=Max(0,velocity.z);
                    var planar=new Vector3(velocity.x,velocity.y,0);
                    velocity+=Vector3.MoveTowards(planar,Vector3.zero,.55f*Gravity*h)-planar;
                }
                if(!held)
                {
                    // A scripted open hand is a compliant follower, not a
                    // second drive for the cylinder. Yield at the unilateral
                    // surface after release. The free load retains momentum,
                    // gravity and floor friction. Lost input freezes the wrist.
                    if(online && s.wrap && terminal=="Released" && s.request=="Release")
                        YieldAtSurface(f,s,response);
                    continue;
                }
                float delta=(position-hand-relative).magnitude;
                if(delta>1e-7f){slip+=delta;result.slipping=true;}
                if(slip>=MaxSlip||!Patch(f,s,out count))Detach(true);
            }
            result.pitchRad=pitch;result.wristVelocity=(hand-startHand)/dt;result.hand=hand;result.position=position;result.velocity=velocity;
            result.slip=slip;result.grip=held;result.contacts=count;
            result.supported=position.z<=1e-6f;
            result.state=result.dropped?"Dropped":result.released?"Released":held?
                (result.slipping?"Sliding":result.supported?"Gripped":"Lifted"):
                result.supported?(terminal??"Rest"):"Falling";
            return result;
        }
    }

    public static class MotionCsv
    {
        public const string Header="trial,frame,time,shape,phase,valid,grip,supported,slipping,released,dropped,hand_x,hand_y,hand_z,obj_x,obj_y,obj_z,vx,vy,vz,mass,mu,limit_N,slip_m,contacts";
        public static string Line(string trial,string phase,Row r)
        {
            var a=r.motion??throw new InvalidDataException("No movable body");
            string V(Vector3 v)=>FormattableString.Invariant($"{v.x:R},{v.y:R},{v.z:R}");
            int B(bool b)=>b?1:0;
            string kind=r.setup.wrap?"cylinder":"box";
            return FormattableString.Invariant($"{trial},{r.input.frame},{r.input.time:R},{kind},{phase},{B(r.target.valid&&r.feedback.valid)},{B(a.grip)},{B(a.supported)},{B(a.slipping)},{B(a.released)},{B(a.dropped)},{V(a.hand)},{V(a.position)},{V(a.velocity)},{r.setup.mass:R},{r.setup.friction:R},{a.limitN:R},{a.slip:R},{a.contacts}");
        }
    }
}
