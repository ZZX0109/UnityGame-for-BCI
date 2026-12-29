using System.Collections;
using System.Linq;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Experiments.ContactGrasp;
using Neuralife.VirtualHand.UpperLimb;
using UnityEngine;
using Side = Neuralife.VirtualHand.SeatedHandSide;
namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    // Wrist paths adapted from HoiBilateralControlTests at 4e3dc902.
    // Commands use only IK, hand channels and grasp requests. Stop if real contact is lost.
    internal sealed class AdlGuidedMotion
    {
        readonly PhysicalGraspLabDriver lab;
        readonly BilateralTaskMenu menu;
        public string Phase {get;private set;}="接近道具";
        public AdlGuidedMotion(BilateralTaskMenu menu){this.menu=menu;lab=menu.lab;}
        static readonly WaitForFixedUpdate Tick=new WaitForFixedUpdate();
        static Vector3 V(float x,float y,float z)=>new Vector3(x,y,z)*.001f;
        static void Require(bool valid,string message="关节或接触条件不满足"){
            if(!valid) throw new System.InvalidOperationException(message);
        }
        readonly System.Collections.Generic.Stack<IEnumerator> steps=new System.Collections.Generic.Stack<IEnumerator>();
        public bool Advance()=>Advance(steps);
        static bool Advance(System.Collections.Generic.Stack<IEnumerator> steps){
            while(steps.Count>0){
                var next=steps.Peek();
                if(!next.MoveNext()){ steps.Pop(); continue; }
                if(next.Current is IEnumerator nested){steps.Push(nested);continue;}
                return true;
            }
            return false;
        }
        public void Begin(){
            switch(menu.Selected){
                case BilateralTaskId.CapPen:steps.Push(FitCap());break;
                case BilateralTaskId.UnscrewLid:steps.Push(Twist());break;
                case BilateralTaskId.CarryTray:steps.Push(Carry());break;
                case BilateralTaskId.CutPotato:steps.Push(Cut());break;
                default:throw new System.InvalidOperationException("未知动作");
            }
        }
        static IEnumerator Rest(float seconds){
            for(int i=Mathf.CeilToInt(seconds/Time.fixedDeltaTime);i>0;i--)yield return Tick;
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
            Require(lab.ManualArms.TrySetHandControls(hand,channels));
        }

        void Aim(Side hand,Vector3 pos,Quaternion q)
        {
            Require(lab.ManualArms.TrySetWristTargetWorld(hand,pos,q,
                UpperLimbInputProvenance.KinematicInference,"physical_grasp_lab_desktop",out var ik),
                "IK "+hand+" "+(pos*1000).ToString("F2")+" "+lab.ManualArms.LastAdmissionError);
        }

        IEnumerator Reach(Side side,int id,Vector3 delta,float[] controls,float above=.028f,float yaw=0,float pitch=0,float roll=0)
        {
            var w=Wrist(side);
            var body=Item(id);
            int hand=side==Side.Left?0:1;
            bool lateGrip=id==609;
            lab.contactDriver.ManualIntent[hand]=!lateGrip;
            Pose(side,Digits());
            yield return Rest(.2f);
            var initial=w.rotation;
            var attitude0=Quaternion.Euler(pitch,0,roll)*initial;
            var turn=Quaternion.AngleAxis(yaw,Vector3.up);
            var q=turn*attitude0;
            delta=turn*delta;
            var start=w.position;
            // Approach the vertical rod from the open side of the pinch.
            // A vertical approach with the palm over the shaft is obstructed.
            var approach=Vector3.up*above;
            var goal=body.position-delta+approach;
            bool tilted=pitch!=0 || roll!=0;
            foreach(var dest in new[]{new Vector3(start.x,start.y,tilted?-.245f:Mathf.Min(-.245f,goal.z)),goal})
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
                Require(stable==3,"Pen approach did not settle before closing");
            }
            else yield return Rest(.35f);
            Pose(side,controls);
            yield return Rest(.45f);
            int descend=10;
            for(int k=1;k<=descend;k++)
            {
                Aim(side,goal-approach*(k/(float)descend),q);
                for(int n=0;n<3;n++) yield return Tick;
            }
            if(lateGrip)
            {
                yield return Rest(.16f);
                lab.contactDriver.ManualIntent[hand]=true;
            }
            yield return Rest(.25f);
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
                    yaw=angle;
                    ok=true;
                    break;
                }
                Require(ok,"no upright wrist pose "+id+" step "+j+" at "+((pos+shift*(j/(float)steps))*1000).ToString("F2"));
                for(int n=0;n<ticks;n++) yield return Tick;
                Require(Bound(id),"Lost "+id+" step "+j);
            }
            yield return Rest(.25f);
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
                yield return Rest(.16f);
            }
            Require(Bound(id),menu.Status);
        }

        static float[] Relax(float[] channels,float amount)
        {
            for(int f=2;f<5;f++){
                float bend=amount*(1f+.12f*(f-2));
                channels[4*f]=.27f*bend;
                channels[4*f+1]=.65f*bend;
                channels[4*f+2]=.43f*bend;
            }
            return channels;
        }
        static float[] Narrow()=>Relax(Digits(1,.22468f,.27399f,.91983f,.55802f,.48332f,.24166f,.03334f),.48f);

        // Both arms advance against the same physics clock.
        IEnumerator Together(IEnumerator left,IEnumerator right)
        {
            var l=new System.Collections.Generic.Stack<IEnumerator>();
            var r=new System.Collections.Generic.Stack<IEnumerator>();
            l.Push(left); r.Push(right);
            while(Advance(l) | Advance(r)) yield return Tick;
        }

        IEnumerator Withdraw(Side side)
        {
            var w=Wrist(side);
            var pos=w.position;
            var rot=w.rotation;
            bool pen=menu.Selected==BilateralTaskId.CapPen;
            Pose(side,Relax(Digits(),pen ? .44f : .24f));
            yield return Rest(.18f);
            for(int j=1;j<=16;j++)
            {
                float lateral=pen?(side==Side.Left?-4:4)*j:0;
                Aim(side,pos+V(lateral,Mathf.Min(j,8)*3,-Mathf.Max(j-8,0)*4),rot);
                for(int n=0;n<3;n++)yield return Tick;
            }
        }

        IEnumerator Carry()
        {

            var s=menu.ActiveSuite;
            var u=new Quaternion(.647047f,-.441828f,-.05317f,.619105f);
            var arms=lab.ManualArms;
            IEnumerator Move(Side side,Vector3 goal,Quaternion rot,int ticks){
                bool left=side==Side.Left;
                var start=left?arms.leftTarget:arms.rightTarget;
                if(left){goal.x=-goal.x;rot.y=-rot.y;rot.z=-rot.z;}
                Aim(side,goal,rot);
                var finish=left?arms.leftTarget:arms.rightTarget;
                for(int k=1;k<=ticks;k++){
                    var x=start;
                    for(int h=0;h<10;h++)x=x.With(h,Mathf.SmoothStep(start.Get(h),finish.Get(h),k/(float)ticks));
                    Require(arms.TrySetJointAngles(side,x,out _,out _));
                    yield return Tick;
                    Require(!s.TrayDropped&&!s.TrayTiltedSpill,"托盘失稳");
                }
                yield return HoldTicks(24);

            }
            IEnumerator Pair(Vector3 goal,Quaternion rot,int ticks){
                yield return Together(Move(Side.Left,goal,rot,ticks),Move(Side.Right,goal,rot,ticks));
            }
            lab.contactDriver.ManualIntent[0]=lab.contactDriver.ManualIntent[1]=false;
            Pose(Side.Left,Digits());Pose(Side.Right,Digits());
            var grip=new Quaternion(.05724702f,-.569807f,-.739078f,-.354692f);
            var curled=Digits(1,.42f,.04f,.86f,.035f,.015f,.015f,.5f,.14f,.075f,.06f,.5f,.125f,.11f,.08f,.5f,.17f,.2f,.10f,.5f);
            var fingers=new float[20];
            void Shape(float pinch){
                curled.CopyTo(fingers,0);
                for(int i=0;i<4;i++)fingers[i]=Mathf.Lerp(i==3?.1f:0,curled[i],pinch);
                Pose(Side.Left,fingers);Pose(Side.Right,fingers);
            }
            Phase="双手靠近两侧盘沿";
            yield return Pair(V(295,143,-365),Quaternion.AngleAxis(15,Vector3.up)*u,65);
            var flat=Quaternion.Euler(0,-25,0)*Quaternion.AngleAxis(10,Vector3.forward)*new Quaternion(-.30805748f,-.69264437f,-.60331936f,-.24768954f);
            yield return Pair(V(300,170,-375),flat,120);
            Shape(0);
            yield return Pair(V(405,120,-360),Quaternion.AngleAxis(20,Vector3.up)*grip,65);
            yield return Pair(V(385,40.5f,-360),Quaternion.AngleAxis(20,Vector3.up)*grip,35);
            yield return Pair(V(340,40,-360),Quaternion.AngleAxis(10,Vector3.up)*grip,40);
            yield return Pair(V(300.25f,40.55f,-360),grip,40);
            Phase="双手捏紧盘沿";
            for(int i=1;i<=16;i++){Shape(Mathf.SmoothStep(0,1,i/16f));yield return Tick;}
            // Curl the distal finger under the lip only after approaching from outside.
            for(int k=1;k<=24;k++){
                curled[5]=Mathf.Lerp(.015f,0.182f,k/24f);
                curled[6]=Mathf.Lerp(.015f,0.082f,k/24f);
                Shape(1);yield return Tick;
            }
            lab.contactDriver.ManualIntent[0]=lab.contactDriver.ManualIntent[1]=true;
            yield return HoldTicks(28);
            if(!Bound(s.Tray.Id)||!menu.TwoSupports){
                foreach(var h in new[]{FingerContactHand.Left,FingerContactHand.Right}){
                    if(lab.contactDriver.TryGetManualGraspProximity(h,s.Tray.Id,out var hit)){
                        var mm=Enumerable.Range(0,5).Select(n=>(hit.DistanceM((FingerContactFinger)n)*1000).ToString("F2"));
                        Debug.Log("[ADL Rim] "+h+" support="+hit.SupportMask+" mm="+string.Join(",",mm)+" "+hit.RejectionReason);
                    }
                }
                Require(false,"两侧盘沿未形成有效支撑");
            }
            var left=Wrist(Side.Left);var right=Wrist(Side.Right);
            var a=left.position;var b=right.position;
            var qa=left.rotation;var qb=right.rotation;
            void Shift(Vector3 offset){Aim(Side.Left,a+offset,qa);Aim(Side.Right,b+offset,qb);}
            Phase="双手捏住两边，水平提起";
            for(int k=1;k<=300;k++){
                Shift(V(0,Mathf.SmoothStep(0,47,k/300f),0));
                yield return Tick;
                Require(menu.TwoSupports&&!s.TrayDropped&&!s.TrayTiltedSpill,"提起不稳 "+k);
            }
            yield return HoldTicks(14);
            Require(s.Tray.Position.y>s.Tray.Initial.y+.035f,"未提离桌面");
            Phase="双手保持盘沿支撑，平稳前送";
            for(int k=1;k<=900;k++){
                Shift(V(0,47,Mathf.SmoothStep(0,112,k/900f)));
                yield return Tick;
                Require(Bound(s.Tray.Id)&&menu.TwoSupports&&!s.TrayDropped&&!s.TrayTiltedSpill,"盘沿支撑不稳 "+k);
            }
            Phase="双手托稳";
            yield return HoldTicks(50);
            Require(menu.TwoSupports&&menu.HasScored,menu.Status);
        }

        static IEnumerator HoldTicks(int count)
        {
            while(count-->0)yield return Tick;
        }
        static float[] HalfClose(float[] grip,float fraction)
        {
            var f=(float[])grip.Clone();
            for(int i=0;i<f.Length;i++) if(i%4!=3) f[i]*=fraction;
            return f;
        }
        // One reference per motion. The editor can compare candidate wrist
        // frames without changing the next action or the default pose.
        Quaternion cutPivot=Quaternion.Euler(0,-5,0);
        Vector4 indexFold=new Vector4(.25f,.82f,.96f,.02f);
        IEnumerator Cut()
        {
            // Fold the distal joints before lowering the palm. The proximal
            // joint remains above the shoulder. Contact still requires real
            // opposing pads on the uncut end.
            Vector4 fold=indexFold;
            var left=Digits(.82f,.51f,.55f,.35f,fold.x+.08f,fold.y,fold.z,fold.w,.49f,.76f,.71f,.5f,.56f,.79f,.66f,.5f,.69f,.78f,.66f,.5f);
            var right=Digits(.71f,.41f,.46f,.34f,.528f,.868f,.588f,.5f,.564f,.904f,.614f,.5f,.612f,.942f,.662f,.5f,.629f,.889f,.569f,.5f);
            var home=Item(605).position;
            var food=Item(603).position;
            // Approach from the uncut end, keeping the index finger clear of the cutting hull.
            // Approach across the short axis, leaving the middle finger
            // on the round end and the extended index away from the blade.
            var pivot=cutPivot;
            var l=food+pivot*V(-58.15f,55.7f,-115f);
            var r=home+V(-62.95979f,56.81898f,-92.26412f);
            var ql=pivot*new Quaternion(.647047f,.441828f,.05317f,.619105f);
            var qr0=new Quaternion(.647047f,-.441828f,-.05317f,.619105f);
            var qr=new Quaternion(.53216062f,-.13374599f,-.43571398f,.7134917f);
            Phase="左手对准土豆 · 右手对准刀柄";
            Pose(Side.Left,Digits());Pose(Side.Right,Digits());
            yield return HoldTicks(10);
            var up=V(0,48,0);
            var lp=V(-160,132,-297);
            var rp=V(160,132,-297);
            var arms=lab.ManualArms;
            var restLeft=arms.leftTarget;var restRight=arms.rightTarget;
            // Interpolate in joint space through the wrist IK gap. Each endpoint
            // is solved independently and every step still goes through arm guards.
            IEnumerator ReachPair(Vector3 a,Vector3 c,Quaternion q,int n,bool rest=false)
            {
                var la=arms.leftTarget;var ra=arms.rightTarget;
                if(!rest){Aim(Side.Left,a,ql);Aim(Side.Right,c,q);}
                var lb=rest?restLeft:arms.leftTarget;var rb=rest?restRight:arms.rightTarget;
                for(int j=1;j<=n;j++)
                {
                    float u=j/(float)n;
                    var lt=la;var rt=ra;
                    for(int i=0;i<10;i++)
                    {
                        lt=lt.With(i,Mathf.Lerp(la.Get(i),lb.Get(i),Mathf.SmoothStep(0,1,Mathf.Min(1,u*1.1f))));
                        rt=rt.With(i,Mathf.Lerp(ra.Get(i),rb.Get(i),Mathf.SmoothStep(0,1,u)));
                    }
                    Require(arms.TrySetJointAngles(Side.Left,lt,out _,out _));
                    Require(arms.TrySetJointAngles(Side.Right,rt,out _,out _));
                    yield return Tick;
                }
                yield return HoldTicks(6);
            }
            yield return ReachPair(lp,rp,qr0,46);
            yield return ReachPair(l+up,r+up,qr,78);
            Phase="左手扣稳土豆 · 右手包握刀柄";
            var pre=HalfClose(Digits(.77f,.49f,.53f,.34f,0,0,0,.5f,.36f,.68f,.63f,.5f,.47f,.73f,.58f,.5f,.65f,.72f,.60f,.5f),.87f);
            for(int i=0;i<4;i++)pre[4+i]=fold[i];
            // Leave the middle finger raised until the thumb and the folded
            // index have reached the short end. Close it with the other pads.
            pre[8]=.09f; pre[9]=.25f; pre[10]=.22f;
            Pose(Side.Left,pre);Pose(Side.Right,HalfClose(right,.70f));
            yield return HoldTicks(24);
#if UNITY_EDITOR
            bool audit=!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("NEURALIFE_FINE_PINCH_EVIDENCE_DIR"));
            var anchor=Item(603);
            float worst=0;
#endif
            // Skirt the shoulder before the descending index reaches it.
            // Subtract any motion of the loose workpiece away from the grasp
            // target. Return to the original target for closure, on the same
            // schedule. All intermediate commands still pass the arm guards.
            var away=Vector3.ProjectOnPlane(-menu.ActiveSuite.CutAxis,Vector3.up).normalized;
            var shoulder=Item(603);
            for(int j=1;j<=56;j++)
            {
                float separation=Vector3.Dot(food-shoulder.position,away);
                float offset=Mathf.Clamp(.0044f-separation,0f,.0044f);
                float retreat=offset*Mathf.SmoothStep(0,1,Mathf.Min(j/16f,(56-j)/12f));
                Aim(Side.Left,l+up*(1-Mathf.SmoothStep(0,1,j/46f))+away*retreat,ql);
                Aim(Side.Right,r+up*(1-Mathf.SmoothStep(0,1,j/56f)),qr);
                yield return Tick;
#if UNITY_EDITOR
                if(!audit)continue;
                var wrist=Wrist(Side.Left);
                float delta=0;
                for(int k=0;k<10;k++)delta=Mathf.Max(delta,Mathf.Abs(arms.leftTarget.Get(k)-arms.LeftCurrent.Get(k)));
                bool increasing=delta>worst+.1f;
                worst=Mathf.Max(worst,delta);
                if(j==1 || j%4==0 || increasing)
                {
                    lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,603,out var contact);
                    Debug.Log($"[CutApproach] j={j} step={lab.ManualStep} targetMm={l*1000:F5} foodMm={anchor.position*1000:F5} up={anchor.up:F6} wristMm={wrist.position*1000:F5} dq={delta:F4} angle={Quaternion.Angle(wrist.rotation,ql):F4} extra={arms.IsCarryLimited(Side.Left)} table={arms.IsGraspTableLimited(Side.Left)} collision={arms.CollisionMotionLimited} retreatMm={retreat*1000:F4} gaps={contact.DistanceM((FingerContactFinger)0)*1000:F4},{contact.DistanceM((FingerContactFinger)1)*1000:F4}");
                }
#endif
            }
            yield return HoldTicks(12);
            Pose(Side.Left,left);
            lab.contactDriver.ManualIntent[0]=true;
            yield return HoldTicks(10);
#if UNITY_EDITOR
            if(audit && lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,603,out var grasp))
            {
                var gaps=string.Join(" ",Enumerable.Range(0,5).Select(i=>(grasp.DistanceM((FingerContactFinger)i)*1000).ToString("F4")));
                Debug.Log($"[CutSeat] step={lab.ManualStep} bound={Bound(603)} gapMm={gaps} mask={grasp.SupportMask} reason={grasp.RejectionReason}");
            }
#endif
            Require(Bound(603),"左手未稳住土豆");
            Pose(Side.Right,right);
            lab.contactDriver.ManualIntent[1]=true;
            yield return HoldTicks(22);
            Require(Bound(603)&&Bound(605),"未握稳土豆或刀柄");
            // Hold the measured closure instead of driving the fingertips further
            // into the handle as the spring joint changes load.
            var closure=(float[])lab.ManualSampler(Side.Right).handDriver.LastControls.Clone();
            Pose(Side.Right,closure);
            food=Item(603).position;
            var current=home;
            IEnumerator Move(Vector3 goal,int steps)
            {
                for(int j=1;j<=steps;j++)
                {
                    // Short acceleration ramps with constant speed through the cut.
                    float u=j/(float)steps;
                    const float ramp=.16f;
                    float x=Mathf.Min(u,1-u);
                    float travel=(x<ramp ? x*x/(2*ramp) : x-ramp*.5f)/(1-ramp);
                    Aim(Side.Right,r+(Vector3.Lerp(current,goal,u<.5f?travel:1-travel)-home),qr);
                    yield return Tick;
                    Require(Bound(603)&&Bound(605),"土豆或刀柄脱手");
                }
                current=goal;
                yield return HoldTicks(3);
            }
            Phase="抬刀";
            var raised=home+V(0,90,0);
            yield return Move(raised,100);
            for(int k=0;k<3;k++)
            {
                Phase="刀刃对准土豆右端 · 第 "+(k+1)+" 刀";
                var high=new Vector3(food.x,raised.y,food.z)+Quaternion.Euler(0,55,0)*V(174,0,105-13*k);
                yield return Move(high,k==0?72:22);
                Phase="垂直下切 · 第 "+(k+1)+" 刀";
                yield return Move(high-V(0,90,0),126);
                Require(menu.ActiveSuite.SliceThicknessesM.Count==k+1,menu.Status);
                Phase="抬离切面";
                yield return Move(high,100);
            }
            Phase="放回刀具再松手";
            // Leave a clear landing zone to the right of the detached slices.
            var park=V(63,0,40);
            yield return Move(raised+park,196);
            yield return Move(home+park,134);
            Require(Vector3.Distance(home+park,Item(605).position)<.006f,"刀未放回");
            lab.contactDriver.ManualIntent[1]=false;
            Pose(Side.Right,HalfClose(right,.45f));
            yield return HoldTicks(10);
            lab.contactDriver.ManualIntent[0]=false;
            Pose(Side.Left,HalfClose(left,.45f));
            yield return HoldTicks(18);
            yield return ReachPair(l+up,r+park+up,qr,42);
            Pose(Side.Left,Digits());Pose(Side.Right,Digits());
            yield return ReachPair(lp,rp,qr0,84);
            yield return ReachPair(lp,rp,qr0,46,true);
            yield return HoldTicks(22);
            Require(!menu.HasAnyBinding&&menu.HasScored,menu.Status);
        }

        IEnumerator Twist()
        {
            var twist=Digits(.77237f,.58646f,.78194f,.07837f,.62072f,.6485f,.63192f,0,.6888f,.4936f,.346f,.187f);
            // Use the reachable arc (-8 to -30) while keeping the elbow below its limit.
            // Reset above the lid. Keep the actual contact, IK and lift gates intact.
            const float startYaw=-8, arc=22;
            for(int f=3;f<=4;f++){twist[f*4]=.18f;twist[f*4+1]=.44f;twist[f*4+2]=.3f;}
            Phase="右手从上方接近盖缘";
            yield return Reach(Side.Right,607,V(-79,-85.85f,107.4f),twist,0,startYaw-arc);
            var approach=Wrist(Side.Right).position;
            var attitude=Wrist(Side.Right).rotation;


            Phase="左手环握瓶身";
            var side=new Quaternion(.26821988f,.80328663f,.45328279f,.27807087f);
            var waiting=V(-251,97,-248);
            var grasp=Item(606).position+V(-96,-3,-100);
            var joints=lab.ManualArms.leftTarget;
            for(int k=4;k<7;k++)joints=joints.With(k,0);
            Require(lab.ManualArms.TrySetJointAngles(Side.Left,joints,out _,out _));
            Pose(Side.Left,Digits(.25f,.22f,.18f,.06f,.06f,.17f,.12f,.5f,.06f,.17f,.12f,.5f,.06f,.17f,.12f,.5f,.06f,.17f,.12f,.5f));
            yield return HoldTicks(32);
            Aim(Side.Left,waiting,side);
            yield return HoldTicks(42);
            for(int j=1;j<=56;j++){
                Aim(Side.Left,Vector3.Lerp(waiting,grasp,Mathf.SmoothStep(0,1,j/56f)),side);
                yield return Tick;
            }
            yield return HoldTicks(15);
            Pose(Side.Left,Digits(.7f,.45f,.45f,.16f,.18f,.68f,.38f,.5f,.24f,.65f,.37f,.5f,.25f,.75f,.33f,.5f,.32f,.68f,.3f,.5f));
            yield return HoldTicks(35);
            Pose(Side.Left,Digits(.7f,.45f,.45f,.48f,.18f,.68f,.38f,.5f,.252f,.65f,.37f,.5f,.25f,.75f,.33f,.5f,.332f,.68f,.3f,.5f));
            lab.contactDriver.ManualIntent[0]=true;
            yield return HoldTicks(18);
            Require(Bound(606),"左手未握稳瓶身");
            Pose(Side.Left,(float[])lab.ManualSampler(Side.Left).handDriver.LastControls.Clone());
            Phase="左手固定，右手握盖";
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
            Require(Bound(606)&&Bound(607),"起始接触 瓶身="+Bound(606)+" 盖="+Bound(607));
            var w=Wrist(Side.Right);
            var initial=w.rotation;
            var delta=lid.position-w.position;
            var jar=Item(606);
            var loose=HalfClose(twist,.78f);
            var fingers=new float[20];
            void Pinch(float amount){
                for(int i=0;i<fingers.Length;i++)fingers[i]=Mathf.SmoothStep(loose[i],twist[i],amount);
                fingers[0]+=.075f*amount;
                fingers[4]+=.015f*amount;
                Pose(Side.Right,fingers);
            }
            yield return Travel(Side.Right,607,V(0,.1f,0),2,8);
            for(int cycle=0;cycle<80 && menu.Turns<3;cycle++)
            {
                // Stay in the current grasp frame while steering the centre
                // gradually back over the jar. Never teleport the free body.
                Phase="右手逆时针旋拧";
                var center=lid.position;
                var axis=jar.up;
                var drift=Vector3.ProjectOnPlane(jar.position-center,axis);
                var steer=Vector3.ClampMagnitude(drift*.5f,.0008f);
                delta=lid.position-w.position;
                var baseline=menu.Turns;
                for(int j=1;j<=40;j++)
                {
                    float u=Mathf.SmoothStep(0,1,j/40f);
                    var turn=Quaternion.AngleAxis(-u*arc,axis);
                    Aim(Side.Right,center+steer*u-turn*delta,turn*initial);
                    yield return HoldTicks(2);
                    Require(Bound(606)&&Bound(607),"旋转时脱手，轮次 "+cycle+" step "+j);
                }
                for(int n=0;n<6;n++) yield return Tick;
                if(cycle>=1) Require(menu.Turns>baseline+.001f,"本次握持未产生实际转动");
                if(menu.Turns>=3) break;
                Phase="左手保持，右手松指退让";
                lab.contactDriver.ManualIntent[1]=false;
                for(int j=1;j<=12;j++){Pinch(1-j/12f);yield return Tick;}
                Require(Bound(606)&&!Bound(607),"换握前未松盖或瓶身脱手");
                var from=w.position;
                var orientation=w.rotation;
                var raised=lid.position+jar.up*.0167f;
                for(int j=1;j<=18;j++){
                    Aim(Side.Right,Vector3.Lerp(from,raised-Quaternion.AngleAxis(-arc,axis)*seatOffset,
                        Mathf.SmoothStep(0,1,j/18f)),orientation);
                    yield return Tick;
                }
                Phase="抬指回腕 · 第 "+(cycle+1)+" 次换握";
                for(int j=1;j<=26;j++){
                    var reset=Quaternion.AngleAxis(Mathf.SmoothStep(-arc,0,j/26f),axis);
                    Aim(Side.Right,raised-reset*seatOffset,reset*attitude);
                    yield return HoldTicks(2);
                    Require(Bound(606)&&!Bound(607),"回腕时接触异常");
                }
                Phase="沿瓶轴落指，重新包握盖缘";
                for(int k=1;k<=32;k++){
                    float u=Mathf.SmoothStep(0,1,k/32f);
                    Aim(Side.Right,lid.position-seatOffset+jar.up*(.0167f*(1-u)),attitude);
                    Pinch(Mathf.InverseLerp(.25f,1,u));
                    yield return Tick;
                }
                lab.contactDriver.ManualIntent[1]=true;
                yield return HoldTicks(16);
                initial=w.rotation;
                Require(Bound(606)&&Bound(607),"未重新握稳盖缘，第 "+(cycle+1)+" 次");
                Pose(Side.Right,(float[])lab.ManualSampler(Side.Right).handDriver.LastControls.Clone());
                // Leave axial headroom for the wobble of the loaded cap.
                yield return Travel(Side.Right,607,V(0,.1f,0),2,7);
            }
            Require(menu.Turns>=3,"旋转未达到三圈");
            Require(!menu.HasScored);
            // Lift vertically from the actual unlocked wrist pose. Unwinding
            // here moves the raised elbow beyond its reachable workspace.
            Phase="旋开后上提";
            var unlockedPosition=w.position;
            var unlockedRotation=w.rotation;
            for(int j=1;j<=24;j++)
            {
                Aim(Side.Right,unlockedPosition+jar.up*(.002f*j),unlockedRotation);
                for(int n=0;n<7;n++) yield return Tick;
                Require(Bound(606)&&Bound(607));
            }
            for(int n=0;n<28;n++) yield return Tick;
            Require(menu.HasScored);
        }

        IEnumerator FitCap()
        {
            var pen=Item(608);
            var cap=Item(609);
            var pinch=Relax(Digits(.83076f,0,.33375f,1,.39966f,.56468f,.49555f,.38557f),.26f);
            var lq=new Quaternion(.68912f,.44008f,.08678f,.56914f).normalized;
            var rq=new Quaternion(.68912f,-.44008f,-.08678f,.56914f).normalized;
            var left=cap.position+V(-90,65.95f,-134.4f);
            var right=pen.position+V(112,62.6f,-135.65f);
            Phase="从上方靠近平放的笔帽和笔杆";

            Pose(Side.Left,pinch);Pose(Side.Right,pinch);
            yield return HoldTicks(20);
            Aim(Side.Left,left+V(0,35,0),lq);
            Aim(Side.Right,right+V(0,35,0),rq);
            yield return HoldTicks(86);
            Phase="捏住笔帽和笔杆";
            for(int j=1;j<=40;j++){
                var lift=V(0,35*Mathf.SmoothStep(1,0,j/40f),0);
                Aim(Side.Left,left+lift,lq);
                Aim(Side.Right,right+lift,rq);
                yield return Tick;
            }
            yield return HoldTicks(12);
            lab.contactDriver.ManualIntent[0]=lab.contactDriver.ManualIntent[1]=true;
            yield return HoldTicks(16);
            Require(Bound(608)&&Bound(609),"未握稳笔或笔帽");
            Phase="提起并对正笔尖";
            yield return Together(Travel(Side.Left,609,V(36,42,0),24,3),Travel(Side.Right,608,V(-42,44,0),24,3));
            yield return Travel(Side.Right,608,cap.position+V(110,0,0)-pen.position,18,4);
            Phase="沿轴线套入";
            yield return Travel(Side.Right,608,cap.position+V(56,0,0)-pen.position,54,3);
            Require(menu.CapRetained && menu.ActiveSuite.CapLatched,"笔帽尚未沿轴锁合");
            Phase="双手平放，松开后退手";
            var down=V(0,8.5f,0)-Vector3.up*cap.position.y;
            yield return Together(Travel(Side.Left,609,down,32,3),Travel(Side.Right,608,down,32,3));
            Require(menu.CapRetained,"放下时笔帽松脱");
            for(int h=1;h>=0;h--){
                lab.contactDriver.ManualIntent[h]=false;
                Require(lab.TrySetManualGripPose(h==1?Side.Right:Side.Left,h==1?608:609,null));
                yield return HoldTicks(10);
            }
            Require(!menu.HasAnyBinding && menu.CapRetained,"松手后检查笔帽");
            yield return Together(Withdraw(Side.Left),Withdraw(Side.Right));
            Require(menu.CapRetained,"退手后检查笔帽");
        }
    }
}
