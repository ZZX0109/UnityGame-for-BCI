using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Neuralife.Integration;
using static System.FormattableString;

// Test the actual EX02 skin, including native proportions and the visual correctives.
// These are independent samples, never a source of controller input.
public class Arm7ContactTests
{
    sealed class Patch
    {
        public int[] Vertices;
        public int[] Indices;
        public int[] Segments;
        public Patch(SkinnedMeshRenderer target,H39Mount m,int finger)
        {
            var bones=target.bones;
            // Unity's legacy BoneWeight array is sorted by descending contribution.
            int Label(int index){
                var bone=bones[index];
                for(int joint=2;joint>=0;joint--)
                    if(bone && bone.IsChildOf(m.Fingers[finger,joint]))return joint+1;
                return 0;
            }
            var segment=target.sharedMesh.boneWeights.Select(w=>Label(w.boneIndex0)).ToArray();
            var triangles=target.sharedMesh.triangles;
            var points=new List<int>();
            var faces=new List<int>();
            var zones=new List<int>();
            var ids=new Dictionary<int,int>();
            for(int i=0;i<triangles.Length;i+=3){
                int a=segment[triangles[i]],b=segment[triangles[i+1]],c=segment[triangles[i+2]];
                int zone=Math.Min(a,Math.Min(b,c));
                if(zone<1)continue;
                zones.Add(zone);
                for(int j=i;j<i+3;j++){
                    int original=triangles[j];
                    if(!ids.TryGetValue(original,out var id)){
                        id=points.Count;ids[original]=id;points.Add(original);
                    }
                    faces.Add(id);
                }
            }
            Vertices=points.ToArray();Indices=faces.ToArray();Segments=zones.ToArray();
            Assert.Greater(Segments.Count(x=>x==3),40,"no distal triangles for digit "+finger);
        }
        public void Header(BinaryWriter file)
        {
            file.Write(Vertices.Length);file.Write(Segments.Length);
            foreach(int x in Indices)file.Write(x);
            foreach(int x in Segments)file.Write((byte)x);
            foreach(int i in Vertices)file.Write(i);
        }
    }
    static void Point(BinaryWriter file,Vector3 v){
        file.Write(v.x);file.Write(v.y);file.Write(v.z);
    }
    [Test] public void DynamicThumbGeometry()
    {
        if(Environment.GetEnvironmentVariable("ARM7_CONTACTS")!="1")Assert.Ignore("Opt in for the full EX02 surface export");
        string home=Arm7Tests.Root;
        using var manifest=new StreamWriter(Path.Combine(home,"contact-samples.csv"));
        manifest.WriteLine("side,size,pose,frame,alpha,otherDigit,proxyMm,cmc,mcp,ip,wire0,wire1,wire2,stroke4mm,fault");
        int faults=0;
        var areas=new[]{true,true,true};
        var skin=new Mesh();
        try{
            foreach(bool left in new[]{false,true})for(int size=0;size<3;size++){
                using var p=new BWearPreview(left,0,size,true);
                var m=p.Linkage;m.Detail=true;
                var target=p.Visuals[2].Target;
                string side=left?"L":"R",tag=side+"SML"[size];
                var patches=Enumerable.Range(0,5).Select(f=>new Patch(target,m,f)).ToArray();
                var q=new float[20];var from=new float[20];var to=new float[20];
                H39Motion.Pose(0,from);
                foreach(int id in new[]{6,7,8,9}){
                    H39Motion.Demonstration(id,to);
                    int other=id==7?1:id==8?3:0;
                    using var outFile=new BinaryWriter(File.Create(Path.Combine(home,tag+"-"+id+".pads")));
                    outFile.Write(1702);outFile.Write(201);outFile.Write(other);
                    patches[4].Header(outFile);patches[other].Header(outFile);
                    byte[] first=null;
                    for(int i=0;i<=200;i++){
                        float blend=Mathf.SmoothStep(0,1,Mathf.Min(i,200-i)*2.65f/200f);
                        for(int j=0;j<20;j++)q[j]=Mathf.Lerp(from[j],to[j],blend);
                        p.Animate(0,0,0,q,H39Motion.Wrist(id));
                        p.ShapeByPose(1,areas,true,q,0);
                        m.Update(5);if(m.Fault!="")faults++;
                        if(Environment.GetEnvironmentVariable("ARM7_VERIFY_CABLES")=="1"&&i%5==0&&i<=80){
                            H39DeliveryTests.Geometry(p,$"{tag}-{id:D2}-{i:D3}");
                            m.Update(5);
                        }
                        target.BakeMesh(skin,false);
                        var verts=skin.vertices;
                        var mat=target.transform.localToWorldMatrix;
                        using var bytes=new MemoryStream();
                        using var data=new BinaryWriter(bytes);
                        foreach(int f in new[]{4,other})
                            foreach(int j in patches[f].Vertices)Point(data,mat.MultiplyPoint3x4(verts[j]));
                        for(int k=0;k<3;k++){
                            float measured=0;
                            foreach(string part in new[]{" route"," exit"," end"," guide"," clamp"}){
                                var rod=m.Items["Cable"+k+part];
                                Assert.IsTrue(rod.enabled);
                                var pose=rod.transform;
                                Point(data,pose.TransformPoint(-.5f*Vector3.forward));
                                Point(data,pose.TransformPoint(.5f*Vector3.forward));
                                data.Write(.5f*pose.lossyScale.x);
                                if(part!=" guide"&&part!=" clamp")measured+=pose.lossyScale.z*1000;
                            }
                            Assert.Less(Mathf.Abs(measured-m.CableMm[k]),.001f);
                        }
                        var sample=bytes.ToArray();outFile.Write(sample);
                        if(i==0)first=sample;
                        if(i==200)CollectionAssert.AreEqual(first,sample,tag+" "+id+" return");
                        Vector3 Pad(int j)=>Vector3.Lerp(m.Fingers[j,2].position,m.Fingers[j,3].position,id==9&&j==0?.25f:.82f);
                        var gap=Vector3.Distance(Pad(4),Pad(other))*1000;
                        manifest.WriteLine(Invariant($"{side},{"SML"[size]},{id},{i},{blend:R},{other},{gap:R},{m.ThumbSpread:R},{m.ThumbMcp:R},{m.ThumbFlex:R},{m.CableMm[0]:R},{m.CableMm[1]:R},{m.CableMm[2]:R},{m.Chains[3].Stroke:R},{m.Fault}"));
                    }
                }
            }
        }finally{BWearPreview.Release(skin);}
        Assert.Zero(faults,"See contact-samples.csv for every individual mechanism fault.");
    }
}
