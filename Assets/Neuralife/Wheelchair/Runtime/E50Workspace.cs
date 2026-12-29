using UnityEngine;

namespace Neuralife.Wheelchair
{
    public enum ReachState { Off, NotParked, Occluded, Blocked, EndpointOut, PathOut, Ready, Complete }
    public enum ReachStage { Pickup, Lift, Transport, Lower }

    // Values only. This interface never conveys an entry ticket, score or control authority.
    public interface IE50ReachReader { ReachAdvice ReachAdvice { get; } }

    public readonly struct ReachAdvice
    {
        public readonly ReachState State;
        public readonly ReachStage Stage;
        public readonly float Margin, SuggestedMargin, SuggestedYaw;
        public readonly int Slot;
        public readonly bool HasSuggestion, Locked, Batch;
        public readonly Vector3 SuggestedAxle;
        public readonly string Obstacle;
        internal ReachAdvice(ReachState state,bool batch,bool locked,float margin=0,int slot=0,
            ReachStage stage=default,string obstacle=null,Vector3? target=null,float yaw=0,float better=0)
        {
            State=state; Batch=batch; Locked=locked; Margin=margin; Slot=slot;
            Stage=stage; Obstacle=obstacle; HasSuggestion=target.HasValue && !locked;
            SuggestedAxle=HasSuggestion?target.Value:default;
            SuggestedYaw=HasSuggestion?yaw:0; SuggestedMargin=HasSuggestion?better:0;
        }
    }

    // The shoulder is the same geometric proxy used by TableCup. Measured human
    // reach, full arm IK and control of an actual chair are outside this model.
    public sealed class E50Workspace
    {
        public static Vector3 ShoulderLocal(WheelchairProfile p) =>
            new Vector3(.18f,1.04f+(p.IsE50 ? p.seatHeight-.49f : 0),0);

        public static float Margin(Vector3 shoulder,Vector3 centre,float reach) =>
            reach-Mathf.Max(Vector3.Distance(shoulder,centre),Vector3.Distance(shoulder,centre+TableCup.GripOffset));

        internal struct Route
        {
            internal Vector3 Start,End;
            internal float LiftY;
            internal Transform Cup,Pad;
            internal bool Done;
            internal int Slot;
        }

        internal struct Check
        {
            internal ReachState State;
            internal ReachStage Stage;
            internal float Margin,Pickup,Raise,Transport,Lower;
            internal string Obstacle;
            internal int Slot;
            internal void Measure(Vector3 shoulder,Vector3 point,float reach,ReachStage stage)
            {
                float gap=E50Workspace.Margin(shoulder,point,reach);
                switch(stage)
                {
                    case ReachStage.Pickup: Pickup=Mathf.Min(Pickup,gap);break;
                    case ReachStage.Lift: Raise=Mathf.Min(Raise,gap);break;
                    case ReachStage.Transport: Transport=Mathf.Min(Transport,gap);break;
                    case ReachStage.Lower: Lower=Mathf.Min(Lower,gap);break;
                }
                if(gap<Margin) { Margin=gap;Stage=stage; }
            }
        }

        internal readonly Route[] Routes=new Route[3];
        internal readonly Check[] Checks=new Check[3];
        internal int Count { get; private set; }
        readonly WheelchairIndoor room;
        readonly Camera camera;
        readonly RaycastHit[] hits=new RaycastHit[24];
        readonly Collider[] overlaps=new Collider[24];
        readonly Check[] scratch=new Check[3];
        readonly TableCup desk;
        Transform singleCup,singlePad,shelf;
        bool live;
        readonly int[] destination={0,1,2};
        const int Layers=1 | (1<<2);
        const float MinGain=.001f;
        internal E50Workspace(WheelchairIndoor room,Camera camera)
        {
            this.room=room; this.camera=camera; desk=room.Cup;
            singleCup=room.transform.Find("Cup reference");
            singlePad=room.transform.Find("Placement pad");
        }

        // Keep the remaining pads unique when the player assigns a different
        // destination. A completed pad owns a cup ID, not its array index.
        void Assign(int slot,int pad)
        {
            int previous=System.Array.IndexOf(destination,pad);
            destination[previous]=destination[slot];
            destination[slot]=pad;
        }

        void ReadLayout(bool three)
        {
            live=room.AtTable && (!three || desk.Multi);
            Count=three?3:1;
            for(int i=0;i<3;i++)destination[i]=i;
            if(live && three)
            {
                if(desk.Batch)
                    for(int i=0;i<3;i++)
                    for(int j=0;j<3;j++)
                        if(desk.PadOwner(j+1)==TableCup.BodyId(i+1))Assign(i,j);
                if(desk.SelectedSlot>0 && desk.SelectedPad>0)Assign(desk.SelectedSlot-1,desk.SelectedPad-1);
            }
            if(!shelf)shelf=room.transform.Find("Placement shelf");
            for(int i=0;i<Count;i++)
            {
                int padIndex=destination[i];
                bool placed=live && desk.Batch && desk.PadOwner(padIndex+1)==TableCup.BodyId(i+1);
                Transform cup=three ? (live?desk.Options[i]:null) :
                    live && desk.Guided && desk.SelectedSlot>0?desk.Options[desk.SelectedSlot-1]:singleCup;
                Transform pad=three ? (live?desk.Pads[padIndex]:null) : singlePad;
                var from=live?cup.position:three?desk.LayoutCup(i):desk.SingleStart;
                var end=live?pad.position:three?desk.LayoutPad(i,true):desk.SinglePad;
                end.y+=desk.PadRestHeight;
                Routes[i]=new Route {Start=from,End=end,Cup=cup,Pad=pad,Done=placed,
                    LiftY=three?end.y+.14f:desk.SingleStart.y+(live && desk.Guided?.14f:.04f),
                    Slot=three?padIndex+1:2};
            }
        }

        // Ignore the previous tray while previewing the next layout, never a
        // wall, a foreign prop, another active cup, or an occupied destination.
        bool PreviewProp(Transform t)
        {
            if(live)return false;
            if(t==shelf || t==singlePad || t.IsChildOf(singleCup))return true;
            if(desk.Options!=null)
                for(int i=0;i<desk.Options.Length;i++)
                    if(t.IsChildOf(desk.Options[i]) || t==desk.Pads[i])return true;
            return false;
        }

        string FirstBarrier(Vector3 a,Vector3 b,float radius,Route route)
        {
            Vector3 delta=b-a;
            float distance=delta.magnitude;
            if(distance<.0001f)return null;
            int count=radius>0?
                Physics.SphereCastNonAlloc(a,radius,delta/distance,hits,distance,Layers,QueryTriggerInteraction.Ignore):
                Physics.RaycastNonAlloc(a,delta/distance,hits,distance,Layers,QueryTriggerInteraction.Ignore);
            if(count==hits.Length)return "crowded";
            float nearest=distance;
            string name=null;
            for(int i=0;i<count;i++)
            {
                var t=hits[i].transform;
                if(hits[i].distance>=nearest || PreviewProp(t) || t==route.Pad ||
                    route.Cup && t.IsChildOf(route.Cup))continue;
                nearest=hits[i].distance;
                name=t.name;
            }
            return name;
        }

        string Visibility(Vector3 eye,Quaternion facing,Vector3 target,Route r)
        {
            var local=Quaternion.Inverse(facing)*(target-eye);
            float half=local.z*Mathf.Tan(camera.fieldOfView*Mathf.Deg2Rad*.5f);
            if(local.z<camera.nearClipPlane || Mathf.Abs(local.y)>half || Mathf.Abs(local.x)>half*camera.aspect)
                return "outside_view";
            return FirstBarrier(eye,target,0,r);
        }

        // Independent of the live collision guard. Never call Move or relocate the
        // chair to query a hypothetical pose. Check every body box and door tail.
        internal bool ClearPose(Vector3 position,Quaternion rotation)
        {
            room.Task.MeasureDockPose(position,rotation,rotation.eulerAngles.y,out float error,out float heading);
            if(!(error<=.1f && Mathf.Abs(heading)<=10))return false;
            Vector3 right=rotation*Vector3.right, forward=rotation*Vector3.forward;
            foreach(var part in room.Guard.Envelope)
            {
                Vector3 c=position+rotation*part.localPosition, e=part.localScale*.5f;
                if(c.z-Mathf.Abs(right.z)*e.x-Mathf.Abs(forward.z)*e.z<=3.06f ||
                    Physics.CheckBox(c,e,rotation,1,QueryTriggerInteraction.Ignore))return false;
            }
            return true;
        }

        bool ClearAdjustment(Vector3 p,Quaternion q,Vector3 proposed,float angle)
        {
            Vector3 delta=proposed-p;
            if(angle!=0)
            {
                // Bound all intermediate rotation by the maximum half-step
                // corner displacement in XZ, without inflating the tyre in Y.
                int n=Mathf.CeilToInt(Mathf.Abs(angle)*2);
                for(int i=0;i<n;i++)
                {
                    var mid=q*Quaternion.Euler(0,angle*(i+.5f)/n,0);
                    foreach(var part in room.Guard.Envelope)
                    {
                        var e=part.localScale*.5f;
                        float skin=(part.localPosition.magnitude+e.magnitude)*Mathf.Abs(angle)*Mathf.Deg2Rad/(2*n);
                        if(Physics.CheckBox(p+mid*part.localPosition,e+new Vector3(skin,0,skin),mid,1,QueryTriggerInteraction.Ignore))
                            return false;
                    }
                }
            }
            else if(delta.sqrMagnitude>0)
                foreach(var part in room.Guard.Envelope)
                    if(Physics.BoxCast(p+q*part.localPosition,part.localScale*.5f,delta.normalized,q,delta.magnitude,1,
                        QueryTriggerInteraction.Ignore))return false;
            return true;
        }

        string PathBarrier(Vector3 shoulder,Vector3 point,Route route)
        {
            // Sample a thin forearm corridor and cup body in addition to the centre ray.
            // The table, shelf and destination are legitimate supports at rest.
            string body=FirstBarrier(shoulder,point+TableCup.GripOffset,.012f,route);
            if(body!=null)return body;
            int n=Physics.OverlapSphereNonAlloc(point,desk.Radius,overlaps,Layers,QueryTriggerInteraction.Ignore);
            if(n==overlaps.Length)return "crowded";
            for(int j=0;j<n;j++)
            {
                var part=overlaps[j].transform;
                if(PreviewProp(part) || part==route.Pad || route.Cup && part.IsChildOf(route.Cup))continue;
                return part.name;
            }
            return null;
        }

        Check Inspect(Route r,Vector3 shoulder,Vector3 eye,Quaternion facing)
        {
            if(r.Done)return new Check { State=ReachState.Complete,Slot=r.Slot };
            float reach=room.tableReachMetres;
            var c=new Check {State=ReachState.Ready,Margin=float.PositiveInfinity,Slot=r.Slot,
                Pickup=float.PositiveInfinity,Raise=float.PositiveInfinity,Transport=float.PositiveInfinity,Lower=float.PositiveInfinity};
            string sight=Visibility(eye,facing,r.Start,r);
            var barrierStage=sight==null?ReachStage.Lower:ReachStage.Pickup;
            sight??=Visibility(eye,facing,r.End-Vector3.up*(desk.PadRestHeight-.001f),r);
            string obstruction=null;
            var point=r.Start;
            for(int phase=0;phase<4;phase++)
            {
                var to=phase==0?r.Start:phase==1?new Vector3(r.Start.x,r.LiftY,r.Start.z):
                    phase==2?new Vector3(r.End.x,r.LiftY,r.End.z):r.End;
                int count=Mathf.Max(1,Mathf.CeilToInt(Vector3.Distance(point,to)/.02f));
                for(int sample=1;sample<=count;sample++)
                {
                    Vector3 at=Vector3.Lerp(point,to,(float)sample/count);
                    c.Measure(shoulder,at,reach,(ReachStage)phase);
                    if(obstruction==null && sight==null)
                    {
                        obstruction=PathBarrier(shoulder,at,r);
                        if(obstruction!=null)barrierStage=(ReachStage)phase;
                    }
                }
                point=to;
            }
            if(sight!=null || obstruction!=null)c.Stage=barrierStage;
            bool ends=c.Pickup<0 || Margin(shoulder,r.End,reach)<0;
            if(sight!=null){ c.State=ReachState.Occluded;c.Obstacle=sight; }
            else if(obstruction!=null){c.State=ReachState.Blocked;c.Obstacle=obstruction;}
            else if(ends)c.State=ReachState.EndpointOut;
            else if(c.Margin<0)c.State=ReachState.PathOut;
            return c;
        }

        static int Rank(ReachState state) => state==ReachState.Occluded || state==ReachState.Blocked ? 3 :
            state==ReachState.EndpointOut || state==ReachState.PathOut ? 2 : state==ReachState.Ready?1:0;

        Check Examine(Vector3 position,Quaternion rotation,Check[] results)
        {
            var shoulder=position+rotation*ShoulderLocal(room.profile);
            var eye=position+rotation*Vector3.up*room.profile.EffectiveEyeHeight;
            var facing=rotation*camera.transform.localRotation;
            var worst=new Check {State=ReachState.Complete,Margin=float.PositiveInfinity};
            for(int i=0;i<Count;i++)
            {
                var c=results[i]=Inspect(Routes[i],shoulder,eye,facing);
                if(Rank(c.State)>Rank(worst.State) || Rank(c.State)==Rank(worst.State) && c.Margin<worst.Margin)worst=c;
            }
            return worst;
        }

        internal ReachAdvice Evaluate(Vector3 p,Quaternion q,bool three,bool locked,bool search)
        {
            ReadLayout(three);
            var current=Examine(p,q,Checks);
            if(search && !ClearPose(p,q))search=false;
            Vector3? best=null;
            float yaw=0, improved=0, cost=float.PositiveInfinity;
            if(search && !locked && current.State!=ReachState.Ready && current.State!=ReachState.Complete)
            {
                void Consider(Vector3 delta,float angle)
                {
                    var candidate=p+q*delta;
                    var turn=q*Quaternion.Euler(0,angle,0);
                    if(!ClearPose(candidate,turn) || !ClearAdjustment(p,q,candidate,angle))return;
                    var test=Examine(candidate,turn,scratch);
                    if(test.State!=ReachState.Ready || test.Margin<.002f || test.Margin<current.Margin+MinGain)return;
                    // Prefer a small forward correction over a multi-point lateral
                    // manoeuvre. A lateral target is a parking offset, never a strafe.
                    float effort=delta.magnitude+Mathf.Abs(delta.x)+.010f*Mathf.Abs(angle);
                    if(effort>cost || effort==cost && test.Margin<=improved)return;
                    cost=effort; best=candidate; yaw=turn.eulerAngles.y; improved=test.Margin;
                }
                for(int sign=-1;sign<=1;sign+=2)
                {
                    Consider(Vector3.forward*(sign*.025f),0);
                    Consider(Vector3.forward*(sign*.05f),0);
                    Consider(Vector3.right*(sign*.025f),0);
                    Consider(Vector3.right*(sign*.05f),0);
                    Consider(Vector3.zero,sign*2);
                    Consider(Vector3.zero,sign*5);
                }
            }
            return new ReachAdvice(current.State,three,locked,current.State==ReachState.Complete?0:current.Margin,current.Slot,current.Stage,current.Obstacle,best,yaw,improved);
        }
    }
}
