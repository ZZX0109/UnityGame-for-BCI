using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.Rehab.Tests
{
    public sealed class PedalPresentationTests
    {
        static Color32[] Read(Camera camera,string name)
        {
            var target=camera.targetTexture;
            Assert.True(target && target.IsCreated());
            var prior=RenderTexture.active;
            var image=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
            try
            {
                RenderTexture.active=target;
                image.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
                image.Apply();
                var dir=Environment.GetEnvironmentVariable("NL_R5_PEDAL_OUTPUT");
                if(!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                    using(var stream=new FileStream(Path.Combine(dir,name+".png"),FileMode.CreateNew))
                    {
                        byte[] bytes=image.EncodeToPNG();
                        stream.Write(bytes,0,bytes.Length);
                    }
                }
                var pixels=image.GetPixels32();
                int visible=0;
                foreach(var pixel in pixels) if(Difference(pixel,pixels[0])>32) visible++;
                Assert.Greater(visible,pixels.Length/40,"Blank seated view");
                return pixels;
            }
            finally
            {
                RenderTexture.active=prior;
                Object.Destroy(image);
            }
        }

        static int Difference(Color32 p,Color32 q)=>
            Math.Abs(p.r-q.r)+Math.Abs(p.g-q.g)+Math.Abs(p.b-q.b);

        [UnityTest]
        public IEnumerator SeatedInputMovesTheRequestedLegAndKeepsTheContactResult()
        {
            if (SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Requires a graphics device for camera readback");
            var game=new GameObject("M01 visual test");
            var view=game.AddComponent<RehabView>();
            view.module="M01";
            view.SaveReports=false;
            try
            {
                yield return null;
                yield return null;
                var camera=Object.FindObjectsOfType<Camera>(true).Single(t=>t.name=="M01 offscreen view");
                var stage=camera.transform.parent;
                Assert.IsEmpty(stage.GetComponentsInChildren<Collider>(true));
                Assert.IsEmpty(stage.GetComponentsInChildren<Rigidbody>(true));
                // Atlas is skinned. The chair's open-pose Elena hands use
                // MeshFilter and MeshRenderer, just as on the original rider.
                var renderers=stage.GetComponentsInChildren<Renderer>(true);
                foreach (var label in new[]{"Performance","Portrait","Elena_L","Elena_R"})
                {
                    var item=renderers.Single(r=>r.name==label);
                    var mesh=item is SkinnedMeshRenderer body ? body.sharedMesh : item.GetComponent<MeshFilter>().sharedMesh;
                    Assert.True(item.enabled && item.gameObject.activeInHierarchy && mesh && mesh.vertexCount>1000,label);
                    Debug.Log($"[M01] {label} {item.GetType().Name} vertices={mesh.vertexCount}");
                }
                Transform Bone(string name)=>stage.GetComponentsInChildren<Transform>(true).Single(t=>t.name==name);
                var left=Bone("foot_l");
                var right=Bone("foot_r");
                var pose=(Pedals)view.Current;
                Assert.AreEqual(0,pose.Attempts);
                Read(camera,"ready");
                pose.Playback=true;
                var reference=new Pedals{Playback=true};
                void Send(string key)
                {
                    view.Send(key);
                    reference.Frame=pose.Frame;
                    reference.ProcessMs=pose.ProcessMs;
                    reference.Step(key,reference.Time+100);
                    Assert.AreEqual(reference.Json("same",1),pose.Json("same",1));
                }
                Send("alternate");
                yield return null;
                var first=left.position;
                var second=right.position;
                Send("left");
                yield return null;
                var pressed=Read(camera,"left");
                Assert.True(pose.Front[0].Down && !pose.Front[1].Down);
                Assert.Less(left.position.y,first.y-.005f);
                Assert.Less(Vector3.Distance(right.position,second),1e-5f);
                Send("hold");Send("lift");
                yield return null;
                Assert.AreEqual(1,pose.Hits);
                Send("right");
                yield return null;
                var other=Read(camera,"right");
                Assert.True(!pose.Front[0].Down && pose.Front[1].Down);
                Assert.Less(right.position.y,second.y-.005f);
                Assert.Less(Vector3.Distance(left.position,first),1e-5f);
                int changed=0;
                for(int i=0;i<pressed.Length;i++) if(Difference(pressed[i],other[i])>24) changed++;
                Assert.Greater(changed,pressed.Length/500,"Foot pose did not reach the rendered frame.");
                Send("hold");Send("lift");
                Assert.True(pose.Done && pose.Hits==2 && pose.Errors==0);
                view.ResetTrial();
                pose=(Pedals)view.Current;
                pose.Playback=true;
                foreach(string key in Catalog.Keys(pose.Fault)) view.Send(key);
                Assert.True(pose.Locked && pose.Missing && pose.Hits==0);
                view.enabled=false;
                yield return null;
                Assert.IsFalse(stage);
            }
            finally {Object.Destroy(game);}
        }
    }
}
