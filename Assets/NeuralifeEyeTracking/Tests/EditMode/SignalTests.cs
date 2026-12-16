using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.EyeTracking.Tests
{
    public class SignalTests
    {
        static GazeFrame Frame(double t, float yaw=0, float head=0, bool ok=true,
            GazeSource source=GazeSource.SimulatedMouse) =>
            new GazeFrame(t,source,new Ray(Vector3.zero,Quaternion.Euler(0,yaw,0)*Vector3.forward),
                new Pose(Vector3.zero,Quaternion.Euler(0,head,0)),ok,true,"test");

        [Test]
        public void FirstFingerLocksPredictionUntilLastExitAcrossBothHands()
        {
            var history=new GazeIntentPredictor();
            var episodes=new GazeContactEpisodes();
            for(int i=50;i<100;i++) history.Observe(Frame(i*.01),"405",Vector3.forward,true,null,default);
            var first=episodes.Observe("Left","404",1,"Down",1,history,out var opened);
            Assert.True(opened);
            Assert.AreEqual("405",first.Prediction.Target);
            history.Clear();
            var right=episodes.Observe("Right","404",1,"Down",1.01,history,out opened);
            Assert.True(opened);
            Assert.AreNotEqual(first.Id,right.Id);
            Assert.IsNull(right.Prediction.Target);
            for(int i=102;i<140;i++) history.Observe(Frame(i*.01),"404",Vector3.forward,true,null,default);
            Assert.AreEqual("404",history.Before(1.4).Target);
            Assert.AreSame(first,episodes.Observe("Left","404",0,"Down",1.4,history,out opened));
            Assert.False(opened);
            episodes.Observe("Right","404",0,"Down",1.4,history,out _);
            episodes.Observe("Left","404",1,"Up",1.41,history,out _);
            Assert.AreEqual(1,first.Remaining);
            var held=episodes.FirstHold("Left","404");
            Assert.AreEqual("405",held.Prediction.Target);
            Assert.AreEqual(.45,1.45-held.Start,1e-7);
            Assert.IsNull(episodes.FirstHold("Right","404").Prediction.Target);
            Assert.IsNull(episodes.FirstHold("Left","404"));
            episodes.Observe("Left","404",0,"Cancel",1.46,history,out _);
            var next=episodes.Observe("Left","404",2,"Down",1.47,history,out opened);
            Assert.True(opened);
            Assert.AreNotEqual(first.Id,next.Id);
            Assert.AreEqual("404",next.Prediction.Target);
            episodes.Clear();
            Assert.IsNull(episodes.FirstHold("Left","404"));
            episodes.Observe("Left","404",0,"Held",1.48,history,out opened);
            Assert.False(opened);
            episodes.Observe("Left","404",1,"Down",1.49,history,out opened);
            Assert.False(opened);
            Assert.False(episodes.FirstHold("Left","404").HasStart);
        }

        [Test]
        public void CompareIdenticalSyntheticSamples()
        {
            var board = new GameObject("Synthetic plane");
            board.transform.position = Vector3.forward * 1.8f;
            try
            {
                var report = new System.Text.StringBuilder("source,path,filter,valid,step_rms_deg,lag_s,wrong_first,confirmed,trials\n");
                foreach (string path in new[]{"Static","Horizontal","Circle"})
                foreach (Smoothing mode in System.Enum.GetValues(typeof(Smoothing)))
                {
                    var filter = new GazeFilter{mode=mode};
                    var metric = new GazeMeasurement();
                    var selection = new GazeSelection();
                    int wrong=0, confirmed=0;
                    bool done=false;
                    // Five independent choices. Bias, periodic jitter and identical loss on all filters.
                    for (int i=0;i<600;i++)
                    {
                        if (i%120==0) { selection.Reset(); done=false; }
                        double t=i*.01;
                        Vector3 Goal(float time) => new Vector3(path=="Static"?0:.32f*Mathf.Sin(3*time),
                            path=="Circle"?.32f*Mathf.Cos(3*time):0,1.8f);
                        bool ok = i%120<106;
                        Vector3 seen=Goal((float)t-.08f);
                        float bias=i/120==3?1.7f:.35f;
                        var raw = new Ray(Vector3.zero, Quaternion.Euler(0,bias+(i%2==0?.38f:-.38f),0)*seen);
                        var frame = new GazeFrame(t,GazeSource.SimulatedMouse,raw,Pose.identity,ok,false,"Synthetic");
                        var ray = filter.Apply(frame);
                        var output = new GazeFrame(t,frame.Source,ray,Pose.identity,ok,false,"Synthetic");
                        var goal = Goal((float)t);
                        metric.Observe(output,goal,board.transform,path!="Static",out _,out _);
                        // A neighbour is 2.4 degrees to the right of the expected target.
                        var hit = Vector3.Angle(ray.direction,goal) <= Vector3.Angle(ray.direction,
                            Quaternion.Euler(0,2.4f,0)*goal)?"A":"B";
                        if (!done && selection.Step(output,hit,ConfirmMode.Dwell,.3f,false))
                        {
                            done = true;
                            confirmed++;
                            if (hit!="A") wrong++;
                        }
                    }
                    Assert.AreEqual(530,metric.Valid);
                    var lag = metric.LagSeconds();
                    if (path!="Static") Assert.IsTrue(lag.HasValue);
                    if (mode==Smoothing.Raw && path=="Horizontal") Assert.AreEqual(.08,lag.Value,.02);
                    report.AppendLine($"Synthetic,{path},{mode},{metric.Valid},{GazeLog.Number(metric.RmsStep)},"+
                        $"{GazeLog.Number(lag??double.NaN)},{wrong},{confirmed},5");
                }
                Directory.CreateDirectory("BuildOutput/EyeLab");
                File.WriteAllText("BuildOutput/EyeLab/filter-comparison.csv",report.ToString());
            }
            finally { Object.DestroyImmediate(board); }
        }

        [TestCase(Smoothing.MovingAverage)]
        [TestCase(Smoothing.EMA)]
        [TestCase(Smoothing.OneEuro)]
        [TestCase(Smoothing.Kalman)]
        public void AttenuatesJitterResetsWithoutMixingSources(Smoothing mode)
        {
            var filter=new GazeFilter {mode=mode};
            Ray y=default;
            for(int i=0;i<50;i++) y=filter.Apply(Frame(i*.01,i%2==0?.5f:-.5f));
            Assert.Less(FixationDetector.Angle(Vector3.forward,y.direction),.2);
            for(int i=50;i<70;i++) y=filter.Apply(Frame(i*.01,20));
            Assert.Less(FixationDetector.Angle(Frame(.7,20).Ray.direction,y.direction),.75);
            filter.Apply(Frame(.7,0,0,false));
            Assert.AreEqual(Vector3.forward,filter.Apply(Frame(.71)).direction);
            var newInput=Frame(.72,8,0,true,GazeSource.HeadDirection);
            Assert.Less(FixationDetector.Angle(newInput.Ray.direction,filter.Apply(newInput).direction),1e-4);
        }

        [Test]
        public void WorldAndHeadRelativeMotionAndCandidateAreDifferent()
        {
            var d=new FixationDetector();
            for(int i=0;i<=10;i++) d.Push(Frame(i*.01));
            Assert.True(d.Ivt && d.Idt);
            d.Push(Frame(.11,2,2));
            Assert.That(d.WorldSpeed,Is.EqualTo(200).Within(.01));
            Assert.Less(d.RelativeSpeed,.01);
            Assert.False(d.Ivt || d.Idt);
            d.Push(Frame(.12,4,4));
            d.Push(Frame(.13,4,4));
            Assert.True(d.SaccadeCandidateEnded);
            Assert.That(d.SaccadeDegrees,Is.EqualTo(4).Within(.001));
            d.Push(Frame(.14,4,4,false));
            Assert.True(d.Lost); Assert.False(d.Idt);
            d.Push(Frame(.2,4,4));
            Assert.True(d.Recovered);
            Assert.That(d.RecoverySeconds,Is.EqualTo(.06).Within(1e-6));
            d.Push(Frame(.6,4,4));
            Assert.True(d.Gap); Assert.False(d.Ivt);
            d.Push(Frame(.61,6,4));
            Assert.That(d.RelativeSpeed,Is.EqualTo(200).Within(.01));
        }

        [Test]
        public void QuietMovementCanPassVelocityButFailDispersion()
        {
            var d=new FixationDetector();
            for(int i=0;i<=10;i++) d.Push(Frame(.01*i,i*.2f));
            Assert.True(d.Ivt); Assert.False(d.Idt);
        }

        [Test]
        public void LockIsNotASelectionOrAnEyeMovement()
        {
            var proc=new GazeProcessing();
            var ui=new GazeSelection();
            int count=0;
            for(int i=0;i<=90;i++)
            {
                var f=Frame(i*.01); proc.Process(f); proc.Resolve(f,"cup");
                if(ui.Step(f,"cup",ConfirmMode.Dwell,.8f,false)) count++;
                if(i==52) {Assert.AreEqual("cup",proc.LockedTarget); Assert.AreEqual(0,count);}
            }
            Assert.AreEqual(1,count);
            var lost=Frame(.91,0,0,false); proc.Process(lost); proc.Resolve(lost,null);
            Assert.IsNull(proc.LockedTarget);
        }

        [Test]
        public void HeatmapAndCsvPreserveUnfilteredSpaceAndExcludeMissingTime()
        {
            var heat=new GazeHeatmap();
            heat.Push(1,Vector3.zero); heat.Push(1.05,Vector3.right); heat.Push(1.06,null);
            heat.Push(2,Vector3.right); heat.Push(2.1,Vector3.right); heat.Push(3,Vector3.right);
            Assert.That(heat.Seconds,Is.EqualTo(.15).Within(1e-6));
            Assert.AreEqual(2,heat.Count);
            var proc=new GazeProcessing();
            var f=Frame(3); proc.Process(f); proc.RawTarget="X"; proc.Resolve(f,"Y");
            string path;
            using(var log=new GazeLog("Signal",Application.temporaryCachePath))
            {
                path=log.FilePath;
                log.Write(f,"T","sample","Y",processing:proc);
                heat.Export(log,f,"T");
            }
            var rows=File.ReadAllLines(path);
            Assert.AreEqual(4,rows.Length);
            foreach(string row in rows) Assert.AreEqual(rows[0].Split(',').Length,row.Split(',').Length);
            Assert.AreEqual("\"X\"",rows[1].Split(',')[40]);
        }

        [Test]
        public void NearPinchRequiresHandRawGazeLockAndThreeDimensionalReach()
        {
            string Try(bool l,bool r,Vector3? p,string raw="A",string locked="A") =>
                NearPinchGate.Check("A",locked,raw,Vector3.zero,true,l,r,p);
            Assert.AreEqual("aligned",Try(true,false,Vector3.forward*.03f));
            Assert.AreEqual("other_hand",Try(false,true,Vector3.zero));
            Assert.AreEqual("ambiguous",Try(true,true,Vector3.zero));
            Assert.AreEqual("missing_pose",Try(true,false,null));
            Assert.AreEqual("look_first",Try(true,false,Vector3.zero,"B"));
            Assert.AreEqual("look_first",Try(true,false,Vector3.zero,"A",null));
            Assert.AreEqual("out_of_range",Try(true,false,Vector3.forward*.04f));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ProfileCannotCherryPickGoodSamples(bool largeErrors)
        {
            var p = new GazeProfile();
            for(int i=0;i<900;i++)
            {
                bool good = i%100 < 10;
                p.Observe(Frame(i*.02,ok:largeErrors || good),i/100,good ? .5 : 12);
            }
            Assert.False(p.Freeze(),"Ten good frames must not hide 90 inaccurate or untracked frames.");
            Assert.AreEqual(largeErrors ? "median_error" : "tracking_coverage",p.Rejection);
            Assert.AreEqual(largeErrors ? 12 : .5,p.MedianError);
            Assert.AreEqual(largeErrors
                ? "profile_frames=100;tracked=100;independent=100;scored=100;excluded=90;fit=10"
                : "profile_frames=100;tracked=10;independent=10;scored=10;excluded=0;fit=10",p.RegionDescription(8));
        }

        [Test]
        public void ProfileChecksEachRegionAndDoesNotDoubleCountFreshInput()
        {
            var p=new GazeProfile();
            for(int i=0;i<180;i++)
                p.Observe(new GazeFrame(i*.01,GazeSource.OpenXREye,new Ray(Vector3.zero,Vector3.forward),
                    Pose.identity,true,true,"synthetic",(i/2)*.02),i/20,i%2==0 ? .5 : 12);
            Assert.True(p.Freeze());
            Assert.AreEqual(.5,p.MedianError);
            StringAssert.Contains("tracked=20;independent=10;scored=10;excluded=0;fit=10",p.RegionDescription(0));
            p=new GazeProfile();
            for(int i=0;i<180;i++) p.Observe(Frame(i*.02),i/20,i<5 ? 12 : .5);
            Assert.False(p.Freeze());
            Assert.AreEqual("outlier_fraction",p.Rejection);
            p=new GazeProfile();
            for(int i=0;i<180;i++) p.Observe(Frame(i*.02),i/20,i<5 ? double.NaN : .5);
            Assert.False(p.Freeze());
            Assert.AreEqual("scoring_coverage",p.Rejection);
        }

        [Test]
        public void ProfileRequiresEveryRegionAndDistinctEyeSamples()
        {
            var p=new GazeProfile();
            for(int i=0;i<90;i++) p.Observe(Frame(i*.02),i/10,.8);
            Assert.True(p.Freeze()); Assert.AreEqual(20,p.Speed);
            p=new GazeProfile();
            for(int i=0;i<90;i++) p.Observe(Frame(i*.02),i%8,.5);
            Assert.False(p.Freeze());
            p=new GazeProfile();
            for(int i=0;i<90;i++) p.Observe(new GazeFrame(i*.02,GazeSource.OpenXREye,
                new Ray(Vector3.zero,Vector3.forward),Pose.identity,true,true,"synthetic",1),i/10,.1);
            Assert.False(p.Freeze());
        }

        [Test]
        public void PredictionDoesNotUseContactOrFutureTargets()
        {
            var p=new GazeIntentPredictor();
            for(int i=0;i<50;i++) p.Observe(Frame(i*.01),"A",Vector3.forward,true,null,default);
            p.Observe(Frame(.50),"B",Vector3.forward,true,null,default);
            Assert.AreEqual("A",p.Before(.51).Target);
            Assert.IsNull(p.Current.Target);
            p.Observe(Frame(.52,0,0,false),null,null,false,null,default);
            Assert.IsNull(p.Before(.53).Target);
            for(int i=60;i<120;i++) p.Observe(Frame(i*.01),"B",Vector3.forward,false,Vector3.forward*.9f,Vector3.forward);
            Assert.IsNull(p.Current.Target);
        }

        [Test]
        public void LiftRequiresCorrectObjectClearanceAndContinuousOwner()
        {
            var t=new GazeLiftTrial();
            t.Arm("A",0);
            Assert.True(t.Step(.01,"B","Left",.1f)); Assert.AreEqual("wrong_object",t.Outcome);
            t.Arm("A",1);
            Assert.False(t.Step(1.1,"A","Left",0));
            Assert.True(t.Step(1.2,null,null,0)); Assert.AreEqual("released_early",t.Outcome);
            t.Arm("A",2);
            Assert.False(t.Step(2.1,"A","Left",.02f));
            Assert.False(t.Step(2.5,"A","Left",.02f));
            Assert.False(t.Step(2.6,"A","Right",.02f));
            Assert.False(t.Step(2.7,"A","Right",.02f));
            Assert.False(t.Step(2.8,"A","Right",.02f));
            Assert.True(t.Step(2.9,"A","Right",.02f));
            t.Arm("A",3); Assert.True(t.Step(48,null,null,0));
            Assert.AreEqual(4,t.Attempts); Assert.AreEqual(1,t.Successes);
        }

        [Test]
        public void AttemptUsesPriorSustainedHitAndSeparatesTouchFromBinding()
        {
            var t=new GazeLiftTrial();
            t.Arm("A",0,51);
            Assert.False(t.Look(51,true,"A"));
            Assert.True(t.Look(51.1,true,"A"));
            t.Contact("B");
            Assert.True(t.ObserveBody(.2,"B","Left",0,false,51.12,true));
            Assert.AreEqual("wrong_object",t.Result);
            Assert.AreEqual("mismatch",t.Comparison);
            Assert.AreEqual("A",t.Prior);
            Assert.AreEqual("B",t.HeldId);
            t.Arm("A",1);
            t.ObserveBody(46,null,null,0,false,46,true);
            Assert.AreEqual("no_contact",t.Result);
            Assert.AreEqual("unscored",t.Comparison);
            t.Arm("A",50);
            t.Contact("A");
            t.ObserveBody(95,null,null,0,false,95,true);
            Assert.AreEqual("contact_only",t.Result);
            Assert.IsNull(t.HeldId);
        }

        [Test]
        public void AttemptCannotTurnALostGazeOrAFallingObjectIntoSuccess()
        {
            var t=new GazeLiftTrial();
            t.Arm("A",0);
            t.Look(0,true,"A"); t.Look(.1,true,"A");
            t.Look(.11,false,null); t.Look(.12,true,"A");
            for(int i=0;i<4;i++) t.ObserveBody(.13+i*.1,"A","Right",.04f,false,.13+i*.1,true);
            Assert.AreEqual("unscored",t.Comparison);
            Assert.True(t.GazeMissing);
            Assert.AreEqual("lifted",t.Outcome);
            Assert.True(t.Observing);
            t.ObserveBody(.45,null,null,.04f,false,.45,true);
            Assert.AreEqual("dropped",t.Result);
            t.ObserveBody(1,null,null,0,true,1,true);
            Assert.AreEqual("dropped",t.Result);
            t.Arm("B",2);
            t.ObserveBody(2.02,"B","Left",float.NaN,false,2.02,true);
            Assert.AreEqual("missing",t.Result);
            Assert.AreEqual("unscored",t.Comparison);
        }

        [Test]
        public void AttemptRequiresContinuousStableReturnAndRetainsHeldIdentity()
        {
            var t=new GazeLiftTrial();
            t.Arm("A",0);
            t.Look(0,true,"A"); t.Look(.1,true,"A");
            for(int i=0;i<4;i++) t.ObserveBody(.12+i*.1,"A","Left",.02f,false,.12+i*.1,true);
            Assert.AreEqual("match",t.Comparison);
            t.ObserveBody(.5,null,null,0,true,.5,true);
            t.ObserveBody(.6,null,null,0,false,.6,true);
            t.ObserveBody(.7,null,null,0,true,.7,true);
            t.ObserveBody(.8,null,null,0,true,.8,true);
            t.ObserveBody(.9,null,null,0,true,.9,true);
            Assert.True(t.Observing);
            t.ObserveBody(1,null,null,0,true,1,true);
            Assert.AreEqual("placed",t.Result);
            Assert.AreEqual("A",t.HeldId);
            Assert.AreEqual("Left",t.HeldBy);
            Assert.That(t.StableSeconds,Is.EqualTo(.3).Within(1e-6));
        }

        [Test]
        public void EyeInHeadDiagnosticExcludesCameraAndHeadOnlyChannels()
        {
            var plane=new GameObject();
            try
            {
                foreach(GazeSource s in System.Enum.GetValues(typeof(GazeSource)))
                {
                    var m=new GazeMeasurement();
                    m.Observe(Frame(0,0,0,true,s),Vector3.forward,plane.transform,false,out _,out _);
                    m.Observe(Frame(.1,14,1,true,s),Vector3.forward,plane.transform,false,out _,out _);
                    if(s==GazeSource.OpenXREye)
                    {
                        Assert.That(m.HeadMotion,Is.EqualTo(1).Within(.01));
                        Assert.That(m.EyeInHeadMotion,Is.EqualTo(13).Within(.01));
                    }
                    else Assert.True(double.IsNaN(m.EyeInHeadMotion));
                }
            }
            finally { Object.DestroyImmediate(plane); }
        }

        [Test]
        public void SpatialDeviationUsesRecentRawSameObjectOnly()
        {
            var m=new HandEyeMetrics(0);
            m.Observe(0,true,"L",Vector3.zero);
            m.Observe(.11,true,"L",Vector3.zero);
            Assert.That(m.ContactError("L",Vector3.right*.012f,.12),Is.EqualTo(.012).Within(1e-6));
            Assert.True(double.IsNaN(m.ContactError("L",Vector3.zero,.31)));
            Assert.True(double.IsNaN(m.ContactError("R",Vector3.zero,.12)));
            m.Observe(.15,true,"R"); m.Observe(.26,true,"R");
            Assert.AreEqual(1,m.Switches);
            m.Observe(.28,false,null);
            Assert.True(double.IsNaN(m.ContactError("L",Vector3.zero,.29)));
            m.Wrist("L",Vector3.zero,0); m.Wrist("L",Vector3.right*.02f,.1);
            m.Wrist("L",Vector3.right*.0205f,.12); m.Wrist("L",Vector3.zero,.2);
            Assert.AreEqual(1,m.Corrections);
        }
    }
}
