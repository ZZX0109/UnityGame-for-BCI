using System;
using System.IO;
using Neuralife.VirtualHand.Interaction.Grasp;
using UnityEngine;
using UnityEngine.XR.Hands;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;

namespace Neuralife.VirtualHand
{
    // Diagnostic channel only. No data from the trace flows back to the host.
    internal sealed partial class DailyInteraction
    {
        [Serializable] internal struct Surface
        {
            public int candidate;
            public bool measured;
            public float gapM;
            public Vector3 normal;
        }

        [Serializable] internal struct Snapshot
        {
            public double now, received, ageMs, stamp, anchorTime;
            public long dyn, sourceEpoch, epoch, revision, interrupts;
            // Sequence counts captures, including both hands at one timestamp.
            // Omitted rows count actual capacity loss in this file only.
            public long captureSequence;
            public int omittedRows;
            public int recoveryMs, weakMask, causeSide, causeObject;
            public bool protection, collateral, firmVessels, preserveReleasePose, protectVesselPalm;
            public string recovery, observation;
            public ulong physics, generation, record;
            public int side, count, bits, validDigits, mask, support, down, up, cancel, id, previousId;
            public bool focused, running, visible, wristValid, fresh, bound, validBinding, eligible, proposed, accepted;
            public string phase, task, source, action, reason, refusal, physical, signal, body, mode, opening;
            public Pose wrist, palm, anchor, candidate, actual;
            // Only a positive releasedId has a measured vessel release pair.
            public int releasedId;
            public Pose releaseBefore,releaseDisplay,releaseAfter;
            public float maxSlipM, actualErrorM, rotationErrorDeg, candidateErrorM, thumbSpreadM, curl;
            public Surface thumb, index, middle, ring, little;
        }

        internal sealed class Trace
        {
            // Dynamic + physical samples, two sides. Keep pre-roll even after a window ends.
            const int Capacity=2048;
            readonly Snapshot[] rows = new Snapshot[Capacity];
            readonly string prefix;
            // Freeze completed windows in bounded memory. Avoid disk IO and
            // serializing the executor while the user is moving a held body.
            readonly Snapshot[] saved = new Snapshot[Capacity];
            // Mark completed windows in place. Spill only when overwriting
            // a required slot, so adjacent windows share their overlap once.
            readonly bool[] retained = new bool[Capacity];
            int next, count, sequence, stored, clipped;
            long captureSequence;
            double start = -1, latest = -1;
            bool off;
            internal Trace(string path) { prefix=path; }
            internal void Add(Snapshot row)
            {
                if (off) return;
                if(count==rows.Length && (retained[next] || (start>=0 && rows[next].now>=start-.5)))
                {
                    // Even an unbroken stream of signals cannot overwrite
                    // the first event. Keep the newest window in the ring.
                    if(stored<saved.Length) saved[stored++]=rows[next];
                    else clipped++;
                }
                retained[next]=false;
                row.captureSequence=++captureSequence;
                rows[next]=row;
                next=(next+1)%rows.Length;
                count=Math.Min(count+1,rows.Length);
                if (!string.IsNullOrEmpty(row.signal))
                {
                    if (start<0) start=row.now;
                    latest=row.now;
                }
            }

            internal void Poll(double now, PhysicalGraspExecutor executor, bool held)
            {
                if (off || start<0 || now-latest<.5) return;
                if (!held) { Write(now,executor,"window"); return; }
                // Preserve a full first-cause window even in a long static hold.
                for(int j=0;j<count;j++)
                {
                    int slot=(next+rows.Length-count+j)%rows.Length;
                    if(rows[slot].now>=start-.5)retained[slot]=true;
                }
                start=latest=-1;
            }
            internal void Write(double now, PhysicalGraspExecutor executor, string end)
            {
                if (off || count==0) return;
                double mark=start>=0 ? start : now;
                string path=prefix+"-"+(++sequence).ToString("D4");
                try
                {
                    using (var file=new StreamWriter(path+".jsonl",false))
                    {
                        void Emit(Snapshot row)
                        {
                            row.omittedRows=clipped;
                            file.WriteLine(JsonUtility.ToJson(row));
                        }
                        for (int j=0;j<stored;j++) Emit(saved[j]);
                        for (int j=0;j<count;j++)
                        {
                            int slot=(next+rows.Length-count+j)%rows.Length;
                            var r=rows[slot];
                            if (retained[slot] || (r.now>=mark-.5 && r.now<=now)) Emit(r);
                            retained[slot]=false;
                        }
                    }
                    if (executor && executor.Records.Count!=0)
                        File.WriteAllText(path+".executor.ndjson",executor.BuildNdjson());
                    Debug.Log("[DailyGrip] "+path+".jsonl end="+end+" clipped="+clipped+" postMs="+(now-(latest>=0?latest:mark))*1000);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    off=true;
                    Debug.LogWarning("[DailyGrip] recording disabled: "+e.Message);
                }
                start=latest=-1;
                stored=clipped=0;
                if (end!="window") count=next=0;
            }
        }

        static Surface Finger(Hand h,int i,bool sampled)
        {
            var s=h.best[i];
            bool ok=sampled && (h.measured & (1<<i))!=0;
            return new Surface { measured=ok,candidate=ok?s.ObjectId:0,gapM=ok?s.SignedDistance:0,normal=ok?s.Normal:default };
        }

        internal static int JointMask(BareHandJointFrame f)
        {
            int bits=0;
            for (int j=0;j<BareHandJointFrame.JointCount;j++)
                if (f.TryGetJoint(XRHandJointIDUtility.FromIndex(j),out _)) bits|=1<<j;
            return bits;
        }

        internal static int DigitMask(int bits)
        {
            int mask=0;
            for(int i=0;i<5;i++)
            {
                int first=BareHandJointFrame.FingerStarts[i].ToIndex();
                int required=(i==0?15:31)<<first;
                if ((bits&required)==required) mask|=1<<i;
            }
            return mask;
        }

        internal void ObserveTrace(Trace log, int side, BareHandJointFrame f, string task,
            string phase, double now, long dyn, long sourceEpoch, bool running, bool focused, bool offline, string terminal)
        {
            Hand h=hands[side];
            bool sample=phase=="sample" && h.fresh;
            var r=new Snapshot {
                protection=protection,firmVessels=world.FirmVessels,
                preserveReleasePose=world.PreserveReleasePose,protectVesselPalm=world.ProtectPalm,recoveryMs=practiceMs,weakMask=sample?h.weakMask:0,
                recovery=h.guard.Pending==DailyGripGuard.Kind.None?null:
                    h.guard.Pending==DailyGripGuard.Kind.Anchor?"anchor":"support",
                causeSide=FaultSide,causeObject=FaultObject,
                now=now,phase=phase,source=offline?"REPLAY":"LIVE",task=task,side=side,focused=focused,
                running=running,visible=world.Tracking[side],dyn=dyn,sourceEpoch=sourceEpoch,epoch=h.identity.Epoch,
                revision=h.identity.Revision,stamp=h.stamp,physics=world.Executor.LastPhysicsStepSequence,
                fresh=sample,mask=h.mask,down=sample?h.down:0,up=sample?h.up:0,cancel=phase=="sample"?h.cancel:0,
                action=phase=="sample"?h.action:null,reason=phase=="sample"?h.cause:null,refusal=sample?h.refusal:null,
                proposed=sample && h.proposed,accepted=sample && h.accepted,palm=h.palm,
                count=f.ValidJointCount,interrupts=f.Interruptions,bits=JointMask(f),signal=terminal,
                thumb=Finger(h,0,sample),index=Finger(h,1,sample),middle=Finger(h,2,sample),
                ring=Finger(h,3,sample),little=Finger(h,4,sample),previousId=h.traceOwner,
                id=sample?h.eventId:0,opening=sample?h.trend:null,curl=h.curl,thumbSpreadM=h.spread
            };
            if(phase=="sample" && h.releasedId!=0 && h.eventId==h.releasedId)
            {
                r.releasedId=h.releasedId;
                r.releaseBefore=h.releaseBefore;
                r.releaseDisplay=h.releaseDisplay;
                r.releaseAfter=h.releaseAfter;
            }
            r.wristValid=f.TryGetJoint(XRHandJointID.Wrist,out r.wrist);
            r.validDigits=DigitMask(r.bits);
            r.observation=!focused?"FocusLost":!running?"SessionLost":r.count==0?"TrackingLost":
                r.count<26?"Partial":sample?"Fresh":phase=="sample"?"NoNewFrame":"Snapshot";
            r.received=f.ReceivedFrame<0?-1:f.UpdatedAt;
            r.ageMs=r.received<0 || offline?-1:(now-r.received)*1000;
            var records=world.Executor.Records;
            if (records.Count!=0)
            {
                var last=records[records.Count-1];
                r.record=last.record_sequence;
                if (last.hand==(side==0?"Left":"Right")) r.physical=last.terminal;
            }
            for(int id=1;id<=2;id++)
            {
                if (!world.Executor.TryGetBinding(id,out var b) || (int)b.OwnerHand!=side) continue;
                r.id=id;r.bound=true;r.validBinding=b.Valid;r.generation=b.BindingGeneration;
                r.mode=b.Mode==GraspMode.Pinch?"Pinch":b.Mode.ToString();
                r.anchor=new Pose(b.DesiredWorldPositionM,b.DesiredWorldRotationXyzw);
                r.anchorTime=b.AnchorTimestampS;
                r.actualErrorM=Vector3.Distance(b.DesiredWorldPositionM,b.ActualWorldPositionM);
                r.rotationErrorDeg=Quaternion.Angle(b.DesiredWorldRotationXyzw,b.ActualWorldRotationXyzw);
                r.eligible=sample && h.Supported(id,world);
                if (r.proposed)
                {
                    r.candidate=h.attempt;
                    r.candidateErrorM=Vector3.Distance(r.candidate.position,b.ActualWorldPositionM);
                    r.anchor=h.before;
                }
                for (int j=0;j<5;j++)
                    if (sample && h.best[j].ObjectId==id && h.best[j].Valid && h.best[j].SignedDistance<.004f)
                        r.support|=1<<j;
                break;
            }
            if (r.id==0) r.id=h.traceOwner>0?h.traceOwner:h.target;
            r.collateral=phase=="before-clear" && r.bound && FaultObject>0 && FaultObject!=r.id;
            if(phase=="physics" && r.previousId>0 && !r.bound)
                r.signal="ConstraintLost";
            if(!r.bound && phase=="sample" && h.proposed)
            {
                r.candidate=h.attempt;
                r.anchor=h.before;
            }
            if (r.id>0 && world.Bodies.TryGetValue(r.id,out var rb))
            {
                r.actual=new Pose(rb.position,rb.rotation);
                r.body=rb.name;
                var profile=rb.GetComponent<PhysicalGraspBody>();
                if(profile) r.maxSlipM=profile.MaxSlipM;
            }
            if (phase=="sample" && r.signal==null)
            {
                if (h.refusal!=null) r.signal=h.refusal;
                else if (h.traceOwner>0 && (!focused || !running)) r.signal="SessionLost";
                else if (h.traceOwner>0 && f.ValidJointCount!=BareHandJointFrame.JointCount)
                    r.signal=f.ValidJointCount==0?"TrackingLost":"Partial";
                else if (h.traceOwner>0 && !r.bound) r.signal=h.action??"Unbound";
                else if (r.bound && sample && !r.eligible && !h.traceWeak) r.signal="SupportWeak";
                else if (!r.bound && h.traceOwner==0 && h.down!=0) r.signal="TouchOnly";
                else if (r.bound && h.traceOwner==0) r.signal="Bound";
            }
            if (phase=="sample")
            {
                h.traceOwner=r.bound?r.id:0;
                if(sample) h.traceWeak=r.bound && !r.eligible;
            }
            log.Add(r);
        }
    }
}
