using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.InputSystem;
using Neuralife.Wheelchair;
using GooseCove.Breakfast;

namespace GooseCove.Station
{
    // D has no driving API. C grants a ticket and remains the only owner of station transitions.
    public sealed class BreakfastStation : IStationTask, IStationStep
    {
        readonly WheelchairIndoor chair;
        readonly bool synthetic;
        readonly int level;
        readonly string runId=Guid.NewGuid().ToString("N");
        readonly GameObject root;
        StationState ticket, observed;
        StationResult last;
        bool closed;
        long lastMs, sampleMs, step;
        double fixedSeconds;
        Vector2 point;
        bool down,held,up,queued,invalid;
        Camera eye;
        readonly Renderer[] referenceMarkers = new Renderer[2];
        readonly bool[] previousVisibility = new bool[2];
        public BreakfastTable Table { get; private set; }
        public bool HandsFree => !Table || Table.Game==null || (!Table.Game.Busy && !Table.Game.AwaitingClear);
        public bool Pending => Table && Table.Game!=null && !Table.Game.Terminal;
        public int Level => level;

        BreakfastStation(WheelchairIndoor room,int orderLevel,bool fixture)
        {
            chair=room;
            synthetic=fixture;
            level=orderLevel;
            root=new GameObject("Goose breakfast · D");
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root,room.gameObject.scene);
        }

        public static BreakfastStation Enter(WheelchairIndoor room,bool synthetic=false) =>
            EnterOrder(room,5,synthetic);

        public static BreakfastStation EnterOrder(WheelchairIndoor room,int level,bool synthetic=false)
        {
            if ((level!=5 && level!=2 && level!=3) || !room || !room.isActiveAndEnabled ||
                !room.profile.IsE50 || room.AtTable || !room.Task.Docked || room.Authorized)
                return null;
            var s=room.Current;
            if (!s.fresh || s.phase!="docked" || !s.docked || string.IsNullOrEmpty(s.session)) return null;
            var module=new BreakfastStation(room,level,synthetic);
            if (room.TryEnterTask(module,module.root,s.session)) return module;
            UnityEngine.Object.Destroy(module.root);
            return null;
        }

        static bool Valid(StationState s) => s.phase=="table" && s.vehicleId=="E50" &&
            s.fresh && s.driveLocked && s.docked;

        public void Begin(StationState state)
        {
            if (!Valid(state) || closed || Table) throw new InvalidOperationException("Invalid station ticket");
            ticket=observed=state;
            Transform desk=chair.transform.Find("Table");
            eye=Camera.main;
            if (!desk || !eye || eye.gameObject.scene!=root.scene)
                throw new InvalidOperationException("Missing host table or camera");
            var pos=desk.position;
            pos.y=chair.profile.tableHeight+.002f;
            // Driver faces world +X. Suppress only the two old visual guides for this ticket.
            string[] names={"Cup reference","Placement pad"};
            for(int i=0;i<names.Length;i++)
            {
                var marker=chair.transform.Find(names[i]);
                if (!marker || !marker.TryGetComponent(out Renderer r)) continue;
                referenceMarkers[i]=r;
                previousVisibility[i]=r.forceRenderingOff;
                r.forceRenderingOff=true;
            }
            var direction=desk.rotation*Quaternion.Euler(0,90,0);
            root.transform.SetPositionAndRotation(pos-direction*Vector3.forward*.056f,direction);
            Table=root.AddComponent<BreakfastTable>();
            Table.OpenStation(eye,runId,state.session,state.epoch,ReadTicket,synthetic,level);
        }

        DockFrame ReadTicket(long now)
        {
            lastMs=now;
            var s=observed;
            // Only the E50 fixed-step callback advances the permit sequence.
            return new DockFrame {
                version="1.0",kind="dock",source="C",vehicleId=s.vehicleId,
                runId=runId,session=s.session,epoch=s.epoch,seq=step+1,sourceTime=fixedSeconds,
                sourceUnit="s",receivedTime=now*.001,clock="station-fixed",
                phase="docked",docked=s.docked,driveLocked=s.driveLocked,fresh=Valid(s)
            };
        }

        internal void SimulatePointer(long now,Vector2 mouse,bool down,bool held,bool up)
        {
            if (!synthetic || closed || !Table) return;
            Buffer(now,mouse,down,held,up);
        }

        internal void CapturePointer(long fixtureMs)
        {
            if (synthetic!=(fixtureMs>0) || closed || !Table) return;
            var mouse=Mouse.current;
            if (mouse==null || !mouse.enabled || !mouse.added) { invalid=true; return; }
            var button=mouse.leftButton;
            Buffer(synthetic?fixtureMs:BreakfastTable.Now,mouse.position.ReadValue(),button.wasPressedThisFrame,
                button.isPressed,button.wasReleasedThisFrame);
        }

        void Buffer(long now,Vector2 mouse,bool pressed,bool holding,bool released)
        {
            if (!eye || !eye.pixelRect.Contains(mouse)) { invalid=true; return; }
            if (queued && now<sampleMs) return;
            // Do not combine an open and a subsequent new grip into one transfer.
            if (up && pressed) { invalid=true; return; }
            if (!down && !up) point=mouse;
            if (released) point=mouse;
            down|=pressed;
            up|=released;
            held=holding;
            sampleMs=now;
            queued=true;
        }

        public void ObserveStation(StationState state,float dt)
        {
            if (closed || !Table || Table.Game.Terminal) return;
            if (!chair || !chair.isActiveAndEnabled || !Valid(state) ||
                state.session!=ticket.session || state.epoch!=ticket.epoch || !(dt>0 && dt<float.PositiveInfinity))
            { Cancel("dock_lost"); return; }
            if (!eye || !eye.isActiveAndEnabled) { Cancel("camera_lost"); return; }
            if (invalid || (!synthetic && (Mouse.current==null || !Mouse.current.enabled ||
                !Mouse.current.added || !eye.pixelRect.Contains(Mouse.current.position.ReadValue()))))
            { Cancel("tracking_lost"); return; }
            observed=state;
            fixedSeconds+=dt;
            step++;
            if (!queued) return;
            long now=synthetic ? sampleMs : BreakfastTable.Now;
            if (now<=lastMs) return;
            bool press=down, release=up;
            queued=down=up=false;
            if (now-sampleMs>=BreakfastOrder.ContactAge) { Cancel("stale"); return; }
            // A click shorter than one step has no supported hold sample.
            if (press && release && !Table.Game.Busy) return;
            Table.Pointer(now,point,press,held,release,false);
        }

        public StationResult Result
        {
            get
            {
                if (closed || !Table || Table.Game==null) return last;
                var g=Table.Game;
                var r=g.Dock.Result;
                last=new StationResult {
                    session=ticket.session,epoch=ticket.epoch,task="breakfast",layout=g.Layout.ToString(),
                    seed=g.Seed,attempt=g.Attempts,objectId=((int)g.Target).ToString(),
                    hand=g.Hand==1?"Right":"Left",holdId=g.Ticket.ToString(),
                    handsFree=HandsFree,pending=Pending,
                    status=r==null?"active":r.status=="ended"?"completed":"aborted",
                    reason=r?.reason??""
                };
                return last;
            }
        }

        public void Pause() { queued=held=down=up=false; }
        public void Cancel(string reason)
        {
            if (Table && Table.Game!=null)
                Table.Game.Abort(reason,Math.Max(lastMs,synthetic ? sampleMs : BreakfastTable.Now));
        }
        public void Exit()
        {
            if (closed) return;
            for(int i=0;i<referenceMarkers.Length;i++)
                if(referenceMarkers[i]) referenceMarkers[i].forceRenderingOff=previousVisibility[i];
            last=Result;
            closed=true;
        }
        public void ResetTask()
        {
            if (root) UnityEngine.Object.Destroy(root);
        }
    }
}
