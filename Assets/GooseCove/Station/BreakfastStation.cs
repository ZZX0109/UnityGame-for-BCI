using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using Neuralife.Wheelchair;
using GooseCove.Breakfast;

namespace GooseCove.Station
{
    // D has no driving API. C grants a ticket and remains the only owner of station transitions.
    public sealed class BreakfastStation : IStationTask
    {
        readonly WheelchairIndoor chair;
        readonly bool synthetic;
        readonly string runId=Guid.NewGuid().ToString("N");
        readonly GameObject root;
        StationState ticket;
        StationResult last;
        bool closed;
        long lastMs;
        readonly Renderer[] referenceMarkers = new Renderer[2];
        readonly bool[] previousVisibility = new bool[2];
        public BreakfastTable Table { get; private set; }
        public bool HandsFree => !Table || !Table.Game.Busy;
        public bool Pending => Table && Table.Game.Busy;

        BreakfastStation(WheelchairIndoor room,bool fixture)
        {
            chair=room;
            synthetic=fixture;
            root=new GameObject("Goose breakfast · D");
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root,room.gameObject.scene);
        }

        public static BreakfastStation Enter(WheelchairIndoor room,bool synthetic=false)
        {
            if (!room || !room.profile.IsE50 || room.AtTable || !room.Task.Docked || room.Authorized)
                return null;
            var s=room.Current;
            if (!s.fresh || s.phase!="docked" || !s.docked || string.IsNullOrEmpty(s.session)) return null;
            var module=new BreakfastStation(room,synthetic);
            if (room.TryEnterTask(module,module.root,s.session)) return module;
            UnityEngine.Object.Destroy(module.root);
            return null;
        }

        static bool Valid(StationState s) => s.phase=="table" && s.vehicleId=="E50" &&
            s.fresh && s.driveLocked && s.docked;

        public void Begin(StationState state)
        {
            if (!Valid(state) || closed || Table) throw new InvalidOperationException("Invalid station ticket");
            ticket=state;
            Transform desk=chair.transform.Find("Table");
            var camera=Camera.main;
            if (!desk || !camera || camera.gameObject.scene!=root.scene)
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
            Table.OpenStation(camera,runId,state.session,state.epoch,ReadTicket,synthetic);
        }

        DockFrame ReadTicket(long now)
        {
            lastMs=now;
            var s=chair ? chair.Current : default;
            // This is a local read time. C supplies its own source freshness and epoch.
            return new DockFrame {
                version="1.0",kind="dock",source="C",vehicleId=s.vehicleId,
                runId=runId,session=s.session,epoch=s.epoch,seq=now+1,sourceTime=now,
                sourceUnit="ms",receivedTime=now*.001,clock="UnityRealtime",
                phase="docked",docked=s.docked,driveLocked=s.driveLocked,fresh=Valid(s)
            };
        }

        internal void SimulatePointer(long now,Vector2 mouse,bool down,bool held,bool up)
        {
            if (!synthetic || closed || !Table) return;
            Table.Pointer(now,mouse,down,held,up,false);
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
                    seed=g.Seed,attempt=g.Attempts,objectId=((int)Food.Cup).ToString(),
                    hand=g.Hand==1?"Right":"Left",holdId=g.Ticket.ToString(),
                    handsFree=HandsFree,pending=Pending,
                    status=r==null?"active":r.status=="ended"?"completed":"aborted",
                    reason=r?.reason??""
                };
                return last;
            }
        }

        public void Pause() { /* C calls Cancel with the specific reason immediately after Pause. */ }
        public void Cancel(string reason)
        {
            if (Table && Table.Game!=null)
                Table.Game.Abort(reason,Math.Max(lastMs,BreakfastTable.Now));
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
