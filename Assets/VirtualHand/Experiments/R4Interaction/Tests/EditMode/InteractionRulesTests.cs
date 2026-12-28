using System.Linq;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.R4Interaction.Tests
{
    public class InteractionRulesTests
    {
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NaN)]
        public void MissingPositionInvalidatesMotionAndSettlement(float invalid)
        {
            var state=new Transfer();
            var s=new Observation{Fresh=true,Owner=1,Bound=true,Raised=true};
            state.Step(s,2,_=>{});
            s.X=invalid;
            state.Step(s,2,_=>{});
            Assert.False(state.Carried);
            Assert.Zero(state.Owner);
            Assert.AreEqual("tracking",state.LossReason);
            s=new Observation{Fresh=true,Supported=true,Still=true,Inside=true,IntendedRelease=true};
            state.Step(s,2,_=>{});
            state.Step(s,2,_=>{});
            Assert.False(state.Scored);
        }

        [Test]
        public void LossAfterSettlementPreservesOnlyHistoricalCredit()
        {
            var state=new Transfer();
            var s=new Observation{Fresh=true,Owner=1,Bound=true,Raised=true};
            state.Step(s,2,_=>{});
            s.X=.1f;
            state.Step(s,2,_=>{});
            s=new Observation{X=.1f,Fresh=true,Supported=true,Still=true,Inside=true,IntendedRelease=true};
            state.Step(s,2,_=>{});
            state.Step(s,2,_=>{});
            Assert.True(state.Settled && state.Scored);
            s.Fresh=false;
            state.Step(s,2,_=>{});
            Assert.False(state.Settled);
            Assert.True(state.Scored);
            Assert.Zero(state.Stable);
        }

        [TestCase(1)]
        [TestCase(2)]
        public void RetainedJointCannotEarnMotionAfterOpen(int side)
        {
            var t=new Transfer();
            var s=new Observation{Fresh=true,Bound=true,Owner=side,Raised=true};
            t.Step(s,2,_=>{});
            s.IntendedRelease=true;
            s.X=.08f;
            t.Step(s,2,_=>{});
            Assert.False(t.Carried);
            Assert.AreEqual(2,t.OpeningSince);
            t.Step(new Observation{Fresh=true,IntendedRelease=true,Inside=true},2,_=>{});
            Assert.AreEqual(2,t.DepartureRequest);
            Assert.False(t.AwaitingRest);
        }

        [TestCase(310)]
        [TestCase(311)]
        public void ClosingOnClampedFruitCannotStealItAfterRelease(int id)
        {
            var gate=new Arbiter();
            var samples=new[]{new Evidence{Id=id,Mask=3,Fresh=true}};
            for(int i=1;i<=8;i++)
                Assert.Zero(gate.Choose(i,samples,0,i<=3?id:0));
            Assert.AreEqual("retry_grip",gate.Reason);
            gate.EndGesture();
            for(int i=9;i<=11;i++)
                Assert.AreEqual(i==11?id:0,gate.Choose(i,samples,0));
        }

        [TestCase(false,1)]
        [TestCase(false,2)]
        [TestCase(true,1)]
        [TestCase(true,2)]
        public void InterruptedDwellRequiresFreshClosure(bool fine,int side)
        {
            var spec=new ToolSpec(fine);
            var clamp=new Clamp();
            var pair=new Pair{Left=310,Right=310,Grip=new HandleGrip(side,5),Pinching=true,Fresh=true,
                HasTipBatch=true,LeftDot=1,RightDot=1,Gap=spec.Min,Distance=spec.Span};
            clamp.Tick(pair,spec);
            clamp.Tick(pair,spec);
            var reserved=pair;
            reserved.Left=0;
            reserved.CheckReservation(310,true,0);
            clamp.Tick(reserved,spec);
            Assert.AreEqual("owned",clamp.Reason);
            for(int i=0;i<4;i++) clamp.Tick(pair,spec);
            Assert.True(clamp.AwaitingOpen);
            Assert.Zero(clamp.Target);
            pair.Pinching=false;
            clamp.Tick(pair,spec);
            Assert.Zero(clamp.Released);
            pair.Pinching=true;
            for(int i=1;i<=3;i++)
            {
                clamp.Tick(pair,spec);
                Assert.AreEqual(i==3?310:0,clamp.Target);
            }
        }

        [Test]
        public void FailedSnapshotKeepsOriginalFrameWhenRetryingAfterRestart()
        {
            string root=Path.Combine(Path.GetTempPath(),"nl-oth-"+System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string blocked=Path.Combine(root,"snapshots");
                File.WriteAllText(blocked,"occupied");
                var queue=new ExportQueue();
                var trace=new Trace("edit",17,"cups","Off",.02,"fixture",1);
                trace.Event(1,"O","touch",1,101,0,true);
                try { queue.SaveSnapshot(trace,1,root); }
                catch(IOException) { }
                catch(System.UnauthorizedAccessException) { }
                Assert.AreEqual(1,queue.SnapshotCount);
                trace.Event(2,"O","push",1,101,0,true);
                trace.ObjectSummary(2,101,0,new Transfer());
                trace.Finish(2,TrialStop.Restart);
                queue.Add(trace);
                Assert.AreEqual(1,queue.TrialCount);
                File.Move(blocked,blocked+".bak");
                queue.Flush(root,null);
                queue.Flush(root,null);
                Assert.Zero(queue.Count);
                string copy=Directory.GetDirectories(blocked).Single();
                string[] rows=File.ReadAllLines(Path.Combine(copy,"events.jsonl"));
                Assert.AreEqual(3,rows.Length);
                Assert.True(rows.Last().Contains("\"step\":1,"));
                Assert.True(rows.Last().Contains("\"status\":\"snapshot\""));
                Assert.True(File.ReadAllText(Path.Combine(root,trace.Id,"events.jsonl")).Contains("\"push\""));
            }
            finally { Directory.Delete(root,true); }
        }

        [Test]
        public void SeparateAirGripsAreLoggedButSteadyHoldsAreNotRepeated()
        {
            var trace=new Trace("edit",17,"cup","Off",.02);
            var gate=new Arbiter();
            var log=new GraspAttempt();
            var none=new[]{new Evidence{Id=101,Fresh=true}};
            for(int tick=1;tick<=5;tick++)
            {
                gate.Choose(tick,none,0);
                log.Observe(trace,tick,1,tick!=1 && tick!=4,101,gate);
            }
            Assert.AreEqual(3,trace.Sequence);
            log.Observe(trace,6,1,true,102,gate);
            Assert.AreEqual(4,trace.Sequence);
        }

        [TestCase(2,17)] [TestCase(6,17)] [TestCase(12,17)]
        [TestCase(2,81)] [TestCase(6,81)] [TestCase(12,81)]
        public void EqualCupsAreRefusedInEitherOrder(int count,int seed)
        {
            var items=Item.Layout(count,seed);
            Assert.AreEqual(items[0].Name,items[1].Name);
            var gate=new Arbiter();
            var all=items.Select(x=>new Evidence{Id=x.Id,Mask=x.Wrap?31:0,Fresh=true}).ToArray();
            for(int i=1;i<=4;i++) Assert.Zero(gate.Choose(i,i%2==1?all:all.Reverse().ToArray(),0));
            Assert.AreEqual("ambiguous",gate.Reason);
        }

        [TestCase(true)] [TestCase(false)]
        public void ConflictingCupObservationsRestartDwell(bool reverse)
        {
            var valid=new Evidence{Id=101,Mask=31,Fresh=true};
            var blocked=valid;
            blocked.Blocked=true;
            var gate=new Arbiter();
            var clean=new[]{valid};
            Assert.Zero(gate.Choose(1,clean,0));
            Assert.Zero(gate.Choose(2,clean,0));
            Assert.Zero(gate.Choose(3,reverse?new[]{blocked,valid}:new[]{valid,blocked},0));
            Assert.AreEqual("duplicate_candidate",gate.Reason);
            Assert.Zero(gate.Choose(4,clean,0));
            Assert.Zero(gate.Choose(5,clean,0));
            Assert.AreEqual(101,gate.Choose(6,clean,0));
        }

        [TestCase(true)] [TestCase(false)]
        public void ExchangeRequiresContinuousLiftForPlacement(bool airborne)
        {
            var state=new Transfer();
            var sample=new Observation{Owner=1,Bound=true,Fresh=true,Raised=true};
            state.Step(sample,2,_=>{});
            sample.Z=.06f;
            state.Step(sample,2,_=>{});
            sample.Owner=2;
            sample.Raised=airborne;
            state.Step(sample,2,_=>{});
            Assert.AreEqual(1,state.PreviousSide);
            Assert.AreEqual(2,state.LastSide);
            sample=new Observation{Fresh=true,IntendedRelease=true,Inside=true,Supported=true,Still=true};
            for(int i=0;i<3;i++) state.Step(sample,2,_=>{});
            Assert.AreEqual(airborne,state.Scored);
        }

        [TestCase(1)] [TestCase(2)] [TestCase(3)]
        public void CreditSurvivesRegraspButCurrentRestDoesNot(int owner)
        {
            var transfer=new Transfer();
            int placed=0;
            var hold=new Observation{Owner=owner,ToolSide=2,Fresh=true,Bound=true,Raised=true};
            void Step(Observation value) => transfer.Step(value,2,kind=>{ if(kind=="placed") placed++; });
            for(int i=0;i<2;i++)
            {
                Step(hold);
                Assert.False(transfer.Settled);
                var carry=hold;
                carry.X=.08f;
                carry.Transported=true;
                Step(carry);
                var rest=new Observation{Fresh=true,IntendedRelease=true,Inside=true,Still=true,Supported=true};
                Step(rest);
                Assert.True(transfer.AwaitingRest);
                Step(rest);
                Assert.True(transfer.Settled);
                Assert.AreEqual(1,placed);
            }
            Step(hold);
            Step(new Observation{Fresh=true});
            Assert.True(transfer.Dropped && transfer.Scored && !transfer.Settled);
        }

        [TestCase(true)] [TestCase(false)]
        public void SettlingCountsDistinctConsecutivePhysicsSteps(bool skip)
        {
            var transfer=new Transfer();
            var s=new Observation{FixedStep=1,Owner=1,Bound=true,Raised=true,Fresh=true};
            transfer.Step(s,3,_=>{});
            s.X=.08f; s.FixedStep=2;
            transfer.Step(s,3,_=>{});
            s=new Observation{FixedStep=3,Fresh=true,Inside=true,IntendedRelease=true,Still=true,Supported=true};
            transfer.Step(s,3,_=>{});
            transfer.Step(s,3,_=>{});
            Assert.AreEqual(1,transfer.Stable);
            for(int i=skip?5:4;i<=8;i++)
            {
                s.FixedStep=i;
                transfer.Step(s,3,_=>{});
            }
            Assert.AreEqual(!skip,transfer.Scored);
        }

        [Test]
        public void CupHasOneBodyIncludingHandle()
        {
            var root=new GameObject();
            try
            {
                var cup=DeskProp.Make(Item.Layout(2,17)[0],root.transform,Vector3.zero,null);
                Assert.AreEqual(1,root.GetComponentsInChildren<Rigidbody>().Length);
                Assert.AreEqual(28,cup.Profile.colliders.Length);
                Assert.True(cup.Profile.colliders.All(c=>c.attachedRigidbody==cup.Body));
                Assert.True(cup.Profile.TryValidate(out _,out _));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [TestCase(false)] [TestCase(true)]
        public void SliderHysteresisKeepsClosedPadsTogether(bool fine)
        {
            var jaw=new JawControl();
            var tool=new ToolSpec(fine);
            var grip=new HandleGrip(2,21);
            jaw.Observe(1,grip,true,false);
            jaw.BeginGesture(2);
            Assert.True(jaw.TrySet(2,.961f) && jaw.Pinching);
            Assert.True(jaw.TrySet(2,.95f) && jaw.Pinching);
            Assert.AreEqual(tool.Min,tool.Travel(tool.Min,jaw.Drive,.02f));
            Assert.True(jaw.TrySet(2,.90f));
            Assert.False(jaw.Pinching);
            Assert.True(jaw.TrySet(2,.96f));
            Assert.False(jaw.Pinching);
            Assert.True(jaw.TrySet(2,1f));
            jaw.Observe(2,grip,true,true);
            Assert.Zero(jaw.Drive);
        }

        [TestCase(false)] [TestCase(true)]
        public void PadsMatchPhysicalOpening(bool fine)
        {
            var root=new GameObject();
            try
            {
                var spec=new ToolSpec(fine);
                var jaws=root.AddComponent<JawContacts>();
                jaws.Build(spec);
                foreach(var gap in new[]{spec.Min,spec.Max})
                {
                    jaws.SetGap(gap);
                    Physics.SyncTransforms();
                    var pads=root.GetComponentsInChildren<BoxCollider>()
                        .Where(x=>Mathf.Abs(x.transform.localPosition.x+spec.Reach)<.0001f)
                        .OrderBy(x=>x.bounds.center.z).ToArray();
                    Assert.AreEqual(2,pads.Length);
                    Assert.That(pads[1].bounds.min.z-pads[0].bounds.max.z,Is.EqualTo(gap).Within(.00001f));
                    Assert.True(pads.All(c=>c.GetComponent<Renderer>()));
                }
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void ExpiredOrConsumedTipBatchCannotSupportClosure()
        {
            var clock=new TipBatchClock();
            Assert.True(clock.Note(1,out bool first) && first);
            Assert.True(clock.Note(1,out first) && !first);
            Assert.True(clock.Consume(1.02,.02));
            Assert.False(clock.Note(1,out _));
            Assert.False(clock.Consume(1.02,.02));
            Assert.True(clock.Note(1.02,out _));
            Assert.False(clock.Consume(1.06,.02));
        }

        [TestCase(.00025f,1f)] [TestCase(0f,-1f)]
        public void ProximityAndBackFacesNeverSupplyJawFeedback(float separation,float dot)
        {
            var tip=new TipContact();
            tip.Include(310,separation,dot,1,2,3);
            Assert.False(tip.WorkingFace);
            tip.Include(310,-.0005f,1,2,3,4);
            Assert.True(tip.WorkingFace);
            tip.Include(311,0,1,2,3,4);
            Assert.False(tip.WorkingFace);
        }

        [TestCase(Form.Block)] [TestCase(Form.Eraser)]
        public void DesktopBoxMustFitAtItsSolvedOrientation(Form form)
        {
            var root=new GameObject();
            try
            {
                var target=DeskProp.Make(new Item(103,form,0,0),root.transform,Vector3.zero,null);
                Assert.False(target.InsideDeskZone(new Vector2(.038f,0)));
                Assert.True(target.InsideDeskZone(new Vector2(.035f,0)));
                target.Body.rotation=Quaternion.Euler(0,45,0);
                Assert.False(target.InsideDeskZone(new Vector2(.035f,0)));
                Assert.True(target.InsideDeskZone(new Vector2(.032f,0)));
                target.Body.rotation=Quaternion.Euler(0,0,45);
                Assert.False(target.InsideDeskZone(new Vector2(.032f,0)));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void RotatingEraserChangesItsProjectedRimClearance()
        {
            var root=new GameObject();
            try
            {
                var target=DeskProp.Make(new Item(310,Form.Eraser,0,0,true),root.transform,Vector3.zero,null);
                var offset=new Vector2(.0529f,0);
                Assert.AreEqual(PlateZone.Lip,target.Footprint(offset));
                target.Body.rotation=Quaternion.Euler(0,90,0);
                Assert.AreEqual(PlateZone.Inside,target.Footprint(offset));
                target.Body.rotation=Quaternion.Euler(0,0,45);
                Assert.AreEqual(PlateZone.Lip,target.Footprint(offset));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [TestCase(false)] [TestCase(true)]
        public void OpeningWithBrokenJointCannotScore(bool fine)
        {
            var clamp=new Clamp();
            var spec=new ToolSpec(fine);
            var p=new Pair{HasTipBatch=true,Grip=new HandleGrip(1,19),Fresh=true,Pinching=true,Gap=spec.Min,
                Distance=spec.Span,Left=310,Right=310,LeftDot=1,RightDot=1};
            for(int i=0;i<3;i++) clamp.Tick(p,spec);
            Assert.AreEqual(310,clamp.Target);
            p.Broken=true;
            p.Pinching=false;
            clamp.Tick(p,spec);
            Assert.Zero(clamp.Target);
            Assert.Zero(clamp.Released);
            Assert.AreEqual("joint_lost",clamp.Reason);
        }

        [Test]
        public void TrackingLossCancelsBothSidesBeforeDelivery()
        {
            var o=new HintObserver(new Trace("edit",81,"test","Fake",.02),FeedbackMode.Fake,.02);
            var s=new PatchSample{Side=1,Id=8,Gap=.0002f};
            Assert.True(o.BeginStep(1,true,true));
            o.Observe(1,s);
            Assert.False(o.BeginStep(2,true,false));
            o.Observe(2,s);
            Assert.IsEmpty(o.Fake.Received);
            Assert.False(o.BeginStep(3,true,true));
        }

        [TestCase(1)] [TestCase(2)]
        public void ToolSliderRequiresOwnerAndNewPressAfterRebind(int side)
        {
            var input=new JawControl();
            input.Observe(1,new HandleGrip(side,30),true,false);
            input.BeginGesture(side);
            Assert.True(input.TrySet(side,1));
            input.BeginGesture(3-side);
            Assert.False(input.TrySet(3-side,0));
            Assert.True(input.Pinching);
            input.BeginGesture(side);
            input.Observe(2,new HandleGrip(side,31),true,false);
            Assert.False(input.TrySet(side,1));
            Assert.Zero(input.Demand);
        }

        [TestCase(0)] [TestCase(5)] [TestCase(7)]
        public void DisplayAndObserverUseTheSameExitThresholds(int zone)
        {
            var log=new Trace("edit",17,"display","Visual",.02);
            var observer=new HintObserver(log,FeedbackMode.Visual,.02);
            var sample=new PatchSample{Id=101,Side=1,Zone=zone,Held=true,Gap=0};
            observer.Observe(1,sample);
            observer.Observe(2,sample);
            sample.Gap=.002f;
            observer.Observe(3,sample);
            Assert.AreEqual(PatchStatus.Stable,observer.Observe(4,sample));
            sample.Slip=.002f;
            Assert.AreEqual(PatchStatus.Sliding,observer.Observe(5,sample));
            sample.Slip=.001f;
            Assert.AreEqual(PatchStatus.Sliding,observer.Observe(6,sample));
            sample.Gap=.003f;
            Assert.AreEqual(PatchStatus.Released,observer.Observe(7,sample));
        }

        [TestCase(1)] [TestCase(2)]
        public void JawContactCannotCrossPhysicalGripChanges(int hand)
        {
            var route=new JawFeedback();
            var state=new Transfer();
            var grip=new HandleGrip(hand,41);
            route.Begin(1,grip,true);
            route.Begin(2,grip,true);
            state.Step(new Observation{Owner=3,Bound=true,Fresh=true,ToolSide=hand},16,_=>{});
            Assert.True(route.Sample(hand,310,301,6,state,310,0,0).Held);
            route.Begin(3,new HandleGrip(3-hand,42),true);
            state.Step(new Observation{Fresh=true},16,_=>{});
            var former=route.Sample(hand,310,301,6,state,310,0,0);
            var next=route.Sample(3-hand,310,301,6,state,310,0,0);
            Assert.True(former.Dropped && !former.Proxy.HasValue);
            Assert.False(next.Dropped || next.Valid);
            route.Begin(4,new HandleGrip(3-hand,43),true);
            Assert.False(route.Sample(3-hand,310,301,6,state,310,0,0).Valid);
        }

        [Test]
        public void NoReceiptReuseAfterMissingContact()
        {
            var o=new HintObserver(new Trace("edit",81,"test","Fake",.02),FeedbackMode.Fake,.02);
            var s=new PatchSample{Side=2,Id=8,Gap=0,Held=true};
            o.Observe(1,s);
            o.Observe(2,s);
            Assert.AreEqual("simulated",o.Receipts[1]);
            s.Gap=null;
            s.Dropped=true;
            o.Observe(3,s);
            Assert.AreEqual("no_data",o.Receipts[1]);
            Assert.AreEqual("silent",o.Receipts[0]);
            Assert.AreEqual(1,o.Fake.Received.Count);
        }

        [Test]
        public void DeepContactAfterMissingSampleWarnsOnceWithoutARequest()
        {
            var trace=new Trace("edit",17,"missing","Fake",.02);
            var observer=new HintObserver(trace,FeedbackMode.Fake,.02);
            var s=new PatchSample{Side=1,Id=101,Zone=5};
            Assert.AreEqual(PatchStatus.NoData,observer.Observe(1,s));
            int before=trace.Sequence;
            s.Gap=-.003f;
            Assert.AreEqual(PatchStatus.Penetrating,observer.Observe(2,s));
            Assert.AreEqual(PatchStatus.Penetrating,observer.Observe(3,s));
            Assert.AreEqual(before+1,trace.Sequence);
            Assert.AreEqual("no_data",observer.Receipts[0]);
            Assert.Zero(observer.AcceptedCount);
            Assert.IsNull(s.Proxy);
            s.Gap=0;
            Assert.AreEqual(PatchStatus.Pending,observer.Observe(4,s));
            Assert.AreEqual(PatchStatus.Touch,observer.Observe(5,s));
            Assert.AreEqual(1,observer.Fake.Received.Count);
        }

        [Test]
        public void DelayedOtherHandCannotRewindFeedback()
        {
            var log=new Trace("edit",17,"test","Fake",.02);
            var observer=new HintObserver(log,FeedbackMode.Fake,.02);
            var patch=new PatchSample{Side=1,Id=101,Gap=0};
            observer.Observe(20,patch);
            observer.Observe(21,patch);
            patch.Side=2;
            observer.Observe(5,patch);
            observer.Observe(6,patch);
            Assert.AreEqual(1,observer.AcceptedCount);
            observer.Observe(21,patch);
            observer.Observe(22,patch);
            Assert.AreEqual(2,observer.AcceptedCount);
        }

        [TestCase(true,false)] [TestCase(false,true)] [TestCase(false,false)]
        public void StoppedTrialCannotResumeByChangingObserver(bool left,bool right)
        {
            var log=new Trace("edit",17,"tracking","Fake",.02);
            var first=new HintObserver(log,FeedbackMode.Fake,.02);
            var sample=new PatchSample{Id=101,Side=1,Gap=0};
            first.Observe(1,sample);
            first.Observe(2,sample);
            Assert.False(first.BeginStep(3,left,right));
            int last=log.Sequence;
            var replacement=new HintObserver(log,FeedbackMode.Fake,.02);
            Assert.False(replacement.BeginStep(4,true,true));
            replacement.Observe(4,sample);
            replacement.Observe(5,sample);
            Assert.AreEqual(last,log.Sequence);
            Assert.IsEmpty(replacement.Fake.Received);
        }

        [Test]
        public void NoFeedbackAfterStop()
        {
            var o=new HintObserver(new Trace("edit",81,"test","Fake",.02),FeedbackMode.Fake,.02);
            var s=new PatchSample{Side=2,Id=8,Gap=.0002f};
            o.Observe(1,s);
            o.Stop();
            for(int i=2;i<=6;i++) o.Observe(i,s);
            Assert.IsEmpty(o.Fake.Received);
        }
    }
}
