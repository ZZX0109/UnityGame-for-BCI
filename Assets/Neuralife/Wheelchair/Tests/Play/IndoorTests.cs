using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.SceneManagement;
using System.Collections;

namespace Neuralife.Wheelchair.Tests
{
    public class IndoorTests
    {
        WheelchairIndoor room;
        Transform axle;
        [UnitySetUp]
        public IEnumerator Open()
        {
            yield return SceneManager.LoadSceneAsync("WheelchairIndoor");
            room = Object.FindObjectOfType<WheelchairIndoor>();
            axle = room.Axle;
            Physics.SyncTransforms();
        }

        float Move(float distance,float yaw=0)
            => room.Guard.Move(axle,distance,yaw,room.profile.sweepResolution);

        string ReadLog(string file)
        {
            using var stream = new System.IO.FileStream(room.TrialFolder+"/"+file,System.IO.FileMode.Open,
                System.IO.FileAccess.Read,System.IO.FileShare.ReadWrite);
            using var reader = new System.IO.StreamReader(stream);
            return reader.ReadToEnd();
        }

        void Samples(int count, float x=0, float y=0, bool confirm=false, bool park=false, bool valid=true)
        {
            room.enabled = false;
            var input = new DriveSample { Axis = new Vector2(x,y), Confirm = confirm, Park = park, Valid = valid };
            for (int i=0; i<count; i++)
                room.Advance(input,"Replay","BuildOutput/Wheelchair");
        }

        [Test]
        public void ReplayDoorTurnAndPark()
        {
            Samples(1,confirm:true);
            Samples(405,y:1);
            Samples(1,park:true);
            Assert.IsTrue(room.Task.PassedDoor);
            Assert.IsFalse(room.Task.Docked);
            Samples(1,confirm:true);
            Samples(129,x:1);
            Samples(152,y:1);
            Samples(1,park:true);
            Samples(23);
            Assert.IsFalse(room.Task.Docked);
            Samples(1);
            Assert.IsTrue(room.Task.Docked);
            room.FlushTrial();
            var events = ReadLog("events.csv");
            StringAssert.Contains(",door_cleared,",events);
            StringAssert.Contains(",docked,",events);
            Assert.AreEqual(715,ReadLog("drive.csv").TrimEnd().Split('\n').Length);
            Samples(1,valid:false);
            Assert.IsFalse(room.Task.Docked);
            Samples(1,y:1,confirm:true);
            Assert.IsFalse(room.Authorized);
        }

        [Test]
        public void ReplayOneContinuousBlockAndReverse()
        {
            room.SetDoor(.6f);
            Samples(1,confirm:true);
            Samples(380,y:1);
            var z = axle.position.z;
            Assert.Less(z,3);
            Samples(40,y:-1);
            Assert.Less(axle.position.z,z);
            room.FlushTrial();
            var events = ReadLog("events.csv");
            Assert.AreEqual(1,System.Text.RegularExpressions.Regex.Matches(events,",blocked_start,").Count);
            Assert.AreEqual(1,System.Text.RegularExpressions.Regex.Matches(events,",blocked_end,").Count);
        }

#if UNITY_EDITOR
        [TestCase("95dccf72f41945d4b32753e5faf39f1c",716)]
        [TestCase("14b8184b2b334eedb38edf1524b1310b",421)]
        public void ArchivedCommandsReproduceRoute(string id,int count)
        {
            room.enabled = false;
            string folder = "Evidence/Wheelchair/Docking/"+id;
            room.BeginReplay(folder,"BuildOutput/Wheelchair");
            Assert.Throws<System.InvalidOperationException>(() => Samples(1,confirm:true));
            for (int step=0;step<count+1;step++) room.StepReplay();
            Assert.IsFalse(room.Authorized);
            StringAssert.Contains(id,ReadLog("session.json"));
            foreach (var name in new[]{"drive.csv","events.csv"})
            {
                var expected = System.IO.File.ReadAllLines(folder+"/"+name);
                var actual = ReadLog(name).TrimEnd().Split('\n');
                Assert.AreEqual(expected.Length,actual.Length);
                for (int i=1;i<actual.Length;i++)
                {
                    var row = actual[i].TrimEnd();
                    Assert.AreNotEqual(id,row.Split(',')[0]);
                    Assert.AreEqual(expected[i].Substring(32),row.Substring(32),name+" row "+i);
                }
            }
        }
#endif

        [UnityTest]
        public IEnumerator DesktopViews()
        {
            Assert.AreEqual(1, Camera.allCamerasCount);
            foreach (bool overhead in new[]{false,true})
            {
                room.TopView = overhead;
                yield return null;
                var camera = Camera.main;
                Assert.AreEqual(overhead,camera.orthographic);
#if UNITY_EDITOR
                if (!System.IO.Directory.Exists("BuildOutput/Wheelchair")) continue;
                var rt = RenderTexture.GetTemporary(960,540,24);
                var previous = RenderTexture.active;
                var pixels = new Texture2D(960,540,TextureFormat.RGB24,false);
                try
                {
                    camera.targetTexture = rt;
                    camera.Render();
                    RenderTexture.active = rt;
                    pixels.ReadPixels(new Rect(0,0,960,540),0,0);
                    System.IO.File.WriteAllBytes("BuildOutput/Wheelchair/"+(overhead?"top":"seat")+".png",pixels.EncodeToPNG());
                }
                finally
                {
                    camera.targetTexture = null;
                    RenderTexture.active = previous;
                    RenderTexture.ReleaseTemporary(rt);
                    Object.Destroy(pixels);
                }
#endif
            }
        }

        [Test]
        public void DoorClearance()
        {
            Assert.AreEqual(1,Move(4));
            axle.position = Vector3.right*.15f;
            Assert.Less(Move(4),1);
            StringAssert.EndsWith("Jamb 1",room.Guard.Hit);
            Assert.AreEqual(1,Move(-.2f));
            room.SetDoor(.6f);
            axle.position = Vector3.zero;
            Assert.Less(Move(4),1);
            axle.position = Vector3.forward*4;
            Assert.Less(Move(-4),1);
        }

        [Test]
        public void FootplateSweepsBetweenClearEndpoints()
        {
            var leg = room.transform.Find("Leg near 1");
            leg.position = new Vector3(.49f,.35f,.49f);
            Physics.SyncTransforms();
            Assert.Less(Move(0,Mathf.PI/2),1);
            Assert.AreEqual("Footplate/Leg near 1",room.Guard.Hit);
            Assert.AreEqual(1,Move(0,-.1f));
        }

        [Test]
        public void LookingSidewaysDoesNotSteer()
        {
            var head = Camera.main.transform;
            head.localRotation = Quaternion.Euler(0,90,0);
            head.localPosition += Vector3.right*.2f;
            Assert.AreEqual(Vector3.zero,axle.position);
            Assert.AreEqual(1,Move(1));
            Assert.Less(Vector3.Distance(Vector3.forward,axle.position),.0001f);
        }
    }
}
