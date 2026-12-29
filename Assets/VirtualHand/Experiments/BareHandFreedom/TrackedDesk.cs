// W02 contact subset for the standalone Goose Cove sensor. No D task suite or XR routing.
using System;
using UnityEngine;
using UnityEngine.UI;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;

namespace Neuralife.VirtualHand.TrackedTasks
{
    internal enum SeatedHandSide { Left,Right }
    internal class BilateralProp
    {
        public string Name;
        public GameObject Root;
        public Rigidbody Body;
        public Collider Collider;
        /// <summary>World-space collider size recorded at build time;
        /// EditMode has no physics refresh, so bounds are computed
        /// from this instead of Collider.bounds.</summary>
        public Vector3 Size;
        public int SupportMask;
        public bool Held;
        public SeatedHandSide? Holder;
        /// <summary>Second grip for two-hand carries (the tray).</summary>
        public SeatedHandSide? SecondHolder;

        public Vector3 Position => Root.transform.position;
        public Quaternion Rotation => Root.transform.rotation;

        public PhysicalGraspBody Profile;
        public int Id => Profile.objectId;
        public Vector3 Initial;
        public Quaternion InitialRotation;
        public void ClearOwnership()
        {
            SupportMask=0;
            Holder = SecondHolder = null;
            Held = false;
        }
    }

    internal static class SphereGeometry
    {
        static readonly float[] Radii = { .0092f, .0079f, .0081f, .0077f, .0069f };
        internal const float MaxPadPush=.014f;
        internal static float PadRadius(int finger,float width) =>
            Radii[finger]*Mathf.Clamp(width/.062f,.65f,1.4f)*.95f;

        internal static float SegmentRadius(float pad,int fromTip) =>
            pad*(fromTip==0?1:fromTip==1?1/.95f:1.1f/.95f);

        internal static float BoxGap(Vector3 v,Vector3 half,out Vector3 normal)
        {
            var q=new Vector3(Mathf.Abs(v.x),Mathf.Abs(v.y),Mathf.Abs(v.z))-half;
            var edge=Vector3.Max(q,Vector3.zero);
            var axis=edge.sqrMagnitude>1e-12f?edge.normalized:
                q.x>=q.y && q.x>=q.z?Vector3.right:q.y>=q.z?Vector3.up:Vector3.forward;
            normal=Vector3.Scale(axis,new Vector3(Mathf.Sign(v.x),Mathf.Sign(v.y),Mathf.Sign(v.z)));
            return edge.magnitude+Mathf.Min(0,Mathf.Max(q.x,Mathf.Max(q.y,q.z)));
        }

    }

    internal sealed class TrackedDesk
    {
        readonly BoxCollider desk;
        internal TrackedDesk(BoxCollider table) => desk=table;
        internal float TablePush(Vector3 point,float radius)
        {
            var local=desk.transform.InverseTransformPoint(point)-desk.center;
            if(Mathf.Abs(local.x)>desk.size.x*.5f || Mathf.Abs(local.z)>desk.size.z*.5f) return 0;
            return Mathf.Max(0,radius+(desk.size.y*.5f-local.y)*desk.transform.lossyScale.y);
        }
        internal static bool Recent(double received,double now) =>
            received>=0 && now>=received && now<received+.045;

        internal sealed class Contact
        {
            readonly FingerContactStateMachine fsm=new FingerContactStateMachine(.0008f,.0025f,2,1);
            readonly BimanualGraspCoordinator host;
            // Only desk tools use a thumb opposed by another digit after a roll.
            // Keep shared Pinch/Tripod/Power priorities and all other desks unchanged.
            static GraspModePolicy[] ToolPolicies()
            {
                var modes=GraspModePolicy.Defaults();
                Array.Resize(ref modes,modes.Length+1);
                modes[modes.Length-1]=new GraspModePolicy(GraspMode.Pinch,
                    new[]{FingerContactFinger.Thumb},
                    new[]{FingerContactFinger.Middle,FingerContactFinger.Ring,FingerContactFinger.Little},1);
                return modes;
            }
            readonly Vector3[] normals=new Vector3[5],surface=new Vector3[5];
            readonly float[] gaps=new float[5];
            readonly bool[] blocked=new bool[2];
            readonly Vector3[] centres=new Vector3[2];
            readonly Quaternion[] attitude=new Quaternion[2];
            public readonly float[] projection=new float[2];
            public readonly float[] clearance={float.NaN,float.NaN};
            public readonly int[] masks=new int[2];
            readonly int[] confirmed=new int[2];
            readonly int[,] eligiblePairs=new int[2,10];
            readonly int[] pairCount=new int[2];
            // Lexicographic pair bits: 01,02,03,04,12,13,14,23,24,34.
            internal int PairBits(int h)
            {
                int result=0;
                for(int n=0;n<pairCount[h];n++){
                    int pair=eligiblePairs[h,n];
                    if((pair&masks[h]&confirmed[h])!=pair) continue;
                    int bit=0;
                    for(int a=0;a<4;a++) for(int b=a+1;b<5;b++,bit++)
                        if(pair==((1<<a)|(1<<b))) result|=1<<bit;
                }
                return result;
            }
            internal readonly float[][] digitMm={new float[5],new float[5]};
            int ConfirmedSupport(int h)
            {
                int result=0;
                for(int n=0;n<pairCount[h];n++)
                {
                    int pair=eligiblePairs[h,n];
                    if((masks[h]&confirmed[h]&pair)==pair) result|=pair;
                }
                return result;
            }
            public readonly BilateralProp item;
            int owner=-1,previousMask;
            double observationTime;
            readonly Vector3[,] priorLocal=new Vector3[2,5];
            readonly bool[] hasPrior=new bool[2];
            public readonly int[] crossMask=new int[2];
            // A discontinuity through a solid is not a new contact on the far wall.
            // Use object-space endpoints so moving the hand and object together is harmless.
            internal bool CrossedSolid(Vector3 a,Vector3 b)
            {
                if((b-a).sqrMagnitude<.012f*.012f) return false;
                var p=item.Position;
                var q=item.Rotation;
                if(Gap(p+q*a,0,out var n0)<0 || Gap(p+q*b,0,out var n1)<0 ||
                    Vector3.Dot(n0,n1)>-.4f) return false;
                int n=Mathf.Clamp(Mathf.CeilToInt((b-a).magnitude/.006f),2,16);
                for(int i=1;i<n;i++)
                    if(Gap(p+q*Vector3.Lerp(a,b,i/(float)n),0,out _) < -.003f) return true;
                return false;
            }
            public float DriftMm { get; private set; }
            static bool HasPair(int mask) => (mask & (mask-1) & 31)!=0;
            // Only the current owner can bridge a short loss of opposition.
            // An unconfirmed pair cannot create contact events or earn task credit.
            const double RecoverySeconds=.065;
            const float DriftLimit=.006f;
            double weakSince=-1;
            float supportedSpan;
            // Span is relative to this user's established grasp on this vessel.
            const float OpenTravel=.008f;
            bool pressureSupport,changingDigit;
            readonly Vector3[,] candidateNormals=new Vector3[2,5];
            readonly Vector3[] supportNormals=new Vector3[5];
            readonly float[] spans=new float[2];
            internal enum GripPhase { Free, Acquiring, Held, Recovering, Opened, Slipped, Lost }
            internal GripPhase Phase {get;private set;}
            internal string ReleaseReason {get;private set;}
            public bool Reserves(int h) => masks[h]!=0 || (h==owner && weakSince>=0);
            int simultaneous;
            Quaternion orientation;
            Vector3 offset;
            bool paired,wasThreaded;
            // One immutable sample until the following physics solve. These
            // probes measure the result; they never feed ownership or scoring.
            readonly Vector4[] knifePads;
            int padCount;
            internal float SolvedKnifeGapMm()
            {
                float best=float.PositiveInfinity;
                for(int i=0;i<padCount;i++)
                {
                    var pad=knifePads[i];
                    best=Mathf.Min(best,Gap(pad,pad.w,out _));
                }
                return best*1000;
            }
            readonly bool vessel,knife,sphere,board;
            // Only cups have an open, thin sidewall that can roll under the fingers.
            readonly bool cup;
            struct Pad
            {
                public Vector3 point,normal;
                public float gap;
            }
            readonly Pad[,] patches=new Pad[5,Probes];
            readonly int[] counts=new int[5];
            Vector3 load;
            const int Probes=13; // tip centre, then four subdivisions per measured phalanx
            readonly bool[,,] outside=new bool[2,5,Probes];
            readonly Renderer[] walls;
            readonly MaterialPropertyBlock original,tint;
            int feedback;
            internal Text caption;
            internal int expectedHand;
            internal string SupportText(int side)
            {
                if(item.Held)
                {
                    string hand=item.Holder==SeatedHandSide.Left?"左手":"右手";
                    if(Phase==GripPhase.Recovering) return hand+"  握持不稳";
                    return Lift>.01f?$"{hand}  抬起 {Lift*1000:F0} mm":hand+"  已握持";
                }
                if(masks[0]!=0 || masks[1]!=0) return "未握  保持";
                if(float.IsNaN(clearance[side])) return "未追踪";
                if(blocked[side] || clearance[side]<-SphereGeometry.MaxPadPush) return "未握  请松开";
                return clearance[side]<=.0008f?"未握  请对准":"未握";
            }
            public Contact(BilateralProp p,bool vessel=false,bool knife=false)
            {
                item=p;
                this.vessel=vessel;
                this.knife=knife;
                if(knife) knifePads=new Vector4[5*Probes];
                sphere=p.Collider is SphereCollider;
                board=p.Collider is BoxCollider && p.Profile.colliders.Length==1;
                cup=p.Profile.colliders.Length>2 && vessel;
                host=new BimanualGraspCoordinator(vessel?ToolPolicies():null);
                if(!vessel) return;
                walls=knife?new[]{p.Profile.colliders[1].GetComponent<Renderer>()}:p.Root.GetComponentsInChildren<Renderer>();
                original=new MaterialPropertyBlock();
                walls[0].GetPropertyBlock(original);
                tint=new MaterialPropertyBlock();
            }

            // Distance from the lowest point of the tilted cylinder to the desk.
            internal float Lift
            {
                get
                {
                    if(knife)
                    {
                        float bottom=Mathf.Min(item.Collider.bounds.min.y,item.Profile.colliders[1].bounds.min.y);
                        return bottom-item.Initial.y+item.Size.y*.5f;
                    }
                    float cosine=Mathf.Abs((item.Rotation*Vector3.up).y);
                    float extent=cosine*item.Size.y+Mathf.Sqrt(Mathf.Max(0,1-cosine*cosine))*item.Size.x;
                    return item.Position.y-item.Initial.y+(item.Size.y-extent)*.5f;
                }
            }
            internal void ShowSupport()
            {
                if(!vessel) return;
                int state=Phase==GripPhase.Recovering?1:item.Held?(Lift>.01f?3:2):masks[0]!=0 || masks[1]!=0?1:0;
                if(caption)
                {
                    caption.text=SupportText(expectedHand);
                    caption.color=state==3?new Color(.38f,1,.62f):state==2?new Color(.46f,.86f,1):
                        state==1?new Color(1,.8f,.32f):Color.white;
                }
                if(state==feedback) return;
                feedback=state;
                tint.SetColor("_Color",state==3?new Color(.12f,.83f,.43f):
                    state==2?new Color(.08f,.65f,.98f):new Color(1,.69f,.15f));
                // Keep the identifying colour of the two vessels in every phase.
                // Their captions and front volume gauges provide feedback.
                if(walls.Length>2) return;
                foreach(var wall in walls) wall.SetPropertyBlock(state==0?original:tint);
            }

            // Outer grasp envelope for fingers only. The physical vessel and pour opening stay hollow.
            public float Gap(Vector3 point,float radius,out Vector3 normal)
            {
                if(sphere)
                {
                    Vector3 radial=point-item.Position;
                    normal=radial.sqrMagnitude>1e-10f?radial.normalized:item.Rotation*Vector3.right;
                    return radial.magnitude-item.Size.x*.5f-radius;
                }
                if(knife || board)
                {
                    var inv=Quaternion.Inverse(item.Rotation);
                    var local=inv*(point-item.Position);
                    float best=float.PositiveInfinity;
                    normal=Vector3.zero;
                    foreach(var col in item.Profile.colliders)
                    {
                        var v=local-col.transform.localPosition;
                        var ext=col.transform.localScale*.5f;
                        float gap=SphereGeometry.BoxGap(v,ext,out var axis)-radius;
                        if(gap>=best) continue;
                        best=gap;
                        normal=item.Rotation*axis;
                    }
                    return best;
                }
                if(vessel)
                {
                    Vector3 up=item.Rotation*Vector3.up;
                    Vector3 offset=point-item.Position;
                    float y=Vector3.Dot(offset,up);
                    Vector3 lateral=offset-y*up;
                    float rho=lateral.magnitude;
                    Vector3 outward=rho>1e-6f?lateral/rho:item.Rotation*Vector3.right;
                    Vector3 vertical=y>=0?up:-up;
                    float side=rho-item.Size.x*.5f, cap=Mathf.Abs(y)-item.Size.y*.5f;
                    Vector3 edge=outward*Mathf.Max(side,0)+vertical*Mathf.Max(cap,0);
                    normal=side>0 && cap>0?edge.normalized:side>=cap?outward:vertical;
                    return edge.magnitude+Mathf.Min(0,Mathf.Max(side,cap))-radius;
                }
                normal=Vector3.zero;
                float nearest=float.PositiveInfinity;
                foreach(var col in item.Profile.colliders)
                {
                    Vector3 diff=point-col.ClosestPoint(point);
                    float distance=diff.magnitude;
                    // ClosestPoint returns the probe itself inside a collider. Recover the
                    // signed depth and escape direction for the actual component, not
                    // for the convex hull of the whole tray or hollow pen cap.
                    if(distance<1e-6f)
                    {
                        var t=col.transform;
                        var v=Quaternion.Inverse(t.rotation)*(point-t.position);
                        var size=t.lossyScale;
                        if(col is BoxCollider box)
                            distance=SphereGeometry.BoxGap(v-Vector3.Scale(box.center,size),
                                Vector3.Scale(box.size,size)*.5f,out diff);
                        else if(col is MeshCollider)
                        {
                            // The lab only creates unit-cylinder mesh colliders (height 2).
                            var radial=new Vector3(v.x,0,v.z);
                            float side=radial.magnitude-size.x*.5f, end=Mathf.Abs(v.y)-size.y;
                            distance=Mathf.Max(side,end);
                            diff=end>=side?Vector3.up*Mathf.Sign(v.y):
                                radial.sqrMagnitude>1e-10f?radial.normalized:Vector3.right;
                        }
                        diff=t.rotation*diff;
                    }
                    if(distance>=nearest) continue;
                    nearest=distance;
                    normal=diff.normalized;
                }
                return nearest-radius;
            }
            // Aperture of the fingers actually backing the grasp. Ignore unused fingers.
            static float Span(Vector3[] tips,int mask)
            {
                float width=float.MaxValue;
                for(int j=1;j<5;j++) if((mask&(1<<j))!=0)
                    width=Mathf.Min(width,Vector3.Distance(tips[0],tips[j]));
                return width;
            }

            bool TipsWithdrawn(Vector3[] tips,float[] radii)
            {
                for(int j=0;j<5;j++)
                    if((previousMask&(1<<j))!=0 && Gap(tips[j],radii[j],out _)<=DriftLimit) return false;
                return true;
            }

            bool Recover(Vector3[] tips,double time,bool opposedNear)
            {
                // An explicit opening or real separation beats any remaining debounce time.
                bool opened=Span(tips,previousMask)>supportedSpan+OpenTravel;
                if(opened || !opposedNear || (weakSince>=0 && time-weakSince>=RecoverySeconds))
                {
                    Phase=opened?GripPhase.Opened:GripPhase.Slipped;
                    ReleaseReason=opened?"opened":opposedNear?"support_timeout":"opposition_lost";
                    weakSince=-1;
                    return false;
                }
                if(weakSince<0) weakSince=time;
                Phase=GripPhase.Recovering;
                return true;
            }

            // The deepest point is not necessarily the load-bearing point during a roll.
            // Keep the original normal test, same-wall history and core veto. Never acquire
            // from an alternative point or count a near miss as a support.
            void RollingPair()
            {
                if((previousMask&1)==0) return;
                for(int j=1;j<5;j++)
                    if(gaps[0]<.0025f && gaps[j]<.0025f && Vector3.Dot(normals[0],normals[j])<=-.4f) return;
                int best=0;
                float cost=float.MaxValue;
                Pad a=default,b=default;
                for(int i=0;i<counts[0];i++)
                for(int j=1;j<5;j++)
                {
                    if((previousMask&(1<<j))==0) continue;
                    var thumb=patches[0,i];
                    for(int k=0;k<counts[j];k++)
                    {
                        var digit=patches[j,k];
                        if(Vector3.Dot(thumb.normal,digit.normal)>-.4f) continue;
                        float distance=Mathf.Abs(thumb.gap)+Mathf.Abs(digit.gap);
                        if(distance>=cost) continue;
                        cost=distance;
                        best=j;
                        a=thumb;
                        b=digit;
                    }
                }
                if(best==0) return;
                gaps[0]=a.gap; normals[0]=a.normal; surface[0]=a.point;
                gaps[best]=b.gap; normals[best]=b.normal; surface[best]=b.point;
            }

            public void Sample(int h,bool valid,Vector3[] tips,float[] radii,Quaternion palm,double time,bool available,bool tray,TrackedDesk desk,Vector3[] chain,Vector3 palmPosition)
            {
                observationTime=time;
                if(knife && h==1) padCount=0;
                var side=(FingerContactHand)h;
                bool holding=vessel && owner==h;
                if(holding) { Phase=GripPhase.Held; pressureSupport=false; load=default; }
                if(holding || owner<0) ReleaseReason=null;
                masks[h]=0;
                crossMask[h]=0;
                pairCount[h]=0;
                for(int j=0;j<5;j++) digitMm[h][j]=9999;
                clearance[h]=float.NaN;
                if(!valid)
                {
                    hasPrior[h]=false;
                    if(owner==h) ReleaseReason="tracking_lost";
                    if(holding) { Phase=GripPhase.Lost; weakSince=-1; ReleaseReason="tracking_lost"; }
                    blocked[h]=true;
                    for(int j=0;j<5;j++) for(int k=0;k<Probes;k++) outside[h,j,k]=false;
                    fsm.CancelHand(side,time);
                    return;
                }
                bool nearPair=false;
                float coreLimit=knife?.007f:item.Size.x*.25f;
                var worldToProp=Quaternion.Inverse(item.Rotation);
                if(vessel)
                {
                    for(int j=0;j<5;j++)
                    {
                        var point=worldToProp*(tips[j]-item.Position);
                        if(hasPrior[h] && CrossedSolid(priorLocal[h,j],point)) crossMask[h]|=1<<j;
                        priorLocal[h,j]=point;
                    }
                    hasPrior[h]=true;
                    if(crossMask[h]!=0)
                    {
                        // Reject the jump. A previously held prop must be cleared before regrasp.
                        // For an unowned prop re-establish exterior evidence per probe below.
                        if(holding)
                        {
                            blocked[h]=true;
                            weakSince=-1;
                            Phase=GripPhase.Lost;
                            ReleaseReason="crossed_solid";
                        }
                        for(int j=0;j<5;j++) for(int k=0;k<Probes;k++) outside[h,j,k]=false;
                        fsm.CancelHand(side,time);
                        available=false;
                        holding=false;
                    }
                }
                float min=float.MaxValue;
                int a=-1,b=-1,c=-1;
                for(int j=0;j<5;j++)
                {
                    gaps[j]=1;
                    counts[j]=0;
                    bool throughCore=false,wrongSide=false;
                    float wallGap=1;
                    Vector3 wallNormal=default,wallPoint=default;
                    bool supported=holding && (previousMask&(1<<j))!=0;
                    int count=vessel && chain!=null?Probes:1;
                    for(int k=0;k<count;k++)
                    {
                        Vector3 point=tips[j];
                        float radius=radii[j];
                        if(k>0)
                        {
                            int segment=(k-1)/4;
                            int end=j*3+segment;
                            point=Vector3.Lerp(segment==0?tips[j]:chain[end-1],chain[end],((k-1)%4+1)*.25f);
                            radius=SphereGeometry.SegmentRadius(radius,segment);
                        }
                        // An occluded finger below the table cannot cancel another finger's contact.
                        if(desk.TablePush(point,radius)>SphereGeometry.MaxPadPush)
                        {
                            outside[h,j,k]=false;
                            continue;
                        }
                        if(knife && h==1) knifePads[padCount++]=new Vector4(point.x,point.y,point.z,radius);
                        float gap=Gap(point,radius,out var normal);
                        min=Mathf.Min(min,gap);
                        if(vessel)
                        {
                            if(gap>=0) outside[h,j,k]=true;
                            if(gap < -SphereGeometry.MaxPadPush)
                            {
                                // The sensor can close farther than the rigid wall. Project an
                                // established pad onto the same side of the shell. A new finger,
                                // cut through the core, or entry from above is never promoted.
                                bool sameWall=supported && outside[h,j,k] &&
                                    gap+radius>=-coreLimit &&
                                    Vector3.Dot(worldToProp*normal,supportNormals[j])>.5f;
                                if(!sameWall)
                                {
                                    outside[h,j,k]=false;
                                    // A single occluded sample may not cancel a different,
                                    // measured pad on the same wall. Crossing the core still vetoes it.
                                    if(!supported || gap+radius < -coreLimit) throughCore=true;
                                    if(supported)
                                    {
                                        // Near the centre the closest feature can switch to an end
                                        // cap. Reject an actual axis crossing in the grip plane.
                                        var radial=worldToProp*(point-item.Position);
                                        var direction=supportNormals[j];
                                        if(!sphere) { radial.y=0; direction.y=0; }
                                        if(Vector3.Dot(radial,direction)<=0) wrongSide=true;
                                    }
                                }
                            }
                            if(gap<-.002f && !outside[h,j,k]) continue;
                            var localNormal=worldToProp*normal;
                            if(Mathf.Abs(localNormal.y)>.65f) continue;
                            if(knife && (Mathf.Abs(localNormal.z)<.7f ||
                                (worldToProp*(point-item.Position)).x<.010f)) continue;
                            if(cup && supported && outside[h,j,k] && gap>=-radius && gap<.0025f &&
                                Vector3.Dot(localNormal,supportNormals[j])>.5f)
                                patches[j,counts[j]++]=new Pad{normal=normal,gap=gap,point=point-normal*(gap+radius)};
                            // Keep an independent exterior witness on the same phalanx chain.
                            // A compressed tip cannot grant contact. The shaft must have
                            // approached from outside and still straddle the original wall.
                            if(supported && !knife && k>0 && outside[h,j,k] &&
                                gap>=-radius && gap<=.0025f && Mathf.Abs(gap)<Mathf.Abs(wallGap) &&
                                Vector3.Dot(localNormal,supportNormals[j])>.5f)
                            {
                                wallGap=gap;
                                wallNormal=normal;
                                wallPoint=point-normal*(gap+radius);
                            }
                        }
                        if(gap>=gaps[j]) continue;
                        gaps[j]=gap;
                        normals[j]=normal;
                        surface[j]=point-normal*(gap+radius);
                    }
                    if(wrongSide || throughCore) counts[j]=0;
                    if(wrongSide) gaps[j]=1;
                    else if(throughCore)
                    {
                        gaps[j]=wallGap;
                        normals[j]=wallNormal;
                        surface[j]=wallPoint;
                    }
                    if(tray && Mathf.Abs(item.Root.transform.InverseTransformPoint(surface[j]).x-(h==0?-.115f:.115f))>.023f)
                        gaps[j]=1;
                }
                clearance[h]=min==float.MaxValue?1f:min;
                if(min>.006f && min<float.MaxValue) blocked[h]=false;
                if(!vessel && min<-.002f) blocked[h]=true;
                if(!blocked[h] && available)
                {
                    if(holding && cup && chain!=null) RollingPair();
                    float limit=(owner==h || paired)?.0025f:.0008f;
                    float maxLoad=0;
                    for(int i=0;i<5;i++)
                    for(int j=i+1;j<5;j++)
                    {
                        float alignment=Vector3.Dot(normals[i],normals[j]);
                        if(alignment>-.4f)
                        {
                            // A fast translation yaws the two normals while the dynamic
                            // body trails the palm. Both measured pads must remain loaded
                            // on their own walls. Coast only in unscored, timed recovery.
                            if(cup && holding && chain!=null && i==0 && alignment<0 &&
                                (previousMask&(1<<j))!=0 && gaps[i]<=0 && gaps[j]<=0 &&
                                Vector3.Dot(worldToProp*normals[i],supportNormals[i])>.5f &&
                                Vector3.Dot(worldToProp*normals[j],supportNormals[j])>.5f)
                                pressureSupport=nearPair=true;
                            continue;
                        }
                        // A moving hand loads the trailing pad before the rigid body catches
                        // up. Only a previously confirmed opposing pair can transmit that
                        // load, and only within one pad radius of its measured contact.
                        int pair=(1<<i)|(1<<j);
                        if(holding && chain!=null && (previousMask & pair)==pair)
                        {
                            int far=gaps[i]>gaps[j]?i:j;
                            float squeeze=Mathf.Min(gaps[i],gaps[j])*alignment;
                            // A compressed digit pushes the vessel towards the unloaded
                            // side. This is a one-sided force, not a pull from a distant pad.
                            if(cup && i==0 && gaps[far]>.0005f && gaps[far]<=radii[far])
                            {
                                float push=Mathf.Min(squeeze,gaps[far]);
                                if(push>maxLoad)
                                {
                                    maxLoad=push;
                                    load=-normals[far==i?j:i]*Mathf.Min(.004f,push);
                                }
                            }
                            if(gaps[far]>limit && gaps[far]<=radii[far] && squeeze>=gaps[far]-limit)
                            {
                                var motion=palmPosition+palm*offset-item.Position;
                                if(Vector3.Dot(motion,normals[far])>=gaps[far]-limit)
                                    pressureSupport=nearPair=true;
                            }
                        }
                        if(holding && gaps[i]<=DriftLimit && gaps[j]<=DriftLimit &&
                            Mathf.Min(gaps[i],gaps[j])<=limit &&
                            (previousMask & pair)!=0) nearPair=true;
                        if(gaps[i]>limit || gaps[j]>limit) continue;
                        if(a<0) {a=i;b=j;}
                        eligiblePairs[h,pairCount[h]++]=(1<<i)|(1<<j);
                        masks[h]|=(1<<i)|(1<<j);
                    }
                    if(a>=0)
                    {
                        float sum=0; int count=0;
                        for(int k=0;k<5;k++) if((masks[h]&(1<<k))!=0)
                        { sum+=item.Root.transform.InverseTransformPoint(surface[k]).y; count++; }
                        projection[h]=sum/count;
                        // With a wrap grip the contact can roll from tip to phalanx.
                        // Keep the acquired offset in the tracked palm frame across support changes.
                        centres[h]=vessel && chain!=null?palmPosition:(tips[a]+tips[b])*.5f;
                        if(vessel) attitude[h]=palm;
                        else
                        {
                            Vector3 x=(tips[b]-tips[a]).normalized;
                            for(int j=0;j<5;j++)
                                if(j!=a && j!=b && (masks[h]&(1<<j))!=0) { c=j;break; }
                            Vector3 axis=c>=0?tips[c]-centres[h]:palm*Vector3.up;
                            Vector3 z=Vector3.Cross(x,axis);
                            attitude[h]=z.sqrMagnitude>1e-6f?Quaternion.LookRotation(z,x):palm;
                        }
                    }
                }
                for(int j=0;j<5;j++) if(gaps[j]<1f) digitMm[h][j]=gaps[j]*1000;
                bool transfer=false;
                if(holding)
                {
                    // An open hand can still brush the sides with proximal phalanges.
                    // Require both withdrawn pads and a widening grasp, never just a roll.
                    if(masks[h]!=0 && (previousMask & 1)!=0 &&
                        Span(tips,previousMask)>supportedSpan+OpenTravel &&
                        TipsWithdrawn(tips,radii))
                    {
                        masks[h]=0;
                        blocked[h]=true;
                    }
                    if(masks[h]==0)
                    {
                        if(Recover(tips,time,nearPair))
                        {
                            // Let a measured trailing pad push the cup. If neither pad is
                            // loaded, only the last confirmed spring target can decay.
                            if(pressureSupport) target=palmPosition+palm*offset;
                            return;
                        }
                    }
                    else
                    {
                        // Keep the existing owner in unscored recovery for one sample
                        // while the new opposing pad debounces. No synthetic Down or Held.
                        int common=previousMask&masks[h];
                        if(cup && chain!=null && common==1 && !changingDigit && gaps[0]<fsm.ExitThreshold &&
                            b>0 && (weakSince<0 || time-weakSince<RecoverySeconds))
                        {
                            pressureSupport=true;
                            if(weakSince<0) weakSince=time;
                            Phase=GripPhase.Recovering;
                            target=palmPosition+palm*offset;
                            if(gaps[b]>fsm.EnterThreshold) { masks[h]=0; return; }
                            transfer=changingDigit=true;
                        }
                        else weakSince=-1;
                    }
                }
                if(vessel && masks[h]!=0)
                {
                    spans[h]=Span(tips,masks[h]);
                    for(int j=0;j<5;j++) if((masks[h]&(1<<j))!=0)
                        candidateNormals[h,j]=worldToProp*normals[j];
                }
                for(int j=0;j<5;j++)
                {
                    if(transfer && j>0 && (previousMask&(1<<j))!=0) continue;
                    fsm.Step(new FingerContactSample{Hand=side,Finger=(FingerContactFinger)j,
                        Valid=true,Time=time,ObjectId=item.Id,Point=surface[j],Normal=normals[j],
                        SignedDistance=(masks[h]&(1<<j))==0?.01f:
                            vessel?Mathf.Max(0,gaps[j]):gaps[j],
                        TruthSource=FingerContactTruthSource.InferredContact});
                }
            }
            public void Resolve(bool tray)
            {
                var events=fsm.DrainEvents();
                // Between enter and exit thresholds a latched contact can be silent.
                // Follow the same Down/Up/Cancel lifecycle as the grasp coordinator.
                foreach(var e in events)
                {
                    int bit=1<<(int)e.Finger;
                    if(e.Type==FingerContactEventType.Down) confirmed[(int)e.Hand]|=bit;
                    if(e.Type==FingerContactEventType.Up || e.Type==FingerContactEventType.Cancel)
                        confirmed[(int)e.Hand]&=~bit;
                }
                host.ConsumeAuthorizedFrame(events);
                int next=host.TryGetOwner(item.Id,out var who)?(int)who:-1;
                if(next>=0 && next==owner && weakSince>=0)
                {
                    item.SupportMask=0;
                    return;
                }
                changingDigit=false;
                int support=next<0?0:ConfirmedSupport(next);
                if(!HasPair(support)) next=-1;
                if(vessel)
                {
                    if(next>=0)
                    {
                        weakSince=-1;
                        Phase=GripPhase.Held;
                        // Follow gradual reshaping while loaded. The minimum over a whole
                        // lift makes a harmless roll much later look like a deliberate opening.
                        supportedSpan=next==owner && previousMask==support?
                            Mathf.Max(spans[next],Mathf.Lerp(supportedSpan,spans[next],.4f)):spans[next];
                        for(int j=0;j<5;j++) supportNormals[j]=candidateNormals[next,j];
                    }
                    else if(owner<0) Phase=(masks[0]|masks[1])==0?GripPhase.Free:GripPhase.Acquiring;
                    else if(Phase==GripPhase.Held || Phase==GripPhase.Recovering)
                    {
                        Phase=GripPhase.Slipped;
                        ReleaseReason="host_unconfirmed";
                    }
                }
                simultaneous=tray && HasPair(ConfirmedSupport(0)) && HasPair(ConfirmedSupport(1))?Math.Min(2,simultaneous+1):0;
                bool both=next>=0 && simultaneous==2;
                if(tray && !both) next=-1;
                item.ClearOwnership();
                if(next>=0)
                {
                    var anchor=both?(centres[0]+centres[1])*.5f:centres[next];
                    var q=both?Quaternion.FromToRotation(Vector3.right,centres[1]-centres[0]):attitude[next];
                    if(next!=owner || (!vessel && previousMask!=support) || both!=paired)
                    {
                        load=default;
                        offset=Quaternion.Inverse(q)*(item.Body.position-anchor);
                        orientation=Quaternion.Inverse(q)*item.Body.rotation;
                    }
                    target=anchor+q*offset;
                    rotation=q*orientation;
                    previousMask=support;
                    item.Holder=(SeatedHandSide)next;
                    item.SupportMask=previousMask;
                    if(both) item.SecondHolder=(SeatedHandSide)(1-next);
                    item.Held=true;
                }
                paired=both;
                owner=next;
            }
            Vector3 target;
            Quaternion rotation;
            internal Vector3 Travel {get;private set;}
            public void ExpireRecovery(double now)
            {
                if(weakSince<0 || now-weakSince<RecoverySeconds) return;
                fsm.CancelHand((FingerContactHand)owner,now);
                weakSince=-1;
                Phase=GripPhase.Slipped;
                ReleaseReason="support_timeout";
                Resolve(false);
            }
            public void Drive(bool threaded=false)
            {
                Travel=Vector3.zero;
                DriftMm=0;
                if(owner<0) { wasThreaded=false; return; }
                var body=item.Body;
                // A threaded cap is allowed to turn, but cannot translate. On release
                // of the joint start the lifting spring at the actual constrained pose.
                if(wasThreaded && !threaded)
                {
                    target=body.position;
                    offset=Quaternion.Inverse(attitude[owner])*(target-centres[owner]);
                }
                wasThreaded=threaded;
                var delta=target-body.position;
                DriftMm=delta.magnitude*1000f;
                if(!threaded && delta.sqrMagnitude>.025f*.025f)
                {
                    fsm.CancelHand((FingerContactHand)owner,observationTime);
                    confirmed[owner]=0;
                    host.ResetHand((FingerContactHand)owner);
                    ReleaseReason="spring_drift";
                    if(vessel) { Phase=GripPhase.Slipped; weakSince=-1; ReleaseReason="spring_drift"; }
                    blocked[owner]=true;
                    owner=-1;
                    item.ClearOwnership();
                    return;
                }
                // Semi-implicit Euler: place both poles at 1 - omega*dt for
                // the unloaded grip. Fixed damping can destabilize light props
                // (especially the pen) when the physics interval increases.
                float omega=Mathf.Min(Mathf.Sqrt(2400f),1f/Time.fixedDeltaTime);
                float spring=omega*omega;
                float damper=2*omega-Time.fixedDeltaTime*spring;
                // Weaken the residual spring when unloaded. A marginal pair cannot
                // turn the vessel or count towards the task. Gravity stays active.
                var acceleration=Vector3.ClampMagnitude((delta+load)*spring-damper*body.velocity,35);
                if(weakSince>=0 && !pressureSupport) acceleration*=.75f;
                if(!threaded)
                {
                    body.AddForce(acceleration,ForceMode.Acceleration);
                    float dt=Time.fixedDeltaTime;
                    Travel=(body.velocity+dt*(acceleration+Physics.gravity))*dt;
                }
                if(weakSince>=0) return;
                var q=rotation*Quaternion.Inverse(body.rotation);
                q.ToAngleAxis(out float angle,out Vector3 axis);
                if(angle>180) angle-=360;
                var turn=angle==0?Vector3.zero:axis*(angle*Mathf.Deg2Rad);
                var torque=turn*800-34*body.angularVelocity;
                if(threaded) torque=Vector3.Project(torque,body.rotation*Vector3.up);
                body.AddTorque(Vector3.ClampMagnitude(torque,150),ForceMode.Acceleration);
            }
        }
    }
}
