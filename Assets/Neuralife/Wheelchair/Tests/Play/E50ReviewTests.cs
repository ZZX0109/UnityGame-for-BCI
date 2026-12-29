#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.Profiling;

namespace Neuralife.Wheelchair.Tests
{
    public partial class IndoorTests
    {
        [UnityTest]
        public IEnumerator E50FixedReview()
        {
            var clock=System.Diagnostics.Stopwatch.StartNew();
            yield return LoadE50();
            var elapsed=clock.Elapsed.TotalMilliseconds;
            var path=Path.Combine(string.IsNullOrEmpty(evidence)?"BuildOutput/Wheelchair":evidence,"Review");
            Directory.CreateDirectory(path);
            var mesh=room.Seating.GetComponentsInChildren<MeshFilter>().Select(x=>x.sharedMesh).ToArray();
            var manifest=mesh.Select(m=>m.name+","+m.vertexCount+","+m.triangles.Length/3+","+Profiler.GetRuntimeMemorySizeLong(m));
            File.WriteAllLines(path+"/meshes.csv",new[]{"mesh,vertices,triangles,unity_memory_bytes"}.Concat(manifest));
            File.WriteAllText(path+"/load.txt",room.profile.modelId+" "+room.profile.revision+" "+room.profile.source+
                " "+Application.unityVersion+" "+SystemInfo.graphicsDeviceName+"\nSwitch including scene reload ms "+elapsed+
                "\nCamera "+Screen.width+"x"+Screen.height+" renderers "+mesh.Length+" distinct materials "+
                room.Seating.GetComponentsInChildren<Renderer>().Select(x=>x.sharedMaterial).Distinct().Count());
            var root=new GameObject("Catalogue axle");
            root.transform.position=Vector3.right*15;
            E50Model.Build(root.transform,room.profile);
            var aim=new Vector3(0,.461f,.148f);
            void Shot(string id,Vector3 eye,Vector3 to,float fov=36) =>
                CapturePose("Review/"+id,root.transform.position+eye,root.transform.position+to,false,fov);
            for(int i=0;i<8;i++)
                Shot("view-"+(45*i),aim+Quaternion.Euler(0,i*45,0)*new Vector3(0,.305f,2.26f),aim);
            Shot("top",aim+new Vector3(0,2.26f,.0001f),aim);
            Shot("controls",new Vector3(.523f,.966f,.444f),new Vector3(.267f,.730f,.214f),42);
            Shot("rollers",new Vector3(.611f,.345f,.688f),new Vector3(.244f,.155f,.4f),42);
            Shot("hub",new Vector3(.839f,.236f,.091f),new Vector3(.273f,.16f,0),42);
            Shot("seam",new Vector3(.28f,.74f,.411f),new Vector3(.067f,.490f,.109f),42);
            Shot("rear",new Vector3(.49f,.874f,-1.093f),new Vector3(0,.702f,-.152f),42);
            Shot("foot",new Vector3(.18f,.451f,1.073f),new Vector3(0,.121f,.531f),42);
            Object.Destroy(root);
            yield return null;
            var cam=Camera.main.transform;
            CapturePose("Review/driver",cam.position,cam.position+cam.forward,false,Camera.main.fieldOfView);
            var ft=new FrameTiming[1];
            using(var stream=new StreamWriter(path+"/frames.csv"))
            {
                stream.WriteLine("frame,interval_ms,cpu_ms,gpu_ms,allocated_bytes,batches");
                for(int i=0;i<80;i++)
                {
                    FrameTimingManager.CaptureFrameTimings();
                    yield return null;
                    bool ok=FrameTimingManager.GetLatestTimings(1,ft)>0;
                    if(i<16) continue;
                    string cpu=ok && ft[0].cpuFrameTime>0?ft[0].cpuFrameTime.ToString("R",System.Globalization.CultureInfo.InvariantCulture):"";
                    string gpu=ok && ft[0].gpuFrameTime>0?ft[0].gpuFrameTime.ToString("R",System.Globalization.CultureInfo.InvariantCulture):"";
                    int batches=UnityEditor.UnityStats.batches;
                    stream.WriteLine(System.FormattableString.Invariant($"{i},{Time.unscaledDeltaTime*1000:R},{cpu},{gpu},{Profiler.GetTotalAllocatedMemoryLong()},{(batches>0?batches.ToString():"")}"));
                }
            }
        }
    }
}

#endif
