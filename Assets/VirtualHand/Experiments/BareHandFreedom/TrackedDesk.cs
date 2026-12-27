using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;

namespace Neuralife.VirtualHand.TrackedTasks
{
    // One instance per contact-check session. Only measured joint frames can feed this desk.
    internal sealed class TrackedDesk : IDisposable
    {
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
            internal readonly float[] bestDot={2,2};
            internal readonly int[] nearestPair=new int[2];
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
                if(Guarded && CupGuard.CrossedCore(a.x,a.y,a.z,b.x,b.y,b.z,item.Size.x*.5f,item.Size.y*.5f))
                    return true;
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
            const double RecoverySeconds=CupGuard.RecoverySeconds;
            const float DriftLimit=CupGuard.NearLimit;
            double weakSince=-1;
            double missedAt=-1;
            internal readonly bool Guarded;
            internal string RecoveryKind {get;private set;}
            float supportedSpan;
            // Span is relative to this user's established grasp on this vessel.
            bool pressureSupport,changingDigit;
            readonly Vector3[,] candidateNormals=new Vector3[2,5];
            readonly Vector3[] supportNormals=new Vector3[5];
            readonly float[] spans=new float[2];
            internal enum GripPhase { Free, Acquiring, Held, Recovering, Opened, Slipped, Lost }
            internal GripPhase Phase {get;private set;}
            internal string ReleaseReason {get;private set;}
            // Read-only telemetry. Never consume ReleaseForLog from the UI.
            bool observedHeld;
            internal int LastReleaseStep {get;private set;}=-1;
            internal string LastRelease {get;private set;}
            internal double WeakMilliseconds(double now)=>weakSince<0 || !item.Held ? 0 :
                Math.Max(0,now-weakSince)*1000;
            internal void ObserveStep(int step)
            {
                if(observedHeld && !item.Held)
                {
                    LastReleaseStep=step;
                    LastRelease=ReleaseReason ?? "unknown";
                }
                observedHeld=item.Held;
            }
            bool loggedHeld;
            internal string ReleaseForLog()
            {
                if(!Guarded) return ReleaseReason;
                // A reused FixedUpdate or a handover is not another release.
                var reason=loggedHeld && !item.Held ? ReleaseReason : null;
                loggedHeld=item.Held;
                return reason;
            }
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
                if(blocked[side] || clearance[side]<-HandDisplayContacts.MaxPadPush) return "未握  请松开";
                return clearance[side]<=.0008f?"未握  请对准":"未握";
            }
            public Contact(BilateralProp p,bool vessel=false,bool knife=false,bool guarded=false)
            {
                item=p;
                this.vessel=vessel;
                this.knife=knife;
                if(knife) knifePads=new Vector4[5*Probes];
                sphere=p.Collider is SphereCollider;
                board=p.Collider is BoxCollider && p.Profile.colliders.Length==1;
                cup=p.Profile.colliders.Length>2 && vessel;
                Guarded=guarded && cup;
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
                        float gap=HandDisplayContacts.BoxGap(v,ext,out var axis)-radius;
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
                            distance=HandDisplayContacts.BoxGap(v-Vector3.Scale(box.center,size),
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
                bool opened=CupGuard.Opened(Span(tips,previousMask),supportedSpan);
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

            void ClearMeasurements(int h)
            {
                masks[h]=crossMask[h]=pairCount[h]=0;
                bestDot[h]=2;
                nearestPair[h]=0;
                for(int j=0;j<5;j++) digitMm[h][j]=9999;
                clearance[h]=float.NaN;
            }

            internal void Invalidate(int h,double time,bool supportTimeout=false)
            {
                ClearMeasurements(h);
                hasPrior[h]=false;
                if(owner==h)
                {
                    ReleaseReason=supportTimeout?"support_timeout":"tracking_lost";
                    if(vessel)
                    {
                        Phase=supportTimeout?GripPhase.Slipped:GripPhase.Lost;
                        weakSince=missedAt=-1;
                        RecoveryKind=null;
                    }
                }
                blocked[h]=true;
                for(int j=0;j<5;j++) for(int k=0;k<Probes;k++) outside[h,j,k]=false;
                fsm.CancelHand((FingerContactHand)h,time);
            }

            public void Sample(int h,bool valid,Vector3[] tips,float[] radii,Quaternion palm,double time,bool available,bool tray,TrackedDesk desk,Vector3[] chain,Vector3 palmPosition,double gapAt=-1)
            {
                observationTime=time;
                if(knife && h==1) padCount=0;
                var side=(FingerContactHand)h;
                bool holding=vessel && owner==h;
                if(holding) { Phase=GripPhase.Held; pressureSupport=false; load=default; }
                if(holding || owner<0) { ReleaseReason=null; RecoveryKind=null; }
                // Do not extend a recovery deadline on a fresh frame arriving late.
                bool timedOut=Guarded && holding && CupGuard.Expired(weakSince,time);
                bool missedExpired=Guarded && holding && missedAt>=0 && !CupGuard.Recent(missedAt,time);
                if(!valid && CupGuard.CanSuspend(Guarded,holding,available,weakSince,missedAt,gapAt,time))
                {
                    ClearMeasurements(h);
                    missedAt=gapAt;
                    if(weakSince<0) weakSince=time;
                    Phase=GripPhase.Recovering;
                    RecoveryKind="missing_update";
                    return;
                }
                if(holding) missedAt=-1;
                if(!valid || timedOut || missedExpired)
                {
                    Invalidate(h,time,timedOut && valid && !missedExpired);
                    return;
                }
                ClearMeasurements(h);
                bool nearPair=false,dualGap=false;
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
                            radius=HandDisplayContacts.SegmentRadius(radius,segment);
                        }
                        // An occluded finger below the table cannot cancel another finger's contact.
                        if(desk.TablePush(point,radius)>HandDisplayContacts.MaxPadPush)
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
                            if(gap < -HandDisplayContacts.MaxPadPush)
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
                        if((desk.RecordGripEvidence || desk.ReadoutActive) && gaps[i]<=DriftLimit && gaps[j]<=DriftLimit && alignment<bestDot[h])
                        {
                            bestDot[h]=Mathf.Clamp(alignment,-1,1);
                            nearestPair[h]=(1<<i)|(1<<j);
                        }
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
                        if(holding && CupGuard.NearPair(Guarded,previousMask,pair,gaps[i],gaps[j],alignment,
                            Guarded ? Vector3.Dot(worldToProp*normals[i],supportNormals[i]) : 0,
                            Guarded ? Vector3.Dot(worldToProp*normals[j],supportNormals[j]) : 0))
                        {
                            nearPair=true;
                            if(gaps[i]>limit && gaps[j]>limit) dualGap=true;
                        }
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
                        CupGuard.Opened(Span(tips,previousMask),supportedSpan) &&
                        TipsWithdrawn(tips,radii))
                    {
                        masks[h]=0;
                        blocked[h]=true;
                    }
                    if(masks[h]==0)
                    {
                        if(Recover(tips,time,nearPair))
                        {
                            RecoveryKind=pressureSupport?"pressure":dualGap?"dual_gap":"near_pair";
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
                            RecoveryKind="digit_change";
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
                missedAt=-1;
                RecoveryKind=null;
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
                bool inputExpired=missedAt>=0 && !CupGuard.Recent(missedAt,now);
                if(weakSince<0 || owner<0 || (!inputExpired && (Guarded ?
                    !CupGuard.Expired(weakSince,now) : now-weakSince<RecoverySeconds))) return;
                if(Guarded)
                {
                    Invalidate(owner,now,!inputExpired);
                    Resolve(false);
                    return;
                }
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
                    RecoveryKind=null;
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
        readonly List<Contact> objects=new List<Contact>();
        readonly BoxCollider desk;
        readonly TextMesh label;
        TabletopFeedback feedback;
        Font taskFont;
        readonly TextWriter log;
        readonly Pose[] palms=new Pose[2];
        readonly TrackedBarriers[] barriers=new TrackedBarriers[2];
        readonly Vector3[] tips=new Vector3[2];
        readonly bool[] tracked=new bool[2];
        readonly int[] claimed={-1,-1};
        readonly string[] names={"Pour 200-300 ml","Hold & press x3","Twist x3 + lift","Cap 24 mm","Carry tray","Roll to 3","Slide A to B"};
        internal BilateralTaskSuite Suite{get;private set;}
        internal IReadOnlyList<Contact> Objects=>objects;
        public int Mode{get;private set;}
        BilateralProp small;
        InHand.TrainingProgress progress;
        Quaternion initial,firstPalm;
        Vector3 start;
        int side=-1;
        float dwell;
        internal int Attempt { get; private set; }
        double lastFresh=-1;
        readonly double[] lastObservation={-1,-1};
        internal bool ScorePaused { get; private set; }
        readonly bool guardedPour;
        internal bool GuardedPour=>guardedPour && Mode==0;
        int hover=-1;
        bool done;
        readonly Vector3 front;
        readonly Quaternion frame;
        public TrackedDesk(BoxCollider table,TextWriter output,int mode=0,Font font=null,int priorAttempt=0,
            bool guardedPour=false)
        {
            this.guardedPour=guardedPour;
            Attempt=priorAttempt;
            desk=table;
            log=output;
            frame=desk.transform.rotation;
            front=desk.transform.TransformPoint(desk.center+new Vector3(0,desk.size.y*.5f,-desk.size.z*.5f));
            label=new GameObject("Training / touch for 0.8 s").AddComponent<TextMesh>();
            label.transform.SetPositionAndRotation(front+frame*new Vector3(0,.274f,.365f),frame*Quaternion.Euler(18,0,0));
            label.anchor=TextAnchor.MiddleCenter;
            label.alignment=TextAlignment.Center;
            if(font)
            {
                label.font=font;
                label.GetComponent<MeshRenderer>().sharedMaterial=font.material;
            }
            label.fontSize=56; label.characterSize=.0034f;
            Select(mode);
        }
        void Clear()
        {
            feedback?.Dispose();
            feedback=null;
            foreach(var c in objects) if(c.caption) Remove(c.caption.transform.parent.gameObject);
            objects.Clear();
            for(int h=0;h<2;h++)
            {
                barriers[h]?.Clear();
                barriers[h]=null;
            }
            Suite?.DestroyAll();
            if(small!=null && small.Root) { small.Root.SetActive(false); Remove(small.Root); }
            small=null;
            progress=default;
            claimed[0]=claimed[1]=side=-1;
            done=false;
        }
        static void Remove(GameObject o)
        {
            if(Application.isPlaying) UnityEngine.Object.Destroy(o);
            else UnityEngine.Object.DestroyImmediate(o);
        }
        public void Dispose(){ Clear(); if(label) Remove(label.gameObject); }
        // Keep status above the work area and level even when the jug tilts.
        Text Caption(int side)
        {
            var panel=new GameObject("Vessel status",typeof(RectTransform),typeof(Canvas),typeof(Image));
            panel.GetComponent<Canvas>().renderMode=RenderMode.WorldSpace;
            var rect=(RectTransform)panel.transform;
            rect.sizeDelta=new Vector2(420,74);
            rect.localScale=Vector3.one*.00037f;
            rect.SetPositionAndRotation(front+frame*new Vector3(side==0?-.143f:.143f,.144f,.417f),frame*Quaternion.Euler(28,0,0));
            var bg=panel.GetComponent<Image>();
            bg.raycastTarget=false;
            bg.color=new Color(.018f,.046f,.091f,.94f);
            var text=new GameObject("Grip",typeof(RectTransform),typeof(Text)).GetComponent<Text>();
            text.rectTransform.SetParent(rect,false);
            text.rectTransform.sizeDelta=rect.sizeDelta;
            text.font=taskFont;
            text.alignment=TextAnchor.MiddleCenter;
            text.fontSize=46;
            text.raycastTarget=false;
            return text;
        }
        public void Select(int index)
        {
            if(index<0 || index>=names.Length) return;
            Clear();
            Mode=index;
            ObservedStep=-1;
            pendingKnife=null;
            Attempt++;
            lastFresh=-1;
            lastObservation[0]=lastObservation[1]=-1;
            ScorePaused=false;
            hover=-1;
            dwell=0;
            tracked[0]=tracked[1]=false;
            status=string.Empty;
            label.GetComponent<MeshRenderer>().enabled=index>4 || !Application.isPlaying;
            if(index<=4 && Application.isPlaying) taskFont=Resources.Load<Font>("Fonts/DeskSC");
            Suite=new BilateralTaskSuite(desk,null){SimDeltaTime=Time.fixedDeltaTime,StreamObstructed=BlocksStream};
            Suite.BuildAll();
            Suite.SelectTask((BilateralTaskId)index);
            if(index<5)
            {
                foreach(var p in Suite.ActiveProps)
                {
                    bool tool=p==Suite.Knife;
                    bool grip=p==Suite.Jug || p==Suite.Cup || p==Suite.Potato || p==Suite.Jar || p==Suite.Lid || tool;
                    var contact=new Contact(p,grip,tool,GuardedPour && (p==Suite.Cup || p==Suite.Jug));
                    contact.expectedHand=p==Suite.Jug || tool || p==Suite.Lid?1:0;
                    if(grip && Application.isPlaying) contact.caption=Caption(contact.expectedHand);
                    objects.Add(contact);
                }
            }
            else
            {
                bool die=index==5;
                small=Suite.MakeProp(die?"Die":"Pen",die?PrimitiveType.Cube:PrimitiveType.Cylinder,
                    die?Vector3.one*.032f:new Vector3(.014f,.07f,.014f),
                    front+frame*new Vector3(.06f,die?.016f:.07f,.25f),new Color(.27f,.56f,.79f));
                objects.Add(new Contact(small));
                for(int n=0;n<(die?6:2);n++)
                {
                    var tag=new GameObject("Mark").AddComponent<TextMesh>();
                    tag.transform.SetParent(small.Root.transform,false);
                    tag.anchor=TextAnchor.MiddleCenter;
                    tag.fontSize=48; tag.characterSize=.002f;
                    tag.text=die?(n+1).ToString():n==0?"A":"B";
                    var normal=die?InHand.FaceNormal(n+1):Vector3.back;
                    tag.transform.localPosition=die?normal*.0161f:normal*.0071f+Vector3.up*(n==0?-.03f:.03f);
                    tag.transform.localRotation=Quaternion.LookRotation(-normal,Mathf.Abs(normal.y)>.5f?Vector3.forward:Vector3.up);
                }
            }
            if(index<=4 && Application.isPlaying)
                feedback=new TabletopFeedback(Suite,label.transform,taskFont);
            Physics.SyncTransforms();
        }
        internal float TablePush(Vector3 point,float radius)
        {
            var local=desk.transform.InverseTransformPoint(point)-desk.center;
            if(Mathf.Abs(local.x)>desk.size.x*.5f || Mathf.Abs(local.z)>desk.size.z*.5f) return 0;
            return Mathf.Max(0,radius+(desk.size.y*.5f-local.y)*desk.transform.lossyScale.y);
        }
        internal float NearestGap(Vector3 point,float radius)
        {
            float gap=1;
            foreach(var c in objects) gap=Mathf.Min(gap,c.Gap(point,radius,out _));
            return gap;
        }
        public void Sample(int h,bool valid,Vector3[] fingers,float[] radii,Pose palm,double time,
            Vector3[] chain=null,double gapAt=-1)
        {
            // A render stall can swallow both the gap and the invalidation tick.
            // Invalidate the old support first, even when this sample is fresh.
            double prior=lastObservation[h];
            if (double.IsNaN(time) || double.IsInfinity(time) || time<0 ||
                (valid && prior>=0 && (time<prior || time>=prior+BareHandTrackingSource.MaxFrameAgeS)))
                valid=false;
            lastObservation[h]=valid ? time : -1;
            palms[h]=palm;
            if(Mode<5 && valid && chain!=null)
            {
                if(barriers[h]==null) barriers[h]=new TrackedBarriers(h);
                barriers[h].Sample(palm,fingers,radii,chain);
            }
            else barriers[h]?.Hide();
            tips[h]=fingers[1];
            tracked[h]=valid;
            int active=claimed[h];
            claimed[h]=-1;
            foreach(var c in objects)
            {
                var p=c.item;
                bool can=p!=Suite.Board && p!=Suite.CupOnTray && (active<0 || active==p.Id) && claimed[h]<0;
                c.Sample(h,valid,fingers,radii,palm.rotation,time,can,p==Suite.Tray,this,chain,palm.position,gapAt);
                if(c.Reserves(h)) claimed[h]=p.Id;
            }
        }
        // Additional local observations only. No scoring or contact decisions consume them.
        internal bool RecordGripEvidence,ReadoutActive;
        internal int ObservedStep {get;private set;}=-1;
        [Serializable] sealed class Evidence
        {
            public string schema="pour-evidence/1",build=Application.version+"-"+Application.buildGUID;
            public bool practice;
            public Pose leftPalm,rightPalm;
            public float bottomMm,radiusMm,heightMm,leftDot,rightDot;
            public int leftNear,rightNear;
        }
        Evidence Observe(Contact c)
        {
            if(Mode!=0 || !RecordGripEvidence) return null;
            return new Evidence{practice=Suite.Practice,bottomMm=c.Lift*1000,
                radiusMm=c.item.Size.x*500,heightMm=c.item.Size.y*1000,
                leftPalm=tracked[0]?palms[0]:default,rightPalm=tracked[1]?palms[1]:default,
                leftNear=c.nearestPair[0],rightNear=c.nearestPair[1],leftDot=c.bestDot[0],rightDot=c.bestDot[1]};
        }
        [Serializable] sealed class Entry
        {
            public Evidence gripDetail;
            public string schema="tracked-training/1",source=Application.isBatchMode?"Unity/batch-simulation":"XRHands/inferred",status,grip;
            public int step,mode,id,owner,left,right,support,secondHolder,leftPairs,rightPairs;
            public float[] leftDigitMm,rightDigitMm;
            public long dynamicSequence,leftSequence,rightSequence,epoch;
            // XR Hands exposes no native camera frame ID on this path.
            public long deviceSequence=-1;
            public string releaseReason,gripPolicy,recoveryKind;
            public int attempt,cuts,crossLeft,crossRight;
            public double observedAt,dynamicAt;
            public bool stale;
            public float anchorDriftMm,turns,insertMm;
            public bool fresh,scorePaused,trackedLeft,trackedRight,traySpill,trayDrop;
            public bool flowing,onTarget,success,oppositeHandBlocked,streamBlocked;
            public float receivedMl,spilledMl,axisErrorMm,riseMm,tiltDeg,validFlowSeconds,physicsDt;
            public bool insertionBlocked,toolClear,sliceReady,unlocked;
            public int steadySteps;
            public float leftGapMm,rightGapMm;
            public Vector3 position;
            public Quaternion orientation;
        }
        void InHandStep()
        {
            var p=small;
            int h=p.Held?(int)p.Holder.Value:-1;
            if(side!=h)
            {
                side=h;
                progress=default;
                if(h>=0)
                {
                    firstPalm=palms[h].rotation;
                    initial=Quaternion.Inverse(firstPalm)*p.Rotation;
                    start=Quaternion.Inverse(firstPalm)*(p.Position-palms[h].position);
                }
            }
            if(h<0) { status="Open and approach"; return; }
            var palm=palms[h];
            var turn=Quaternion.Angle(firstPalm,palm.rotation);
            bool lifted=p.Position.y>p.Initial.y+.01f && InHand.StableSupport(p.SupportMask,Mode==5);
            if(Mode==5)
            {
                float angle=InHand.RelativeAngle(initial,palm.rotation,p.Rotation);
                int top=InHand.TopFace(p.Rotation,Physics.gravity);
                done|=progress.ObserveDie(angle,90,top,lifted && turn<=25);
                status=$"Top {top}  relative {angle:F1}  palm {turn:F1}";
            }
            else
            {
                var now=Quaternion.Inverse(palm.rotation)*(p.Position-palm.position);
                float slide=Vector3.Dot(start-now,initial*Vector3.up);
                done|=progress.ObservePen(p.SupportMask,objects[0].projection[h],.06f,
                    lifted && slide>=.054f && p.Body.angularVelocity.magnitude<.25f);
                status=$"Slide {slide*1000:F0} mm  gait {progress.Alternated}";
            }
        }
        bool BlocksStream(Vector3 lip,Vector3 impact,float radius) =>
            barriers[0]?.BlocksStream(lip,impact,radius)==true ||
            barriers[1]?.BlocksStream(lip,impact,radius)==true;

        int Owner(int h)
        {
            foreach(var c in objects) if(c.item.Held &&
                ((int)c.item.Holder.Value==h || c.item.SecondHolder==(SeatedHandSide)h)) return c.item.Id;
            return -1;
        }
        string status;
        internal long DynamicSequence=-1,LeftSequence=-1,RightSequence=-1,Epoch=-1;
        internal bool Diagnostics;
        Contact pendingKnife;
        int knifeStep;
        [Serializable] sealed class KnifeStep
        {
            public string schema="tracked-knife/1";
            public int attempt,step,id;
            public long rightSequence,epoch;
            public float beforeMm,afterMm;
        }
        // FixedUpdate observes the previous solve before consuming another
        // pose. Never compare a moving hand with a different sample's prop.
        internal void ObserveKnifeSolve()
        {
            var c=pendingKnife;
            pendingKnife=null;
            if(c==null) return;
            float gap=c.SolvedKnifeGapMm();
            if(!float.IsInfinity(gap) && !float.IsNaN(gap))
                log.WriteLine(JsonUtility.ToJson(new KnifeStep{attempt=Attempt,step=knifeStep,id=c.item.Id,
                    rightSequence=RightSequence,epoch=Epoch,beforeMm=c.clearance[1]*1000,afterMm=gap}));
        }
        internal static bool Recent(double received,double now) => CupGuard.Recent(received,now);

        public void Step(int step,bool fresh,double now=double.NaN,double dynamicAt=double.NaN)
        {
            // Synthetic calls without a Dynamic timestamp use the fixture
            // clock. Live FixedUpdate always supplies the XR callback time.
            bool stamped=!double.IsNaN(dynamicAt);
            if(stamped) lastFresh=dynamicAt;
            else if(fresh) lastFresh=now;
            bool stale=(stamped || !fresh) && !Recent(lastFresh,now);
            bool recovering=false;
            bool invalidate=GuardedPour && stale && (tracked[0] || tracked[1]);
            if(invalidate)
            {
                // No Dynamic callback at all. Cancel even a strong grip and its
                // pending handover rather than waiting for the 150 ms display timeout.
                for(int h=0;h<2;h++)
                {
                    if(!tracked[h]) continue;
                    barriers[h]?.Hide();
                    tracked[h]=false;
                    claimed[h]=-1;
                    lastObservation[h]=-1;
                    foreach(var c in objects) c.Invalidate(h,now);
                }
            }
            if(fresh || invalidate)
            {
                foreach(var c in objects) c.Resolve(c.item==Suite.Tray);
            }
            bool blocked=true,oppositeHandBlocked=false;
            foreach(var c in objects)
            {
                if((!fresh || stale) && !double.IsNaN(now)) c.ExpireRecovery(now);
                if(fresh && !stale && tracked[1] && Mode==1 && c.item==Suite.Knife && c.item.Held)
                {
                    pendingKnife=c;
                    knifeStep=step;
                }
                c.Drive(c.item==Suite.Lid && Suite.Threaded);
                recovering|=c.item.Held && c.Phase==Contact.GripPhase.Recovering;
                c.ShowSupport();
                if(Mode==0 && Suite.Cup.Held && Suite.Jug.Held && (c.item==Suite.Cup || c.item==Suite.Jug))
                {
                    int other=c.item==Suite.Jug?0:1;
                    oppositeHandBlocked|=c.crossMask[other]!=0 || !(c.clearance[other]>=0) ||
                        !(TrackedBarriers.PalmGap(c,palms[other])>=0);
                }
                if(c.item==Suite.Knife) Suite.ObserveToolGap(c.clearance[0]);
                if(c.item==Suite.Pen && Suite.Cap.Held)
                    blocked=!BilateralTaskSuite.ShaftClear(c.clearance[(int)Suite.Cap.Holder.Value]);
            }
            for(int h=0;h<2;h++) barriers[h]?.Update(this);
            // A Dynamic callback from the other hand can still be fresh.
            // Never integrate a formal pour against an unobserved support.
            bool missingSupport=Mode==0 && !Suite.Practice && !Suite.PourSuccess &&
                (!tracked[0] || !tracked[1]) && (Suite.Jug.Held || Suite.Flowing ||
                    Suite.MilkInCupL>0 || Suite.MilkSpilledL>0);
            ScorePaused=stale || missingSupport || oppositeHandBlocked ||
                (Mode==0 && recovering && (GuardedPour || (Suite.Cup.Held && Suite.Jug.Held)));
            if(Mode<5)
            {
                Suite.ReadContactPairs(Suite.Tray.Held && Suite.Tray.SecondHolder.HasValue,blocked);
                if(ScorePaused) Suite.PauseObservation(stale || missingSupport,oppositeHandBlocked);
                else Suite.TickTask();
                ScorePaused|=Suite.StreamBlocked;
                status=Suite.StatusLine;
                done=Suite.PourSuccess || Suite.LidLiftedOff || Suite.CapSeated || Suite.TrayDelivered || Suite.SliceThicknessesM.Count>=3;
            }
            else if(!stale) InHandStep();
            ObservedStep=step;
            foreach(var c in objects)
            {
                var p=c.item;
                c.ObserveStep(step);
                log.WriteLine(JsonUtility.ToJson(new Entry{step=step,mode=Mode,id=p.Id,owner=p.Held?(int)p.Holder.Value:-1,
                    attempt=Attempt,crossLeft=c.crossMask[0],crossRight=c.crossMask[1],fresh=fresh,observedAt=double.IsNaN(now)?-1:now,
                    dynamicAt=stamped?dynamicAt:-1,stale=stale,
                    scorePaused=ScorePaused,oppositeHandBlocked=oppositeHandBlocked,streamBlocked=Suite.StreamBlocked,trackedLeft=tracked[0],trackedRight=tracked[1],anchorDriftMm=c.DriftMm,
                    axisErrorMm=Suite.AxisErrorMm,riseMm=Suite.RiseMm,physicsDt=Time.fixedDeltaTime,
                    tiltDeg=Mode==4?Vector3.Angle(Suite.Tray.Rotation*Vector3.up,-Physics.gravity):Suite.JugTilt,
                    steadySteps=Suite.SteadySteps,validFlowSeconds=Suite.ValidPourSeconds,unlocked=Suite.Unlocked,
                    toolClear=Suite.ToolClear,sliceReady=Suite.SliceReady,insertionBlocked=Mode==3 && Suite.InsertionBlocked,
                    cuts=Suite.SliceThicknessesM.Count,turns=Suite.LidTurnProgress,insertMm=Suite.CapInsertDepthM*1000f,
                    traySpill=Suite.TrayTiltedSpill,trayDrop=Suite.TrayDropped,
                    secondHolder=p.Held && p.SecondHolder.HasValue?(int)p.SecondHolder.Value:-1,
                    dynamicSequence=DynamicSequence,leftSequence=LeftSequence,rightSequence=RightSequence,epoch=Epoch,
                    leftPairs=c.PairBits(0),rightPairs=c.PairBits(1),leftDigitMm=c.digitMm[0],rightDigitMm=c.digitMm[1],
                    gripPolicy=c.Guarded?"pour_guard_1":"baseline",recoveryKind=c.RecoveryKind,gripDetail=Observe(c),
                    releaseReason=c.ReleaseForLog(),grip=Mode<=2?c.Phase.ToString():null,left=c.masks[0],right=c.masks[1],
                    support=p.SupportMask,success=done,flowing=Suite.Flowing,onTarget=Suite.OnTarget,
                    receivedMl=Suite.MilkInCupL*1000,spilledMl=Suite.MilkSpilledL*1000,
                    leftGapMm=tracked[0] && !float.IsNaN(c.clearance[0])?c.clearance[0]*1000:9999,
                    rightGapMm=tracked[1] && !float.IsNaN(c.clearance[1])?c.clearance[1]*1000:9999,
                    position=p.Position,orientation=p.Rotation,status=status}));
            }
            int button=-1;
            for(int h=0;h<2;h++) if(!stale && tracked[h])
            {
                var v=label.transform.InverseTransformPoint(tips[h]);
                if(Mathf.Abs(v.z)>=.035f || Mathf.Abs(v.y-.016f)>=.013f) continue;
                if(Mathf.Abs(v.x)<.111f) button=v.x<-.035f?0:v.x>.035f?2:1;
                else if(feedback!=null && Mathf.Abs(v.x-.148f)<.031f) button=3;
            }
            if(button!=hover) {hover=button;dwell=0;}
            if(hover>=0 && dwell>=0 && (dwell+=Time.fixedDeltaTime)>=.8f)
            {
                if(hover==3) { Diagnostics=!Diagnostics; log.Flush(); }
                else Select((Mode+hover-1+names.Length)%names.Length);
                dwell=-1;
                status="";
            }
            string debug=null;
            if(Diagnostics)
            {
                string Describe(int h)
                {
                    if(!tracked[h]) return "—";
                    foreach(var c in objects)
                        if(c.item.Holder==(SeatedHandSide)h || c.item.SecondHolder==(SeatedHandSide)h)
                            return $"{c.item.Id} / {c.PairBits(h):X} / {c.DriftMm:F1} mm";
                    return "—";
                }
                debug=$"L {Describe(0)}   R {Describe(1)}   XR {DynamicSequence}   {(ScorePaused?"PAUSE":"LIVE")}";
            }
            if(feedback!=null) { feedback.Refresh(hover,dwell,debug); return; }
            var hint=Mode<5?new[]{"Left cup / right jug","Left potato / right tool","Left jar / right lid","Align openings","Hold both ends"}[Mode]:status;
            string Feedback(int h)
            {
                if(!tracked[h]) return "--";
                int id=Owner(h);
                if(id>=0) return "HOLD "+id;
                if(claimed[h]>=0) return "CONTACT";
                float nearest=float.MaxValue;
                foreach(var o in objects) nearest=Mathf.Min(nearest,o.clearance[h]);
                return nearest< -HandDisplayContacts.MaxPadPush?"OPEN":nearest<=.0008f?"OPPOSE":$"{nearest*1000:F0}mm";
            }
            string hands=Mode==0?"":$"L {Feedback(0)}   R {Feedback(1)}";
            label.text=$"< PREV      RESET      NEXT >\n{Mode+1} / 7   {names[Mode]}   {(done?"OK":hint)}\n{debug??hands}   {(dwell>0?dwell.ToString("F1"):"")}";
        }
    }
}
