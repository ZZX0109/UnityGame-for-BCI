using System;
using System.Collections.Generic;
using Neuralife.EyeTracking;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    // Observation only. Read already published rows without draining the host or sending any grasp command.
    [DefaultExecutionOrder(800)]
    [RequireComponent(typeof(PhysicalGraspLabDriver))]
    public sealed class PhysicalGraspGaze : MonoBehaviour
    {
        public GazeSensor sensor;
        public bool Recording => log != null;
        public string LastFile { get; private set; }
        public string Hover { get; private set; }
        public HandEyeMetrics Metrics { get; private set; }
        PhysicalGraspLabDriver lab;
        BilateralTaskMenu menu;
        GazeLog log;
        GazeFrame frame;
        string scope;
        int contactIndex, physicsIndex;
        object lastContact, lastPhysics;
        readonly Dictionary<int,string> owners = new Dictionary<int,string>();
        readonly Dictionary<Collider,BilateralProp> props = new Dictionary<Collider,BilateralProp>();
        readonly Dictionary<BilateralProp,string> held = new Dictionary<BilateralProp,string>();
        BilateralTaskSuite suite;
        Renderer highlighted;
        MaterialPropertyBlock restore, highlight;
        readonly GazeSelection dwell = new GazeSelection();
        public GazeProcessing processing = new GazeProcessing();
        readonly GazeRaycaster caster=new GazeRaycaster();
        readonly GazeHeatmap heat=new GazeHeatmap();
        readonly Dictionary<string,(Vector3 position,double time)> priorWrist=new Dictionary<string,(Vector3,double)>();
        Vector3 approach, wrist;
        double movementTime;
        readonly Dictionary<string,PrecontactComparison> forecasts=new();
        GraspGeometryTarget[] visibleTargets;
        string eyeCandidate;
        double eyeStart,eyeStamp=double.NaN,eyeSource=double.NaN;
        IEnumerable<(string id,Vector3 center)> Candidates(){
            foreach(var o in visibleTargets)
                if(o&&o.gameObject.activeInHierarchy&&Visible(o.GetComponentInChildren<MeshRenderer>()))
                    yield return (o.objectId.ToString(),o.transform.position);
        }
        PrecontactComparison Forecast(string hand){
            if(!forecasts.TryGetValue(hand,out var f))forecasts[hand]=f=new PrecontactComparison();
            return f;
        }
        readonly GazeIntentPredictor intent=new GazeIntentPredictor();
        GazeLiftTrial trial=new GazeLiftTrial();
        readonly GazeContactEpisodes contactsByHand=new GazeContactEpisodes();
        readonly Dictionary<string,(Vector3 position,double time)> wristLog=new Dictionary<string,(Vector3,double)>();
        readonly Dictionary<string,(Vector3 position,double time)> rest=new Dictionary<string,(Vector3,double)>();
        readonly HashSet<string> reaching=new HashSet<string>();
        readonly int[] trialIds={404,405,406,407};
        int trialIndex,attemptId,attemptContactIndex;
        public string RequestedObject=>trial.Active?trial.Target:null;
        public string Prediction=>intent.Current.Target;
        Collider previousHit;
        Func<Collider,bool> selectable;
        string message;
        string Scope => menu && menu.ActiveSuite!=null ? "ADL/"+menu.Selected :
            lab.ManualMode ? "ManualDesk" : "Replay/"+lab.SelectedScenario;

        void Awake()
        {
            selectable=c=>TargetId(c)!=null;
            lab=GetComponent<PhysicalGraspLabDriver>();
            menu=GetComponent<BilateralTaskMenu>();
            if (!sensor) sensor=GetComponent<GazeSensor>() ?? gameObject.AddComponent<GazeSensor>();
            if (!sensor.view) sensor.view=lab.experimentCamera;
            if (!sensor.view) sensor.view=transform.root.GetComponentInChildren<Camera>(true);
            if (!sensor.trackingOrigin && sensor.view) sensor.trackingOrigin=sensor.view.transform.parent;
            sensor.source=XRSettings.isDeviceActive?GazeSource.OpenXREye:GazeSource.SimulatedMouse;
            restore=new MaterialPropertyBlock(); highlight=new MaterialPropertyBlock();
        }

        public void Begin()
        {
            if (Recording || !sensor.view || !lab.contactDriver) return;
            frame=sensor.Sample();
            log=new GazeLog("GraspGaze");
            LastFile=log.FilePath;
            contactIndex=lab.contactDriver.Records.Count; physicsIndex=lab.Records.Count;
            RememberRows();
            StartSegment();
        }

        void StartSegment()
        {
            forecasts.Clear();eyeCandidate=null;eyeStamp=eyeSource=double.NaN;
            visibleTargets=FindObjectsOfType<GraspGeometryTarget>();
            scope=Scope; Metrics=new HandEyeMetrics(frame.Time);
            owners.Clear(); held.Clear(); props.Clear(); dwell.Reset();
            previousHit=null; priorWrist.Clear(); movementTime=double.NegativeInfinity;
            processing.Reset(); heat.Clear();
            intent.Clear(); contactsByHand.Clear(); wristLog.Clear(); rest.Clear(); reaching.Clear();
            suite=menu?menu.ActiveSuite:null;
            if(suite!=null)
            {
                foreach(var p in new[]{suite.Cup,suite.Jug,suite.Potato,suite.Board,suite.Knife,suite.Jar,
                    suite.Lid,suite.Pen,suite.Cap,suite.Tray,suite.CupOnTray})
                    if(p!=null && p.Collider) props[p.Collider]=p;
            }
            log.Write(frame,scope,"begin",result:"filter="+processing.filter.mode+";comparison=raw_direct;assisted=highlight_only");
        }
        void EndSegment()
        {
            if(trial.Observing) InterruptAttempt("cancelled","segment_end",frame);

            if(suite!=null)
                log.Write(frame,scope,"task_state",handSource:"ADL_KINEMATIC",result:
                    $"pour={suite.PourSuccess};slices={suite.SliceThicknessesM.Count};lid={suite.LidLiftedOff};cap={suite.CapSeated};tray={suite.TrayDelivered};dropped={suite.TrayDropped}");
            contactsByHand.Clear();
            heat.Export(log,frame,scope);
            log.Write(frame,scope,"end",result:Metrics.Summary());
        }
        void RememberRows()
        {
            lastContact=contactIndex>0?lab.contactDriver.Records[contactIndex-1]:null;
            lastPhysics=physicsIndex>0?lab.Records[physicsIndex-1]:null;
        }

        public void Stop()
        {
            if (!Recording) return;
            EndSegment();
            log.Dispose(); message=log.Error??"Saved • EyeLab"; log=null;
            SetHighlight(null); Hover=null;
        }
        void OnDisable() => Stop();
        void OnApplicationPause(bool paused) { if(paused) Stop(); }
        void OnApplicationFocus(bool focused) { if(!focused && !Application.isEditor) Stop(); }

        void LateUpdate()
        {
            if (Input.GetKeyDown(KeyCode.F8)) { if (Recording) Stop(); else Begin(); }
            if (Input.GetKeyDown(KeyCode.F9))
            {
                Stop(); sensor.source=(GazeSource)(((int)sensor.source+1)%3);
            }
            if(!Recording) return;
            var contacts=lab.contactDriver.Records;
            var physics=lab.Records;
            bool resetC=contactIndex>contacts.Count || contactIndex>0 && !ReferenceEquals(lastContact,contacts[contactIndex-1]);
            bool resetP=physicsIndex>physics.Count || physicsIndex>0 && !ReferenceEquals(lastPhysics,physics[physicsIndex-1]);
            var next=sensor.Sample();
            if (resetC || resetP || Scope!=scope || next.Source!=frame.Source || suite!=(menu?menu.ActiveSuite:null))
            {
                EndSegment();
                frame=next;
                if(resetC) contactIndex=0;
                if(resetP) physicsIndex=0;
                StartSegment();
            }
            frame=next;
            processing.Process(frame);
            if(Input.GetKeyDown(KeyCode.F7)) StartLiftTrial();
            // Resolve hand events before applying this frame's new fixation.
            if(!frame.Valid || processing.detector.Gap)
            {
                Metrics.Observe(frame.Time,false,null);
                intent.Clear();
            }
            ReadPublishedRows();
            if(suite!=null)
            {
                if(menu.leftHandTarget) ObserveWrist("Left",menu.leftHandTarget.position,"ADL_TARGET",double.NaN);
                if(menu.rightHandTarget) ObserveWrist("Right",menu.rightHandTarget.position,"ADL_TARGET",double.NaN);
            }
            foreach(var entry in props)
            {
                var prop=entry.Value;
                if(!entry.Key || !entry.Key.gameObject.activeInHierarchy) continue;
                string side=prop.Holder?.ToString();
                if (prop.Held && side!=null && (!held.TryGetValue(prop,out string old) || old!=side))
                {
                    held[prop]=side;
                    RecordHold(prop.Name,side,"ADL_KINEMATIC",double.NaN,"task_hold");
                }
                if(!prop.Held && held.Remove(prop))
                    log.Write(frame,scope,"task_release",handSource:"ADL_KINEMATIC",objectId:prop.Name);
            }

            if (frame.Valid && Physics.Raycast(frame.Ray,out var hit,15,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
            {
                processing.RawPoint=hit.point;
                processing.RawTarget=TargetId(hit.collider);
            }
            Vector3? point=null;
            previousHit=frame.Valid?caster.Resolve(processing.Interaction,selectable,previousHit,dwell.Seconds,
                frame.Time-movementTime<=.15?wrist:(Vector3?)null,approach,out point):null;
            Hover=TargetId(previousHit);
            Renderer surface=null;
            if(previousHit)
            {
                if(props.TryGetValue(previousHit,out var prop)) surface=prop.Root.GetComponentInChildren<MeshRenderer>();
                else surface=previousHit.GetComponentInParent<GraspGeometryTarget>().GetComponentInChildren<MeshRenderer>();
            }
            SetHighlight(surface);
            processing.Resolve(frame,Hover);
            dwell.Step(frame,Hover,ConfirmMode.Dwell,.8f,false);
            heat.Push(frame.Time,processing.RawPoint);
            string raw=processing.RawTarget;
            if(!frame.Valid||frame.Source!=GazeSource.OpenXREye||!double.IsFinite(frame.InputTime)){
                eyeCandidate=null;eyeStamp=double.NaN;
            }else if(!(frame.InputTime<=eyeSource)){
                if(raw!=eyeCandidate||double.IsNaN(eyeStamp)||frame.Time-eyeStamp>.15)eyeStart=frame.Time;
                eyeCandidate=raw;eyeStamp=frame.Time;eyeSource=frame.InputTime;
            }
            string oldPrediction=Prediction;
            intent.Observe(frame,Hover,point,raw!=null && raw==Hover,
                frame.Time-movementTime<=.15?wrist:(Vector3?)null,approach);
            if(oldPrediction!=Prediction)
                log.Write(frame,scope,"intent",Prediction,point,result:"score="+GazeLog.Number(intent.Current.Score));
            if (Metrics.Observe(frame.Time,frame.Valid,raw,processing.RawPoint))
                log.Write(frame,scope,"first_fixation",raw,processing.RawPoint,
                    result:Metrics.Timing(raw,"",frame.Time)+";definition=sustained_raw_hit;min_s=0.1");
            if(trial.Look(frame.Time,frame.Valid,raw))
                log.Write(frame,scope,"attempt_look",raw,processing.RawPoint,expected:trial.Target,
                    handSource:"MANUAL",sourceTime:frame.InputTime,
                    result:$"attempt_id={attemptId};definition=sustained_raw_hit;min_s=0.1");
            log.Write(frame,scope,"sample",Hover,point,dwell.Seconds,
                result:previousHit && caster.Assisted?"near_score="+GazeLog.Number(caster.LastScore):null,processing:processing);
        }

        void ReadPublishedRows()
        {
            var contacts=lab.contactDriver.Records;
            var physics=lab.Records;
            while(contactIndex<contacts.Count)
            {
                var row=contacts[contactIndex++];
                if (!row.Validity) continue;
                string hand=row.Hand.ToString(), id=row.ObjectId.ToString();
                if (row.RecordKind=="hand_sample" && GazeFrame.Finite(row.WristPositionM))
                {
                    var p=row.WristPositionM;
                    ObserveWrist(hand,p,row.SourceType,row.SourceTimestamp);
                    // No current-frame gaze is used. Score only at a later contact event.
                    string handGuess=null;
                    if(priorWrist.TryGetValue(hand,out var lastPose)){
                        double dt=frame.Time-lastPose.time;
                        if(dt>0&&dt<=.15)
                            handGuess=PrecontactComparison.Project(p,(p-lastPose.position)/(float)dt,Candidates());
                    }
                    Forecast(hand).Observe(frame.Time,frame.Valid&&frame.Source==GazeSource.OpenXREye&&frame.Time-eyeStamp<=.15&&
                        eyeStamp-eyeStart>=.1?eyeCandidate:null,handGuess);
                    if(priorWrist.TryGetValue(hand,out var prev) && frame.Time-prev.time<=.15 &&
                        (p-prev.position).sqrMagnitude>1e-6f)
                    {
                        approach=p-prev.position; wrist=p; movementTime=frame.Time;
                    }
                    priorWrist[hand]=(p,frame.Time);
                    if(Metrics.Wrist(hand,p,frame.Time))
                        log.Write(frame,scope,"motion_start",point:p,hand:hand,handSource:row.SourceType,sourceTime:row.SourceTimestamp,
                            result:"threshold_m=0.005");
                }
                if(row.RecordKind=="contact_event" && row.ContactEvent!="Contact")
                {
                    var episode=contactsByHand.Observe(hand,id,(int)row.Finger,row.ContactEvent,
                        frame.Time,intent,out bool first);
                    if(first)
                    {
                        var prediction=episode.Prediction;
                        log.Write(frame,scope,"intent_before_contact",prediction.Target,hand:hand,handSource:row.SourceType,objectId:id,
                            result:"episode_id="+episode.Id+";"+(prediction.Target==null?"abstain":
                                "lead_s="+GazeLog.Number(frame.Time-prediction.Time)+";score="+GazeLog.Number(prediction.Score))+
                                Forecast(hand).Freeze(frame.Time)+";clock=first_down_receipt;build="+Application.buildGUID);
                    }
                    if(row.ContactEvent!="Held")
                        log.Write(frame,scope,"contact_"+row.ContactEvent,point:row.ContactPosition,
                            offset:row.ContactEvent=="Down"?Metrics.ContactError(id,row.ContactPosition,frame.Time):double.NaN,
                            hand:hand,handSource:row.SourceType,objectId:id,sourceTime:row.SourceTimestamp,
                            result:row.Finger+";"+Metrics.Timing(id,hand,frame.Time)+
                                (episode==null?"":$";episode_id={episode.Id};remaining={episode.Remaining}"));
                }
                if(row.RecordKind=="grasp_transition" && row.GraspTransition!="GraspMaintained")
                    log.Write(frame,scope,row.GraspTransition,hand:hand,handSource:row.SourceType,objectId:id,
                        sourceTime:row.SourceTimestamp,result:"mapper_accepted="+row.MapperAccepted);
            }
            while(physicsIndex<physics.Count)
            {
                var row=physics[physicsIndex++];
                int n=row.object_id;
                bool bound=row.validity && row.has_owner && row.constraint_active;
                owners.TryGetValue(n,out var old);
                if(bound && old!=row.owner_hand)
                {
                    if(old!=null) log.Write(frame,scope,"handover",hand:row.owner_hand,objectId:n.ToString(),
                        handSource:row.source_type,sourceTime:row.timestamp_s,result:"from="+old);
                    owners[n]=row.owner_hand;
                    RecordHold(n.ToString(),row.owner_hand,row.source_type,row.timestamp_s,"constraint_acquired");
                }
                else if(!bound && owners.Remove(n))
                    log.Write(frame,scope,"constraint_lost",hand:old,handSource:row.source_type,objectId:n.ToString(),
                        sourceTime:row.timestamp_s);
            }
            RememberRows();
        }

        string TargetId(Collider c)
        {
            if(!c) return null;
            if(props.TryGetValue(c,out var p)) return Visible(p.Root.GetComponentInChildren<MeshRenderer>())?p.Name:null;
            var geometry=c.GetComponentInParent<GraspGeometryTarget>();
            return geometry && Visible(geometry.GetComponentInChildren<MeshRenderer>())?geometry.objectId.ToString():null;
        }

        // Presentation intentionally keeps non-participating bodies collidable. Do not call them seen.
        bool Visible(Renderer r) => r && r.enabled && !r.forceRenderingOff && r.gameObject.activeInHierarchy &&
            (sensor.view.cullingMask & (1<<r.gameObject.layer))!=0;

        void ObserveWrist(string side,Vector3 p,string source,double stamp)
        {
            if(!GazeFrame.Finite(p)) return;
            double t=frame.Time;
            string key=source+"/"+side;
            if(wristLog.TryGetValue(key,out var last) && t-last.time<.016) return;
            if(!rest.TryGetValue(key,out var anchor) || t-last.time>.2)
            {
                rest[key]=(p,t); reaching.Remove(key);
            }
            else if(!reaching.Contains(key) && Vector3.Distance(p,anchor.position)>=.005f)
            {
                reaching.Add(key);
                log.Write(frame,scope,"reach_start",Prediction,p,hand:side,handSource:source,sourceTime:stamp);
                rest[key]=(p,t);
            }
            else if(reaching.Contains(key))
            {
                if(Vector3.Distance(p,anchor.position)>.002f) rest[key]=(p,t);
                else if(t-anchor.time>=.25)
                {
                    reaching.Remove(key); rest[key]=(p,t);
                    log.Write(frame,scope,"reach_stop",point:p,hand:side,handSource:source,sourceTime:stamp);
                }
            }
            wristLog[key]=(p,t);
            log.Write(frame,scope,"wrist",point:p,hand:side,handSource:source,sourceTime:stamp);
        }

        public bool StartLiftTrial(int requested=0)
        {
            if(!Recording || trial.Observing || scope!="ManualDesk" || !lab.ManualContactReady || !frame.Valid) return false;
            if(requested!=0 && Array.IndexOf(trialIds,requested)<0) return false;
            foreach(int id in trialIds)
                if(!lab.TryGetManualGraspFeedback(id,out var state) || state.Owner.HasValue) return false;
            int i=requested==0?trialIndex++%trialIds.Length:Array.IndexOf(trialIds,requested);
            if(i==0 && requested==0)
            {
                var rng=new System.Random(Guid.NewGuid().GetHashCode());
                for(int n=trialIds.Length-1;n>0;n--)
                {
                    int j=rng.Next(n+1);
                    int temp=trialIds[n]; trialIds[n]=trialIds[j]; trialIds[j]=temp;
                }
            }
            trial.Arm(trialIds[i].ToString(),Time.fixedTimeAsDouble,frame.Time);
            attemptId++; attemptContactIndex=lab.contactDriver.Records.Count;
            intent.Clear(); contactsByHand.Clear();
            log.Write(frame,scope,"trial_begin",expected:trial.Target,sourceTime:trial.Start,
                result:(requested==0?"random":"explicit")+";attempt_id="+attemptId);
            WriteAttempt("attempt_begin",frame);
            return true;
        }

        // Sample the existing feedback after the driver on every physics step, including render stalls.
        void FixedUpdate()
        {
            if(!Recording || Scope!=scope || sensor.source!=frame.Source) return;
            // LateUpdate handles source/segment changes. Otherwise sample the observer
            // clock after each driver step so a later Up cannot mask an earlier hold.
            var published=lab.contactDriver.Records;
            var bodies=lab.Records;
            if((published.Count>contactIndex || bodies.Count>physicsIndex) &&
                contactIndex<=published.Count && physicsIndex<=bodies.Count &&
                (contactIndex==0 || ReferenceEquals(lastContact,published[contactIndex-1])) &&
                (physicsIndex==0 || ReferenceEquals(lastPhysics,bodies[physicsIndex-1])))
            {
                frame=sensor.Sample();
                if(!frame.Valid) { Metrics.Observe(frame.Time,false,null); intent.Clear(); }
                ReadPublishedRows();
            }
            if(!trial.Observing) return;
            double time=Time.fixedTimeAsDouble;
            // The first contact for an explicit F7 attempt is independent of gaze prediction.
            // A terminal wrong-object hold can occur on this same step.
            var contacts=lab.contactDriver.Records;
            while(trial.ContactId==null && attemptContactIndex<contacts.Count)
            {
                var c=contacts[attemptContactIndex++];
                if(c.Validity && c.SourceType=="MANUAL" && c.RecordKind=="contact_event" && c.ContactEvent=="Down")
                    trial.Contact(c.ObjectId.ToString());
            }
            var records=lab.Records;
            PhysicalGraspLabDriver.PhysicalTraceRecord observed=null;
            ManualGraspFeedback feedback=default;
            int count=0;
            for(int i=records.Count-1;i>=0 && records[i].timestamp_s==time;i--)
            {
                var row=records[i];
                if(!row.validity || row.source_type!="MANUAL" ||
                    !lab.TryGetManualGraspFeedback(row.object_id,out var state)) break;
                if(state.Owner.HasValue && (!row.has_owner || !row.constraint_active ||
                    row.owner_hand!=state.Owner.Value.ToString())) break;
                if(state.Owner.HasValue || observed==null && row.object_id.ToString()==trial.Target)
                {
                    if(observed==null || !feedback.Owner.HasValue || observed.object_id.ToString()==trial.Target)
                    { observed=row; feedback=state; }
                }
                count++;
            }
            // A stale cached Owner or Placed is not a new physics sample.
            if(observed==null || count!=trialIds.Length)
            { InterruptAttempt("missing","missing_physics_step",sensor.Sample()); return; }
            string heldId=feedback.Owner.HasValue?observed.object_id.ToString():null;
            string side=feedback.Owner?.ToString();
            float clearance=feedback.TableClearanceM;
            bool firstHold=heldId!=null && trial.HeldId==null, wasReleased=trial.Released;
            var gaze=firstHold?sensor.Sample():frame;
            bool liftEnded=trial.ObserveBody(time,heldId,side,clearance,
                feedback.State==ManualGraspState.Placed,GazeSensor.Now,gaze.Valid);
            if(!firstHold && !liftEnded && wasReleased==trial.Released && trial.Observing) return;
            if(!firstHold) gaze=sensor.Sample();
            Vector3 point=observed.body_position_world_m;
            if(firstHold) WriteAttempt("attempt_bound",gaze,point,clearance);
            if(liftEnded)
            {
                log.Write(gaze,scope,"trial_end",expected:trial.Target,hand:side??trial.Owner,handSource:"MANUAL",
                    objectId:heldId,sourceTime:time,result:"outcome="+trial.Outcome+";elapsed_s="+GazeLog.Number(time-trial.Start)+
                    ";clearance_m="+GazeLog.Number(clearance)+";attempt_id="+attemptId);
                if(trial.Outcome=="lifted") WriteAttempt("attempt_lifted",gaze,point,clearance);
            }
            if(!wasReleased && trial.Released) WriteAttempt("attempt_released",gaze,point,clearance);
            if(!trial.Observing) WriteAttempt("attempt_end",gaze,point,clearance);
        }

        void InterruptAttempt(string outcome,string reason,GazeFrame gaze)
        {
            if(trial.Active)
                log.Write(gaze,scope,"trial_cancel",expected:trial.Target,result:reason+";attempt_id="+attemptId);
            trial.EndObservation(outcome,reason);
            WriteAttempt("attempt_end",gaze);
            trial=new GazeLiftTrial();
        }

        void WriteAttempt(string kind,GazeFrame gaze,Vector3? point=null,double clearance=double.NaN)
        {
            double time=Time.fixedTimeAsDouble;
            string result=$"attempt_id={attemptId};hold_kind=physical_constraint;elapsed_s={GazeLog.Number(time-trial.Start)}"+
                $";clearance_m={GazeLog.Number(clearance)};contact_id={trial.ContactId};prior={trial.Prior};comparison={trial.Comparison}";
            if(kind=="attempt_end")
            {
                contactsByHand.Clear();
                result+=$";outcome={trial.Result};reason={trial.Reason};gaze_missing={trial.GazeMissing};stable_s={GazeLog.Number(trial.StableSeconds)}";
            }
            log.Write(gaze,scope,kind,trial.Prior,point,expected:trial.Target,hand:trial.HeldBy,handSource:"MANUAL",
                objectId:trial.HeldId,sourceTime:time,result:result);
        }

        void RecordHold(string id,string side,string source,double timestamp,string kind)
        {
            string comparison=Metrics.Grasp(id,side,frame.Time);
            // A kinematic ADL hold provides no confirmed contact edge.
            var episode=kind=="constraint_acquired"?contactsByHand.FirstHold(side,id):null;
            if(episode!=null)
            {
                var guess=episode.Prediction;
                string outcome=!episode.HasStart?"unknown":guess.Target==null?"abstain":guess.Target==id?"match":"mismatch";
                log.Write(frame,scope,"intent_result",guess.Target,hand:side,handSource:source,objectId:id,
                    result:"prediction="+outcome+";episode_id="+episode.Id+
                        ";contact_to_hold_s="+GazeLog.Number(frame.Time-episode.Start));
            }
            log.Write(frame,scope,kind,hand:side,handSource:source,objectId:id,sourceTime:timestamp,
                result:comparison+";other_fraction="+GazeLog.Number(Metrics.OtherFraction(id)));
        }

        void SetHighlight(Renderer next)
        {
            if(highlighted==next) return;
            if(highlighted) highlighted.SetPropertyBlock(restore.isEmpty?null:restore);
            highlighted=next;
            if(!highlighted) return;
            highlighted.GetPropertyBlock(restore);
            highlighted.GetPropertyBlock(highlight);
            var tint=new Color(.23f,1f,.73f,1f);
            highlight.SetColor("_Color",tint); highlight.SetColor("_BaseColor",tint);
            highlighted.SetPropertyBlock(highlight);
        }

        void OnGUI()
        {
            if(!lab || !lab.showOnGui || !sensor || !sensor.view || lab.externalExperimentControl) return;
            var area=new Rect(Mathf.Max(0,Screen.width-304),Screen.height-67,296,62);
            if(Recording)
            {
                GUI.Box(new Rect(area.x,area.y-61,296,26),
                    $"Intent {Prediction??"—"}  |  Lift {trial.Successes}/{trial.Attempts}  {trial.Result??trial.Outcome}");
                if(scope=="ManualDesk" && GUI.Button(new Rect(area.x,area.y-32,148,30),
                    trial.Active?"Lift "+trial.Target+" "+(trial.Target=="404"?"small ball":trial.Target=="405"?"large ball":
                        trial.Target=="406"?"box":"cylinder"):trial.Observing?"Return "+trial.Target:"F7   Lift trial")) StartLiftTrial();
            }
            const string labScene="Assets/NeuralifeEyeTracking/NeuralifeEyeTrackingLab.unity";
            if(SceneUtility.GetBuildIndexByScenePath(labScene)>=0 &&
                GUI.Button(new Rect(area.x+150,area.y-32,146,30),"Eye Tracking Lab"))
            { Stop(); SceneManager.LoadScene(labScene); return; }
            if(GUI.Button(new Rect(area.x,area.y,148,30),Recording?"F8   Save gaze":"F8   Record gaze"))
            { if(Recording) Stop(); else Begin(); }
            if(GUI.Button(new Rect(area.x+150,area.y,146,30),"F9   "+sensor.source))
            { Stop(); sensor.source=(GazeSource)(((int)sensor.source+1)%3); }
            GUI.Box(new Rect(area.x,area.y+32,296,26),Recording?
                (log.Error??$"{frame.Status}  |  {Hover??"—"}  |  {Metrics.Matches}/{Metrics.Eligible} match"):message??"Hand / eye coordination");
        }
    }
}
