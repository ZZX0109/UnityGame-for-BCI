using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;

namespace Neuralife.R4Interaction
{
    [DefaultExecutionOrder(50), RequireComponent(typeof(PhysicalGraspLabDriver))]
    public sealed partial class InteractionLab : MonoBehaviour
    {
        public string Build;
        public bool Running => root && host.ManualMode;
        public int Step => host.ManualStep;
        PhysicalGraspLabDriver host;
        GameObject root;
        Trace trace;
        readonly List<DeskProp> props=new List<DeskProp>();
        readonly List<Evidence> samples=new List<Evidence>(12);
        readonly List<string> transitions=new List<string>(5);
        Action<string> collectTransition;
        readonly Arbiter[] gates=new Arbiter[2];
        readonly int[] freshStep=new int[2], requested=new int[2], previous=new int[2];
        readonly string[] refused=new string[2];
        Vector3 front, goal;
        float radius, baseY;
        string[] layouts={"双杯","6 件","12 件"};
        string status="请选择布局并开始";
        int layout, seed=17, hand=1, focus, step, errors, extra, switches;
        int clamped, toolId, toolSide;
        double lastObservation;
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
        const float Rim=.024f;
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
            StopTrial();
            if(!host.DeskTable) { status="缺少桌面"; return; }
            step=focus=errors=extra=switches=clamped=toolId=toolSide=0;
            for(int h=0;h<2;h++)
            {
                gates[h]=new Arbiter();
                freshStep[h]=requested[h]=previous[h]=0;
                refused[h]=null;
            }
            var table=host.DeskTable.bounds;
            front=new Vector3(table.center.x,table.max.y,table.min.z);
            goal=front+new Vector3(0,0,.135f);
            radius=.058f;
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
                foreach(var p in props) host.SetGripHint(p.Spec.Id,p.Spec.Hint);
                host.contactDriver.ManualCandidateSelector=Choose;
                string initial=layouts[layout]+" "+string.Join("|",props.Select(p=>
                    FormattableString.Invariant($"{p.Spec.Id},{p.Spec.Shape},{p.Spec.X:F4},{p.Spec.Z:F4}")));
                trialDelta=Time.fixedDeltaTime;
                lastObservation=Time.realtimeSinceStartupAsDouble;
                trace=new Trace(Build,seed,initial,EffectiveMode.ToString(),trialDelta);
                StartFeedback();
                status="等待手动输入";
            }
            catch(Exception e) { StopTrial(); status=e.Message; Debug.LogException(e); }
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
                var e=new Evidence{Id=id,Blocked=id==clamped};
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
            int pick=gates[h].Choose(tick,samples,held);
            // Always submit the releasing owner's unmodified open / invalid observation.
            if(held!=0 && !host.contactDriver.ManualIntent[h]) return held;
            return pick;
        }

        void Observe(PhysicalGraspLabDriver lab)
        {
            if(!root || trace==null) return;
            lastObservation=Time.realtimeSinceStartupAsDouble;
            step=lab.ManualStep;
            for(int h=0;h<2;h++)
            {
                string reason= freshStep[h]!=step?"tracking":gates[h].Reason;
                if(lab.contactDriver.ManualIntent[h] && reason!="supported" && reason!=refused[h])
                    trace.Event(step,"O","rejected",h+1,0,0,false,Trace.Fields("reason",reason));
                refused[h]=reason;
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
                    p.LastHand=p.Hand;
                    p.Slip=binding.SlipM;
                }
                int source=p.Hand!=0?p.Hand:p.State.Owner;
                p.Fresh=source==0 || source==3 || freshStep[source-1]==step &&
                    p.TryPatch(source-1,step,out var current) &&
                    current.ValidSkinClearance;
            }
            ToolStep();
            foreach(var p in props) ObserveProp(p);
            ReadFeedback();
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
            float bottom=float.PositiveInfinity;
            foreach(var part in p.Profile.colliders) bottom=Mathf.Min(bottom,part.bounds.min.y);
            bool inside=flat.magnitude+p.Spec.Width*.5f<=radius;
            bool elevated=bottom>front.y+(toolId!=0?Rim:.005f);
            bool released=prior==3 ? clamp.Released==id : prior!=0 && !host.contactDriver.ManualIntent[prior-1];
            bool canSettle=toolId==0 || p.Spec.ToolTarget && p.Route.MaySettle(
                owner==0 && !p.Bound,inside,prior==3 && released,toolFresh?handle.Grip:default);
            bool moved=toolId!=0 ? p.Route.Advance(owner==3,elevated,flat.magnitude>radius,inside) :
                Vector2.Distance(new Vector2(at.x,at.z),new Vector2(p.StartPoint.x,p.StartPoint.z))>.035f;
            bool still=body.velocity.sqrMagnitude<.0004f && body.angularVelocity.sqrMagnitude<.16f;
            var observation=new Observation{
                Owner=owner, Bound=p.Bound || owner==3, Fresh=p.Fresh && (prior!=3 || toolFresh),
                Touch=touch,Moving=!still,Raised=elevated,Transported=moved,Inside=inside && canSettle,
                Still=still,Supported=p.OnBase && Mathf.Abs(bottom-baseY)<.002f &&
                    (!p.Spec.Wrap || Vector3.Dot(p.transform.up,Vector3.up)>.96f),
                IntendedRelease=released,Depth=depth};
            if(!observation.Fresh && prior!=0) observation.Bound=false;
            if(owner==0 && prior==0 && !p.State.Lifted && elevated && !p.UnownedLift)
            {
                extra++;
                trace.Event(step,"O","rejected",side,id,toolId,false,
                    Trace.Fields("reason","unowned_lift","extra",extra));
            }
            p.UnownedLift=elevated;
            transitions.Clear();
            p.State.Step(observation,p.Spec.SettleSteps,collectTransition);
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
                bool leaving=kind=="release" || kind=="slip" || kind=="lost";
                int eventSide=leaving && (prior==1 || prior==2)?prior:side;
                string fields=Trace.Fields("owner",leaving?0:owner,"peak_m",p.State.Peak,
                    "penetration_steps",p.State.LongestPenetration,"wrong",errors,"extra",extra,
                    "switches",switches,"drops",p.State.Drops,"transported",p.State.Carried);
                trace.Event(step,"O",kind,eventSide,id,toolId,kind!="lost",fields);
                status=$"{p.Spec.Name} #{id}  ·  {kind}";
            }
        }

        public void StopTrial()
        {
            if(Running) host.UsePresetMode();
            if(root) Cleanup();
        }
        void Cleanup()
        {
            if(!root) return;
            host.contactDriver.ManualCandidateSelector=null;
            host.contactDriver.ManualIntent[0]=host.contactDriver.ManualIntent[1]=false;
            StopFeedback();
            StopTools();
            if(trace!=null)
            {
                foreach(var p in props)
                    trace.Event(step,"O","reset",0,p.Spec.Id,toolId,true,Trace.Fields("peak_m",p.State.Peak,
                        "penetration_steps",p.State.LongestPenetration,"drops",p.State.Drops,"placed",p.State.Scored));
                Export();
                trace=null;
            }
            root.SetActive(false);
            Destroy(root);
            root=null;
            props.Clear();
        }
        void Export()
        {
            try { status="已导出  "+trace.Id.Substring(0,8); Debug.Log(trace.Export(Output)); }
            catch(IOException ex) { status=ex.Message; Debug.LogException(ex); }
            catch(UnauthorizedAccessException ex) { status=ex.Message; Debug.LogException(ex); }
        }
        void OnApplicationFocus(bool focus) { if(!focus && Running) Suspend(); }
        void OnApplicationPause(bool pause) { if(pause && Running) Suspend(); }
        void Update()
        {
            if(!Running) return;
            bool stale=Time.realtimeSinceStartupAsDouble-lastObservation>(host.ManualContactReady?1.5:8);
            if(stale || !host.contactDriver.isActiveAndEnabled || Time.fixedDeltaTime!=trialDelta || Time.timeScale==0)
                Suspend();
        }
        void Suspend()
        {
            trace.Event(step,"O","lost",0,0,toolId,false,Trace.Fields("reason","suspended"));
            // A paused experiment is ended so neither a held key nor a stale clamp
            // can resume the previous trial. This lifecycle rule applies in every mode.
            StopTrial();
        }

        void OnDisable()
        {
            if(!host) return;
            StopTrial();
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
