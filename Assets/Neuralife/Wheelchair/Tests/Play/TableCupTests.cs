#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.Wheelchair.Tests
{
    public class TableCupTests
    {
        WheelchairIndoor room;
        Transform cup, pad;
        SkinnedMeshRenderer hand;
        InputTestFixture fixture;
        Mouse mouse;
        Keyboard keyboard;

        // Input is synthetic but reaches the same Update and FixedUpdate as desktop users.
        void Point(Vector3 world, bool hold, Key key = Key.None)
        {
            Vector2 cursor = Camera.main.WorldToScreenPoint(world);
            InputSystem.QueueStateEvent(mouse,new MouseState { position=cursor }.WithButton(MouseButton.Left,hold));
            InputSystem.QueueStateEvent(keyboard,key == Key.None ? default : new KeyboardState(key));
            InputSystem.Update();
            room.SendMessage("Update");
            room.SendMessage("FixedUpdate");
            room.SendMessage("LateUpdate");
        }

        [UnitySetUp]
        public IEnumerator Open()
        {
            yield return SceneManager.LoadSceneAsync("WheelchairIndoor");
            room = Object.FindObjectOfType<WheelchairIndoor>();
            room.enabled = false;
            fixture = new InputTestFixture();
            fixture.Setup();
            mouse = InputSystem.AddDevice<Mouse>();
            keyboard = InputSystem.AddDevice<Keyboard>();
            cup = room.transform.Find("Cup reference");
            pad = room.transform.Find("Placement pad");
            hand = room.Axle.GetComponentsInChildren<SkinnedMeshRenderer>().Single(r => r.name == "Elena_R");

            // Isolate the table gate. IndoorTests exercises the full door and turn trajectory.
            room.Axle.position = Vector3.forward*4;
            room.HandInput(Vector2.zero,true,true);
            room.SendMessage("FixedUpdate");
            room.Axle.SetPositionAndRotation(new Vector3(room.Task.Target.x,0,room.Task.Target.y),
                Quaternion.Euler(0,90,0));
            for (int i=0; i<25; ++i)
            {
                if (i==24)
                {
                    room.ToggleTable();
                    Assert.IsFalse(room.AtTable,"24 ticks are insufficient");
                }
                room.HandInput(Vector2.zero,false,false);
                room.SendMessage("FixedUpdate");
            }
            room.SendMessage("LateUpdate");
            Point(cup.position,false,Key.C);
            Assert.IsTrue(room.AtTable);
            Assert.IsTrue(room.Task.Docked);
        }

        [TearDown]
        public void Close() => fixture?.TearDown();

        [TestCase(Key.Digit1,4.49f)]
        [TestCase(Key.Digit2,4.40f)]
        [TestCase(Key.Digit3,4.31f)]
        public void LiftAndPlaceWithDriveLocked(Key slot, float z)
        {
            var parked = room.Axle.position;
            Point(cup.position,false,slot);
            Assert.AreEqual(z,cup.position.z,.0001f);
            var start = cup.position;
            Point(start,true);
            Assert.IsTrue(room.Cup.Holding);
            Assert.AreEqual(0f,hand.GetBlendShapeWeight(0));
            var mesh = new Mesh();
            hand.BakeMesh(mesh);
            float lowest = mesh.vertices.Min(v => hand.transform.TransformPoint(v).y);
            Object.Destroy(mesh);
            Assert.Greater(lowest,room.profile.tableHeight);
            Point(start,true,Key.C);
            Assert.IsTrue(room.AtTable,"Cannot drive away holding the cup");
            Point(start,true,Key.E);
            Assert.AreEqual(start.y+.04f,cup.position.y,.0001f);
            room.Advance(new DriveSample { Valid=true, Confirm=true },"Desktop","BuildOutput/Wheelchair");
            room.Advance(new DriveSample { Valid=true, Axis=Vector2.up },"Desktop","BuildOutput/Wheelchair");
            Assert.IsFalse(room.Authorized);
            Point(pad.position,true);
            Point(pad.position,true,Key.Q);
            Point(pad.position,false);
            Assert.AreEqual("placed",room.Cup.Status);
            Assert.IsFalse(room.Cup.Holding);
            Assert.AreEqual(100f,hand.GetBlendShapeWeight(0));
            Assert.Less(Vector3.Distance(cup.position,pad.position + Vector3.up*.046f),.001f);
            Point(pad.position,false,Key.C);
            Assert.IsFalse(room.AtTable);
            Assert.IsFalse(room.Authorized);
            Assert.AreEqual(parked,room.Axle.position);
            var cap = room.Axle.GetComponentsInChildren<Renderer>().Single(r=>r.name=="Top");
            Point(cap.bounds.center,true);
            Assert.IsTrue(room.Authorized,"Fresh centered grip after leaving the table");
        }

        [Test]
        public void MissDropAndInterruptedCarryNeverScore()
        {
            var start = cup.position;
            Point(start + Vector3.right*.30f,true);
            Assert.AreEqual("out_of_reach",room.Cup.Status);
            Point(start,true);
            Assert.IsFalse(room.Cup.Holding,"Dragging into range cannot acquire a cup");
            Point(start,false);
            Point(start + Vector3.forward*.06f,true);
            Assert.AreEqual("missed",room.Cup.Status);
            Point(start,false);
            Point(start,true);
            Point(pad.position,true);
            Point(pad.position,false);
            Assert.AreEqual("not_lifted",room.Cup.Status);
            Assert.Less(Vector3.Distance(start,cup.position),.0001f);
            Point(start,true);
            Point(start,true,Key.E);
            Point(start,false);
            Assert.AreEqual("dropped",room.Cup.Status);
            Point(start,true);
            Point(start,true,Key.E);
            Point(start,true,Key.Q);
            Point(start,false);
            Assert.AreEqual("off_pad",room.Cup.Status);
            Point(start,true);
            Point(start,true,Key.E);
            room.SendMessage("OnApplicationFocus",false);
            room.SendMessage("OnApplicationFocus",true);
            room.SendMessage("FixedUpdate");
            Assert.AreEqual("interrupted",room.Cup.Status);
            Assert.IsFalse(room.Cup.Holding);
            Assert.IsFalse(room.AtTable);
            Assert.IsFalse(room.Authorized);
            Assert.IsFalse(room.Task.Docked);
            Assert.GreaterOrEqual(cup.position.y,room.profile.tableHeight+.0449f);
        }
    }
}
#endif
