using System;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;

namespace Neuralife.VirtualHand
{
    // Per owner, not per device frame. An unresolved interruption cannot reset its own deadline.
    internal sealed class DailyGripGuard
    {
        internal enum Outcome { Reject, Hold, End, Ready }
        internal enum Kind { None, Anchor, Support }
        internal Kind Pending { get; private set; }
        internal double Started { get; private set; }
        internal int ObjectId { get; private set; }
        long epoch, revision;
        ulong generation;
        double last;
        int duration;
        // Reject rigid-pose noise without tying the opening detector to a
        // specific display rate. Only the finger-relative fit is gated.
        internal static bool Opening(double dt,float spreadM,float extensionDeg) =>
            Finite(dt) && dt>0 && dt<.045 && Finite(spreadM) && Finite(extensionDeg) &&
            spreadM>=.072*dt && extensionDeg>=72*dt;

        internal static int Window(int ms) => ms==0 || ms==30 || ms==50 || ms==65 ? ms : 0;
        internal void Reset() { Pending=Kind.None; ObjectId=0; }
        internal bool Expired(double time) => Pending!=Kind.None &&
            (!Finite(time) || time<last || (time-Started)*1000d+1e-8>=duration);

        internal Outcome Read(Kind weak, int ms, double time, int id,long session,ulong binding,long sample,
                              bool witnessed)
        {
            if(!Finite(time) || time<0 || id<1 || session<1 || sample<1 || !witnessed) return Outcome.Reject;
            if(Pending!=Kind.None)
            {
                if(session!=epoch || binding!=generation || id!=ObjectId || sample<=revision || time<=last)
                    return Outcome.Reject;
                if(Expired(time)) return Outcome.End;
                if(weak==Kind.None) { Reset(); return Outcome.Ready; }
                if(weak!=Pending || weak==Kind.Anchor) return Outcome.End;
            }
            else
            {
                if(weak==Kind.None) return Outcome.Ready;
                duration=Window(ms);
                if(duration==0) return Outcome.End;
                epoch=session;generation=binding;ObjectId=id;Started=time;Pending=weak;
            }
            revision=sample;last=time;
            return Outcome.Hold;
        }

        internal static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);
        internal static bool Finite(Pose p) => Finite(p.position.sqrMagnitude) &&
            Finite(Quaternion.Dot(p.rotation,p.rotation)) && Quaternion.Dot(p.rotation,p.rotation)>1e-8f;
    }

    // UI-only. A release by the unaffected hand must not hide the failure,
    // regardless of the order in which the host delivered the two transitions.
    internal struct VesselLossNotice
    {
        int hand;
        public int Vessel { get; private set; }
        string text;
        double until;

        public string Read(double now) => now<until ? text : null;
        public void ClearFor(int id,int side)
        {
            if(Vessel==id || hand==side)text=null;
        }
        public void Set(int id,int side,string refusal,string tracking,double now)
        {
            string issue=refusal switch
            {
                "SlipDropped"=>"物理滑脱",
                "SlipExceeded"=>"目标偏差过大",
                "RecoveryTimeout"=>"支撑超时",
                _=>tracking??"接触中断"
            };
            hand=side;
            Vessel=id;
            text=(side==0?"左手":"右手")+(id==1?"杯子":"奶壶")+"已脱手 · "+issue;
            until=now+1.5;
        }
    }

    internal sealed partial class DailyInteraction
    {
        // The old complete-frame contract remains in DailyInput. The experimental gap
        // band can retain measured contacts, never create Down events or change owners.
        internal bool protection=true;
        internal int practiceMs;
        internal bool replay;
        internal string Feedback { get; private set; }
        internal DailyInput noticeInput;
        VesselLossNotice loss;
        double NoticeTime => replay && noticeInput!=null
            ? noticeInput.PairTime : Time.unscaledTimeAsDouble;
        internal string VesselNotice => loss.Read(NoticeTime);

        void NoteVesselTransition(int id,int side,bool owned,bool released,string refusal)
        {
            if(!protection || !world.Vessels)return;
            if(owned || released)
            {
                loss.ClearFor(id,side);
                return;
            }
            if(!bound.Contains(id) || (id!=1 && id!=2))return;
            loss.Set(id,side,refusal,noticeInput?.TrackingIssue(side),NoticeTime);
        }

        internal string PanelFeedback()
        {
            if(VesselNotice==null || Feedback=="抓握不稳")return Feedback;
            int peer=loss.Vessel==1?2:1;
            if(!world.Executor.TryGetBinding(peer,out var binding) || !binding.Valid)return "未持物";
            return binding.OwnerHand==FingerContactHand.Left
                ? (peer==1?"左手持杯":"左手持壶")
                : (peer==1?"右手持杯":"右手持壶");
        }
        internal bool BlockScore { get; private set; }
        internal int FaultObject { get; private set; }
        internal int FaultSide { get; private set; }=-1;
        internal string Failure(string reason)
        {
            string side=FaultSide==0?"左手":FaultSide==1?"右手":"双手";
            string what=world.Bodies.TryGetValue(FaultObject,out var rb)?rb.name:"";
            return side+" "+what+ " / "+reason;
        }

        double Clock(Hand h) => replay?h.stamp:Time.realtimeSinceStartupAsDouble;
        void Stop(string cause,int id,int side)
        {
            Fault=cause;FaultObject=id;FaultSide=side;
        }

        bool Timely(Hand h)
        {
            if(!h.fresh || !DailyGripGuard.Finite(h.stamp))return false;
            double age=Clock(h)-h.stamp;
            return age>=0 && age<.045;
        }

        void OwnerLost(int id,Hand h,long epoch,ulong droppedCommand=0)
        {
            Feedback=(h.identity.Hand==FingerContactHand.Left?"左手 ":"右手 ")+world.Bodies[id].name+
                 " / "+(h.refusal??"接触中断");
            h.guard.Reset();
            h.reference=default;
            h.mask=0;
            h.weakMask=0;
            world.ReleasedNormally[id]=false;
            host.NotifyPhysicalSlip(id,h.identity.Hand,epoch);
            Drain(droppedCommand==0?0:id,droppedCommand);
            if (bound.Contains(id) || world.Held(id))
                Stop("Cancellation failed",id,(int)h.identity.Hand);
            BlockScore=true;
        }

        // A missing joint is recoverable locally only with a matching terminal record.
        // Missing or invalid evidence and welded trays still fail closed.
        internal bool ResolveDrops()
        {
            if(!protection || world.Tray) return !LostBinding();
            for(int id=1;id<=2;id++)
            {
                if(!bound.Contains(id) || world.Executor.TryGetBinding(id,out _)) continue;
                var records=world.Executor.Records;
                bool resolved=false;
                for(int k=records.Count-1;k>=0;k--)
                {
                    var record=records[k];
                    if(record.object_id!=id)continue;
                    if(record.terminal!="SlipDropped")break;
                    int side=record.hand=="Left"?0:record.hand=="Right"?1:-1;
                    if(side<0 || hands[side].identity.Epoch!=record.source_epoch ||
                        hands[side].bindingGeneration!=record.binding_generation) break;
                    var h=hands[side];
                    h.refusal="SlipDropped";
                    if(record.command_sequence==0 || record.event_type!="physical_drop" ||
                        record.refusal!="SlipExceeded") break;
                    OwnerLost(id,h,record.source_epoch,record.command_sequence);
                    resolved=Fault==null;
                    break;
                }
                if(!resolved){if(Fault==null)Stop("Constraint lost",id,-1);return false;}
            }
            return true;
        }

        internal bool AllowScore()
        {
            if(!protection) return true;
            if(BlockScore) return false;
            bool any=false;
            foreach(var h in hands)
            {
                if(h.guard.Pending!=DailyGripGuard.Kind.None) return false;
                if(!Timely(h) || h.identity.Revision==h.scoredRevision && h.scoredEpoch==h.identity.Epoch)continue;
                any=true;
            }
            foreach(int id in bound)
            {
                if(!world.Executor.TryGetBinding(id,out var b))return false;
                var h=hands[(int)b.OwnerHand];
                if(!h.fresh || !world.Tracking[(int)b.OwnerHand] ||
                    h.identity.Revision==h.scoredRevision && h.scoredEpoch==h.identity.Epoch ||
                    !h.Confirmed(id,world) || !Timely(h))return false;
            }
            if(!any)return false;
            foreach(var h in hands) { h.scoredRevision=h.identity.Revision;h.scoredEpoch=h.identity.Epoch; }
            return true;
        }

        void GuardedAnchor(Hand h,int id,PhysicalGraspBindingSnapshot b,Pose proposal)
        {
            int side=(int)b.OwnerHand;
            var guard=h.guard;
            double now=Clock(h);
            if(guard.Pending!=DailyGripGuard.Kind.None && guard.Expired(now))
            {
                h.refusal="RecoveryTimeout";
                if(world.Tray)Stop(h.refusal,id,side);
                else OwnerLost(id,h,b.SourceEpoch);
                return;
            }
            if (!h.accepted)
            {
                if(h.refusal!="SlipExceeded" || !protection || world.Tray) {Stop(h.refusal,id,side);return;}
                var rb=world.Bodies[id];
                var profile=rb.GetComponent<PhysicalGraspBody>();
                if(!profile || !b.Valid || !DailyGripGuard.Finite(proposal) || !DailyGripGuard.Finite(h.attempt) ||
                   !DailyGripGuard.Finite(h.before) || !DailyGripGuard.Finite(new Pose(rb.position,rb.rotation)) ||
                   b.SourceEpoch!=h.identity.Epoch || (h.identity.Revision<b.SourceRevision || h.identity.Revision==b.SourceRevision && !h.maintained) ||
                   h.stamp<=b.AnchorTimestampS || !DailyGripGuard.Finite(profile.MaxSlipM) || profile.MaxSlipM<=0 ||
                   Vector3.Distance(rb.position,h.before.position)>profile.MaxSlipM ||
                   !world.Executor.TryGetBinding(id,out var still) || !still.Valid ||
                   still.BindingGeneration!=b.BindingGeneration || still.OwnerHand!=b.OwnerHand ||
                   !host.TryGetGraspOwner(id,out var holder) || holder!=b.OwnerHand)
                {
                    Stop("Invalid anchor state",id,side);
                    return;
                }
                BlockScore=true;
                h.reference=default;
                var outcome=guard.Read(DailyGripGuard.Kind.Anchor,30,now,id,b.SourceEpoch,
                    b.BindingGeneration,h.identity.Revision,true);
                if(outcome==DailyGripGuard.Outcome.Hold)
                {
                    h.motion="anchor-rejected";
                    Feedback=(side==0?"左手 ":"右手 ")+rb.name+" / SlipExceeded";
                    return;
                }
                if(world.Tray || outcome==DailyGripGuard.Outcome.Reject)Stop("Repeated anchor refusal",id,side);
                else OwnerLost(id,h,b.SourceEpoch);
            }
            else if(guard.Pending!=DailyGripGuard.Kind.None)
            {
                if(guard.Read(DailyGripGuard.Kind.None,0,now,id,b.SourceEpoch,b.BindingGeneration,
                    h.identity.Revision,true)!=DailyGripGuard.Outcome.Ready)
                    Stop("Recovery identity mismatch",id,side);
                else h.motion="recovered";
            }
        }
    }
}
