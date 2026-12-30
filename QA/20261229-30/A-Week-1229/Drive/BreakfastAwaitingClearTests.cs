using GooseCove.Breakfast;
using NUnit.Framework;

namespace Neuralife.Wheelchair.Tests
{
    public sealed class BreakfastAwaitingClearTests
    {
        static BreakfastOrder Start(Source input,int level=5)
        {
            var dock=new BreakfastDock("run","s",7,false);
            var game=new BreakfastOrder(level,1,74,level==5?Layout.Clear:Layout.Side,7,input,dock);
            Assert.True(dock.Receive(new DockFrame {
                version="1.0",source="C",kind="dock",vehicleId="E50",phase="docked",clock="station-fixed",
                session="s",runId="run",epoch=7,seq=1,sourceUnit="s",sourceTime=0,receivedTime=0,
                fresh=true,docked=true,driveLocked=true},0));
            return game;
        }

        static Sample Grab(BreakfastOrder game,long seq,long at,long ticket)
        {
            return new Sample {hand=1,epoch=7,ticket=ticket,seq=seq,at=at,motion=Motion.Begin,
                item=Food.Cup,pos=game.Cup,tracked=true,supported=true,contact=true};
        }

        static void TimeOut(BreakfastOrder game)
        {
            Assert.True(game.Feed(Grab(game,1,1,1),1));
            Assert.True(game.Tick(151));
            Assert.False(game.Tick(152));
            Assert.AreEqual("timeout",game.Reason);
            Assert.False(game.Busy);
            Assert.Zero(game.Count);
            Assert.IsNull(game.Dock.Result);
        }

        [TestCase(5)]
        [TestCase(3)]
        public void NoNewTicketUntilFreshUnsupportedOpen(int level)
        {
            var game=Start(Source.External,level);
            TimeOut(game);
            Assert.True(game.AwaitingClear);
            var open=new Sample {hand=1,epoch=7,ticket=1,seq=2,at=108,motion=Motion.Open,
                item=Food.Cup,pos=game.Cup,tracked=true,open=true};
            Assert.False(game.Feed(open,153)); // 45 ms old
            open.seq=3;open.at=154;open.supported=true;
            Assert.False(game.Feed(open,154));
            Assert.False(game.Feed(Grab(game,4,155,2),155));
            Assert.True(game.AwaitingClear);
            Assert.False(game.Busy);
            Assert.AreEqual(1,game.Attempts);
            Assert.AreEqual(1L,game.Ticket);
            open.seq=5;open.at=156;open.supported=false;
            Assert.True(game.Feed(open,156));
            Assert.False(game.AwaitingClear);
            Assert.True(game.Feed(Grab(game,6,157,2),157));
            Assert.AreEqual(2L,game.Ticket);
            Assert.True(game.Busy);
            Assert.Zero(game.Count);
        }

        [Test]
        public void BoxCannotMoveWhileExternalHandStillOccupied()
        {
            var game=Start(Source.External,3);
            TimeOut(game);
            int x=game.Box.X;
            var push=new Sample {hand=1,epoch=7,ticket=1,seq=2,at=153,motion=Motion.Push,item=Food.Box,
                tracked=true,contact=true,pos=game.Box.Right(-62).Up(45)};
            Assert.False(game.Feed(push,153));
            Assert.AreEqual(x,game.Box.X);
            Assert.True(game.Feed(new Sample {hand=1,epoch=7,ticket=1,seq=3,at=154,motion=Motion.Open,
                item=Food.Cup,pos=game.Cup,tracked=true,open=true},154));
            push.seq=4;push.at=155;
            Assert.True(game.Feed(push,155));
            Assert.AreEqual(x+16,game.Box.X);
        }

        [Test]
        public void RejectedExternalStartDoesNotConsumeHoldIdOrReplaceHolder()
        {
            var game=Start(Source.External);
            var facts=new BreakfastFacts(game,"run","s");
            bool Send(string phase,string id,long seq,long ms,bool support)
            {
                return facts.Read(new BreakfastFacts.Frame {
                    version="1.0",source="A",kind="grasp",runId="run",session="s",epoch=7,
                    frameId="table-m",sourceSeq=seq,physicsStep=seq,phase=phase,holdId=id,hand="right",
                    tracked=true,supported=support,explicitOpen=phase=="open",objectId=(int)Food.Cup,
                    pose=new[]{game.Cup.X*.001f,0f,game.Cup.Z*.001f,0f,0f,0f,1f}},ms,ms,true);
            }
            Assert.True(Send("start","a",1,1,true));
            Assert.False(game.Tick(152));
            Assert.True(game.AwaitingClear);
            Assert.False(Send("start","b",2,153,true));
            Assert.AreEqual("a",facts.Holder);
            Assert.AreEqual(1L,game.Ticket);
            Assert.True(Send("open","a",3,154,false));
            Assert.True(Send("start","b",4,155,true));
            Assert.AreEqual("b",facts.Holder);
            Assert.AreEqual(2L,game.Ticket);
            Assert.True(game.Busy);
            Assert.Zero(game.Count);
        }

        [TestCase(Source.Mouse)]
        [TestCase(Source.Synthetic)]
        public void NewPointerPressAfterTimeoutDoesNotNeedExternalOpen(Source input)
        {
            var game=Start(input);
            TimeOut(game);
            Assert.False(game.AwaitingClear);
            Assert.True(game.Feed(Grab(game,2,153,2),153));
            Assert.True(game.Busy);
            Assert.AreEqual(2L,game.Ticket);
        }
    }
}
