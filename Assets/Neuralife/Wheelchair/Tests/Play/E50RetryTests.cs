using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace Neuralife.Wheelchair.Tests
{
    public partial class IndoorTests
    {
        static readonly int[] RetryStarts={385,388};
        static readonly int[] ObliqueTurns={127,131};
        int approachYawFrames;
        // First two digits are the seat height, last two the table height, in cm.
        static readonly int[] SeatedFixtures={4972,4976,4980,5372,5376,5380};
        int retryProbeSteps;
        bool turnedInPlace;
        string retryDir;
        sealed class FirstReachRefusal : System.Exception {}

        // This exception belongs only to the original attempt of the paired test.
        // A second refusal remains a genuine failure of the new attempt.
        void CheckRetryBoundary(Transform pad)
        {
            if(retryProbeSteps==0 || room.Cup.Status!="out_of_reach")return;
            bool first=retryProbeSteps==385;
            Assert.IsTrue(room.AtTable && room.Task.Docked && !room.Authorized && !room.Cup.Holding);
            Assert.AreSame(room.Cup.Pads[first?0:2],pad);
            Assert.AreEqual(first?0:1,room.Cup.CompletedCount);
            room.FlushTrial();
            var refusal=ReadLog("events.csv").Split('\n').Single(row=>row.Contains(",cup_failed,"));
            StringAssert.Contains("out_of_reach;",refusal);
            Assert.AreEqual(first?23179999L:35359999L,long.Parse(refusal.Split(',')[1]));
            throw new FirstReachRefusal();
        }

        // Quantise a hand-driven pulse to the nearest fixed-step stopping distance
        // or turn using a separate preview model. Only the synthetic mouse moves
        // the scene chair. There is no transform write, score or permission override.
        int ParkingPulse(Vector2 axis,float target)
        {
            int best=0;
            float error=float.PositiveInfinity,dt=Time.fixedDeltaTime;
            for(int n=1;n<=48;n++)
            {
                var model=new DifferentialDrive(room.profile);
                model.Tick(Vector2.zero,true,0,true,false,dt);
                float travelled=0;
                for(int i=0;i<n || model.Speed!=0 || model.Omega!=0;i++)
                {
                    model.Tick(i<n?axis:Vector2.zero,true,0,false,false,dt);
                    travelled+=(turnedInPlace?Mathf.Abs(model.Omega)*Mathf.Rad2Deg:Mathf.Abs(model.Speed))*dt;
                }
                float delta=Mathf.Abs(travelled-target);
                if(delta<error) { best=n;error=delta; }
                if(travelled>=target)break;
            }
            return best;
        }

        void RunParkingRetry(MouseSteps step,System.Func<Transform,Vector2> point,Vector3 parked,int steps,
            System.Func<int,Transform,Transform> selectCup,System.Func<int,Transform,Transform> selectPad)
        {
            string session=room.Current.session;
            int epoch=room.Current.epoch;
            float yaw=axle.eulerAngles.y;
            retryProbeSteps=steps;
            try
            {
                var blue=selectCup(1,null);
                var a=selectPad(1,null);
                CarryToPad(step,point,blue,a,parked,true);
                foreach(var key in new[]{Key.C,Key.P,Key.T})step(point(a),false,key);
                var gold=selectCup(2,blue);
                selectPad(2,a);
                CarryToPad(step,point,gold,room.Cup.Pads[2],parked,true,"wrong_pad",a);
                Assert.Fail("Expected the original out-of-reach condition");
            }
            catch(FirstReachRefusal) {}
            finally { retryProbeSteps=0; }
            Assert.IsFalse(room.ReachAdvice.HasSuggestion,"No driving cue while locked");
            int originalCount=room.Cup.CompletedCount;
            if(retryDir!=null)File.WriteAllText(Path.Combine(retryDir,"before.csv"),System.FormattableString.Invariant(
                $"steps,epoch,x_m,z_m,yaw_deg,placed,status\n{steps},{epoch},{parked.x:R},{parked.z:R},{yaw:R},{originalCount},{room.Cup.Status}\n"));

            step(Vector2.zero,false,Key.Escape);
            step(Vector2.zero,false,count:4);
            Assert.IsFalse(room.AtTable || room.Authorized || room.Choosing || room.Cup.Holding);
            Assert.AreEqual(parked,axle.position);
            // Esc revokes the old permission. Park without driving, then wait
            // for a fresh dwell and two full advice refreshes.
            step(Vector2.zero,false,Key.Space);
            step(Vector2.zero,false,count:50);
            Assert.IsTrue(room.Task.Docked && !room.Authorized);
            var hint=room.ReachAdvice;
            PracticeImage("retry-before-"+steps);
            Assert.IsTrue(hint.HasSuggestion,"No collision-free improving suggestion after task exit");
            step(Vector2.zero,false,count:20);
            Assert.IsTrue(room.ReachAdvice.HasSuggestion);
            Assert.Less(Vector3.Distance(hint.SuggestedAxle,room.ReachAdvice.SuggestedAxle),.0001f);
            Assert.Less(Mathf.Abs(Mathf.DeltaAngle(hint.SuggestedYaw,room.ReachAdvice.SuggestedYaw)),.01f);
            Assert.AreEqual(parked,axle.position,"A hint must not move the chair");
            var delta=hint.SuggestedAxle-parked;
            float forward=Vector3.Dot(delta,axle.forward);
            float angle=Mathf.DeltaAngle(yaw,hint.SuggestedYaw);
            turnedInPlace=Mathf.Abs(angle)>.1f;
            Assert.Less(Mathf.Abs(Vector3.Dot(delta,axle.right)),.001f,"A differential chair cannot strafe");
            Assert.AreNotEqual(turnedInPlace,Mathf.Abs(forward)>.001f,"Expected either a short drive or a pivot");
            var input=turnedInPlace?Vector2.right*Mathf.Sign(angle):Vector2.up*Mathf.Sign(forward);
            int pulse=ParkingPulse(input,Mathf.Abs(turnedInPlace?angle:forward));
            step(Vector2.zero);
            Assert.IsTrue(room.Authorized);
            step(input,count:pulse);
            step(Vector2.zero,false,count:68);
            var actual=axle.position;
            var after=room.ReachAdvice;
            PracticeImage("retry-after-"+steps);
            Assert.AreEqual(ReachState.Ready,after.State);
            Assert.Greater(after.Margin,hint.Margin);
            if(retryDir!=null)File.WriteAllText(Path.Combine(retryDir,"guidance.csv"),System.FormattableString.Invariant(
                $"steps,initial,initial_margin_m,proposed_margin_m,measured_pose_forecast,measured_pose_margin_m,raw_x,raw_y,pulse_frames\n{steps},{hint.State},{hint.Margin:R},{hint.SuggestedMargin:R},{after.State},{after.Margin:R},{input.x:R},{input.y:R},{pulse}\n"));
            Assert.Less(Vector3.Distance(actual,hint.SuggestedAxle),.004f,"Physical braking must end near the proposed pose");
            Assert.Less(Mathf.Abs(Mathf.DeltaAngle(axle.eulerAngles.y,hint.SuggestedYaw)),.36f);
            Assert.IsTrue(room.Task.Docked && !room.Authorized && room.Task.TableClear);
            Assert.IsNull(room.Guard.Hit);
            step(Vector2.zero,false,Key.C);
            Assert.IsTrue(room.AtTable && room.Current.driveLocked);
            Assert.AreEqual(session,room.Current.session);
            Assert.Greater(room.Current.epoch,epoch);
            Assert.AreEqual(0,room.Cup.CompletedCount,"Reparking must not carry forward a previously placed cup");
            Assert.IsFalse(room.Cup.Holding || room.Choosing || room.Authorized);
            if(retryDir!=null)File.WriteAllText(Path.Combine(retryDir,"adjustment.csv"),System.FormattableString.Invariant(
                $"steps,epoch,desired_x_m,desired_z_m,desired_yaw_deg,pulse_frames,actual_x_m,actual_z_m,actual_yaw_deg,advance_m,lateral_m,delta_yaw_deg,pose_error_m,docked\n{steps},{room.Current.epoch},{hint.SuggestedAxle.x:R},{hint.SuggestedAxle.z:R},{hint.SuggestedYaw:R},{pulse},{actual.x:R},{actual.z:R},{axle.eulerAngles.y:R},{Vector3.Dot(actual-parked,axle.forward):R},{Vector3.Dot(actual-parked,axle.right):R},{Mathf.DeltaAngle(yaw,axle.eulerAngles.y):R},{Vector3.Distance(actual,hint.SuggestedAxle):R},{room.Task.Docked}\n"));
        }

        [UnityTest] public IEnumerator E50RetryAfterReachFailure([ValueSource(nameof(RetryStarts))]int steps)
        {
            yield return LoadE50();
            approachSteps=steps;
            retryDir=string.IsNullOrEmpty(evidence)?null:Path.Combine(evidence,"Reach","retry-"+steps);
            room.SetReachPractice(true,true);
            BeginReachTrace(steps,"retry");
            var route=RunMultiPad(false,true,steps);
            try
            {
                while(route.MoveNext()) yield return route.Current;
                // The existing departures counter intentionally excludes pure yaw.
                Assert.AreEqual(turnedInPlace?1:2,room.DeparturesAfterTable);
                Assert.AreEqual(2,room.RegripsAfterTable);
                room.FlushTrial();
                var rows=ReadLog("events.csv").Split('\n');
                Assert.AreEqual(2,rows.Count(row=>row.Contains(",table_enter,")));
                Assert.AreEqual(2,rows.Count(row=>row.Contains(",table_exit,")));
                Assert.AreEqual(1,rows.Count(row=>row.Contains(",cup_failed,") && row.Contains("out_of_reach;")));
                Assert.AreEqual(3+(steps==385?0:1),rows.Count(row=>row.Contains(",cup_placed,")));
                Assert.AreEqual(turnedInPlace?1:2,rows.Count(row=>row.Contains(",post_table_motion,")));
            }
            finally
            {
                (route as System.IDisposable)?.Dispose();
                retryProbeSteps=0;approachSteps=387;
                EndReachTrace();
            }
        }

        [UnityTest] public IEnumerator E50ObliqueSingleCup([ValueSource(nameof(ObliqueTurns))]int turnFrames)
        {
            yield return LoadE50();
            // Change only the continuous turn duration. The drive remains a
            // mouse trajectory, not a programmed change of the parking pose.
            approachSteps=387;
            approachYawFrames=turnFrames-129;
            room.SetReachPractice(true,false);
            try
            {
                BeginReachTrace(387,"turn"+turnFrames);
                PhysicalCarryAndRedrive("placed");
                Assert.AreEqual(1,room.DeparturesAfterTable);
                Assert.IsNull(room.FirstContact);
                Assert.AreEqual(90.3f+.7f*approachYawFrames,axle.eulerAngles.y,.05f);
            }
            finally
            {
                approachYawFrames=0;
                EndReachTrace();
            }
        }

        [UnityTest] public IEnumerator E50SeatAndTableReach([ValueSource(nameof(SeatedFixtures))]int dimensions)
        {
            int seat=dimensions/100,table=dimensions%100;
            string group=$"seat{seat}-table{table}";
            Object.Destroy(room.gameObject);
            yield return null;
            var root=new GameObject("Seat and table reach");
            root.SetActive(false);
            room=root.AddComponent<WheelchairIndoor>();
            room.profile=WheelchairProfile.E50Preview();
            room.profile.seatHeight=seat/100f;
            room.profile.tableHeight=table/100f;
            root.SetActive(true);
            axle=room.Axle;
            room.SetReachPractice(true,false);
            Assert.AreEqual(.70f,room.tableReachMetres,.00001f);
            Assert.AreEqual(seat/100f,room.Seating.seat.position.y,.00001f);
            Assert.AreEqual(table/100f,room.transform.Find("Table").GetComponent<Renderer>().bounds.max.y,.00001f);
            approachSteps=387;
            BeginReachTrace(387,group);
            try
            {
                // At the highest seat and lowest table the seated shoulder no
                // longer covers the cup body. Verify a real press and refusal.
                if(seat==53 && table==72)
                {
                    WithTable((step,point,parked)=>
                    {
                        var cup=room.transform.Find("Cup reference");
                        room.observation=LookSource.SimulatedMouse;
                        step(point(room.transform.Find("Placement pad")),false,count:2);
                        step(point(cup),false,count:4);
                        Assert.AreEqual("Cup",room.ObservedTarget);
                        step(point(cup),count:52);
                        Assert.AreEqual("out_of_reach",room.Cup.Status);
                        Assert.IsTrue(room.Task.Docked && !room.Authorized && !room.Cup.Holding);
                        Assert.AreEqual(parked,axle.position);
                        step(point(cup),false);
                        room.FlushTrial();
                        var events=ReadLog("events.csv");
                        StringAssert.Contains("out_of_reach;",events);
                        StringAssert.DoesNotContain(",cup_held,",events);
                        StringAssert.DoesNotContain(",cup_placed,",events);
                        LeaveTableAndDrive(step,point(cup),parked);
                    });
                }
                else PhysicalCarryAndRedrive("placed");
                Assert.AreEqual(1,room.DeparturesAfterTable);
            }
            finally { EndReachTrace(); }
        }
    }
}
