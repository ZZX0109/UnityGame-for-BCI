#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using GooseCove.Breakfast;
using Neuralife.Wheelchair;
using UnityEngine;

namespace Neuralife.Integration
{
    // Explicit Windows rehearsal. Drives the same pointer, parking and order
    // inputs as the desktop UI. Neither poses nor task outcomes are replayed.
    [DefaultExecutionOrder(-350)]
    [DisallowMultipleComponent]
    public sealed class E50Demo : MonoBehaviour
    {
        public bool Running => !Completed;
        public bool Completed { get; private set; }
        public bool Passed { get; private set; }
        public int Frame { get; private set; }
        public string Phase { get; private set; } = "loading";
        public string Caption { get; private set; } = "E50 驾驶与早餐订单";
        public string Route { get; private set; }
        public string Failure { get; private set; } = "";
        // Clock advances with simulation steps during offline movie capture.
        // Preserve the order's own origin, even after a full scene reload.
        long clockOrigin;
        long SimulationMs => (long)Math.Round(Time.timeAsDouble*1000);
        internal long Clock => clockOrigin+SimulationMs;

        WheelchairIndoor room;
        WheelchairIndoor.RehearsalInput pointer;
        BreakfastStation station;
        BreakfastOrder game;
        IEnumerator<int> frames;
        Camera eye;
        Vector3 parked;
        Vector2 cursor;
        bool visible, held;
        internal bool CursorVisible=>visible;
        internal bool CursorHeld=>held;
        internal Vector2 Cursor=>cursor;
        int level, epoch;
        string session;
        double lastFixed;

        internal void Begin(BreakfastStation adapter,string route)
        {
            station=adapter;
            Route=route;
            room=GetComponent<WheelchairIndoor>();
            pointer=room.BeginRehearsal();
            frames=Journey().GetEnumerator();
        }

        static void Check(bool ok,string detail)
        {
            if(!ok)throw new InvalidOperationException(detail);
        }

        void Mark(string phase,string caption)
        {
            Phase=phase;
            Caption=caption;
            Debug.Log($"[E50Demo] frame={Frame} phase={phase} route={Route} epoch={room.Current.epoch} count={game?.Count} drive={room.DriveStatus} axle={room.Axle.position:F4}");
        }

        void Update()
        {
            if(pointer!=null)
            {
                pointer.frame=Time.frameCount;
                pointer.press=pointer.hold=pointer.park=pointer.escape=false;
                pointer.position=room.RehearsalCap;
            }
            if(Completed)return;
            Frame++;
            try
            {
                Check(Frame<=4800,"rehearsal timeout");
                Check(room && room.isActiveAndEnabled && station && station.isActiveAndEnabled,"inactive station");
                if(Frame>3)
                    Check(Math.Abs(Time.fixedTimeAsDouble-lastFixed-.02)<.00001,"requires one 20 ms physics step per frame");
                lastFixed=Time.fixedTimeAsDouble;
                if(!frames.MoveNext())Finish(true,"");
            }
            catch(Exception e){Finish(false,e.Message);}
        }

        void Finish(bool passed,string reason)
        {
            if(Completed)return;
            var step=Phase;
            Passed=passed;
            Completed=true;
            visible=false;
            Failure=reason;
            Phase=passed?"complete":"failed";
            Caption=passed?"已离桌并停车":"演示中止";
            if(!passed && pointer!=null)pointer.escape=true;
            try { if(room)room.FlushTrial(); }
            catch(Exception e){Passed=false;Failure=e.Message;Phase="failed";Caption="记录写入失败";}
            Debug.Log($"[E50Demo] {(Passed?"PASS":"FAIL")} route={Route} frame={Frame} last={step} reason={Failure} trial={room?.TrialFolder}");
        }

        void OnDisable(){if(!Completed)Finish(false,"scene closed");}

        IEnumerable<int> Wait(int steps)
        {
            visible=false;
            for(int i=0;i<steps;i++)yield return i;
        }

        // Same projected cap and throw as IndoorTests.DriveToTable. Freeze
        // the pointer centre on press, just as a physical mouse drag would.
        IEnumerable<int> Drive(bool reverse)
        {
            Vector2 center=room.RehearsalCap;
            float radius=Mathf.Clamp(Screen.height*.105f,48,140);
            visible=true;
            held=true;
            cursor=center;
            pointer.press=pointer.hold=true;
            pointer.position=center;
            yield return 0;
            Check(room.Authorized && room.InputEvidence=="AssistedHold","neutral grip refused");
            IEnumerable<int> Drag(Vector2 direction,int count)
            {
                cursor=center+radius*direction;
                for(int i=0;i<count;i++)
                {
                    Check(room.Authorized && room.FirstContact==null,"grip lost or collision");
                    pointer.hold=true;
                    pointer.position=cursor;
                    yield return i;
                }
            }
            foreach(int i in Drag(Vector2.zero,32))yield return i;
            if(reverse)
            {
                Mark("reverse","重新握杆后倒车离桌");
                foreach(int i in Drag(Vector2.down,85))yield return i;
            }
            else
            {
                Mark("drive","向前穿过门洞");
                foreach(int i in Drag(Vector2.up,387))yield return i;
                foreach(int i in Drag(Vector2.zero,40))yield return i;
                Check(room.Task.PassedDoor,"door not cleared");
                Mark("turn","车尾已过门，向右转弯");
                foreach(int i in Drag(Vector2.right,129))yield return i;
                foreach(int i in Drag(Vector2.zero,12))yield return i;
                Mark("approach","靠近桌前的停车区");
                foreach(int i in Drag(Vector2.up,134))yield return i;
            }
            held=false;
            Mark(reverse?"braking":"park","松杆回中，等待停稳");
            foreach(int i in Wait(66))yield return i;
            Check(!room.Authorized && room.Task.Parked && room.FirstContact==null,"failed to stop cleanly");
        }

        Vector2 Pixel(Point p)
        {
            var v=eye.WorldToScreenPoint(station.Order.transform.TransformPoint(new Vector3(p.X,p.Y,p.Z)*.001f));
            Check(v.z>0 && eye.pixelRect.Contains(v),"projection offscreen "+v);
            return v;
        }

        void Locked()
        {
            var state=room.Current;
            Check(room.AtTable && !room.Authorized && state.docked && state.driveLocked && state.fresh &&
                  state.session==session && state.epoch==epoch && room.Axle.position.Equals(parked),
                  "lost lock "+station.Result.reason);
        }

        void Send(Vector2 pixel,bool hold)
        {
            Locked();
            station.Rehearse(pixel,hold && !held,hold,!hold && held);
            visible=true;
            cursor=pixel;
            held=hold;
        }

        IEnumerable<int> Reject(Point point,string reason)
        {
            int count=game.Count;
            var target=Pixel(point);
            Send(target,true);
            yield return 0;
            Check(game.Reason==reason && game.Count==count && game.State==Step.Waiting,"expected "+reason+" got "+game.Reason);
            Send(target,false);
            yield return 0;
            foreach(int i in Wait(52))yield return i;
            Locked();
        }

        IEnumerable<int> Carry(Food item,Point start)
        {
            bool cup=item==Food.Cup;
            int count=game.Count;
            Mark(cup?"cup":"toast",cup?"按住咖啡，等待自动抬升":"按住吐司，等待自动抬升");
            var from=Pixel(start);
            for(int i=0;i<32;i++){Send(from,true);yield return i;}
            Check(game.Stable && game.Lifted && !station.HandsFree,"lift failed "+game.Reason);
            Mark(cup?"round":"square",cup?"移到圆垫中央":"移到方垫中央");
            // After lift the mouse projects to the tray plane. Begin the drag
            // over that plane, not on the cup lid, to avoid a parallax jump.
            from=Pixel(game.Home.Up(game.Area(item).Y));
            var to=Pixel(game.Area(item));
            for(int i=1;i<=68;i++)
            {
                Send(Vector2.Lerp(from,to,Mathf.SmoothStep(0,1,i/68f)),true);
                yield return i;
            }
            Check(game.Inside && game.Target==item,"placement rejected "+game.Reason);
            Mark(cup?"settle-cup":"settle-toast","松开后等待落稳");
            Send(to,false);
            yield return 0;
            Check(game.State==Step.Settling && game.Count==count && station.Pending,"premature score");
            for(int i=0;i<32 && game.Count==count;i++){Send(to,false);yield return i;}
            Check(game.Count==count+1,"not confirmed "+game.Reason);
        }

        IEnumerable<int> Order(bool cancel)
        {
            Check(room.Current.docked && !room.Authorized && !room.AtTable,"parking gate");
            Check(station.TryStart(level),"order refused");
            clockOrigin=BreakfastTable.Now+1-SimulationMs;
            var order=station.Order;
            game=order.Game;
            Check(game.Input==Source.Synthetic && game.Level==level && game.Count==0 &&
                  game.Epoch>epoch && game.Epoch==room.Current.epoch && order.RunId==session &&
                  game.Goal==(level==3?2:1) && !string.IsNullOrEmpty(order.LogPath),"order initial state");
            epoch=room.Current.epoch;
            Locked();
            Check(!station.TryStart(level),"duplicate order accepted");
            Debug.Log($"[E50Demo] order={order.LogPath} session={session} epoch={epoch} input={game.Input}");
            Mark("order",level==5?"B  单杯订单":level==2?"K  推盒取杯":"L  双件订单    0/2");
            foreach(int i in Wait(55))yield return i;
            var cup=game.Cup.Up(85);
            var bread=game.Bread.Up(22);
            if(level==2)
            {
                Mark("blocked","蓝盒挡住咖啡，暂时不能拿取");
                foreach(int i in Reject(cup,"blocked"))yield return i;
                Mark("push","向右推开蓝盒");
                var box=game.Box.Up(45);
                for(int i=0;i<=48;i++){Send(Pixel(box.Right(i*4)),true);yield return i;}
                Send(Pixel(box.Right(192)),false);
                yield return 0;
                Check(!game.Blocked,"box still blocks cup");
            }
            if(level==3)
            {
                Mark("wrong-item","先取吐司无效，必须先放咖啡");
                foreach(int i in Reject(bread,"wrong_item"))yield return i;
            }
            foreach(int i in Carry(Food.Cup,cup))yield return i;
            if(level==3)
            {
                Locked();
                Check(game.Dock.Result==null && game.Target==Food.Bread && station.Pending,"first item ended order");
                Mark("half","1/2  咖啡已放稳，仍锁车");
                foreach(int i in Wait(105))yield return i;
                Locked();
                if(cancel)
                {
                    Mark("escape","Esc  取消未完成的订单");
                    pointer.escape=true;
                    yield return 0;
                    Check(!room.Authorized && !room.AtTable && !room.Task.Docked && game.Count==1 &&
                          game.Dock.Result?.status=="aborted" && game.Dock.Result.reason=="interrupted" &&
                          station.Result.status=="aborted" && !station.TryStart(level),"cancel did not clear permit");
                    yield break;
                }
                Mark("duplicate","重复提交咖啡不加分");
                foreach(int i in Reject(game.Area(Food.Cup).Up(92),"duplicate"))yield return i;
                foreach(int i in Carry(Food.Bread,bread))yield return i;
            }
            var result=game.Dock.Result;
            Check(!room.AtTable && !room.Authorized && room.Axle.position.Equals(parked) &&
                  game.Count==game.Goal && result?.status=="ended" && result.input=="Synthetic" &&
                  result.permit=="C.station" && result.session==session && result.epoch==epoch &&
                  result.handsFree && !result.pending && station.Result.status=="completed","invalid terminal state");
        }

        IEnumerable<int> Journey()
        {
            level=Route=="B"?5:Route=="K"?2:Route=="L"||Route=="retry"?3:0;
            Check(level!=0 && pointer!=null && room.profile.IsE50 && GetComponents<BreakfastStation>().Length==1,
                  "expected --e50 --e50-demo B|K|L|retry and one E50 station");
            Check(Math.Abs(Time.fixedDeltaTime-.02f)<1e-7f && Time.timeScale==1,"unexpected physics clock");
            eye=Camera.main;
            Check(eye && eye.gameObject.scene==room.gameObject.scene,"missing driver camera");
            Mark("preview","E50 虚拟轮椅    参数未标定");
            room.SetPerspective(WheelchairIndoor.ViewMode.Rider);
            foreach(int i in Wait(110))yield return i;
            room.SetPerspective(WheelchairIndoor.ViewMode.Driver);
            foreach(int i in Wait(35))yield return i;
            Check(!station.TryStart(level) && !room.AtTable,"order accepted before parking");
            Mark("denied","未驻车，不能接单");
            foreach(int i in Wait(65))yield return i;
            Mark("grip","在中位握住右侧摇杆");
            foreach(int i in Drive(false))yield return i;
            session=room.Current.session;
            parked=room.Axle.position;
            Check(room.Current.docked && room.Current.fresh,"docking failed "+room.Task.Distance);
            Mark("docked","已驻车，允许接单");
            foreach(int i in Wait(60))yield return i;
            if(Route=="retry")
            {
                foreach(int i in Order(true))yield return i;
                foreach(int i in Wait(62))yield return i;
                Mark("repark","重新驻车，等待新许可");
                pointer.park=true;
                yield return 0;
                foreach(int i in Wait(60))yield return i;
            }
            foreach(int i in Order(false))yield return i;
            Mark("confirmed",level==3?"2/2  订单完成，等待重新握杆":"1/1  订单完成，等待重新握杆");
            foreach(int i in Wait(98))yield return i;
            Check(!room.Authorized && room.Axle.position.Equals(parked),"drive resumed without regrip");
            Mark("regrip","回中，再次握杆");
            foreach(int i in Drive(true))yield return i;
            Check(room.RegripsAfterTable==1 && room.DeparturesAfterTable==1 && room.TableEntries==(Route=="retry"?2:1) &&
                  Vector3.Dot(parked-room.Axle.position,room.Axle.forward)>.1f && !room.Task.Docked,"reverse not observed");
            Mark("departed","倒车离桌，已停车");
            foreach(int i in Wait(70))yield return i;
        }

        void OnGUI()
        {
            if(!visible || Event.current.type!=EventType.Repaint)return;
            int prior=GUI.depth;
            GUI.depth=-50;
            float x=cursor.x, y=Screen.height-cursor.y;
            void Dot(float r,Color color)=>GUI.DrawTexture(new Rect(x-r,y-r,2*r,2*r),Texture2D.whiteTexture,
                ScaleMode.StretchToFill,true,0,color,0,r);
            Dot(held?11:9,new Color(.03f,.12f,.18f));
            Dot(held?8:6,held?new Color(1,.72f,.16f):Color.white);
            GUI.depth=prior;
        }
    }
}
#endif
