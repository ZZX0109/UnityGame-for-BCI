using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
namespace Neuralife.R6.Tests
{
    public class SessionTests
    {
        [UnityTest] public IEnumerator RollHasAnIndependentClockAndStops()
        {
            var go=new GameObject("R6.1 roll");
            var lab=go.AddComponent<R6Lab>();
            yield return null;
            lab.SetRollLab(FingerPilot.Aid.Plan,false);
            lab.Paused=true;lab.DriveRoll(true,true);
            for(int i=0;i<190;i++)lab.Single();
            Assert.AreEqual(94,lab.BodySteps);
            Assert.IsTrue(lab.FingerPassed);
            lab.SetRollLab(FingerPilot.Aid.Hint,true);
            lab.Paused=true;lab.DriveRoll(true,true);
            for(int i=0;i<95;i++)lab.Single();
            lab.DriveRoll(true,false);lab.Single();
            Assert.AreEqual(47,lab.BodySteps);
            Assert.IsTrue(lab.Stopped);
            Assert.IsFalse(lab.FingerPassed);
            Object.Destroy(go);
            yield return null;
        }
        [UnityTest] public IEnumerator SimulatedToolHonoursClockAndGripLoss()
        {
            var go=new GameObject("R6.1 tool");
            var lab=go.AddComponent<R6Lab>();
            yield return null;
            lab.SetToolLab(false,true,ToolPilot.Aid.Bounded);
            lab.Paused=true;lab.DriveTool(true,true);
            for(int i=0;i<11;i++)lab.Single();
            Assert.AreEqual(5,lab.PilotSteps);
            lab.DriveTool(true,false);lab.DriveTool(true,true);lab.Single();
            Assert.IsTrue(lab.Stopped);
            Assert.AreEqual(5,lab.PilotSteps);
            Assert.IsFalse(lab.PilotPassed);
            lab.SetToolLab(true,false,ToolPilot.Aid.Bounded);
            lab.Paused=true;lab.DriveTool(true,true);
            for(int i=0;i<370;i++)lab.Single();
            Assert.IsTrue(lab.PilotPassed);
            Object.Destroy(go);
            yield return null;
        }
        [UnityTest] public IEnumerator TwoSheetsStopAndRetry()
        {
            var go=new GameObject("R6.1 pages");
            var lab=go.AddComponent<R6Lab>();
            yield return null;
            lab.SetPageLab(false);lab.Paused=true;
            for(int i=0;i<142;i++)lab.Single();
            Assert.AreEqual(85,lab.PageTicks);Assert.IsFalse(lab.PagePassed);
            lab.SetPageLab(true);lab.Paused=true;
            for(int i=0;i<10;i++)lab.Single();
            lab.Halt();lab.Single();
            Assert.AreEqual(6,lab.PageTicks);Assert.IsFalse(lab.PagePassed);
            lab.SetPageLab(true);lab.Paused=true;
            for(int i=0;i<142;i++)lab.Single();
            Assert.AreEqual(85,lab.PageTicks);Assert.IsTrue(lab.PagePassed);
            Object.Destroy(go);
            yield return null;
        }
        [UnityTest] public IEnumerator FoldUsesSixtyHzAndStops()
        {
            var go=new GameObject("R6.1 folding");
            var lab=go.AddComponent<R6Lab>();
            yield return null;
            lab.SetFoldLab();lab.Paused=true;
            for(int i=0;i<10;i++)lab.Single();
            Assert.AreEqual(6,lab.FoldTicks);
            lab.Halt();lab.Single();
            Assert.AreEqual(6,lab.FoldTicks);
            Object.Destroy(go);
            yield return null;
        }
        [UnityTest] public IEnumerator FullContactClockAndReset()
        {
            var go=new GameObject("R6.1 3D");
            var lab=go.AddComponent<R6Lab>();
            yield return null;
            lab.SetContactLab(false);lab.Paused=true;
            for(int i=0;i<25;i++)lab.Single();
            Assert.AreEqual(12,lab.BodySteps);
            lab.Halt();lab.Single();
            Assert.AreEqual(12,lab.BodySteps);
            lab.SetContactLab(true);
            Assert.Zero(lab.BodySteps);
            Object.Destroy(go);
            yield return null;
        }
        [UnityTest] public IEnumerator ShoulderElbowResetAndHalt()
        {
            var go=new GameObject("R6.1 shoulder + elbow");
            var lab=go.AddComponent<R6Lab>();
            yield return null;
            lab.SetReach(1,CoupledReach.Policy.Trim);
            lab.Paused=true;
            for(int i=0;i<25;i++)lab.Single();
            Assert.AreEqual(25,lab.ReachSteps);
            lab.Halt();lab.Single();
            Assert.AreEqual(25,lab.ReachSteps);
            lab.SetReach(2,CoupledReach.Policy.Settle);
            Assert.AreEqual(0,lab.ReachSteps);
            Object.Destroy(go);
            yield return null;
        }
        [UnityTest] public IEnumerator StepWhilePaused()
        {
            var go=new GameObject("R6.1 single-step");
            var lab=go.AddComponent<R6Lab>();
            yield return null;
            lab.ResetLab(3);lab.Paused=true;
            var id=lab.Session;
            lab.Single();yield return null;
            Assert.AreEqual(1,lab.Ticks);
            lab.Halt();lab.Single();
            Assert.AreEqual(1,lab.Ticks);
            lab.ResetLab(3);
            Assert.AreNotEqual(id,lab.Session);
            Object.Destroy(go);
            yield return null;
        }
        [UnityTest] public IEnumerator StopsLatchAcrossUpdatesAndResetCreatesNewState()
        {
            for(int pass=0;pass<2;pass++)
            {
                var go=new GameObject("R6 play test");
                var lab=go.AddComponent<R6Lab>();
                yield return null;
                for(int i=0;i<6;i++)
                {
                    lab.ResetLab(i);
                    lab.Advance();
                    Assert.IsFalse(lab.Stopped);
                    lab.Halt();
                    yield return null;
                    lab.Advance();
                    Assert.IsTrue(lab.Stopped);
                }
                Object.Destroy(go);
                yield return null;
                Assert.IsTrue(go==null);
            }
        }
    }
}
