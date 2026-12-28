using NUnit.Framework;
using UnityEngine;

namespace Neuralife.R6.Tests
{
    // Must run in PlayMode with real Unity physics and default gravity.
    public sealed class NativeTransferTests
    {
        [TestCase(30)]
        [TestCase(60)]
        [TestCase(90)]
        [TestCase(120)]
        public void LocalWorldMustActuallyTransportAndRelease(int fps){
            var before=Physics.gravity;
            using(var rig=new NativeTransfer()){
                Assert.That(rig.Isolated,Is.True);
                for(int i=0;i<2*fps&&!rig.Trial.Done;i++)rig.Pump(1.0/fps);
                var t=rig.Trial;
                Assert.AreEqual(264,rig.Calls);
                Assert.IsTrue(t.Passed,"Native transfer failed "+t.Pilot.Reason+
                    " stable="+t.Stable+" moved="+t.Moved+" slip="+t.Slip+" release="+t.Pilot.Release);
                Assert.GreaterOrEqual(t.Moved,.025);
                Assert.LessOrEqual(t.PadSlip,.008);
                Assert.GreaterOrEqual(t.Open,8);
                Assert.AreEqual(266,rig.Csv().Split('\n').Length);
                Assert.IsFalse(rig.Step());
                Assert.AreEqual(264,rig.Calls);
            }
            Assert.AreEqual(before,Physics.gravity);
        }

        // Exercise the UI preset path, including the actual focus callback and a new session.
        static NativeTransfer Open(R6Lab lab,int preset,bool feedback){
            const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
            var type=typeof(R6Lab);
            type.GetField("railPreset",flags).SetValue(lab,preset);
            type.GetField("nextSurface",flags).SetValue(lab,1);
            type.GetField("compensate",flags).SetValue(lab,feedback);
            lab.SendMessage("StartRail");
            var rig=(NativeTransfer)type.GetField("rail",flags).GetValue(lab);
            Assert.NotNull(rig);
            return rig;
        }

        [Test] public void FocusLossStopsUntilNewSession(){
            var go=new GameObject("Focus test");
            try{
                var lab=go.AddComponent<R6Lab>();
                var first=Open(lab,1,true);
                first.Pump(.1);
                go.SendMessage("OnApplicationFocus",false);
                go.SendMessage("OnApplicationFocus",true);
                first.Pump(.1);
                Assert.AreEqual(24,first.Calls);
                Assert.IsFalse(first.Step());
                var second=Open(lab,1,true);
                Assert.IsTrue(first.Disposed);
                Assert.AreNotEqual(first.Id,second.Id);
                Assert.AreEqual(0,second.Calls);
                Assert.IsTrue(second.Step());
            }finally{Object.DestroyImmediate(go);}
        }

        // Transport outcomes are observations. Check the measurement contract independently.
        [Test] public void RecordLowFrictionPairs([Values(1,2,3)] int preset,[Values(false,true)] bool feedback){
            var go=new GameObject("Low friction pair");
            try{
                var rig=Open(go.AddComponent<R6Lab>(),preset,feedback);
                for(int i=0;i<264 && !rig.Trial.Done;i++)rig.Step();
                var t=rig.Trial;
                string id=new[]{"131008","131013","131039"}[preset-1]+(feedback?"-on":"-off");
                var dir=System.Environment.GetEnvironmentVariable("NEURALIFE_RAIL_DIR");
                if(!string.IsNullOrEmpty(dir)){
                    System.IO.Directory.CreateDirectory(dir);
                    using(var f=new System.IO.StreamWriter(new System.IO.FileStream(
                        System.IO.Path.Combine(dir,id+".csv"),System.IO.FileMode.CreateNew)))f.Write(rig.Csv());
                }
                Debug.Log(System.FormattableString.Invariant($"[RailPair] {id} pass={t.Passed} steps={rig.Calls} stable={t.Stable} supported={t.Supported} open={t.Open} release={t.Pilot.Release} abort={t.Pilot.AbortTick} slipMm={t.Slip*1000:F3} padMm={t.PadSlip*1000:F3} depthMm={rig.PeakDepth*1000:F3} endMm={t.Landing*1000:F3} reason={t.Pilot.Reason}"));
                Assert.AreEqual(264,rig.Calls);
                Assert.AreEqual(266,rig.Csv().Split('\n').Length);
                Assert.IsTrue(t.Done);
                if(t.Passed){
                    Assert.GreaterOrEqual(t.Stable,30);
                    Assert.GreaterOrEqual(t.Open,8);
                    Assert.LessOrEqual(t.Landing,.008);
                }
            }finally{Object.DestroyImmediate(go);}
        }

        [Test] public void CylinderAndBoxStress(){
            var dir=System.Environment.GetEnvironmentVariable("NEURALIFE_RAIL_DIR");
            if(!string.IsNullOrEmpty(dir))System.IO.Directory.CreateDirectory(dir);
            foreach(bool cylinder in new[]{false,true})
            foreach(float mass in new[]{.14f,.24f})
            foreach(float mu in new[]{.18f,.04f})
            foreach(bool feedback in new[]{false,true})
            using(var rig=new NativeTransfer(mass,mu,.054f,0,0,feedback,cylinder)){
                bool leftTable=false,dropped=false;
                for(int i=0;i<264&&!rig.Trial.Done;i++){
                    rig.Step();
                    if(rig.Position.y>.05f&&rig.Support<=0)leftTable=true;
                    if(leftTable&&rig.Support>0&&rig.Trial.Pilot.Release<0)dropped=true;
                }
                var t=rig.Trial;
                string id=System.FormattableString.Invariant($"rail-{(cylinder?"round":"box")}-{mass}-{mu}-{feedback}");
                if(!string.IsNullOrEmpty(dir))System.IO.File.WriteAllText(System.IO.Path.Combine(dir,id+".csv"),rig.Csv());
                TestContext.WriteLine(System.FormattableString.Invariant($"{id} passed={t.Passed} stable={t.Stable} lifted={leftTable} supportBeforeRelease={dropped} slip={t.Slip} depth={rig.PeakDepth} end={t.Landing} support={rig.Support} reason={t.Pilot.Reason}"));
                Assert.IsTrue(t.Done);
                if(t.Passed){Assert.IsTrue(leftTable);Assert.GreaterOrEqual(t.Open,8);Assert.LessOrEqual(t.Landing,.008);}
            }
        }

        [Test] public void SlickHeavyBlockMustNotBeReportedAsHeld(){
            using(var rig=new NativeTransfer(.24f,.04f)){
                for(int i=0;i<264;i++)Assert.IsTrue(rig.Step());
                Assert.IsFalse(rig.Trial.Passed);
                Assert.IsFalse(rig.Trial.Pilot.Transferring);
                Assert.IsNotEmpty(rig.Trial.Pilot.Reason);
            }
        }

        [Test] public void AbortAndBacklogAreLatched(){
            using(var rig=new NativeTransfer()){
                rig.Pump(.1);
                Assert.AreEqual(24,rig.Calls);
                rig.Stop();rig.Pump(.1);
                Assert.IsFalse(rig.Step());
                Assert.AreEqual(24,rig.Calls);
            }
            using(var rig=new NativeTransfer()){
                rig.Pump(.251);
                Assert.AreEqual(0,rig.Calls);
                Assert.AreEqual("backlog",rig.Trial.Pilot.Reason);
            }
        }
    }
}
