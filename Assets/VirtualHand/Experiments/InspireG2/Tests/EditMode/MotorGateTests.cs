using System;
using System.IO;
using NUnit.Framework;

namespace Neuralife.G2.Tests
{
    public class MotorGateTests
    {
        static MotorPacket Packet(int i, string command="REST") => new MotorPacket
        {
            session="A",origin="external",model="fixture",seq=i,tMs=i*100,command=command,decision=true
        };

        [TestCase("loss")]
        [TestCase("duplicate")]
        [TestCase("order")]
        [TestCase("backwards")]
        [TestCase("side")]
        [TestCase("disconnect")]
        [TestCase("score")]
        [TestCase("version")]
        [TestCase("stop")]
        public void FaultsLatch(string fault)
        {
            var gate=new MotorGate("A","external");
            Assert.True(gate.Receive(Packet(0)));
            Assert.True(gate.Receive(Packet(1,"CLOSE")));
            var next=Packet(2,"HOLD");
            switch(fault)
            {
                case "loss":next.seq++;break;
                case "duplicate":next.seq=1;break;
                case "order":next.seq=0;break;
                case "backwards":next.tMs=99;break;
                case "side":next.side="left";break;
                case "disconnect":next.quality="lost";break;
                case "score":next.score=double.NaN;break;
                case "version":next.v="legacy";break;
                case "stop":next.command="STOP";break;
            }
            Assert.False(gate.Receive(next));
            Assert.AreEqual("STOP",gate.Command);
            Assert.AreEqual(-1,gate.ClosingSince);
            Assert.False(gate.Receive(Packet(2,"CLOSE")));
        }

        [Test] public void OldSessionCannotRearmAfterTakeover()
        {
            var g=new MotorGate("A","external");
            g.Receive(Packet(0));g.Stop("manual");
            Assert.False(g.Receive(Packet(1,"CLOSE")));
            var restarted=new MotorGate("B","external");
            Assert.False(restarted.Receive(Packet(0)));
            Assert.True(restarted.Stopped);
        }

        [Test] public void MontageAndStaleFrameAreRejected()
        {
            var p=Packet(0);
            p.origin="live";p.sentMs=1000;p.hz=250;p.channels=32;p.model="M1";
            p.unit="uV";p.decision=false;
            var g=new MotorGate("A","live");
            Assert.False(g.Receive(p,1100));Assert.AreEqual("montage",g.Termination);
            p.hz=512;p.channels=61;
            Assert.False(new MotorGate("A","live").Receive(p,1251));
            Assert.True(new MotorGate("A","live").Receive(p,1250));
        }

        [Test] public void GazeCannotOverrideStop()
        {
            var gaze=new GazePreview();
            for(int t=0;t<800;t+=25)Assert.False(gaze.Update(t,true,true,false));
            Assert.False(gaze.Update(800,true,true,true));
            Assert.False(gaze.Update(825,true,true,false));
        }

        [Test] public void NoLiveOrRecordedFaultInjection()
        {
            Assert.Throws<InvalidDataException>(()=>new MotorSession(MotorTask.Fault,false,"live"));
            Assert.Throws<InvalidDataException>(()=>new MotorSession(MotorTask.Fault,false,"recorded"));
        }
    }
}
