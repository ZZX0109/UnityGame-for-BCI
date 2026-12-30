using System.Collections;
using System.Text;
using System.Linq;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.TestTools;
using Neuralife.Integration;
using NUnit.Framework;
using System.IO;
public class H39PerformanceTests
{
    [UnityTest] public IEnumerator CameraFramesAndRelease()
    {
        int Count<T>() where T:UnityEngine.Object => Resources.FindObjectsOfTypeAll<T>().Count(o=>o.name.StartsWith("H39 ")||o.name=="B · 检查相机"||o.name.StartsWith("B39 "));
        int mats=Count<Material>(),cams=Count<Camera>(),colliders=Object.FindObjectsOfType<Collider>().Length;
        var rows=new StringBuilder("lod,sideCount,mode,sample,batches,draws,renderThreadNs,mainThreadNs,gcBytes\n");
        using var batches=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Batches Count");
        using var draws=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Draw Calls Count");
        using var render=ProfilerRecorder.StartNew(ProfilerCategory.Internal,"Render Thread");
        using var main=ProfilerRecorder.StartNew(ProfilerCategory.Internal,"Main Thread");
        using var gc=ProfilerRecorder.StartNew(ProfilerCategory.Memory,"GC Allocated In Frame");
        for(int lod=0;lod<=2;lod++)
        {
            using var p=new BWearPreview(false,lod);
            using var l=new BWearPreview(true,lod);
            foreach(int sides in new[]{1,2})foreach(int mode in new[]{0,7})
            for(int i=0;i<34;i++)
            {
                p.Sample(i/7);l.Sample(i/7);p.Station=4;
                if(sides==2)p.PairView(l,mode==7);else p.Render(mode,false);
                yield return null;
                if(i>=4)rows.AppendLine($"{lod},{sides},{mode},{i-4},{batches.LastValue},{draws.LastValue},{render.LastValue},{main.LastValue},{gc.LastValue}");
            }
        }
        yield return null;yield return null;
        string path=System.Environment.GetEnvironmentVariable("B_WEAR_OUT");
        if(!string.IsNullOrEmpty(path))File.WriteAllText(Path.Combine(path,"profiler.csv"),rows.ToString());
        Assert.AreEqual(cams,Count<Camera>());Assert.AreEqual(mats,Count<Material>());
        Assert.AreEqual(colliders,Object.FindObjectsOfType<Collider>().Length);
    }
}
