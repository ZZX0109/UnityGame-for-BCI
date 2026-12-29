using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace Neuralife.Wheelchair.Tests
{
    public partial class IndoorTests
    {
        // This exercises the existing desktop input path using the same synthetic
        // devices as the journey, not a direct call to DifferentialDrive.Tick.
        [UnityTest]
        public IEnumerator E50EveryGearDisarmsOnTransientFocusLoss()
        {
            yield return LoadE50();
            WithMouse(step=>
            {
                step(Vector2.zero,false,Key.Space);
                step(Vector2.zero,false,Key.M);
                for(int gear=1;gear<=5;gear++)
                {
                    step(Vector2.zero,false,count:3);
                    Assert.IsTrue(room.TryGear(gear));
                    var start=axle.position;
                    step(Vector2.zero,false,Key.Enter);
                    step(Vector2.zero,false,Key.W,25);
                    var stop=axle.position;
                    Assert.Greater(stop.z,start.z);
                    room.SendMessage("OnApplicationFocus",false);
                    room.SendMessage("OnApplicationFocus",true);
                    step(Vector2.zero,false,Key.W,6);
                    step(Vector2.zero,false,count:3);
                    Assert.IsFalse(room.Authorized);
                    Assert.AreEqual(stop,axle.position,"Focus regain must not re-arm gear "+gear);
                }
                if(string.IsNullOrEmpty(evidence))return;
                room.FlushTrial();
                string folder=Path.Combine(evidence,"Calibration","Focus");
                Directory.CreateDirectory(folder);
                foreach(string file in new[]{"session.json","events.csv","input_sources.csv","motion.csv","timeline.csv"})
                    File.WriteAllText(Path.Combine(folder,file),ReadLog(file));
            });
        }

        [UnityTest]
        public IEnumerator E50MouseReleaseKeyboardCenterParkAndFocus()
        {
            yield return LoadE50();
            WithMouse(step=>
            {
                step(Vector2.up,count:30);
                float z=axle.position.z;
                step(Vector2.zero,false);
                Assert.Greater(axle.position.z,z,"Mouse release must coast");
                Assert.IsFalse(room.Task.Parked);
                step(Vector2.zero,false,count:42);
                Assert.IsFalse(room.Authorized);
                Assert.IsTrue(room.Task.Parked);
                step(Vector2.zero,false,Key.M);
                step(Vector2.zero,false,count:2);
                step(Vector2.zero,false,Key.Enter);
                Assert.IsTrue(room.Authorized);
                step(Vector2.zero,false,Key.W,30);
                z=axle.position.z;
                step(Vector2.zero,false,count:42);
                Assert.Greater(axle.position.z,z,"Keyboard release must coast");
                Assert.IsTrue(room.Authorized,"Keyboard centre does not park");
                Assert.IsFalse(room.Task.Parked);
                step(Vector2.zero,false,Key.W,15);
                var stopped=axle.position;
                step(Vector2.zero,false,Key.Space);
                Assert.AreEqual(stopped,axle.position);
                Assert.IsTrue(room.Task.Parked);
                Assert.IsFalse(room.Authorized);
                step(Vector2.zero,false);
                step(Vector2.zero,false,Key.Enter);
                step(Vector2.zero,false,Key.W,10);
                Assert.Greater(axle.position.z,stopped.z);
                stopped=axle.position;
                room.SendMessage("OnApplicationFocus",false);
                room.SendMessage("OnApplicationFocus",true);
                step(Vector2.zero,false,Key.W,8);
                Assert.IsFalse(room.Authorized);
                Assert.AreEqual(stopped,axle.position);
                step(Vector2.zero,false,count:3);
                Assert.IsFalse(room.Authorized);
                step(Vector2.zero,false,Key.Enter);
                step(Vector2.zero,false,Key.S,8);
                Assert.IsTrue(room.Authorized);
                Assert.Less(axle.position.z,stopped.z);
                room.FlushTrial();
                var events=ReadLog("events.csv");
                StringAssert.Contains(",stick_release,",events);
                StringAssert.Contains(",park,",events);
                StringAssert.Contains(",input_lost,",events);
            });
        }
    }
}
