using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using Neuralife.VirtualHand.Interaction.Grasp.Preview;
using Neuralife.VirtualHand.Interaction.Manipulation;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    // The display solver never supplies contact authority. Only routed samples can
    // enter the Host. Physics consumes the newest approved target at its own step.
    internal sealed partial class DailyInteraction
    {
#if UNITY_EDITOR
        internal static Func<int,Pose,Pose> TestAnchor;
        internal bool TestOriginalOpening { get; set; }
        internal Action<long,bool> TestSkin { get; set; }
#endif
        readonly VirtualHandHost host;
        readonly DailyWorld world;
        readonly GraspConstraintCommandMapper mapper;
        readonly Hand[] hands;
        readonly List<Vector3> tips = new List<Vector3>(10);
        readonly HashSet<int> bound = new HashSet<int>();
        internal string Fault { get; private set; }
        internal long Revision(int i) => hands[i].identity.Revision;
        internal int Mask(int i) => hands[i].mask;
        internal int Target(int i) => hands[i].target;
        internal string Motion(int i) => hands[i].motion;
        internal float SkinGap(int i,int finger) => hands[i].best[finger].SignedDistance;
        internal float[] Gaps(int i)
        {
            if (!world.Tracking[i]) return Array.Empty<float>();
            var distances = new float[5];
            for (int j=0; j<5; ++j)
                distances[j] = SkinGap(i,j);
            return distances;
        }
        internal double Timestamp(int i) => hands[i].stamp;

        internal DailyInteraction(VirtualHandHost host, DailyWorld world,
                                  ElenaSkinContactSampler left, ElenaSkinContactSampler right)
        {
            this.host = host;
            this.world = world;
            mapper = new GraspConstraintCommandMapper(world.Executor);
            hands = new[] { new Hand(left), new Hand(right) };
        }

        internal void Sample(BareHandDualArmRig rig, Pose? head)
        {
            Feedback=null;
            BlockScore=false;
            for (int i=0; i<2; ++i)
            {
                var h = hands[i];
#if UNITY_EDITOR
                h.readTicks=h.contactTicks=0;
                h.wallQueries=h.narrowQueries=h.skippedVertices=0;
#endif
                h.weakMask=0;
                h.maintained=false;
                h.motion = "idle";
                h.action=h.refusal=h.cause=null;
                h.down=h.up=h.cancel=h.eventId=h.measured=h.releasedId=0;
                h.proposed=h.accepted=false;
            }
            if(protection && bound.Count!=0)
            {
                bool lost=false;
                foreach(int id in bound) if(!world.Executor.CheckSettledBinding(id)) lost=true;
                if(lost && !ResolveDrops()) { Fault??="Constraint lost"; return; }
            }
            for (int i=0; i<2; ++i)
            {
                var h=hands[i];
                h.fresh = host.TryGetContactFrame(i == 0 ? SeatedHandSide.Left : SeatedHandSide.Right,
                    out var frame, out long epoch, out long revision);
                if (h.fresh)
                {
                    h.frame.BeginFrame(frame.timestamp);
                    for (int j=0; j<frame.jointValidity.Length; ++j)
                        if (frame.jointValidity[j])
                            h.frame.SetJoint(UnityEngine.XR.Hands.XRHandJointIDUtility.FromIndex(j), frame.jointPoses[j]);
                    h.stamp = frame.timestamp;
                    h.identity = new GraspObservationIdentity((FingerContactHand)i, epoch, revision);
                }
                else if (!host.inputRouter.TryGetRoutedFrame(i == 0 ? SeatedHandSide.Left : SeatedHandSide.Right,
                             out _, out _, out _, out _))
                {
                    h.frame.Clear();
                    h.mask = h.target = 0;
                    Array.Clear(h.confirmed,0,5);
                    h.reference = default;
                }
            }

            rig.Apply(hands[0].frame, hands[1].frame, head, deferDisplay: true);
            world.Surfaces.Refresh();
            tips.Clear();
            for (int i=0; i<2; ++i)
            {
                Hand h = hands[i];
                bool visible = h.skin.skinRenderer.enabled && h.frame.IsTracked;
                world.Tracking[i] = visible;
                if (visible) foreach (var tip in h.tipBones) tips.Add(tip.position);
                if (h.fresh && (!protection || Timely(h))) h.Observe(host, world, visible,protection?practiceMs:0,Clock(h),protection && world.Vessels);
            }
            if (world.Tips.Length != tips.Count) world.Tips = new Vector3[tips.Count];
            tips.CopyTo(world.Tips);
            Drain();
            if (Fault!=null) return;
            for(int id=1;id<=2;id++)
            {
                if(!bound.Contains(id)) continue;
                if (!world.Executor.TryGetBinding(id, out var binding))
                {
                    Fault = "Binding lost";
                    return;
                }
                var h = hands[(int)binding.OwnerHand];
                h.bindingGeneration=binding.BindingGeneration;
                bool strong=protection?h.Confirmed(id,world):h.Supported(id,world);
                // Stop withholding out-of-band samples as soon as opening or
                // separation starts. Keep the original deadline during Up debounce.
                if(h.guard.Pending!=DailyGripGuard.Kind.None && Timely(h) && !strong && h.weakMask==0)
                    h.withdrawing=true;
                bool expired=protection && h.guard.Expired(Clock(h));
                bool allowUp=expired && h.withdrawing && Timely(h) && !strong &&
                    h.trend=="opening" && !h.openingGraceUsed;
                if(allowUp)h.openingGraceUsed=true;
                if(expired && !allowUp)
                {
                    // A natural Up or Cancel already drained above takes priority.
                    if(world.Tray) {Stop("Recovery timeout",id,(int)binding.OwnerHand);return;}
                    h.refusal="RecoveryTimeout";
                    OwnerLost(id,h,binding.SourceEpoch);
                    if(Fault!=null)return;
                    continue;
                }
                if (!h.fresh || !world.Tracking[(int)binding.OwnerHand] || protection && !Timely(h)) continue;
                // During the Up debounce, keep the last accepted anchor instead
                // of pulling a released pen/cap along with the departing wrist.
                if (!strong)
                {
                    h.reference=default;
                    BlockScore=true;
                    Feedback="抓握不稳";
                    // Missing contact never restarts a pending guard.
                    continue;
                }
                h.withdrawing=h.openingGraceUsed=false;
                Pose proposal=h.palm;
#if UNITY_EDITOR
                if (TestAnchor!=null) proposal=TestAnchor(id,proposal);
#endif
                h.proposed=true;
                h.attempt=new Pose(proposal.position+proposal.rotation*binding.PalmRelativePositionM,
                    proposal.rotation*binding.PalmRelativeRotationXyzw);
                h.before=new Pose(binding.DesiredWorldPositionM,binding.DesiredWorldRotationXyzw);
                h.accepted=world.Executor.UpdateAuthorizedAnchor(h.identity, proposal, h.stamp, out var refusal);
                if (!h.accepted) h.refusal=refusal.ToString();
                GuardedAnchor(h,id,binding,proposal);
                if (Fault!=null) return;
                if (!h.accepted) continue;
                // A widening pinch and unfolding digits change the fitted finger
                // constellation even when the wrist is stationary. Rebase after
                // opening so a departing finger cannot torque a supported vessel.
                // Contact edges, release, wrist motion and PhysX remain authoritative.
                bool opening=protection && world.Vessels && h.openingVessel;
#if UNITY_EDITOR
                if (TestOriginalOpening) opening=false;
#endif
                if(opening)
                {
                    h.reference=default;
                    h.motion="opening";
                    continue;
                }
                if (!world.Tray && !(world.Knife && id == 2)) h.DriveFingers(world, binding);
            }
            if(Feedback==null)
            {
                if(bound.Count>0)
                    Feedback=hands[0].guard.Pending!=DailyGripGuard.Kind.None ||
                        hands[1].guard.Pending!=DailyGripGuard.Kind.None?"抓握不稳":"已抓稳";
                else if(hands[0].mask!=0 || hands[1].mask!=0 || hands[0].target!=0 || hands[1].target!=0)
                    Feedback="接触中";
            }
#if UNITY_EDITOR
            TestSkin?.Invoke(Revision(0),false);
#endif
            rig.DisplayContacts(world);
#if UNITY_EDITOR
            TestSkin?.Invoke(Revision(0),true);
#endif
        }

        void Drain(int droppedId=0,ulong droppedCommand=0)
        {
            foreach (var edge in host.DrainFingerContactEvents())
            {
                var h = hands[(int)edge.Hand];
                int bit = 1 << (int)edge.Finger;
                if (edge.Type == FingerContactEventType.Down) { h.down|=bit; h.mask |= bit; h.confirmed[(int)edge.Finger]=edge.ObjectId; }
                if (edge.Type == FingerContactEventType.Up) h.up|=bit;
                if (edge.Type == FingerContactEventType.Cancel) { h.cancel|=bit; h.cause=edge.CancelReason.ToString(); }
                if (edge.Type == FingerContactEventType.Up || edge.Type == FingerContactEventType.Cancel)
                {
                    h.mask &= ~bit;
                    h.confirmed[(int)edge.Finger]=0;
                }
            }
            var transitions=host.DrainGraspTransitions();
            for(int i=0;i<transitions.Length;i++)
            {
                var t=transitions[i];
                if (t.Type == GraspTransitionType.HandoverPending || t.Type == GraspTransitionType.HandoverAborted)
                    continue;
                Hand h = hands[(int)t.OwnerHand];
                h.action=t.Type.ToString();
                h.eventId=t.ObjectId;
                h.cause=t.Reason.ToString();
                // Power to cage can appear within CancelHand. Such an
                // intermediate composition cannot update a destroyed joint.
                if(t.ObjectId==droppedId && t.Type==GraspTransitionType.GraspMaintained &&
                    i+1<transitions.Length && transitions[i+1].ObjectId==droppedId &&
                    transitions[i+1].OwnerHand==t.OwnerHand &&
                    transitions[i+1].Type==GraspTransitionType.GraspCancelled &&
                    transitions[i+1].TransitionSequence>t.TransitionSequence)continue;
                var body = world.Bodies[t.ObjectId];
                var palm=h.palm;
                if(protection && t.Type==GraspTransitionType.GraspMaintained && t.ObjectId!=droppedId)
                {
                    if(!world.Executor.TryGetApprovedPalm(t.ObjectId,t.OwnerHand,out palm))
                    { Stop("Missing approved palm",t.ObjectId,(int)t.OwnerHand); return; }
                    h.maintained=true;
                }
                var measuredPose=new Pose(body.position,body.rotation);
                var obs = new GraspConstraintObservation(h.identity,measuredPose,palm);
                if(t.ObjectId==droppedId)
                {
                    if(!mapper.AcknowledgePhysicalDrop(t,obs,droppedCommand))
                    { Stop("Unmatched physical drop",t.ObjectId,(int)t.OwnerHand); return; }
                }
                else
                {
                    bool releasingVessel=world.Vessels && t.Type==GraspTransitionType.GraspReleased;
                    var rendered=releasingVessel ? new Pose(body.transform.position,body.transform.rotation) : default;
                    var result = mapper.Submit(t, obs);
                    if (!result.Accepted) { Stop(result.Refusal.ToString(),t.ObjectId,(int)t.OwnerHand); return; }
                    if(releasingVessel)
                    {
                        h.releasedId=t.ObjectId;
                        h.releaseBefore=measuredPose;
                        h.releaseDisplay=rendered;
                        h.releaseAfter=new Pose(body.position,body.rotation);
                    }
                }
                world.ReleasedNormally[t.ObjectId] = t.Type == GraspTransitionType.GraspReleased &&
                    world.Tracking[(int)t.OwnerHand];
                if(!t.HasOwner && t.Type!=GraspTransitionType.GraspReleased)
                {
                    BlockScore=true;
                    if(world.Tray && protection) { Stop("Tray support lost",t.ObjectId,(int)t.OwnerHand); return; }
                }
                if(t.Type!=GraspTransitionType.GraspMaintained)
                    NoteVesselTransition(t.ObjectId,(int)t.OwnerHand,t.HasOwner,
                        t.Type==GraspTransitionType.GraspReleased,h.refusal);
                if (t.HasOwner) bound.Add(t.ObjectId);
                else bound.Remove(t.ObjectId);
                if(t.Type!=GraspTransitionType.GraspMaintained)
                {
                    foreach(var side in hands)
                        if(side.guard.ObjectId==t.ObjectId) {side.guard.Reset();side.withdrawing=false;}
                    h.withdrawing=h.openingGraceUsed=false;
                }
                h.reference = default;
            }
        }

        internal bool LostBinding()
        {
            foreach (int id in bound)
                if (!world.Executor.TryGetBinding(id, out _)) return true;
            return false;
        }

        internal static bool Opposed(Vector3 a, Vector3 b) => Vector3.Dot(a,b) < -.1f;

        sealed class Hand
        {
            internal readonly BareHandJointFrame frame = new BareHandJointFrame();
            internal readonly ElenaSkinContactSampler skin;
            internal readonly Transform[] tipBones = new Transform[5];
            internal bool fresh, proposed, accepted, traceWeak;
            internal int down, up, cancel, measured, eventId, traceOwner;
            internal string action, cause, refusal, trend;
            internal float spread, curl;
            internal bool openingVessel;
            double trendTime;
            internal Pose before, attempt;
            internal int releasedId;
            internal Pose releaseBefore,releaseDisplay,releaseAfter;
            long lastEpoch;
            internal void ReadTrend()
            {
                float c=0f;
                for (int j=1;j<5;j++) {var a=frame.GetFingerAngles(j);c+=a.Middle+a.Distal;}
                float distance=frame.PinchDistanceM;
                trend=lastEpoch!=identity.Epoch?"unknown":c<curl && distance>spread?"opening":
                    c>curl && distance<spread?"closing":"mixed";
                openingVessel=trend=="opening" &&
                    DailyGripGuard.Opening(stamp-trendTime,distance-spread,curl-c);
                trendTime=stamp;
                lastEpoch=identity.Epoch;
                curl=c;
                spread=distance;
            }
            internal int mask, target;
            internal string motion;
            internal Pose palm;
            internal double stamp;
            internal GraspObservationIdentity identity;
            internal InHandConstellation reference;
            Pose relative;
            readonly List<Vector3> points = new List<Vector3>();
            readonly List<int> fingers = new List<int>();
            readonly float[] depths = new float[5];
            readonly List<InHandFingerPoint> constellation = new List<InHandFingerPoint>(5);
            internal readonly FingerContactSample[] best = new FingerContactSample[5];

            internal Hand(ElenaSkinContactSampler sampler)
            {
                skin = sampler;
                for (int i=0; i<5; ++i)
                    if (!skin.TryGetTipTransform((FingerContactFinger)i, out tipBones[i], out _))
                        throw new InvalidOperationException(skin.ResolveError);
            }

            internal bool withdrawing,maintained,openingGraceUsed;
            int requireSeparation;
            internal readonly int[] confirmed=new int[5];
            internal int weakMask;
            internal readonly DailyGripGuard guard=new DailyGripGuard();
            internal long scoredRevision,scoredEpoch;
            internal ulong bindingGeneration;

            // Only already-confirmed digits on a continuously owned vessel are
            // eligible. Never feed a synthetic distance, a new Down or a foreign item.
            int Retainable(DailyWorld world, int id, int ms, double now)
            {
                if(ms==0 || withdrawing || !world.Vessels || world.Tray || id<1 || id>2 || world.Fine[id] ||
                   (mask&1)==0 || (measured&1)==0 || trend=="opening" ||
                   !world.Executor.TryGetBinding(id,out var b) || !b.Valid || b.OwnerHand!=identity.Hand ||
                   b.SourceEpoch!=identity.Epoch || identity.Revision<=b.SourceRevision ||
                   b.AnchorTimestampS>=stamp || guard.Pending==DailyGripGuard.Kind.Anchor) return 0;
                int use=0;
                for(int i=0;i<5;i++)
                {
                    if(confirmed[i]!=id || (mask&measured&(1<<i))==0 || !best[i].Valid || best[i].ObjectId!=id ||
                       !(best[i].SignedDistance<.005f) ||
                       i!=0 && !Opposed(best[0].Normal,best[i].Normal)) continue;
                    use|=1<<i;
                }
                if((use&1)==0 || use==1 || Confirmed(id,world))return 0;
                if(guard.Read(DailyGripGuard.Kind.Support,ms,now,id,b.SourceEpoch,b.BindingGeneration,
                    identity.Revision,true)!=DailyGripGuard.Outcome.Hold)return 0;
                return use;
            }

            // The same 32 vessel wall boxes used to scan every distal vertex
            // twice. Keep vertex/shape order and the exact PhysX narrow phase.
            readonly Vector3[] lower=new Vector3[5], upper=new Vector3[5];
            // Preserve mesh order, including interleaved fingers. Adjacent
            // vertices mapped to the same digit can be skipped as a run when
            // the existing broad phase has rejected that entire digit.
#if UNITY_EDITOR
            internal long readTicks,contactTicks;
            internal int wallQueries,narrowQueries,skippedVertices;
#endif
            int[] nextRun=Array.Empty<int>();
            void BoundDigits(bool grouped)
            {
                if(grouped && nextRun.Length<points.Count)nextRun=new int[points.Count];
                for(int j=0;j<5;j++)
                {
                    lower[j]=Vector3.positiveInfinity;
                    upper[j]=Vector3.negativeInfinity;
                }
                int first=0;
                for(int j=0;j<points.Count;j++)
                {
                    int i=fingers[j];
                    lower[i]=Vector3.Min(lower[i],points[j]);
                    upper[i]=Vector3.Max(upper[i],points[j]);
                    if(grouped && (j+1==points.Count || fingers[j+1]!=i))
                    {
                        nextRun[first]=j+1;
                        first=j+1;
                    }
                }
            }

            int IntersectingDigits(Bounds b,int pass)
            {
                var min=b.min-Vector3.one*.000001f;
                var max=b.max+Vector3.one*.000001f;
                int keep=0;
                for(int i=pass;i<(pass==0?1:5);i++)
                {
                    var lo=lower[i];var hi=upper[i];
                    if(hi.x<min.x || hi.y<min.y || hi.z<min.z || lo.x>max.x || lo.y>max.y || lo.z>max.z)continue;
                    keep|=1<<i;
                }
                return keep;
            }

            internal void Observe(VirtualHandHost host, DailyWorld w, bool visible,int ms,double now,bool protectedVessel)
            {
                ReadTrend();
#if UNITY_EDITOR
                long started=System.Diagnostics.Stopwatch.GetTimestamp();
#endif
                bool valid = visible && skin.ReadDistalSkin(points, fingers);
#if UNITY_EDITOR
                long sampled=System.Diagnostics.Stopwatch.GetTimestamp();
                readTicks=sampled-started;
#endif
                if (valid) palm = new Pose(skin.PalmReference.position, skin.PalmReference.rotation);
                for (int i=0; i<5; ++i)
                    best[i] = new FingerContactSample { Hand = skin.hand, Finger = (FingerContactFinger)i,
                        SignedDistance = .02f, Normal = Vector3.up, Valid = valid,
                        TruthSource = FingerContactTruthSource.InferredContact };
                if (valid)
                {
                    // The thumb stays on the rail while the other digits roll
                    // underneath it. Moving the index must not drag the tray.
                    if (w.Tray) palm = new Pose(tipBones[0].position,Quaternion.identity);
                    bool grouped=protectedVessel;
#if UNITY_EDITOR
                    grouped &= !w.Surfaces.TestFullScan;
#endif
                    if(protectedVessel)BoundDigits(grouped);
                    // Evaluate the thumb first. Among equally close skin vertices
                    // prefer shallow, opposed surface contact in either mesh order.
                    for (int pass=0; pass<2; pass++)
                    for (int k=0; k<w.Grips.Count; ++k)
                    {
                        var col = w.Grips[k];
                        int id = w.Ids[k];
                        if(protectedVessel && pass==1 && best[0].ObjectId!=id)continue;
                        if (!col || !col.enabled || !col.gameObject.activeInHierarchy) continue;
                        Bounds bounds = col.bounds;
                        bounds.Expand(.012f);
                        int relevant=protectedVessel?IntersectingDigits(bounds,pass):31;
                        if(relevant==0)continue;
#if UNITY_EDITOR
                        ++wallQueries;
#endif
                        var query=grouped?w.Surfaces.PrepareGrip(col):default;
                        bool precision=w.Fine[id];
                        for (int j=0; j<points.Count; ++j)
                        {
                            int finger = fingers[j];
                            if ((finger==0)!=(pass==0) || (relevant & (1<<finger))==0 ||
                                precision && finger>1)
                            {
                                // Every vertex in the run has the same eligibility.
                                if(grouped)
                                {
#if UNITY_EDITOR
                                    skippedVertices+=nextRun[j]-j-1;
#endif
                                    j=nextRun[j]-1;
                                }
                                continue;
                            }
                            Vector3 p = points[j];
                            if (!bounds.Contains(p)) continue;
                            ref var candidate = ref best[finger];
#if UNITY_EDITOR
                            ++narrowQueries;
#endif
                            var contact=grouped?query:w.Surfaces.PrepareGrip(col);
                            if (!contact.Sample(p,out float gap,out var q,out var normal)) continue;
                            if (finger!=0 && !(w.Knife && id==1))
                            {
                                if(best[0].ObjectId!=id || !Opposed(best[0].Normal,normal)) continue;
                                if(best[0].SignedDistance>=.004f && !(ms>0 && w.Vessels && !w.Fine[id] &&
                                    best[0].SignedDistance<.005f && confirmed[0]==id && confirmed[finger]==id &&
                                    w.Executor.TryGetBinding(id,out var vessel) && vessel.OwnerHand==identity.Hand &&
                                    vessel.SourceEpoch==identity.Epoch))continue;
                            }
                            float depth = (p-q).sqrMagnitude;
                            if (gap > candidate.SignedDistance || (gap == candidate.SignedDistance && depth >= depths[finger])) continue;
                            depths[finger] = depth;
                            candidate.SignedDistance = gap;
                            candidate.Point = q;
                            candidate.Normal = normal;
                            candidate.ObjectId = id;
                            measured |= 1<<finger;
                        }
                    }
#if UNITY_EDITOR
                    contactTicks=System.Diagnostics.Stopwatch.GetTimestamp()-sampled;
#endif
                    int rail = best[0].ObjectId;
                    if (w.Tray && rail!=0 && best[0].SignedDistance < .004f &&
                        w.Executor.TryGetBinding(rail,out var owner) && owner.OwnerHand == skin.hand)
                    {
                        for (int j=0;j<points.Count;j++)
                        {
                            int finger = fingers[j];
                            if (finger==0 || best[finger].SignedDistance==0) continue;
                            if (!w.Surfaces.UnderRail(rail,points[j],out var gap,out var q,out var n) ||
                                gap>=best[finger].SignedDistance || !Opposed(best[0].Normal,n)) continue;
                            best[finger].ObjectId = rail;
                            measured |= 1<<finger;
                            best[finger].SignedDistance = gap;
                            best[finger].Point = q;
                            best[finger].Normal = n;
                            motion = "under-rail";
                        }
                    }
                }
                if(protectedVessel)
                {
                    int id=best[0].ObjectId;
                    bool measuredThumb=valid && (measured&1)!=0;
                    // In strict mode we do not bridge the measured 4--5 mm gap.
                    // A closed hand losing its thumb is not an intentional Up.
                    // Reuse the original FSM debounce and require a real exit
                    // before another acquisition can begin on this same vessel.
                    if(requireSeparation!=0)
                    {
                        if(!valid || measuredThumb && id==requireSeparation && best[0].SignedDistance<.005f)
                        {target=0;return;}
                        requireSeparation=0;
                    }
                    if(ms==0 && measuredThumb && id>0 && confirmed[0]==id && trend!="opening" &&
                        best[0].SignedDistance>=.004f && best[0].SignedDistance<.005f &&
                        host.CompletingThumbExit(identity.Hand,id) &&
                        w.Executor.TryGetBinding(id,out var held) && held.OwnerHand==identity.Hand &&
                        held.SourceEpoch==identity.Epoch && host.TryGetGraspOwner(id,out var owner) && owner==identity.Hand)
                    {
                        requireSeparation=id;
                        refusal="SupportLost";
                        target=0;
                        host.NotifyPhysicalSlip(id,identity.Hand,identity.Epoch);
                        return;
                    }
                }
                weakMask=Retainable(w,best[0].ObjectId,ms,now);
                // A departing finger keeps its previous object ID for Up debounce.
                // A switch to another object produces Cancel, never a fake release.
                for (int i=0; i<5; ++i)
                {
                    if (best[i].ObjectId == 0) best[i].ObjectId = previous[i];
                    else previous[i] = best[i].ObjectId;
                    if((weakMask&(1<<i))==0 || best[i].SignedDistance<.004f)
                        host.SubmitFingerContact(best[i], identity.Epoch, identity.Revision);
                }
                target = best[0].SignedDistance < .004f ? best[0].ObjectId : 0;
            }

            readonly int[] previous = new int[5];

            internal bool Confirmed(int id, DailyWorld w)
            {
                if(!Supported(id,w))return false;
                if(!w.Vessels)return true;
                if(confirmed[0]!=id || (measured&1)==0)return false;
                for(int i=1;i<5;i++)
                    if(confirmed[i]==id && (measured&(1<<i))!=0 && best[i].Valid &&
                        best[i].ObjectId==id && best[i].SignedDistance<.004f &&
                        Opposed(best[0].Normal,best[i].Normal))return true;
                return false;
            }

            internal bool Supported(int id, DailyWorld w)
            {
                int count = 0;
                for (int i=0;i<5;i++)
                    if (best[i].Valid && best[i].ObjectId == id && best[i].SignedDistance < .004f) count++;
                return count >= 2 && ((w.Knife && id==1) ||
                    (best[0].ObjectId == id && best[0].SignedDistance < .004f));
            }

            internal void DriveFingers(DailyWorld w, PhysicalGraspBindingSnapshot b)
            {
                constellation.Clear();
                for (int i=0; i<5; ++i)
                    if ((mask & (1 << i)) != 0 && best[i].ObjectId == b.ObjectId && best[i].SignedDistance < .004f)
                        constellation.Add(new InHandFingerPoint((FingerContactFinger)i, tipBones[i].position));
                bool rotate = constellation.Count >= 3;
                if (constellation.Count < 2 ||
                    !InHandManipulationMath.TryBuildConstellation(palm, constellation, rotate, out var current, out _))
                {
                    reference = default;
                    return;
                }
                if (!reference.Valid || current.FingerMask != reference.FingerMask)
                {
                    reference = current;
                    relative = new Pose(b.PalmRelativePositionM, b.PalmRelativeRotationXyzw);
                    return;
                }
                if (InHandManipulationMath.TrySolvePalmRelativeTarget(reference, current, relative, rotate,
                    out var targetPose, out _))
                    motion = w.Executor.TryUpdateAuthorizedPalmRelativeTarget(b.ObjectId,identity,palm,targetPose,stamp,
                        out var refusal,out bool clamped) ? clamped ? "clamped" : "accepted" : refusal.ToString();
            }
        }
    }
}
