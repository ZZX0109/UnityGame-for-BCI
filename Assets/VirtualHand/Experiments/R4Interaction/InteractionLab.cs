using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;

namespace Neuralife.R4Interaction
{
    [DefaultExecutionOrder(50), RequireComponent(typeof(PhysicalGraspLabDriver))]
    public sealed partial class InteractionLab : MonoBehaviour
    {
        public string Build;
        public bool Running => root && host && host.ManualMode;
        public int Step => host.ManualStep;
        PhysicalGraspLabDriver host;
        GameObject root;
        Trace trace;
        readonly ExportQueue exports=new ExportQueue();
        TrialStop stopReason=TrialStop.HostStop;
        public int PendingExports => exports.Count;
        public string ActiveTrialId => trace?.Id;
        readonly List<DeskProp> props=new List<DeskProp>();
        readonly List<Evidence> samples=new List<Evidence>(12);
        readonly List<string> transitions=new List<string>(5);
        Action<string> collectTransition;
        readonly Arbiter[] gates=new Arbiter[2];
        readonly int[] freshStep=new int[2], requested=new int[2], previous=new int[2];
        readonly GraspAttempt[] attempts=new GraspAttempt[2];
        Vector3 front, goal;
        float radius, baseY;
        string[] layouts={"双杯","6 件","12 件"};
        string status="请选择布局并开始";
        int layout, seed=17, hand=1, focus, step, errors, extra, switches;
        int clamped, toolId, toolSide;
        double lastObservation;
        ulong lastRecord;
        float trialDelta;
        public bool SelectLayout(int index,int randomSeed)
        {
            if(Running || index<0 || index>=layouts.Length || (randomSeed!=17 && randomSeed!=81)) return false;
            layout=index;
            seed=randomSeed;
            return true;
        }
        bool evidence=true;
        SeatedHandSide Side => hand==0?SeatedHandSide.Left:SeatedHandSide.Right;
        const float Rim=PlateGeometry.Height;
        string Output => Path.Combine(Application.persistentDataPath,"NL-OTH");

        void OnEnable()
        {
            collectTransition=transitions.Add;
            host=GetComponent<PhysicalGraspLabDriver>();
            host.customDeskPanel=true;
            host.ManualStopping+=Cleanup;
            host.ManualStepCompleted+=Observe;
            Configure();
        }

        public void Begin()
        {
            End(TrialStop.Restart);
            if(!host.DeskTable) { status="缺少桌面"; return; }
            step=focus=errors=extra=switches=clamped=toolId=toolSide=0;
            for(int h=0;h<2;h++)
            {
                gates[h]=new Arbiter();
                freshStep[h]=requested[h]=previous[h]=0;
                attempts[h]=new GraspAttempt();
            }
            var table=host.DeskTable.bounds;
            front=new Vector3(table.center.x,table.max.y,table.min.z);
            goal=front+new Vector3(0,0,.135f);
            radius=DropZone.DesktopRadius;
            baseY=front.y;
            root=new GameObject("NL-OTH trial");
            try
            {
                if(layout<3)
                {
                    foreach(var item in Item.Layout(new[]{2,6,12}[layout],seed))
                        props.Add(DeskProp.Make(item,root.transform,front,host.DeskTable));
                    var disk=DeskProp.Part(root.transform,PrimitiveType.Cylinder,
                        new Vector3(radius*2,.0003f,radius*2),goal+Vector3.up*.0003f,new Color(.16f,.66f,.54f));
                    disk.enabled=false;
                }
                else BuildTools();
                var registry=new Registry();
                foreach(var p in props)
                {
                    registry.Add(p.Spec.Id,p.Body,p.Profile.colliders);
                    if(!p.Profile.TryValidate(out _,out var why)) throw new InvalidOperationException(why);
                }
                if(!host.StartManualMode(props.Select(p=>p.Profile).ToArray()))
                    throw new InvalidOperationException("桌面授权失败");
                // Tall cups occupy the sweep from the default seated fingers to
                // the desk pose. Raise the shoulder before the first skin sample.
                if(layout<3)
                {
                    var arms=host.ManualArms;
                    var options=arms.ikOptions;
                    options.wristRefinementIterations=8;
                    options.maxIterations+=options.wristRefinementIterations;
                    arms.ikOptions=options;
                    arms.leftTarget=arms.leftTarget.With(0,6f).With(4,85f).With(5,15f);
                    arms.rightTarget=arms.rightTarget.With(0,6f).With(4,85f).With(5,15f);
                }
                foreach(var p in props) host.SetGripHint(p.Spec.Id,
                    p.Spec.Wrap ? PhysicalGraspLabDriver.NearCupHint : p.Spec.Hint);
                host.contactDriver.ManualCandidateSelector=Choose;
                lastRecord=LatestRecord();
                string initial=layouts[layout]+" "+string.Join("|",props.Select(p=>
                    FormattableString.Invariant($"{p.Spec.Id},{p.Spec.Shape},{p.Spec.X:F4},{p.Spec.Z:F4}")));
                trialDelta=Time.fixedDeltaTime;
                lastObservation=Time.realtimeSinceStartupAsDouble;
                trace=new Trace(Build,seed,initial,EffectiveMode.ToString(),trialDelta,objectCount:props.Count,
                    jawTool:toolId,items:props.Select(p=>p.Spec).ToArray(),states:props.Select(p=>p.State).ToArray(),motion:captureMotion);
                StartFeedback();
                status="等待手动输入";
            }
            catch(Exception e) { End(TrialStop.SetupFailed); status=e.Message; Debug.LogException(e); }
        }

        int Choose(FingerContactHand side,int tick)
        {
            int h=(int)side, held=0;
            bool continuous=freshStep[h]==tick-1;
            var wrist=host.ManualWrist((SeatedHandSide)(h+1)).position;
            samples.Clear();
            freshStep[h]=tick;
            foreach(var p in props)
            {
                int id=p.Spec.Id;
                if(host.contactDriver.ActiveGraspHost.TryGetGraspOwner(id,out var owner) && owner==side)
                    held=id;
                var e=new Evidence{Id=id};
                if(host.contactDriver.TryGetManualGraspProximity(side,id,out var s))
                {
                    p.Remember(h,tick,s);
                    var local=p.transform.InverseTransformPoint(wrist);
                    e.RelativeStep=p.Previous[h].HasValue && continuous ?
                        Vector3.Distance(p.Previous[h].Value,local):float.PositiveInfinity;
                    p.Previous[h]=local;
                    e.Fresh=s.ValidSkinClearance;
                    e.Mask=s.SupportMask;
                    if(held!=id && !p.Spec.AllowsGrip(e.Mask)) e.Blocked=true;
                    e.Gap=s.MinimumSkinDistanceM;
                }
                else p.Previous[h]=null;
                samples.Add(e);
            }
            int pick=gates[h].Choose(tick,samples,held,clamped,host.contactDriver.ManualIntent[h]);
            // Always submit the releasing owner's unmodified open / invalid observation.
            if(held!=0 && !host.contactDriver.ManualIntent[h]) return held;
            return pick;
        }

        bool FreshHand(DeskProp prop,int side) => freshStep[side-1]==step &&
            prop.TryPatch(side-1,step,out var sample) && sample.ValidSkinClearance;

        ulong LatestRecord()
        {
            var records=host.executor.Records;
            return records.Count==0?0:records[records.Count-1].record_sequence;
        }

        // The executor's list is bounded. Use its monotonic sequence, not a list
        // index. Read only new records for the previous physical owner.
        HandDrop ReadDrop(int id,int prior)
        {
            if(prior!=1 && prior!=2) return HandDrop.None;
            var records=host.executor.Records;
            bool missing=ExecutorWindow.Missing(lastRecord,records.Count==0?0:records[0].record_sequence,LatestRecord());
            string actor=prior==1?nameof(FingerContactHand.Left):nameof(FingerContactHand.Right);
            for(int i=records.Count-1;i>=0;i--)
            {
                var record=records[i];
                if(record.record_sequence<=lastRecord) break;
                if(record.object_id!=id || record.event_type!="physical_drop" || record.hand!=actor) continue;
                if(record.terminal==nameof(PhysicalGraspTerminal.SlipDropped)) return HandDrop.Slip;
                if(record.terminal==nameof(PhysicalGraspTerminal.InvalidPhysicsDropped)) return HandDrop.InvalidPhysics;
            }
            return missing?HandDrop.RecordGap:HandDrop.None;
        }

        void Observe(PhysicalGraspLabDriver lab)
        {
            if(!root || trace==null) return;
            lastObservation=Time.realtimeSinceStartupAsDouble;
            step=lab.ManualStep;
            for(int h=0;h<2;h++)
            {
                attempts[h].Observe(trace,step,h+1,lab.contactDriver.ManualIntent[h],requested[h],
                    freshStep[h]==step?gates[h]:null);
            }
            foreach(var p in props)
            {
                int id=p.Spec.Id;
                p.Hand=0; p.Slip=null; p.Grip=default;
                p.Bound=lab.contactDriver.ActiveGraspHost.TryGetGraspOwner(id,out _) ||
                    lab.executor.TryGetBinding(id,out var any) && any.Valid;
                if(lab.TryGetManualGraspFeedback(id,out var f) && f.Owner.HasValue &&
                    (f.State==ManualGraspState.Holding || f.State==ManualGraspState.Lifted) &&
                    lab.executor.TryGetBinding(id,out var binding) && binding.Valid && !binding.Separated &&
                    binding.OwnerHand==f.Owner.Value && binding.Joint && binding.AnchorBody)
                {
                    p.Hand=(int)f.Owner.Value+1;
                    p.Grip=new HandleGrip(p.Hand,binding.Joint.GetInstanceID());
                    p.Slip=binding.SlipM;
                }
                int source=p.Hand!=0?p.Hand:p.State.Owner;
                p.Fresh=source==0 || source==3 || FreshHand(p,source);
            }
            ToolStep();
            var input=new GripTransitions();
            foreach(var p in props)
            {
                int before=p.State.Owner;
                ObserveProp(p);
                input.Add(before,p.State.Owner,p.Fresh?0:p.Hand);
            }
            for(int h=0;h<2;h++)
                if(input.ShouldWithdraw(h+1,freshStep[h]==step)) Withdraw(h);
            lastRecord=LatestRecord();
            ReadFeedback();
        }

        void Withdraw(int h)
        {
            host.contactDriver.ManualIntent[h]=false;
            requested[h]=previous[h]=0;
            gates[h].EndGesture();
            attempts[h].End();
            if(toolSide==h+1) jawControl.Cancel();
        }

        void ObserveProp(DeskProp p)
        {
            var body=p.Body;
            int id=p.Spec.Id, prior=p.State.Owner;
            int owner=id==clamped?3:p.Fresh?p.Hand:0;
            int side=owner==0?prior:owner;
            if(side==3) side=toolSide;
            float? depth=null;
            bool touch=false;
            for(int h=0;h<2;h++)
                if(p.TryPatch(h,step,out var s))
                {
                    float d=s.MinimumSkinDistanceM;
                    if(float.IsNaN(d)||float.IsInfinity(d)) continue;
                    if(d<=.001f && !touch && owner==0 && prior==0) side=h+1;
                    touch|=d<=.001f;
                    depth=Mathf.Max(depth??0,-d);
                }
            Vector3 at=body.position;
            var flat=new Vector2(at.x-goal.x,at.z-goal.z);
            float bottom=p.Bottom;
            bool inside=toolId==0 && p.InsideDeskZone(flat);
            if(toolId==0 && (p.Spec.Shape==Form.Block || p.Spec.Shape==Form.Eraser))
                p.LastBoxInside=inside;
            bool elevated=bottom>front.y+(toolId!=0?Rim:.005f);
            bool released=prior==3 ? clamp.Released==id : prior!=0 && !host.contactDriver.ManualIntent[prior-1];
            bool moved=false;
            if(toolId!=0 && p.Spec.ToolTarget)
            {
                var zone=p.Footprint(flat);
                p.Route.Observe(step,zone,elevated,owner==3,owner==0 && !p.Bound,
                    prior==3 && released,toolFresh && !pair.HandleOpening?handle.Grip:default);
                inside=zone==PlateZone.Inside;
                moved=p.Route.Eligible;
            }
            bool still=p.Still;
            var observation=new Observation{
                // A receiver's fresh patch cannot validate the giver's last contact.
                FixedStep=step,X=at.x,Z=at.z,PriorLost=prior>=1 && prior<=2 && !FreshHand(p,prior),
                Owner=owner, ToolSide=toolSide, Bound=p.Bound || owner==3, Fresh=p.Fresh && (prior!=3 || toolFresh),
                Touch=touch,Moving=!still,Raised=elevated,Transported=moved,Inside=inside,
                Still=still,Supported=p.Supported(bottom,baseY),
                SettlementBlocked=toolId!=0 && !p.Route.CanSettle,
                IntendedRelease=released,PhysicalDrop=prior!=owner?ReadDrop(id,prior):HandDrop.None,Depth=depth};
            transitions.Clear();
            p.State.Step(observation,p.Spec.SettleSteps,collectTransition);
            if(p.State.UnownedLift)
            {
                extra++;
                trace.Event(step,"O","rejected",side,id,toolId,false,
                    Trace.Fields("reason","unowned_lift","extra",extra));
            }
            foreach(string kind in transitions)
            {
                if(kind=="grab" && owner>0 && owner<3)
                {
                    int h=owner-1;
                    if(requested[h]!=0 && id!=requested[h]) errors++;
                    if(previous[h]!=0 && previous[h]!=id) switches++;
                    previous[h]=id;
                }
                if(kind=="lift" && owner>0 && owner<3 && requested[owner-1]!=id) extra++;
                trace.ObjectEvent(step,kind,p.State,side,id,toolId,errors,extra,switches,prior==3?p.Route:null,
                    kind=="grab" && owner>=1 && owner<=2?requested[owner-1]:(int?)null);
                string message=kind=="release" && owner!=0?"handoff":
                    kind=="lost" || kind=="slip"?prior==3?clamp.Reason:p.State.LossReason:kind;
                status=$"{p.Spec.Name} #{id}  ·  {Describe(message)}";
            }
            trace.Motion(step,p.State,id,toolId,at.x,at.y,at.z);
        }

        public void StopTrial() => End(TrialStop.Manual);
        void End(TrialStop reason)
        {
            stopReason=reason;
            try
            {
                if(Running && host.contactDriver) host.UsePresetMode();
                if(root) Cleanup();
            }
            finally { stopReason=TrialStop.HostStop; }
        }
        void Cleanup()
        {
            if(!root) return;
            if(host && host.contactDriver)
            {
                host.contactDriver.ManualCandidateSelector=null;
                host.contactDriver.ManualIntent[0]=host.contactDriver.ManualIntent[1]=false;
            }
            StopFeedback();
            StopTools();
            if(trace!=null)
            {
                foreach(var p in props) trace.ObjectSummary(step,p.Spec.Id,toolId,p.State);
                trace.Finish(step,stopReason);
                exports.Add(trace);
                trace=null;
            }
            root.SetActive(false);
            Destroy(root);
            root=null;
            props.Clear();
            if(PendingExports>0) Export();
        }
        public void ExportSnapshot() => Export(true);
        void Export(bool snapshot=false)
        {
            try
            {
                if(snapshot)
                {
                    if(trace==null) return;
                    Debug.Log(exports.SaveSnapshot(trace,step,Output));
                    status=$"已导出快照  ·  步 {step}";
                }
                else if(PendingExports>0)
                {
                    int trials=exports.TrialCount, copies=exports.SnapshotCount;
                    exports.Flush(Output,path=>Debug.Log(path));
                    status=$"已保存  ·  试次 {trials}  ·  快照 {copies}";
                }
            }
            catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException)
            {
                status=snapshot?$"步 {step} 的快照已暂存，请检查目录后重试":"部分记录未保存，请检查目录权限和空间后重试";
                Debug.LogWarning(ex.Message);
            }
        }
        void OnApplicationFocus(bool focus) { if(!focus && Running) End(TrialStop.FocusLost); }
        void OnApplicationPause(bool pause) { if(pause && Running) End(TrialStop.Paused); }
        void Update()
        {
            if(!Running) return;
            // A suspended experiment ends here. No held key or clamp resumes on refocus.
            if(!host.contactDriver || !host.contactDriver.isActiveAndEnabled) End(TrialStop.ContactDisabled);
            else if(Time.fixedDeltaTime!=trialDelta) End(TrialStop.TimestepChanged);
            else if(Time.timeScale==0) End(TrialStop.TimeStopped);
            else if(Time.realtimeSinceStartupAsDouble-lastObservation>(host.ManualContactReady?1.5:8))
                End(TrialStop.Timeout);
        }

        void OnDisable()
        {
            End(TrialStop.Disabled);
            if(!host) return;
            host.ManualStopping-=Cleanup;
            host.ManualStepCompleted-=Observe;
            host.customDeskPanel=false;
        }

        bool toolFresh;
        partial void Configure();
        partial void BuildTools();
        partial void ToolStep();
        partial void StopTools();
        partial void ToolPanel();
        partial void StartFeedback();
        partial void ReadFeedback();
        partial void StopFeedback();
        partial void FeedbackPanel();
    }
}
