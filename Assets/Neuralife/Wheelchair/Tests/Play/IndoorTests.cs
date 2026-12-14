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
