using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace GooseCove.Breakfast.Tests
{
    public sealed class BreakfastPlayTests
    {
        GameObject root;
        BreakfastTable table;
        Camera eye;
        long ms;
        BreakfastOrder G => table.Game;
        Vector2 At(Point p) => eye.WorldToScreenPoint(BreakfastView.V(p));

        IEnumerator Setup(int level=2, int seed=74, bool record=false)
        {
            root=new GameObject("Synthetic breakfast");
            table=root.AddComponent<BreakfastTable>();
            table.firstLevel=level;
            table.seed=seed;
            table.sound=false;
            table.recordEvents=record;
            table.Synthetic=true;
            yield return null;
            eye=root.GetComponentInChildren<Camera>();
            Assert.IsNotNull(eye);
            Assert.IsNotNull(root.GetComponentInChildren<MeshRenderer>());
            ms=BreakfastTable.Now+1;
        }

        [UnityTearDown]
        public IEnumerator Clear()
        {
            if (root) Object.Destroy(root);
            yield return null;
        }

        void Sample(Vector2 p, bool down=false,bool held=true,bool up=false,bool brace=false)
        {
            ms+=20;
            table.Pointer(ms,p,down,held,up,brace);
        }

        void DragBox()
        {
            Vector2 start=At(G.Box.Up(50));
            Sample(start,true);
            Vector2 end=At(G.Box.Right(200).Up(50));
            for(int i=1;i<=16;i++) Sample(Vector2.Lerp(start,end,i/16f));
            Sample(end,false,false,true);
            Assert.IsFalse(G.Blocked,"clear rail");
            table.SendMessage("LateUpdate");
        }

        void Carry(bool brace=false)
        {
            var from=At(G.Home.Up(G.Target==Food.Cup?73:23));
            var to=At(G.Area(G.Target));
            if (G.Level==0) Sample(from,false,false);
            Sample(from,true,true,false,brace);
            Assert.AreEqual(Step.Holding,G.State,G.Reason);
            for(int i=0;i<12;i++) Sample(from,false,true,false,brace);
            Assert.IsTrue(G.Lifted,G.Reason);
            for(int i=1;i<=18;i++) Sample(Vector2.Lerp(from,to,i/18f),false,true,false,brace);
            Assert.IsTrue(G.Inside,G.Reason);
            Sample(to,false,false,true,brace);
            Assert.AreEqual(Step.Settling,G.State,G.Reason);
            for(int i=0;i<25;i++) Sample(to,false,false,false,brace);
            table.SendMessage("LateUpdate");
        }

        [TestCase(2,Layout.Blocked)]
        [TestCase(3,Layout.Side)]
        public void SimulatedPermitCannotUnlockLinkedOrders(int level, Layout layout)
        {
            var simulated=new BreakfastDock("run","s",7,true);
            Assert.Throws<System.ArgumentException>(()=>new BreakfastOrder(level,1,74,layout,7,Source.Mouse,simulated));
            var linked=new BreakfastDock("run","s",7,false);
            var game=new BreakfastOrder(level,1,74,layout,7,Source.Mouse,linked);
            Assert.False(linked.Simulate(true,0));
            Assert.False(game.Tick(1));
            Assert.Zero(game.Count);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TimeoutRequiresFreshEmptyHand(bool clear)
        {
            var dock=new BreakfastDock("run","s",7,false);
            var game=new BreakfastOrder(5,1,74,Layout.Clear,7,Source.External,dock);
            Assert.True(dock.Receive(new DockFrame{
                version="1.0",source="C",kind="dock",vehicleId="E50",phase="docked",clock="station-fixed",
                session="s",runId="run",epoch=7,seq=1,sourceUnit="s",sourceTime=0,receivedTime=0,
                fresh=true,docked=true,driveLocked=true},0));
            Assert.True(game.Feed(new Sample{
                hand=1,epoch=7,ticket=1,seq=1,at=1,motion=Motion.Begin,item=Food.Cup,pos=game.Cup,
                tracked=true,supported=true,contact=true},1));
            Assert.False(game.Tick(152));
            Assert.True(game.AwaitingClear && !game.Busy);
            Assert.False(game.Feed(new Sample{
                hand=1,epoch=7,ticket=2,seq=2,at=153,motion=Motion.Begin,item=Food.Cup,pos=game.Cup,
                tracked=true,supported=true,contact=true},153),"A new grip cannot clear the old one");
            Assert.AreEqual(1,game.Attempts);
            var open=new Sample{
                hand=1,epoch=7,ticket=1,seq=3,at=154,motion=Motion.Open,item=Food.Cup,pos=game.Cup,
                tracked=true,supported=!clear,open=true};
            Assert.AreEqual(clear,game.Feed(open,154));
            Assert.AreEqual(!clear,game.AwaitingClear);
            game.Abort("terminated",155);
            Assert.AreEqual(clear,dock.Result.handsFree);
            Assert.AreEqual(!clear,dock.Result.pending);
            Assert.AreEqual("aborted",dock.Result.status);
            Assert.Zero(game.Count);
        }

        [UnityTest]
        public IEnumerator PointerBlockedRetryAndJournal()
        {
            yield return Setup(2,74,true);
            Sample(At(G.Cup.Up(82)),true);
            Assert.AreEqual("blocked",G.Reason);
            Assert.AreEqual(0,G.Count);
            DragBox();
            Carry();
            Assert.AreEqual(Step.Complete,G.State);
            Assert.AreEqual(1,G.Count);
            Assert.AreEqual(2,G.Attempts);
            Assert.IsTrue(File.Exists(table.LogPath));
            string[] events=File.ReadAllLines(table.LogPath);
            StringAssert.Contains("\"action\":\"complete\"",events[events.Length-1]);
            StringAssert.Contains("\"source\":\"Synthetic\"",events[0]);
            Debug.Log("Breakfast synthetic log "+table.LogPath);
        }

        [UnityTest]
        public IEnumerator PointerLevels()
        {
            foreach(int level in new[]{0,1,3,4})
            {
                yield return Setup(level,75);
                Carry(level==4);
                if(level==3)
                {
                    Assert.AreEqual(1,G.Count);
                    Assert.AreEqual(Food.Bread,G.Target);
                    Carry();
                    Assert.AreEqual(Food.Bread,G.Target);
                    var props=root.transform.Find("Breakfast props");
                    Assert.AreEqual(BreakfastView.V(G.Area(Food.Cup)),props.Find("Latte").localPosition);
                    Assert.AreEqual(BreakfastView.V(G.Area(Food.Bread)),props.Find("Butter toast").localPosition);
                }
                Assert.AreEqual(Step.Complete,G.State,G.Reason);
                yield return Clear();
            }
        }

        [UnityTest]
        public IEnumerator SimulatedParkingControlDoesNotCaptureTheDropTarget()
        {
            yield return Setup(5);
            var scale=Mathf.Min(eye.pixelWidth/1440f,eye.pixelHeight/810f);
            Vector2 ScreenPoint(float x,float y) => new Vector2(eye.pixelWidth*.5f+(x-720)*scale,
                Screen.height-eye.pixelHeight*.5f+(405-y)*scale);
            Assert.IsTrue(table.OverHud(ScreenPoint(917,295)));
            Assert.IsTrue(table.OverHud(ScreenPoint(1175,340)));
            Assert.IsFalse(table.OverHud(At(G.Area(Food.Cup))));
            Assert.IsFalse(table.OverHud(At(G.Cup.Up(72))));
            yield return Clear();
            yield return Setup(1);
            Assert.IsFalse(table.OverHud(ScreenPoint(1046,318)));
        }

        [UnityTest]
        public IEnumerator PointerExitOnReleaseDoesNotScore()
        {
            yield return Setup(1);
            var home=At(G.Cup.Up(81));
            var target=At(G.Area(Food.Cup));
            Sample(home,true);
            for(int i=0;i<13;i++) Sample(home);
            Sample(target);
            Assert.IsTrue(G.Inside);
            Sample(At(G.Area(Food.Cup).Right(90)),false,false,true);
            Assert.AreEqual(Step.Waiting,G.State);
            Assert.AreEqual("wrong_area",G.Reason);
            Assert.IsFalse(G.Busy);
        }

        [UnityTest]
        public IEnumerator ReenterTenTimesAndDiscardOldTickets()
        {
            yield return Setup(1);
            for(int i=0;i<10;i++)
            {
                var previous=G;
                Sample(At(G.Cup.Up(84)),true);
                Assert.IsTrue(previous.Busy);
                table.enabled=false;
                Assert.AreEqual(Step.Aborted,previous.State);
                Assert.IsFalse(previous.Busy);
                table.enabled=true;
                Assert.AreEqual(1,root.GetComponentsInChildren<Camera>().Length);
                Assert.AreEqual(1,root.GetComponentsInChildren<AudioListener>().Length);
                Assert.Greater(G.Epoch,previous.Epoch);
                Assert.AreEqual(0,G.Count);
                Assert.IsFalse(G.Busy);
            }
        }

        [UnityTest]
        public IEnumerator ExternalCreatesNoRigAndWaitsForPermit()
        {
            root=new GameObject("Existing anchor");
            var shared=root.AddComponent<Camera>();
            var t=root.AddComponent<BreakfastTable>();
            t.recordEvents=false;
            t.firstLevel=5;
            t.BindExternal(shared,"test-run","session",10);
            yield return null;
            Assert.AreEqual(1,root.GetComponentsInChildren<Camera>().Length);
            Assert.AreEqual(0,root.GetComponentsInChildren<AudioListener>().Length);
            Assert.AreEqual(0,root.GetComponentsInChildren<Rigidbody>().Length);
            Assert.IsFalse(t.Game.Tick(BreakfastTable.Now));
            Assert.AreEqual("not_docked",t.Game.Reason);
            Assert.IsFalse(t.Game.Dock.Simulated);
        }
    }
}
