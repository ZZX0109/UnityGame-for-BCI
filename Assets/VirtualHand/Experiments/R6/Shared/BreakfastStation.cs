using System;
using GooseCove.Breakfast;
using Neuralife.Wheelchair;
using UnityEngine;

namespace Neuralife.Integration
{
    // Adapter for the desktop practice route. C alone owns drive authority, D
    // alone checks its mouse exercise. No physical hand or device claims here.
    public sealed class BreakfastStation : MonoBehaviour, IStationTask, IStationStep
    {
        WheelchairIndoor room;
        readonly System.Collections.Generic.List<Renderer> parkedMarkers=new System.Collections.Generic.List<Renderer>();
        StationState ticket;
        StationResult report;
        GameObject root;
        long nextSequence;
        double seconds;
        Vector2 cursor;
        bool down,up,held;
        string notice="";
        public BreakfastTable Order {get;private set;}
        public StationResult Result=>report;
        public bool HandsFree=>Order && !Order.Game.Busy && !held;
        public bool Pending=>!Order || !Order.Game.Terminal || Order.Game.Busy;
#if UNITY_EDITOR
        public long TestClockMs {get;set;}
#endif
        public static bool Install(GameObject host)
        {
            var room=host.GetComponentInChildren<WheelchairIndoor>();
            if(!room || !room.profile.IsE50)return false;
            if(!room.TryGetComponent<BreakfastStation>(out _))room.gameObject.AddComponent<BreakfastStation>();
            return true;
        }
        void Awake()=>room=GetComponent<WheelchairIndoor>();
        public bool TryStart()
        {
            if(!room || !room.isActiveAndEnabled || root || room.AtTable || room.Authorized ||
                !room.profile.IsE50 || !Camera.main)return false;
            var state=room.Current;
            if(!state.fresh || !state.docked || string.IsNullOrEmpty(state.session))return false;
            root=new GameObject("Linked breakfast");
            root.SetActive(false);
            if(room.TryEnterTask(this,root,state.session))return true;
            if(root)Destroy(root);
            root=null;
            return false;
        }
        public void Begin(StationState grant)
        {
            if(!grant.fresh || !grant.driveLocked || !grant.docked || grant.vehicleId!="E50")
                throw new InvalidOperationException("Station grant invalid");
            ticket=grant;
            seconds=0;nextSequence=0;report=default;
            down=up=held=false;
            var surface=room.transform.Find("Table");
            var anchor=surface.position;
            anchor.y=room.profile.tableHeight;
            root.transform.SetPositionAndRotation(anchor,surface.rotation*Quaternion.Euler(0,90,0));
            // These two visual references belong to the separate C cup exercise.
            // Only suppress their rendering for this order. Preserve all physics.
            foreach(var label in new[]{"Cup reference","Placement pad"}){
                var marker=room.transform.Find(label)?.GetComponent<Renderer>();
                if(!marker || marker.forceRenderingOff)continue;
                marker.forceRenderingOff=true;
                parkedMarkers.Add(marker);
            }
            Order=root.AddComponent<BreakfastTable>();
            Order.Finished+=Finish;
#if UNITY_EDITOR
            if(TestClockMs>0)Order.MarkSyntheticStation();
#endif
            Order.BindStationPointer(Camera.main,grant.session,grant.session,grant.epoch);
            notice="";
        }
        void Finish(BreakfastResult result)
        {
            if(result==null || result.runId!=ticket.session || result.session!=ticket.session ||
                result.epoch!=ticket.epoch || report.status!=null)return;
            report=new StationResult{session=result.session,epoch=ticket.epoch,task=result.task,
                layout=result.layout,seed=result.seed,attempt=result.attempt,hand="Right",
                status=result.status=="ended"?"completed":"aborted",reason=result.reason,
                objectId=result.objectId.ToString(),holdId=result.holdId,
                handsFree=result.handsFree,pending=result.pending};
        }
        public void ObserveStation(StationState state,float dt)
        {
            if(!Order || !room.isActiveAndEnabled || state.session!=ticket.session ||
                state.epoch!=ticket.epoch || state.vehicleId!="E50" || !state.driveLocked ||
                !state.fresh || !state.docked || !(dt>0 && dt<float.PositiveInfinity))
            {
                Cancel("permit_lost");
                return;
            }
            if(Order.Game.Terminal)return;
            long now=BreakfastTable.Now;
#if UNITY_EDITOR
            if(TestClockMs>0)now=TestClockMs;
#endif
            seconds+=dt;
            var frame=new DockFrame{runId=state.session,session=state.session,epoch=state.epoch,
                seq=++nextSequence,sourceTime=seconds,receivedTime=now*.001,clock="station-fixed",
                source="C",sourceUnit="s",version="1.0",kind="dock",vehicleId=state.vehicleId,
                phase="docked",docked=state.docked,driveLocked=state.driveLocked,fresh=state.fresh};
            if(!Order.ReceiveDock(frame,now)){Cancel("dock_rejected");return;}
            Order.StationPointer(now,cursor,down,held,up);
            down=up=false;
        }
        public void Pause(){down=up=held=false;}
        public void Cancel(string reason)
        {
            if(Order){
#if UNITY_EDITOR
                if(TestClockMs>0)Order.Game.Abort(reason,TestClockMs);
                else
#endif
                Order.Interrupt(reason);
            }
            report.status="aborted";report.reason=reason;
            report.session=ticket.session;report.epoch=ticket.epoch;
        }
        public void Exit()
        {
            notice=report.status=="completed"?"Order complete | Regrip at centre":"Order interrupted | Regrip at centre";
            if(Order)Order.Finished-=Finish;
            foreach(var marker in parkedMarkers)if(marker)marker.forceRenderingOff=false;
            parkedMarkers.Clear();
        }
        public void ResetTask()
        {
            Pause();
            Order=null;
            if(root)Destroy(root);
            root=null;
        }
        public void SamplePointer(Vector2 point,bool pressed,bool holding,bool released)
        {
            cursor=point;held=holding;down|=pressed;up|=released;
        }
        void Update()
        {
#if UNITY_EDITOR
            // The Input System fixture sends Update to the entire chair root.
            // A recorded pointer and the user's live mouse must never compete.
            if(TestClockMs>0)return;
#endif
            if(!room)return;
            if(!Order){
                if(Input.GetKeyDown(KeyCode.B))
                    notice=TryStart()?"":"Park and release drive before ordering";
                return;
            }
            SamplePointer(Input.mousePosition,Input.GetMouseButtonDown(0),
                Input.GetMouseButton(0),Input.GetMouseButtonUp(0));
        }
        void OnGUI()
        {
            if(!room || !room.profile.IsE50 || (room.AtTable && !Order))return;
            string text=Order ? (Order.Game.Blocked?"Push the blue box right":"Hold cup, lift, move to mat and release")
                +"   |   Mouse practice   |   Esc exits"
                : room.Task.Docked?"B   Breakfast order   |   C   Cup exercise":notice;
            if(text.Length>0)GUI.Box(new Rect((Screen.width-500)/2,Screen.height-46,500,32),text);
        }
    }
}
