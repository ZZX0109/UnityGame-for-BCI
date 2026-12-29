using System;
using System.Collections.Generic;
using System.IO;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    // Observes the executor only. A binding change is never interpreted as a scored drop.
    public sealed class DeskGraspIndex : IDisposable
    {
        [Serializable] public sealed class Fact
        {
            public string runId, session, source="A", version="1.0", kind="grasp",
                sourceUnit="s", clock="UnityRealtime", input, hand, holdId, phase, reason, frameId="world-m";
            public long epoch, seq, sourceEpoch, sourceSeq, generation;
            public int physicsStep, objectId, supportMask;
            public double sourceTime, receivedTime;
            public bool tracked, supported, explicitOpen;
            [NonSerialized] internal float[] requestedOpen;
            public float[] pose=new float[7];
        }

        readonly Dictionary<int,Fact> active=new Dictionary<int,Fact>();
        readonly StreamWriter file;
        readonly string run,session,input;
        long seq,serial;
        bool closed;

        public DeskGraspIndex(string path,string input,string runId=null)
        {
            file=new StreamWriter(path,false);
            this.input=input;
            run=runId??Guid.NewGuid().ToString("N");
            session=Guid.NewGuid().ToString("N");
        }

        void Write(Fact f,string phase,string reason)
        {
            f.phase=phase;
            f.reason=reason;
            f.seq=++seq;
            f.receivedTime=Time.realtimeSinceStartupAsDouble;
            file.WriteLine(JsonUtility.ToJson(f));
        }

        public void Observe(int id,int step,long generation,string owner,long epoch,long revision,
            double time,bool tracked,int mask,bool open,bool released,Vector3 p,Quaternion q)
        {
            if(closed)return;
            active.TryGetValue(id,out var f);
            bool bound=generation>0;
            if(f!=null && step<=f.physicsStep) return;
            bool replace=f!=null && bound && (generation!=f.generation || owner!=f.hand || epoch!=f.sourceEpoch);
            if(replace){
                f.physicsStep=step;
                f.explicitOpen=false;
                Write(f,"cancel","binding_changed");
                active.Remove(id);
                f=null;
            }
            if(f==null && !bound)return;
            bool first=f==null;
            if(first){
                f=new Fact{runId=run,session=session,input=input,objectId=id,epoch=1,sourceEpoch=epoch,
                    generation=generation,hand=owner,holdId=session+"-"+(++serial)};
                active.Add(id,f);
            }
            bool current=tracked && owner==f.hand && epoch==f.sourceEpoch && revision>0 &&
                (first || revision>f.sourceSeq) && time>=f.sourceTime && time<double.PositiveInfinity;
            f.physicsStep=step;
            f.tracked=current;
            if(current){f.sourceTime=time; f.sourceSeq=revision;}
            f.supportMask=current?mask&31:0;
            f.supported=(f.supportMask & (f.supportMask-1))!=0;
            f.explicitOpen=current && open && !first;
            f.pose[0]=p.x; f.pose[1]=p.y; f.pose[2]=p.z;
            f.pose[3]=q.x; f.pose[4]=q.y; f.pose[5]=q.z; f.pose[6]=q.w;
            if(bound && current){
                Write(f,first?"start":"hold",f.supported?"":"support_absent");
                return;
            }
            bool release=!bound && f.explicitOpen && released;
            Write(f,release?"release":"cancel",release?"explicit_open":current?"binding_ended":"tracking_or_sequence");
            active.Remove(id);
        }

        // The free desk leaves ManualIntent enabled during a finger-pose
        // release. Scope this separate, admitted request to the current hold.
        // A new hold, a new target or a new grip must not inherit the edge.
        internal void PoseAccepted(int id,SeatedHandSide side,bool open,HandRigDriver driver=null)
        {
            string hand=side==SeatedHandSide.Left?"left":"right";
            foreach(var f in active.Values)
                if(f.hand==hand) f.requestedOpen=open && f.objectId==id && f.tracked ? PoseLibrary.OpenPose(driver) : null;
        }

        internal bool RequestedOpen(int id,FingerContactHand hand)
        {
            return active.TryGetValue(id,out var f) && f.requestedOpen!=null &&
                f.hand==(hand==FingerContactHand.Left?"left":"right");
        }

        internal bool OwnsGeneration(int id,ulong generation) =>
            generation!=0 && active.TryGetValue(id,out var f) && (ulong)f.generation==generation;

        bool StillOpen(PhysicalGraspLabDriver lab,int id,FingerContactHand hand)
        {
            if(!RequestedOpen(id,hand))return false;
            var side=hand==FingerContactHand.Left?SeatedHandSide.Left:SeatedHandSide.Right;
            var rest=active[id].requestedOpen;
            if(rest!=null && rest.Length==20){
                int i=0;
                while(i<20 && lab.ManualArms.GetHandControlValue(side,i)==rest[i])i++;
                if(i==20)return true;
            }
            active[id].requestedOpen=null;
            return false;
        }

        internal void Sample(PhysicalGraspLabDriver lab,PhysicalGraspBody[] bodies,int firstRecord)
        {
            foreach(var obj in bodies){
                int id=obj.objectId;
                bool live=lab.executor.TryGetBinding(id,out var b) && b.Valid && b.Joint!=null;
                if(!live && !active.ContainsKey(id))continue;
                var side=live?b.OwnerHand:active[id].hand=="left"?FingerContactHand.Left:FingerContactHand.Right;
                var route=lab.contactDriver;
                bool tracked=route.TryGetLatestAuthorizedPalm(side,out var key,out _,out double stamp);
                int mask=0;
                if(route.TryGetManualGraspProximity(side,id,out var contact) && string.IsNullOrEmpty(contact.RejectionReason))
                    mask=contact.SupportMask;
                bool released=false;
                if(!live){
                    var records=lab.executor.Records;
                    for(int i=records.Count-1;i>=firstRecord;i--){
                        var r=records[i];
                        if(r.object_id!=id || !r.accepted || r.command_type!="Release")continue;
                        released=r.terminal=="Released" && r.hand==side.ToString() && r.source_epoch==key.Epoch &&
                            r.source_revision==key.Revision && OwnsGeneration(id,r.binding_generation);
                        break;
                    }
                }
                Observe(id,lab.ManualStep,live?(long)b.BindingGeneration:0,side==FingerContactHand.Left?"left":"right",
                    key.Epoch,key.Revision,stamp,tracked,mask,
                    !route.ManualIntent[(int)side] || StillOpen(lab,id,side),released,obj.body.position,obj.body.rotation);
            }
        }

        public void Cancel(string reason)
        {
            foreach(var f in active.Values){
                f.tracked=f.supported=f.explicitOpen=false;
                f.supportMask=0;
                Write(f,"cancel",reason);
            }
            active.Clear();
        }

        public void Dispose()
        {
            if(closed)return;
            closed=true;
            try{Cancel("recording_ended");}finally{file.Dispose();}
        }
    }
}
