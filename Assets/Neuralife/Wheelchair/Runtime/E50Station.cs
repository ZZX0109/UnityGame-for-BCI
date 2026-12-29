using System;
using UnityEngine;
using Neuralife.XR;

namespace Neuralife.Wheelchair
{
    // Value-only snapshot for B. No Transform, input or authority handles.
    public readonly struct StationState
    {
        public readonly string vehicleId,session,phase;
        public readonly int epoch;
        public readonly bool docked,driveLocked,fresh;
        public readonly Matrix4x4 seatToTable;
        internal StationState(string vehicle,string session,int epoch,string phase,bool docked,bool locked,bool fresh,Matrix4x4 seat)
        {
            vehicleId=vehicle; this.session=session; this.epoch=epoch; this.phase=phase;
            this.docked=docked; driveLocked=locked; this.fresh=fresh; seatToTable=seat;
        }
    }
    public interface IStationReader { StationState Current { get; } }

    [Serializable] public struct StationResult
    {
        public string session,task,layout,status,reason,objectId,holdId,hand;
        public int epoch,seed,attempt;
        public bool handsFree,pending;
    }

    // One task per lock. D owns its objects, listeners and scoring.
    public interface IStationTask
    {
        void Begin(StationState ticket);
        void Pause();
        void Cancel(string reason);
        void Exit();
        void ResetTask();
        bool HandsFree { get; }
        bool Pending { get; }
        StationResult Result { get; }
    }

    // Same optional contract as the integration adapter. A receives only a
    // fixed-step value snapshot; observing it cannot unlock or move the chair.
    public interface IStationStep
    {
        void ObserveStation(StationState state, float dt);
    }

    [Serializable] internal sealed class StationEvent
    {
        public string runId,session,vehicleId,phase,kind,reason,device,input,version,platform,build;
        public string source="C",clock="physics",unit="us",receiveClock="UnityRealtime",receiveUnit="s",policy="unassisted";
        public long sequence,physicsStep,sourceTime;
        public double receiveTime;
        public int epoch;
        public bool docked,driveLocked,fresh;
        public Vector3 axle;
        public float heading;
        public StationResult result;
    }

    public sealed partial class WheelchairIndoor : IStationReader
    {
        sealed class CupStation : IStationTask
        {
            readonly WheelchairIndoor host;
            TableCup Cup => host.Cup;
            bool interrupted;
            public CupStation(WheelchairIndoor owner) { host=owner; }
            public void Begin(StationState ticket) { interrupted=false; Cup.Enter(host.log); }
            public void Pause() { host.ResetPointer(); }
            public void Cancel(string reason) { interrupted=true;host.ResolveChoice(cancel:reason); }
            public void Exit() { Cup.Exit(interrupted); }
            public void ResetTask() { host.ResetPointer(); }
            public bool HandsFree => !Cup.Holding;
            public bool Pending => !Cup.CanExit || Cup.AwaitingSelection || Cup.Batch && !Cup.CheckPlaced();
            public StationResult Result => new StationResult { session=host.log.SessionId,epoch=host.stationEpoch,
                task="cup",layout=Cup.Batch?"batch":Cup.Multi?"pair":"single",attempt=Cup.Attempt,
                handsFree=HandsFree,pending=Cup.AwaitingSelection || !Cup.CanExit,hand="Right",status=Cup.Status };
        }

        IStationTask station;
        GameObject taskRoot;
        int stationEpoch;
        bool leaving,departureArmed,cleaning;
        double lastStationSample=double.NegativeInfinity;
        float taskRemaining;
        bool External => station!=null && !(station is CupStation);
        bool ExternalReady => External && !cleaning && AtTable && !drive.Authorized &&
            Task.Docked && Fresh && taskRoot && taskRoot.activeInHierarchy &&
            (!(station is Behaviour owner) || owner && owner.isActiveAndEnabled);
        bool Fresh => Task.InputValid && !interruptionPending && !paused && !unfocused &&
            (replayState!=null || Time.realtimeSinceStartupAsDouble-lastStationSample<=profile.timeout);
        public StationState Current
        {
            get
            {
                var top=transform.Find("Table");
                // Ignore the visual table mesh scale. Origin is the tabletop centre.
                var local=top ? Matrix4x4.TRS(new Vector3(top.position.x,profile.tableHeight,top.position.z),top.rotation,Vector3.one).inverse : Matrix4x4.identity;
                return new StationState(profile.modelId,log?.SessionId,stationEpoch,AtTable?"table":Task.Docked?"docked":"drive",
                    Task.Docked,AtTable && !drive.Authorized,Fresh,local*Seating.seat.localToWorldMatrix);
            }
        }

        void MarkStation(string kind,string reason="",StationResult result=default)
        {
            if(log==null)return;
            var s=Current;
            log.Index(new StationEvent {vehicleId=s.vehicleId,epoch=s.epoch,phase=s.phase,kind=kind,reason=reason,
                device=InputDevice,docked=s.docked,driveLocked=s.driveLocked,fresh=s.fresh,axle=Axle.position,
                heading=Axle.eulerAngles.y,result=result});
        }

        bool OwnRoot(GameObject root)
        {
            if(!root || root.scene!=gameObject.scene || root.transform.parent || root==gameObject ||
               transform.IsChildOf(root.transform) || root.GetComponentInChildren<Camera>(true) ||
               root.GetComponentInChildren<AudioListener>(true))return false;
            foreach(var component in root.GetComponentsInChildren<MonoBehaviour>(true))
                if(component && component.GetType().Name=="XROrigin")return false;
            return true;
        }

        // C grants a new ticket only after a valid stationary sample. No transition
        // from another module can issue Confirm, move the chair or change scenes.
        public bool TryEnterTask(IStationTask task,GameObject root,string session,float timeoutSeconds=120)
        {
            if(task==null || cleaning || switchingVehicle || AtTable || log==null || replayState!=null || !Task.Docked || drive.Authorized ||
               confirm || !Fresh || session!=log.SessionId || !OwnRoot(root) || root.activeSelf ||
               !(timeoutSeconds>0 && timeoutSeconds<float.PositiveInfinity))return false;
            taskRemaining=timeoutSeconds;
            taskRoot=root;
            EnterStation(task);
            int epoch=stationEpoch;
            try
            {
                root.SetActive(true);
                // Activation can itself interrupt the host. Never begin on a retired ticket.
                if(station!=task || stationEpoch!=epoch)return false;
                if(!ExternalReady){ CloseStation("invalid");return false; }
                task.Begin(Current);
                if(OwnRoot(root) && ExternalReady && station==task && stationEpoch==epoch)return true;
            }
            catch(Exception e) { Debug.LogWarning("Station begin: "+e.Message); }
            if(station==task && stationEpoch==epoch)CloseStation("begin_failed");
            return false;
        }

        void EnterStation(IStationTask task)
        {
            ++stationEpoch;
            station=task;
            AtTable=true;
            leaving=departureArmed=false;
            TopView=false;
            Perspective=ViewMode.Driver;
            look=0; pitch=28;
            stick=Vector2.zero;
            confirm=park=false;
            MarkStation("enter",External?"D":"cup");
        }

        void CloseStation(string reason,StationResult result=default)
        {
            if(station==null || cleaning)return;
            cleaning=true;
            var active=station;
            void Call(Action action)
            {
                try { action(); }
                catch(Exception ex) { Debug.LogWarning("Station cleanup: "+ex.Message); }
            }
            if(active is CupStation)result=active.Result;
            if(reason!=null)
            {
                Call(active.Pause);
                Call(()=>active.Cancel(reason));
            }
            Call(active.Exit);
            Call(active.ResetTask);
            if(taskRoot)taskRoot.SetActive(false);
            taskRoot=null;
            MarkStation(reason==null?"exit":"cancel",reason??"complete",result);
            station=null;
            AtTable=false;
            inhibitDrive=PicoXR.Requested;
            stick=Vector2.zero;
            confirm=park=false;
            leaving=true;
            cleaning=false;
        }

        void StationStep(float dt)
        {
            MarkStation("locked");
            if(!External)
            {
                if(Cup.Batch && !Cup.CheckPlaced())Interrupt();
                else Cup.Step(dt);
                return;
            }
            // Fixed step only. Invalidity and cancellation take precedence over completion.
            taskRemaining-=dt;
            if(!(dt>0 && dt<float.PositiveInfinity) || !ExternalReady || taskRemaining<=0)
            { CloseStation(taskRemaining<=0?"timeout":"invalid");return; }
            var active=station;
            int epoch=stationEpoch;
            try
            {
                // Process the current safety sample before the task can confirm a result.
                if(active is IStationStep observer)observer.ObserveStation(Current,dt);
                // Focus loss or a disconnected task in the callback wins over a
                // pending completion, even when the same adapter is reused.
                if(station!=active || stationEpoch!=epoch)return;
                if(!ExternalReady){ CloseStation("invalid");return; }
                var report=active.Result;
                if(report.session!=log.SessionId || report.epoch!=stationEpoch)return;
                if(report.status=="aborted" || report.status=="failed")
                { CloseStation(report.status,report);return; }
                if(report.status!="completed" || report.attempt<1 || string.IsNullOrWhiteSpace(report.task) ||
                   string.IsNullOrWhiteSpace(report.layout) || !report.handsFree || report.pending ||
                   !station.HandsFree || station.Pending)return;
                CloseStation(null,report);
            }
            catch(Exception ex)
            {
                Debug.LogWarning("Station update: "+ex.Message);
                if(station==active && stationEpoch==epoch)CloseStation("exception");
            }
        }

        void RecordDeparture(bool prior,float v,float omega)
        {
            if(!leaving)return;
            if(!prior && drive.Authorized)
            {
                departureArmed=true;
                MarkStation("reauthorized",InputDevice=="Mouse"?"regrip":InputDevice=="Replay"?"recorded_confirm":"neutral_confirm");
            }
            if(!drive.Authorized)departureArmed=false;
            if(departureArmed && (v!=0 || omega!=0))
            {
                MarkStation("first_motion");
                departureArmed=leaving=false;
            }
        }
    }
}
