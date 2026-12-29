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
        bool down,up,held,queued;
        long sampledAt,consumedAt;
        string pointerFault;
        int level;
        Layout layout;
        Camera eye;
        string notice="";
        public BreakfastTable Order {get;private set;}
        public StationResult Result=>report;
        public bool HandsFree=>!Order || (!Order.Game.Busy && !Order.Game.AwaitingClear && !held);
        public bool Pending=>Order && (!Order.Game.Terminal || Order.Game.AwaitingClear);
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
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        E50Demo demo;
        internal void Rehearse(Vector2 point,bool press,bool hold,bool release)
        {
            if(demo && demo.Running)Buffer(point,press,hold,release);
        }
#endif
        void Awake()
        {
            room=GetComponent<WheelchairIndoor>();
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            string[] args=Environment.GetCommandLineArgs();
            int i=Array.IndexOf(args,"--e50-demo");
            if(i<0 || Array.IndexOf(args,"--e50")<0)return;
            demo=gameObject.AddComponent<E50Demo>();
            demo.Begin(this,i+1<args.Length?args[i+1]:"");
#endif
        }
        // Preserve the existing blocked level-5 recording for direct callers.
        public bool TryStart()=>TryStart(5,Layout.Blocked);
        public bool TryStart(int orderLevel)=>TryStart(orderLevel,
            orderLevel==2?Layout.Blocked:orderLevel==3?Layout.Side:Layout.Clear);

        bool TryStart(int orderLevel,Layout requested)
        {
            if((orderLevel!=2 && orderLevel!=3 && orderLevel!=5) || !isActiveAndEnabled ||
                !room || !room.isActiveAndEnabled || root || room.AtTable || room.Authorized ||
                !room.profile.IsE50)return false;
            var state=room.Current;
            if(!state.fresh || !state.docked || state.phase!="docked" || string.IsNullOrEmpty(state.session))return false;
            eye=Camera.main;
            if(!eye || eye.gameObject.scene!=room.gameObject.scene)return false;
            level=orderLevel;
            layout=requested;
            root=new GameObject("Linked breakfast");
            root.SetActive(false);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root,room.gameObject.scene);
            if(room.TryEnterTask(this,root,state.session))return true;
            if(root)Destroy(root);
            root=null;
            return false;
        }
        public void Begin(StationState grant)
        {
            if(grant.phase!="table" || !grant.fresh || !grant.driveLocked || !grant.docked || grant.vehicleId!="E50")
                throw new InvalidOperationException("Station grant invalid");
            ticket=grant;
            seconds=0;nextSequence=0;report=default;
            Pause();
            sampledAt=consumedAt=-1;
            var surface=room.transform.Find("Table");
            var anchor=surface.position;
            anchor.y=room.profile.tableHeight;
            var rotation=surface.rotation*Quaternion.Euler(0,90,0);
            // The two-item tray has an additional near-side bread slot.
            if(level==3)anchor-=rotation*Vector3.forward*.056f;
            root.transform.SetPositionAndRotation(anchor,rotation);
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
#elif UNITY_STANDALONE_WIN
            if(demo)Order.MarkSyntheticStation();
#endif
            Order.BindStationPointer(eye,grant.session,grant.session,grant.epoch,level,layout);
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
            if(!Order || !isActiveAndEnabled || !room.isActiveAndEnabled || state.phase!="table" || state.session!=ticket.session ||
                state.epoch!=ticket.epoch || state.vehicleId!="E50" || !state.driveLocked ||
                !state.fresh || !state.docked || !(dt>0 && dt<float.PositiveInfinity))
            {
                Cancel("permit_lost");
                return;
            }
            if(Order.Game.Terminal)return;
            if(!eye || !eye.isActiveAndEnabled){Cancel("camera_lost");return;}
            if(pointerFault!=null){Cancel(pointerFault);return;}
            long now=Clock;
            if(queued && (now<sampledAt || now-sampledAt>=BreakfastOrder.ContactAge))
            { Cancel("stale");return; }
            seconds+=dt;
            var frame=new DockFrame{runId=state.session,session=state.session,epoch=state.epoch,
                seq=++nextSequence,sourceTime=seconds,receivedTime=now*.001,clock="station-fixed",
                source="C",sourceUnit="s",version="1.0",kind="dock",vehicleId=state.vehicleId,
                phase="docked",docked=state.docked,driveLocked=state.driveLocked,fresh=state.fresh};
            if(!Order.ReceiveDock(frame,now)){Cancel("dock_rejected");return;}
            if(!queued || now<=consumedAt)return;
            bool press=down,release=up;
            queued=down=up=false;
            consumedAt=now;
            // A single physics observation cannot prove a click-and-release hold.
            if(press && release && !Order.Game.Busy)return;
            Order.StationPointer(now,cursor,press,held,release);
        }
        public void Pause(){queued=down=up=held=false;pointerFault=null;}
        public void Cancel(string reason)
        {
            // C closes an already-aborted order with a second generic Cancel.
            // Preserve the original cause and the single D result.
            if(report.status=="aborted")return;
            if(Order){
#if UNITY_EDITOR
                if(TestClockMs>0)Order.Game.Abort(reason,TestClockMs);
                else
#elif UNITY_STANDALONE_WIN
                if(demo)Order.Game.Abort(reason,Clock);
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
        long Clock
        {
            get
            {
#if UNITY_EDITOR
                if(TestClockMs>0)return TestClockMs;
#elif UNITY_STANDALONE_WIN
                if(demo)return demo.Clock;
#endif
                return BreakfastTable.Now;
            }
        }
#if UNITY_EDITOR
        public void SamplePointer(Vector2 point,bool pressed,bool holding,bool released)
        {
            if(TestClockMs>0)Buffer(point,pressed,holding,released);
        }
#endif
        void Buffer(Vector2 point,bool pressed,bool holding,bool released)
        {
            if(!Order || Order.Game.Terminal || pointerFault!=null)return;
            if(!eye || !eye.pixelRect.Contains(point)){pointerFault="tracking_lost";return;}
            long now=Clock;
            if(now<sampledAt){pointerFault="stale";return;}
            if(up && pressed){pointerFault="ambiguous_edges";return;}
            if(!queued || (!down && !up) || released)
            {
                cursor=point;
                sampledAt=now;
            }
            held=holding;down|=pressed;up|=released;
            queued=true;
        }
        void Update()
        {
#if UNITY_EDITOR
            // The Input System fixture sends Update to the entire chair root.
            // A recorded pointer and the user's live mouse must never compete.
            if(TestClockMs>0)return;
#elif UNITY_STANDALONE_WIN
            if(demo)return;
#endif
            if(!room)return;
            if(!Order){
                if(Input.GetKey(KeyCode.Escape) || Input.GetKeyDown(KeyCode.C))return;
                int selected=Input.GetKeyDown(KeyCode.B)?5:Input.GetKeyDown(KeyCode.K)?2:
                    Input.GetKeyDown(KeyCode.L)?3:0;
                if(selected!=0)notice=TryStart(selected)?"":"Park and release drive before ordering";
                return;
            }
            if(!Input.mousePresent){pointerFault="tracking_lost";return;}
            Buffer(Input.mousePosition,Input.GetMouseButtonDown(0),
                Input.GetMouseButton(0),Input.GetMouseButtonUp(0));
        }
        void OnGUI()
        {
            if(!room || !room.profile.IsE50 || (room.AtTable && !Order))return;
            string text=Order ? (Order.Game.Blocked?"Push the blue box right":
                Order.Game.Target==Food.Bread?"1/2  Toast to square mat":
                level==3?"0/2  Cup to round mat":"Cup to round mat")
                +"   |   Mouse practice   |   Esc exits"
                : room.Task.Docked?"B  Cup   |   K  Push box   |   L  Cup + toast   |   C  Cup exercise":notice;
            float width=Mathf.Min(560,Screen.width);
            if(text.Length>0)GUI.Box(new Rect((Screen.width-width)/2,Screen.height-46,width,32),text);
        }
    }
}
