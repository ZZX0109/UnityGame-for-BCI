#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using NUnit.Framework;

namespace Neuralife.Wheelchair.Tests
{
    public class DriverFitTests
    {
        [UnityTest]
        public IEnumerator DrivingView()
        {
            yield return SceneManager.LoadSceneAsync("WheelchairIndoor");
            yield return null;
            var room = Object.FindObjectOfType<WheelchairIndoor>();
            var camera = Camera.main;
            room.enabled = false;
            var parts = room.Axle.GetComponentsInChildren<Renderer>();
            foreach (var r in parts.Where(r => r.name.StartsWith("Elena") || r.name.StartsWith("ElbowPad") || r.name=="Grip" || r.name=="Footrest_L"))
                Debug.Log(r.name+" "+r.bounds.center.ToString("F4")+" "+r.bounds.size.ToString("F4"));
            void Capture(string name)
            {
                const string path="BuildOutput/Wheelchair/";
                if (!System.IO.Directory.Exists(path)) return;
                var rt=RenderTexture.GetTemporary(1280,800,24);
                var old=RenderTexture.active;
                var pixels=new Texture2D(1280,800,TextureFormat.RGB24,false);
                camera.targetTexture=rt;
                camera.Render();
                RenderTexture.active=rt;
                pixels.ReadPixels(new Rect(0,0,1280,800),0,0);
                System.IO.File.WriteAllBytes(path+name+".png",pixels.EncodeToPNG());
                camera.targetTexture=null;
                RenderTexture.active=old;
                RenderTexture.ReleaseTemporary(rt);
                Object.Destroy(pixels);
            }
            room.HandInput(Vector2.right,true,true);
            room.SendMessage("FixedUpdate");
            Assert.IsFalse(room.Authorized);
            room.HandInput(Vector2.zero,false,true);
            room.SendMessage("FixedUpdate");
            Assert.IsFalse(room.Authorized,"Holding before reaching the stick must not engage it");
            room.HandInput(Vector2.zero,false,false);
            Capture("reach");
            room.HandInput(Vector2.zero,true,true);
            room.SendMessage("FixedUpdate");
            Assert.IsTrue(room.Authorized);
            Assert.AreEqual(Vector3.zero,room.Axle.position);
            Assert.AreEqual("AssistedHold",room.InputEvidence);
            Assert.AreEqual("Mouse",room.InputDevice);
            Capture("driving");
            camera.fieldOfView=55;
            camera.transform.position=new Vector3(.87f,1.06f,1.36f);
            camera.transform.LookAt(new Vector3(0,.51f,.12f));
            Capture("vehicle");
            camera.transform.position=new Vector3(.06f,.87f,.39f);
            camera.transform.LookAt(new Vector3(.27f,.77f,.236f));
            Capture("grip");
            var grip=parts.Single(r=>r.name=="Grip");
            var hand=parts.Single(r=>r.name=="Elena_R");
            Assert.Less(Vector3.Distance(grip.bounds.center,new Vector3(.27f,.799f,.261f)),.001f);
            var relative=room.Axle.InverseTransformVector(hand.bounds.center-grip.bounds.center);
            for(int i=0;i<12;i++)
            {
                room.HandInput(Vector2.one,false,true);
                room.SendMessage("FixedUpdate");
            }
            Assert.Greater(room.Axle.position.z,.001f);
            Assert.Greater(room.Axle.forward.x,.001f);
            Assert.That(Vector3.Distance(room.Axle.InverseTransformPoint(grip.bounds.center),
                new Vector3(.27f,.799f,.261f)),Is.EqualTo(.007f).Within(.0001f));
            Capture("turn");
            Assert.Less(Vector3.Distance(relative,room.Axle.InverseTransformVector(hand.bounds.center-grip.bounds.center)),.001f);
            room.HandInput(Vector2.one,false,false);
            var stop = room.Axle.position;
            room.SendMessage("FixedUpdate");
            Assert.IsFalse(room.Authorized);
            Assert.AreEqual(stop,room.Axle.position);
            Assert.AreEqual("Pointer",room.InputEvidence);
            Assert.IsTrue(room.Task.Parked, "Release must reach the docking task as a park sample");
            Assert.Less(Vector3.Distance(room.Axle.InverseTransformPoint(grip.bounds.center),new Vector3(.27f,.799f,.261f)),.001f);
            // Isolate the parking gate at the target without replaying the driving route.
            room.Axle.SetPositionAndRotation(Vector3.forward*4,Quaternion.identity);
            room.SendMessage("FixedUpdate");
            Assert.IsTrue(room.Task.PassedDoor);
            room.Axle.SetPositionAndRotation(new Vector3(room.Task.Target.x,0,room.Task.Target.y),
                Quaternion.Euler(0,90,0));
            room.HandInput(Vector2.zero,true,true);
            room.SendMessage("FixedUpdate");
            Assert.IsFalse(room.Task.Parked);
            room.ToggleTable();
            Assert.IsFalse(room.AtTable);
            int settle = Mathf.CeilToInt(.5f/Time.fixedDeltaTime);
            for (int i=0;i<settle;i++)
            {
                room.HandInput(Vector2.zero,false,false);
                room.SendMessage("FixedUpdate");
                Assert.AreEqual(i==settle-1,room.Task.Docked);
            }
            room.ToggleTable();
            Assert.IsTrue(room.AtTable);
            var parked = room.Axle.position;
            var cup = room.transform.Find("Cup reference");
            Assert.Less(Vector3.Distance(cup.position,new Vector3(2.1f,room.profile.tableHeight+.045f,4.4f)),.0001f);
            Assert.IsFalse(cup.IsChildOf(room.Axle));
            room.Advance(new DriveSample{Valid=true,Confirm=true},"Desktop","BuildOutput/Wheelchair");
            room.Advance(new DriveSample{Valid=true,Axis=Vector2.up},"Desktop","BuildOutput/Wheelchair");
            Assert.IsFalse(room.Authorized);
            Assert.AreEqual(parked,room.Axle.position);
            Assert.AreEqual("DriveLocked",room.InputEvidence);
            room.ToggleTable();
            Assert.IsFalse(room.AtTable);
            Assert.IsFalse(room.Authorized);
            room.HandInput(Vector2.zero,true,true);
            room.SendMessage("FixedUpdate");
            Assert.IsTrue(room.Authorized);
            room.SendMessage("OnApplicationFocus",false);
            room.SendMessage("FixedUpdate");
            Assert.IsFalse(room.Authorized);
            Assert.AreEqual("Missing",room.InputEvidence);
            room.FlushTrial();
            string[] Rows(string file)
            {
                using var stream = new System.IO.FileStream(room.TrialFolder+"/"+file,
                    System.IO.FileMode.Open,System.IO.FileAccess.Read,System.IO.FileShare.ReadWrite);
                using var reader = new System.IO.StreamReader(stream);
                return reader.ReadToEnd().TrimEnd().Split('\n').Select(line=>line.TrimEnd()).ToArray();
            }
            var drive = Rows("drive.csv");
            var sources = Rows("input_sources.csv");
            Assert.AreEqual(drive.Length,sources.Length);
            for(int i=1;i<drive.Length;i++)
            {
                var row = drive[i].Split(',');
                var evidence = sources[i].Split(',');
                Assert.AreEqual(row[0],evidence[0]);
                Assert.AreEqual(row[1],evidence[1]);
                Assert.AreEqual(row[14],evidence[4]);
            }
            Assert.IsTrue(sources.Any(line=>line.EndsWith(",Mouse,AssistedHold,True")));
            Assert.IsTrue(sources.Last().EndsWith(",Mouse,Missing,False"));
        }
    }
}
#endif
