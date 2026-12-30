#if UNITY_EDITOR
using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.R6.Tests
{
    public class LabPresentationTests
    {
        static Color32[] Record(Camera camera,string name)
        {
            string root=System.Environment.GetEnvironmentVariable("NL_HAND_OUTPUT");
            if(string.IsNullOrEmpty(root))return null;
            string folder=Path.Combine(root,"R6");
            Directory.CreateDirectory(folder);
            var rt=RenderTexture.GetTemporary(Screen.width,Screen.height,24);
            var prior=RenderTexture.active;
            var target=camera.targetTexture;
            var image=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
            try{
                camera.targetTexture=rt;
                camera.Render();
                RenderTexture.active=rt;
                image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                image.Apply();
                using(var output=new FileStream(Path.Combine(folder,name+".png"),FileMode.CreateNew))
                {
                    var data=image.EncodeToPNG();
                    output.Write(data,0,data.Length);
                }
                var pixels=image.GetPixels32();
                int count=0;
                for(int y=0;y<rt.height;y+=4)
                    for(int x=rt.width/2;x<rt.width;x+=4){
                        var c=pixels[y*rt.width+x];
                        if(Mathf.Abs(c.r-pixels[0].r)+Mathf.Abs(c.g-pixels[0].g)+Mathf.Abs(c.b-pixels[0].b)>40)count++;
                    }
                Assert.Greater(count,rt.width*rt.height/16000,"Empty model area on "+name);
                return pixels;
            }finally{
                camera.targetTexture=target;
                RenderTexture.active=prior;
                RenderTexture.ReleaseTemporary(rt);
                Object.Destroy(image);
            }
        }

        [UnityTest]
        public IEnumerator VisibleModelsFollowTheCurrentPageWithoutAdvancingTheClock()
        {
            var root=new GameObject("R6 lab presentation");
            var mesh=new Mesh();
            try{
                var lab=root.AddComponent<R6Lab>();
                yield return null;
                var cam=root.GetComponentInChildren<Camera>();
                var hand=root.GetComponent<R6HandView>();
                Assert.NotNull(cam);
                Assert.NotNull(hand);
                lab.Paused=true;
                int tick=lab.Ticks;
                // Pause the page while testing the view directly so its EMG input cannot
                // overwrite the forced display pose. Let skinning update before capture.
                lab.enabled=false;
                hand.Show(0);
                yield return null;
                Assert.IsTrue(hand.Ready);
                var skin=hand.GetComponentInChildren<SkinnedMeshRenderer>();
                Assert.IsTrue(skin && skin.enabled && skin.sharedMesh && skin.sharedMesh.vertexCount>1000);
                skin.BakeMesh(mesh);
                var open=mesh.vertices;
                var openImage=Record(cam,"EMG-Open");
                hand.Show(1);
                yield return null;
                skin.BakeMesh(mesh);
                var closed=mesh.vertices;
                Assert.AreEqual(open.Length,closed.Length);
                float delta=0;
                for(int i=0;i<open.Length;i++)delta=Mathf.Max(delta,(closed[i]-open[i]).sqrMagnitude);
                Assert.Greater(delta,1e-10f,"The skin stayed in the same pose");
                var closedImage=Record(cam,"EMG-Fist");
                if(openImage!=null){
                    int changed=0;
                    Assert.AreEqual(openImage.Length,closedImage.Length);
                    for(int i=0;i<openImage.Length;++i){
                        var a=openImage[i];var b=closedImage[i];
                        if(Mathf.Abs(a.r-b.r)+Mathf.Abs(a.g-b.g)+Mathf.Abs(a.b-b.b)>64)changed++;
                    }
                    Assert.Greater(changed,openImage.Length/500,"Rendered hand did not close");
                }
                Assert.AreEqual(tick,lab.Ticks);
                lab.enabled=true;
                foreach(int page in new[]{1,2,3,4,5,0}){
                    lab.ResetLab(page);
                    lab.Paused=true;
                    yield return null;
                    yield return null;
                    Assert.AreEqual(0,lab.Ticks);
                    Assert.AreEqual(page==0,skin.gameObject.activeInHierarchy);
                    Record(cam,"Page-"+page);
                    if(page>=4){
                        bool body=false;
                        foreach(var r in root.GetComponentsInChildren<SkinnedMeshRenderer>())
                            if(r.enabled && r.sharedMesh && r.sharedMesh.vertexCount>1000)body=true;
                        Assert.IsTrue(body,"No seated avatar on page "+page);
                        int hands=0;
                        foreach(var renderer in root.GetComponentsInChildren<Renderer>()){
                            if(renderer.name!="Elena_L" && renderer.name!="Elena_R")continue;
                            if(!renderer.enabled)continue;
                            hands++;
                            Mesh geometry;
                            if(renderer is SkinnedMeshRenderer skinned){
                                mesh.Clear();
                                skinned.BakeMesh(mesh);
                                geometry=mesh;
                            }
                            else geometry=renderer.GetComponent<MeshFilter>().sharedMesh;
                            // Compare against the actual rendered seat, not the wrist pivot.
                            var seat=System.Array.Find(root.GetComponentsInChildren<MeshRenderer>(),
                                r=>Mathf.Abs(r.bounds.size.z-.458f)<.00001f && Mathf.Abs(r.bounds.size.y-.066f)<.00001f);
                            Assert.NotNull(seat);
                            int inside=0;
                            var bounds=seat.bounds;
                            // The left hand is GPU-only in the player. Inspect its source
                            // from the Editor without changing the importer or copying a rig.
                            using var data=UnityEditor.MeshUtility.AcquireReadOnlyMeshData(geometry);
                            using var vertices=new Unity.Collections.NativeArray<Vector3>(
                                data[0].vertexCount,Unity.Collections.Allocator.Temp);
                            data[0].GetVertices(vertices);
                            Assert.AreEqual(geometry.vertexCount,vertices.Length);
                            for(int j=0;j<vertices.Length;j++)
                                if(bounds.Contains(renderer.transform.TransformPoint(vertices[j])))inside++;
                            Debug.Log($"[R6] Page {page} {renderer.name} inside seat {inside}/{geometry.vertexCount}");
                            Assert.AreEqual(0,inside,renderer.name+" intersects seat");
                        }
                        Assert.AreEqual(2,hands);
                    }
                }
            }
            finally{
                Object.Destroy(mesh);
                Object.Destroy(root);
            }
            yield return null;
        }
    }
}
#endif
