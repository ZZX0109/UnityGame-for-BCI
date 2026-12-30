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
        using var anchors=new StreamWriter(Path.Combine(home,"saddle.csv"));
        anchors.WriteLine("side,size,bone,x,y,z,rightX,rightY,rightZ,upX,upY,upZ,forwardX,forwardY,forwardZ");
        int faults=0;
        var areas=new[]{true,true,true};
        var skin=new Mesh();
        try{
            foreach(bool left in new[]{false,true})for(int size=0;size<3;size++){
                using var p=new BWearPreview(left,0,size,true);p.FineHand(true);
                var m=p.Linkage;m.Detail=true;
                var target=p.Visuals[2].Target;
                string side=left?"L":"R",tag=side+"SML"[size];
                var patches=Enumerable.Range(0,5).Select(f=>new Patch(target,m,f)).ToArray();
                if(!left&&size==1&&Environment.GetEnvironmentVariable("ARM7_SEARCH")=="1")SweepTargets(p,patches,skin);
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
                        if(id==8){
                            p.Oppose(blend);
                            if(i==100)foreach(var node in new[]{m.Fingers[4,0].parent,m.Fingers[4,0],m.Fingers[3,0],m.Fingers[4,3],m.Fingers[3,3]}){
                                var pos=1000*node.position;var x=m.Frame*Vector3.right;var y=m.Frame*Vector3.up;var z=m.Frame*Vector3.forward;
                                anchors.WriteLine(Invariant($"{side},{"SML"[size]},{node.name},{pos.x:R},{pos.y:R},{pos.z:R},{x.x:R},{x.y:R},{x.z:R},{y.x:R},{y.y:R},{y.z:R},{z.x:R},{z.y:R},{z.z:R}"));
                            }
                        }
                        p.ShapeByPose(1,areas,true,q,0);
                        m.Update(5);if(m.Fault!="")faults++;
                        if(Environment.GetEnvironmentVariable("ARM7_VERIFY_CABLES")=="1"&&i<=80&&(i%5==0||(id==8&&i>=50))){
                            Directory.CreateDirectory(Path.Combine(home,"Pinch"));
                            H39DeliveryTests.Geometry(p,$"Pinch/{tag}-{id:D2}-{i:D3}");
                            m.Update(5);
                        }
                        target.BakeMesh(skin,true);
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
    static float ValidateSkin(SkinnedMeshRenderer target,Mesh baked,bool accountForScale)
    {
        // Independent CPU skinning of selected original vertices prevents applying the
        // imported mesh object's scale twice (notably 0.152 and mirrored transforms).
        target.BakeMesh(baked,accountForScale);
        var mesh=target.sharedMesh;
        var src=mesh.vertices;var weights=mesh.boneWeights;
        var delta=new Vector3[src.Length];
        for(int i=0;i<mesh.blendShapeCount;i++){
            float w=target.GetBlendShapeWeight(i);
            if(w==0)continue;
            Assert.AreEqual(1,mesh.GetBlendShapeFrameCount(i));
            mesh.GetBlendShapeFrameVertices(i,0,delta,null,null);
            for(int j=0;j<src.Length;j++)src[j]+=delta[j]*(w/mesh.GetBlendShapeFrameWeight(i,0));
        }
        var bp=mesh.bindposes;
        var bones=target.bones;
        var transforms=bones.Select((b,i)=>b?b.localToWorldMatrix*bp[i]:Matrix4x4.identity).ToArray();
        var pts=baked.vertices;var mat=target.transform.localToWorldMatrix;
        float worst=0;var tri=mesh.triangles;
        for(int j=0;j<tri.Length;j+=113){
            int n=tri[j];
            var w=weights[n];
            Vector3 At(int i)=>transforms[i].MultiplyPoint3x4(src[n]);
            var world=w.weight0*At(w.boneIndex0)+w.weight1*At(w.boneIndex1)+w.weight2*At(w.boneIndex2)+w.weight3*At(w.boneIndex3);
            worst=Mathf.Max(worst,1000*Vector3.Distance(world,mat.MultiplyPoint3x4(pts[n])));
        }
        return worst;
    }
    [Test] public void ConfirmBakeUnits()
    {
        using var file=new StreamWriter(Path.Combine(Arm7Tests.Root,"skin-units.csv"));
        file.WriteLine("side,size,pose,part,xScale,falseErrorMm,trueErrorMm");
        var baked=new Mesh();
        float worst=0;
        try{
            foreach(bool left in new[]{false,true})for(int size=0;size<3;size++){
                using var p=new BWearPreview(left,0,size,true);p.FineHand(true);
                foreach(int id in new[]{0,6,7,8,9}){
                    var q=new float[20];H39Motion.Demonstration(id,q);
                    p.Animate(0,0,0,q,H39Motion.Wrist(id));
                    p.ShapeByPose(1,new[]{true,true,true},true,q,0);
                    for(int j=0;j<3;j++){
                        var target=p.Visuals[j].Target;
                        var off=ValidateSkin(target,baked,false);var on=ValidateSkin(target,baked,true);
                        file.WriteLine(Invariant($"{(left?"L":"R")},{"SML"[size]},{id},{j},{target.transform.lossyScale.x:R},{off:R},{on:R}"));
                        worst=Mathf.Max(worst,on);
                    }
                }
            }
        }finally{BWearPreview.Release(baked);}
        Assert.Less(worst,.01f);
    }
    static void SweepTargets(BWearPreview p,Patch[] patches,Mesh skin)
    {
        var target=p.Visuals[2].Target;
        using var log=new StreamWriter(Path.Combine(Arm7Tests.Root,"variants.csv"));
        log.WriteLine("pose,channel,value,strokeMm,valid");
        foreach(var id in new[]{7,8}){
            var other=id==7?1:3;
            using var data=new BinaryWriter(File.Create(Path.Combine(Arm7Tests.Root,id+".sweep")));
            patches[4].Header(data);patches[other].Header(data);
            var q=new float[20];
            foreach(var channel in new[]{0,1,2,3,4+4*other,5+4*other,6+4*other,7+4*other}){
                H39Motion.Demonstration(id,q);
                float start=q[channel];
                for(int i=0;i<=20;i++){
                    q[channel]=i==0?start:(i-1)/19f;
                    p.Animate(0,0,0,q,Quaternion.identity);
                    p.ShapeByPose(1,new[]{true,true,true},true,q,0);
                    p.Linkage.Update(5);target.BakeMesh(skin,true);
                    var verts=skin.vertices;
                    var mat=target.transform.localToWorldMatrix;
                    foreach(var digit in new[]{4,other})
                        foreach(var j in patches[digit].Vertices)Point(data,mat.MultiplyPoint3x4(verts[j]));
                    log.WriteLine(Invariant($"{id},{channel},{q[channel]:R},{p.Linkage.Chains[other].Stroke:R},{p.Linkage.Fault==""}"));
                }
            }
        }
    }
}
