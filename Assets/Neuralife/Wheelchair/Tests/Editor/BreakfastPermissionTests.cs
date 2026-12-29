using System;
using GooseCove.Breakfast;
using NUnit.Framework;

namespace Neuralife.Wheelchair.Tests
{
    public sealed class BreakfastPermissionTests
    {
        [TestCase(2,Layout.Blocked)]
        [TestCase(3,Layout.Side)]
        public void SimulatedPermitCannotUnlockLinkedOrders(int level, Layout layout)
        {
            var simulated=new BreakfastDock("run","s",7,true);
            Assert.Throws<ArgumentException>(()=>new BreakfastOrder(level,1,74,layout,7,Source.Mouse,simulated));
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
            var open=new Sample{
                hand=1,epoch=7,ticket=1,seq=2,at=153,motion=Motion.Open,item=Food.Cup,pos=game.Cup,
                tracked=true,supported=!clear,open=true};
            Assert.AreEqual(clear,game.Feed(open,153));
            Assert.AreEqual(!clear,game.AwaitingClear);
            game.Abort("terminated",154);
            Assert.AreEqual(clear,dock.Result.handsFree);
            Assert.AreEqual(!clear,dock.Result.pending);
            Assert.AreEqual("aborted",dock.Result.status);
            Assert.Zero(game.Count);
        }
    }
}
