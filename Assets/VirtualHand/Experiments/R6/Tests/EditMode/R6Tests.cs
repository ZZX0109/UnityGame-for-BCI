using NUnit.Framework;
using UnityEngine;
namespace Neuralife.R6.Tests
{
    public class R6Tests
    {
        [TestCase(TransferPilot.Policy.Braked)]
        [TestCase(TransferPilot.Policy.Early)]
        [TestCase(TransferPilot.Policy.Rim)]
        public void TransferOnlyReleasesUnderSupport(TransferPilot.Policy policy){
            var sim=new TransferPilot(policy);
            var encoders=new double[5];
            for(int k=0;k<67;k++)Assert.IsTrue(sim.Step(k,default,encoders));
            Assert.AreEqual("no_opposition",sim.Reason);
            Assert.AreEqual(-1,sim.Release);
            for(int k=67;k<70;k++)
                Assert.IsTrue(sim.Step(k,new TransferPilot.Sample{Support=2},encoders));
            Assert.AreEqual(69,sim.Release);
            sim.Stop();Assert.IsFalse(sim.Step(70,default,encoders));
            Assert.Zero(sim.Limit);Assert.Zero(sim.Trim);Assert.Zero(sim.Lift);
        }
        [TestCase(5)]
        [TestCase(7)]
        [TestCase(9)]
        public void MeshMatchesControllerResolution(int size){
            var solver=new FoldDynamics(4,size);
            var mesh=new Mesh();
            try{
                var points=new Vector3[size*size];
                solver.Step(0,true,true,2);
                for(int i=0;i<points.Length;i++){
                    var p=solver.Points[i];
                    points[i]=new Vector3((float)p.X,(float)p.Y,(float)p.Z);
                }
                Surface.UpdateMesh(mesh,points,size);
                Assert.AreEqual(6*(size-1)*(size-1),mesh.triangles.Length);
                Assert.AreEqual(points.Length,mesh.vertexCount);
            }finally{Object.DestroyImmediate(mesh);}
        }
        [TestCase(false,-1)]
        [TestCase(true,1)]
        public void PilotNeedsContactAndHasBoundedRecovery(bool driver,int sign)
        {
            var servo=new ToolPilot(driver,ToolPilot.Aid.Bounded,sign,1,.018,.07,-26,2,3,.0002);
            for(int i=0;i<180;i++)servo.Step(contact:false);
            Assert.IsFalse(servo.Passed);Assert.AreEqual(3,servo.Retries);
            Assert.AreEqual("retry_limit",servo.Reason);
            Assert.Zero(servo.Gauge.Feed);Assert.Zero(servo.Move.Length);
            Assert.LessOrEqual(servo.Cost,.02400001);
        }
        [Test] public void ApertureRequiresACutAndContinuousSupport()
        {
            var c=new ButtonCloth();
            c.Step(false,true,true,.004);
            Assert.Zero(c.Steps);
            for(int i=0;i<48;i++)c.Step(true,true,true,.004);
            c.Step(true,false,true,.004);
            c.Step(true,true,true,.004);
            Assert.IsFalse(c.Passed);
            Assert.AreEqual("support_lost",c.Reason);
        }
        [Test] public void ContactsReleaseAndLatch()
        {
            var body=new ContactBody(reserve:true);
            var points=new DPoint[26];
            body.Pads(points,body.Position,0);
            for(int i=0;i<10;i++)body.Tick(points);
            Assert.AreEqual("R",body.Owner);
            body.Tick(points,intent:false);
            Assert.AreEqual("release",body.Phase);
            body.Stop();body.Tick(points);
            Assert.AreEqual(11,body.Steps);
            Assert.AreEqual(0,body.Count);
        }
        [TestCase(30)] [TestCase(72)] [TestCase(90)] [TestCase(120)]
        public void RenderClockCannotRestart(int fps)
        {
            var c=new LabClock();int calls=0;
            for(int i=0;i<3*fps;i++)c.Pump(1.0/fps,()=>{if(++calls==185)c.Stop();});
            Assert.AreEqual(185,calls);
            c.Pump(.01,()=>calls++);
            Assert.AreEqual(185,calls);
            Assert.AreNotEqual(c.Session,new LabClock().Session);
        }
        [TestCase(CoupledReach.Policy.Trim)] [TestCase(CoupledReach.Policy.Settle)] [TestCase(CoupledReach.Policy.Fast)]
        public void ShoulderElbowHandoff(CoupledReach.Policy policy)
        {
            var reach=new CoupledReach(policy);
            var key=new KeySequence(reach);
            for(int i=0;i<1401&&!key.End;i++)
                key.Tick(key.Stage!="reach"&&key.Stage!="open",true,true,true,true,false);
            Assert.AreEqual("done",key.Stage,key.Reason);
            Assert.LessOrEqual(reach.ErrorMm,35);
            Assert.That(reach.Positive,Is.GreaterThan(0).And.LessThanOrEqualTo(10));
            Assert.IsTrue(reach.Stopped && reach.ShoulderAid==0 && reach.ElbowAid==0 && !key.Body.Held);
        }
        [Test] public void ButtonMustClearTheRim()
        {
            var eye=new Eyelet();
            for(int k=0;k<55;k++)eye.Tick(true,true,true,0);
            Assert.IsTrue(eye.AtPlane && !eye.Crossed);
            eye.Tick(true,false,true,0);
            Assert.IsTrue(eye.Blocked && !eye.Crossed);
        }
        [Test] public void KeyContinuityAndCancellation()
        {
            var q=new KeySequence();var key=q.Body;
            for(int k=0;k<1401&&!q.End;k++){
                q.Tick(q.Stage!="reach"&&q.Stage!="open",true,true,true,true,false);
                Assert.AreSame(key,q.Body);
            }
            Assert.AreEqual("done",q.Stage);
            Assert.IsFalse(q.Body.Held);
            q=new KeySequence();q.Tick(false,true,true,true,true,false,true);
            q.Tick(true,true,true,true,true,false);
            Assert.AreEqual(0,q.Body.Count);
        }
        [Test] public void ShortPulseAndMissingReplayAreNotCommands()
        {
            var weights=new double[7][];
            var scale=new double[24];
            for(int j=0;j<7;j++)weights[j]=new double[25];
            for(int j=0;j<24;j++)scale[j]=1;
            weights[1][24]=4;
            var f=new Causal(new double[24],scale,weights,new[]{.32,.27,1,.54});
            for(int n=0;n<=450;n++){
                var row=new double[9];
                row[0]=n;
                for(int j=1;j<9;j++)row[j]=System.Math.Sin(n+j);
                f.Feed(row);
                if(n==250)Assert.IsFalse(f.ConfirmedFist);
            }
            Assert.IsTrue(f.ConfirmedFist);
            Assert.IsFalse(f.Current(471));
            Assert.IsFalse(f.ConfirmedFist);
            Assert.IsTrue(f.Stopped);
        }
        [Test]
        public void ReusedInputKeepsIndependentSamplesWithoutSteadyStateClones()
        {
            var scale = new double[24];
            for(int j=0;j<24;j++)scale[j]=1;
            var weights = new double[7][];
            for(int j=0;j<7;j++)weights[j]=new double[25];
            weights[1][24]=4;
            var f = new Causal(new double[24],scale,weights,new[]{.32,.27,1,.54});
            var row = new double[9];
            void Feed(int n)
            {
                row[0]=n;
                for(int j=1;j<=8;j++)row[j]=(n%2==0?1:-1)*j;
                f.Feed(row);
            }
            for(int i=0;i<=500;i++)Feed(i);
            using var records=Unity.Profiling.ProfilerRecorder.StartNew(
                Unity.Profiling.ProfilerCategory.Memory,"GC.Alloc",4096,
                Unity.Profiling.ProfilerRecorderOptions.CollectOnlyOnCurrentThread |
                Unity.Profiling.ProfilerRecorderOptions.StartImmediately);
            int initial=records.Count;
            var check=new byte[65536];
            int before=records.Count;
            for(int i=501;i<=2500;i++)Feed(i);
            int after=records.Count;
            System.GC.KeepAlive(check);
            Debug.Log($"EMG input n=2000 allocEvents={after-before} calibration={before-initial}");
            Assert.True(f.ConfirmedFist);
            for(int j=0;j<8;j++){
                Assert.AreEqual(j+1,f.Features[j],1e-9);
                Assert.AreEqual(j+1,f.Features[j+8],1e-9);
                Assert.AreEqual(398*(j+1),f.Features[j+16],1e-9);
            }
            Assert.Greater(before,initial);
            Assert.AreEqual(before,after);
        }

        [Test]
        public void SyntheticRmsMatchesTheOriginalWindowAndRejectsAFault()
        {
            var window = new EmgWindow();
            var sample = new double[8];
            var ring = new double[200,8];
            var timer = new System.Diagnostics.Stopwatch();
            int frames = 0;
            for (int ms=0;ms<100000;ms++)
            {
                for(int c=0;c<8;c++)
                    ring[ms%200,c]=sample[c]=System.Math.Sin((.22+.015*c)*ms)*(ms%2000<1000?.00011:.000014);
                timer.Start();
                bool valid=window.Feed(ms,sample);
                timer.Stop();
                Assert.True(valid);
                if(ms<199 || ms%50!=49) continue;
                frames++;
                for(int c=0;c<8;c++)
                {
                    double mean=0,sum=0;
                    for(int i=0;i<200;i++) mean+=ring[i,c]/200;
                    for(int i=0;i<200;i++){double d=ring[i,c]-mean;sum+=d*d;}
                    Assert.AreEqual(System.Math.Sqrt(sum/200),window.Rms[c]);
                }
            }
            Debug.Log($"EMG windows={frames} ms={timer.Elapsed.TotalMilliseconds:F4}");
            sample[7]=double.NaN;
            Assert.False(window.Feed(100000,sample));
            CollectionAssert.AreEqual(new double[8],window.Rms);
            Assert.True(window.Output.Stopped);
        }

        [Test] public void MissingTimeIsTerminal()
        {
            var grip=new EmgWindow();
            Assert.IsTrue(grip.Feed(0,new double[8]));
            Assert.IsFalse(grip.Feed(2,new double[8]));
            Assert.IsFalse(grip.Feed(3,new double[8]));
        }
        [Test] public void HandleOnly()
        {
            var d=new Hinge();
            for(int i=0;i<40;i++)d.Move(true,false,true,10,.05f);
            Assert.IsFalse(d.Unlocked);
            for(int i=0;i<15;i++)d.Move(true,true,true,10,.05f);
            Assert.Greater(d.Angle,45);
        }
        [Test] public void GridMeshAndUnload()
        {
            var pad=new Compression();
            pad.Step(.02,.0002,true);
            Assert.Less(pad.Y[12],.041);
            var mesh=new Mesh();
            try
            {
                var p=new Vector3[25];
                for(int i=0;i<25;i++)p[i]=new Vector3(i/5,(float)pad.Y[i],i%5);
                Surface.UpdateMesh(mesh,p,5);
                Assert.AreEqual(96,mesh.triangles.Length);
                for(int i=0;i<100;i++)pad.Step(0,.0002,true);
                Assert.AreEqual(.06,pad.Y[12],.004);
            }
            finally { Object.DestroyImmediate(mesh); }
        }
        [Test] public void SoftObjectsResetAfterLoss()
        {
            foreach(Sheet.Kind kind in System.Enum.GetValues(typeof(Sheet.Kind)))
            {
                var s=new Sheet(kind);
                Assert.IsTrue(s.Step(0,true,1));
                Assert.IsFalse(s.Step(0,true,1,false));
                Assert.IsFalse(s.Held);
                Assert.IsFalse(s.Step(0,true,1));
                s=new Sheet(kind);
                for(int i=0;i<85;i++)Assert.IsTrue(s.Step(Mathf.Min(i/48f,1),i<52,1));
                Assert.IsFalse(s.Held);
                if(kind==Sheet.Kind.Page)Assert.Less(s.Points[12].X,-.06f);
                if(kind==Sheet.Kind.Rope)Assert.LessOrEqual(s.LengthError(),.10f);
            }
        }
        [Test] public void LostThumb()
        {
            var r=new Roll(20);r.Step(0,0,false,.01f);r.Step(.1f,0,true,.01f);
            Assert.AreEqual(20,r.PalmDegrees);
            Assert.IsTrue(r.Dropped);
        }
        [Test] public void ReachKeepsLengths()
        {
            Assert.IsFalse(Arm.Solve(Vector3.zero,Vector3.right,Vector3.down,.30f,.26f,out var e,out var w));
            Assert.AreEqual(.30,e.magnitude,1e-5);
            Assert.AreEqual(.26,(e-w).magnitude,1e-5);
        }
        [Test] public void AxisLimitRejectsTheProposedStepBeforeCredit()
        {
            var arm=new CoupledReach(CoupledReach.Policy.Trim,offset:.010,tilt:8);
            for(int i=0;i<300 && !arm.Stopped;i++)
            {
                int before=arm.Samples;
                double q=arm.Elbow, work=arm.Positive, negative=arm.Negative;
                arm.Step();
                if(!arm.Stopped)continue;
                Assert.AreEqual("axis at cuff",arm.Reason);
                Assert.Greater(before,0);
                Assert.AreEqual(before,arm.Samples);
                Assert.AreEqual(q,arm.Elbow);
                Assert.AreEqual(work,arm.Positive);
                Assert.AreEqual(negative,arm.Negative);
                Assert.LessOrEqual(arm.AxisMm,15);
                Assert.Zero(arm.ElbowAid);
            }
            Assert.True(arm.Stopped);
        }

        [TestCase(VirtualElbow.Mode.None,1)]
        [TestCase(VirtualElbow.Mode.Need,0)]
        [TestCase(VirtualElbow.Mode.Fixed,-1)]
        public void ElbowDoesNotCarryOpposingAid(VirtualElbow.Mode mode,double user)
        {
            var arm=new VirtualElbow();
            for(int i=0;i<6;i++)arm.Step(1.2,1,VirtualElbow.Mode.Need,true);
            Assert.Greater(arm.Aid,0);
            arm.Step(1.2,user,mode,true);
            Assert.LessOrEqual(arm.Aid,0);
            Assert.False(arm.Stopped);
        }

        [Test] public void InvalidElbowPolicyStopsWithoutWork()
        {
            var arm=new VirtualElbow();
            arm.Step(1.2,1,(VirtualElbow.Mode)99,true);
            Assert.True(arm.Stopped);
            Assert.Zero(arm.Positive);
            Assert.Zero(arm.Negative);
            Assert.Zero(arm.Aid);
        }

        [Test] public void MisalignmentIsTerminal()
        {
            var p=new VirtualElbow();
            p.Step(1,2,VirtualElbow.Mode.Fixed,true,.1);
            p.Step(1,2,VirtualElbow.Mode.Fixed,true);
            Assert.IsTrue(p.Stopped);
            Assert.AreEqual(0,p.Aid);
        }
    }
}
