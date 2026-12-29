#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace Neuralife.Wheelchair.Tests
{
    public partial class IndoorTests
    {
        // Double-sided segment test on visible baked rider triangles. This is
        // a centre ray to the grip, not a visibility percentage or XR eye test.
        static void PoseRayDepth(Vector3 eye, Vector3 grip, Vector3[] v, int[] triangles, Camera camera, ref float? nearest)
        {
            var dir=(grip-eye).normalized;
            float length=(grip-eye).magnitude;
            float cosine=Vector3.Dot(dir,camera.transform.forward);
            for(int i=0;i<triangles.Length;i+=3)
            {
                var a=v[triangles[i]];
                var edge=v[triangles[i+1]]-a;
                var other=v[triangles[i+2]]-a;
                var normal=Vector3.Cross(dir,other);
                float det=Vector3.Dot(edge,normal);
                if(Mathf.Abs(det)<1e-10f)continue;
                var t=eye-a;
                float u=Vector3.Dot(t,normal)/det;
                if(u<0 || u>1)continue;
                var q=Vector3.Cross(t,edge);
                float w=Vector3.Dot(dir,q)/det;
                if(w<0 || u+w>1)continue;
                float depth=Vector3.Dot(other,q)/det;
                float z=depth*cosine;
                if(depth>0 && z>camera.nearClipPlane && depth<length && (!nearest.HasValue || z<nearest))
                    nearest=z;
            }
        }

        // Evaluate the actual rounded surface under sampled vertices. A negative
        // result means a sampled point lies below a surface at the same X,Z.
        // This directional check cannot certify a watertight intersection volume.
        static float? SurfaceGap(MeshFilter filter, IEnumerable<Vector3> points, Bounds patch)
        {
            var vertices=filter.sharedMesh.vertices;
            var indices=filter.sharedMesh.triangles;
            var samples=points.Select(filter.transform.InverseTransformPoint)
                .Where(v=>patch.Contains(v)).ToArray();
            float result=float.PositiveInfinity;
            for(int i=0;i<indices.Length;i+=3)
            {
                var a=vertices[indices[i]];
                var b=vertices[indices[i+1]];
                var c=vertices[indices[i+2]];
                if(!patch.Contains((a+b+c)/3))continue;
                var u=b-a;
                var v=c-a;
                float det=u.x*v.z-u.z*v.x;
                if(Mathf.Abs(det)<1e-11f)continue;
                float x0=Mathf.Min(a.x,Mathf.Min(b.x,c.x)),x1=Mathf.Max(a.x,Mathf.Max(b.x,c.x));
                float z0=Mathf.Min(a.z,Mathf.Min(b.z,c.z)),z1=Mathf.Max(a.z,Mathf.Max(b.z,c.z));
                foreach(var p in samples)
                {
                    if(p.x<x0 || p.x>x1 || p.z<z0 || p.z>z1)continue;
                    var d=p-a;
                    float s=(d.x*v.z-d.z*v.x)/det;
                    float t=(u.x*d.z-u.z*d.x)/det;
                    if(s>=0 && t>=0 && s+t<=1) result=Mathf.Min(result,d.y-s*u.y-t*v.y);
                }
            }
            return float.IsInfinity(result)?(float?)null:result;
        }

        [UnityTest]
        public IEnumerator E50PoseAuditAndViewTransitions()
        {
            yield return LoadE50();
            var rig=room.Seating;
            var camera=Camera.main;
            var p=room.profile;
            var rows=new List<string>{
                "rider,state,view,side,source,authorized,grip_in_view,body_on_ray,hands_on_ray,environment_on_ray,"+
                "cap_in_view,cap_body_on_ray,cap_hands_on_ray,grip_body_z_m,grip_hands_z_m,cap_body_z_m,cap_hands_z_m,near_z_m,"+
                "camera_step_m,camera_step_deg,hip_anchor_m,shoulder_down_deg,elbow_flex_deg,knee_flex_deg,"+
                "wrist_to_hand_centroid_deg,forearm_m,wrist_anchor_m,hand_centroid_to_grip_m,nearest_hand_vertex_to_grip_m,"+
                "wrist_to_pad_box_m,sole_gap_proxy_m,sole_below_plane_proxy_m,hand_arm_vertical_m,shoe_plate_vertical_m,actual_penetration"
            };
            var lengths=new Dictionary<string,float>();
            var hips=new Dictionary<string,Vector3>();
            var mesh=new Mesh();
            var gaps=new List<string>();
            room.enabled=false;
            room.SendMessage("LateUpdate");
            var prev=new Pose(camera.transform.position,camera.transform.rotation);
            void Sample(string name,string phase)
            {
                var eye=camera.transform.position;
                var grip=rig.grip.position;
                var top=rig.handle.Find("Top").position;
                bool Inside(Vector3 p)
                {
                    var vp=camera.WorldToViewportPoint(p);
                    return vp.z>camera.nearClipPlane && vp.x>=0 && vp.x<=1 && vp.y>=0 && vp.y<=1;
                }
                bool wall=Physics.Linecast(camera.ViewportPointToRay(camera.WorldToViewportPoint(grip)).origin,grip,1,QueryTriggerInteraction.Ignore);
                float? body=null,hand=null,capBody=null,capHand=null;
                void Trace(Vector3[] vertices,int[] triangles,bool isHand)
                {
                    if(isHand)
                    {
                        PoseRayDepth(eye,grip,vertices,triangles,camera,ref hand);
                        PoseRayDepth(eye,top,vertices,triangles,camera,ref capHand);
                    }
                    else
                    {
                        PoseRayDepth(eye,grip,vertices,triangles,camera,ref body);
                        PoseRayDepth(eye,top,vertices,triangles,camera,ref capBody);
                    }
                }
                var points=new Dictionary<string,Vector3[]>();
                if(name!="empty")
                {
                    foreach(var skin in axle.GetComponentsInChildren<SkinnedMeshRenderer>())
                    {
                        if(!skin.enabled)continue;
                        mesh.Clear();
                        // With useScale=false the posed vertices already include the
                        // FBX scale. Applying TransformPoint here scales the rider twice.
                        skin.BakeMesh(mesh,false);
                        var toWorld=Matrix4x4.TRS(skin.transform.position,skin.transform.rotation,Vector3.one);
                        var vertices=mesh.vertices;
                        for(int j=0;j<vertices.Length;j++)
                            vertices[j]=toWorld.MultiplyPoint3x4(vertices[j]);
                        if(phase=="hold")
                        {
                            var area=new Bounds(vertices[0],Vector3.zero);
                            foreach(var v in vertices)area.Encapsulate(v);
                            Debug.Log($"[PoseAudit] {name} {skin.name} world bounds {area} scale {skin.transform.lossyScale}");
                            if(skin.name=="Performance")
                                Assert.That(area.size.y,Is.InRange(.7f,1.6f),"Seated mesh world scale");
                        }
                        points[skin.name]=vertices;
                        Trace(vertices,mesh.triangles,skin.name.StartsWith("Elena"));
                    }
                    // A rest hand with no blend shapes may import as a static mesh.
                    foreach(var part in axle.GetComponentsInChildren<MeshFilter>())
                    {
                        if(part.name!="Elena_L" && part.name!="Elena_R")continue;
                        // The imported Elena_L rest mesh is GPU-only at runtime.
                        // Editor read-only access preserves the importer's memory policy.
                        using var data=UnityEditor.MeshUtility.AcquireReadOnlyMeshData(part.sharedMesh);
                        var handMesh=data[0];
                        using var local=new NativeArray<Vector3>(handMesh.vertexCount,Allocator.Temp);
                        handMesh.GetVertices(local);
                        var vertices=new Vector3[handMesh.vertexCount];
                        for(int j=0;j<vertices.Length;j++)vertices[j]=part.transform.TransformPoint(local[j]);
                        points[part.name]=vertices;
                        for(int j=0;j<handMesh.subMeshCount;j++)
                        {
                            using var indices=new NativeArray<int>(handMesh.GetSubMesh(j).indexCount,Allocator.Temp);
                            handMesh.GetIndices(indices,j,true);
                            Trace(vertices,indices.ToArray(),true);
                        }
                    }
                }
                if(room.Perspective==WheelchairIndoor.ViewMode.Driver && name!="empty")
                {
                    Assert.AreEqual(name=="Atlas"?.075f:.035f,camera.nearClipPlane,.00001f);
                    Assert.IsTrue(Inside(grip) && Inside(top));
                    Assert.IsFalse(body.HasValue || capBody.HasValue,$"{name} {phase} blocked by rider at {body} / {capBody} m");
                }
                string Common(string side)=>System.FormattableString.Invariant(
                    $"{name},{phase},{room.Perspective},{side},simulated_mouse,{room.Authorized},{Inside(grip)},{body.HasValue},{hand.HasValue},{wall},{Inside(top)},{capBody.HasValue},{capHand.HasValue},{body:F6},{hand:F6},{capBody:F6},{capHand:F6},{camera.nearClipPlane:F6},{Vector3.Distance(eye,prev.position):F6},{Quaternion.Angle(camera.transform.rotation,prev.rotation):F5}");
                if(name=="empty")rows.Add(Common("none")+new string(',',15)+"unobserved");
                else
                {
                    if((phase=="hold" || phase=="park") && !string.IsNullOrEmpty(evidence) &&
                        SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Null)
                    {
                        string folder=Path.Combine(evidence,"Review");
                        Directory.CreateDirectory(folder);
                        var previous=RenderTexture.active;
                        var original=camera.targetTexture;
                        var rt=RenderTexture.GetTemporary(Screen.width,Screen.height,24);
                        var pixels=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
                        try
                        {
                            camera.targetTexture=rt;
                            camera.Render();
                            RenderTexture.active=rt;
                            pixels.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                            pixels.Apply();
                            File.WriteAllBytes(Path.Combine(folder,name+"-"+phase+".png"),pixels.EncodeToPNG());
                        }
                        finally
                        {
                            camera.targetTexture=original;
                            RenderTexture.active=previous;
                            RenderTexture.ReleaseTemporary(rt);
                            Object.Destroy(pixels);
                        }
                    }
                    var bones=axle.GetComponentsInChildren<Transform>();
                    Transform Bone(string id)=>bones.Single(t=>t.name==id);
                    Assert.IsTrue(bones.Any(t=>t.name.StartsWith(name+"Rider")),name);
                    var hip=axle.InverseTransformPoint((Bone("thigh_l").position+Bone("thigh_r").position)*.5f);
                    if(!hips.ContainsKey(name))hips[name]=hip;
                    Assert.Less(Vector3.Distance(hips[name],hip),.0001f,"Seated hip drift");
                    float hipOffset=Vector3.Distance(hip,axle.InverseTransformPoint(rig.pelvis.position));
                    for(int i=0;i<2;i++)
                    {
                        var side=i==0?"_l":"_r";
                        Vector3 At(string id)=>Bone(id+side).position;
                        var upper=At("lowerarm")-At("upperarm");
                        var fore=At("hand")-At("lowerarm");
                        var thigh=At("calf")-At("thigh");
                        var shin=At("foot")-At("calf");
                        string key=name+side;
                        if(!lengths.ContainsKey(key))lengths[key]=fore.magnitude;
                        Assert.AreEqual(lengths[key],fore.magnitude,.0001f,"Forearm stretch");
                        var vertices=points["Elena"+side.ToUpperInvariant()];
                        var centre=vertices.Aggregate(Vector3.zero,(a,b)=>a+b)/vertices.Length;
                        float closest=vertices.Min(v=>Vector3.Distance(v,grip));
                        float shoulder=Vector3.Angle(-axle.up,upper), elbow=Vector3.Angle(upper,fore);
                        float knee=Vector3.Angle(thigh,shin),wrist=Vector3.Angle(fore,centre-At("hand"));
                        // Broad geometric regression bounds only. No medical ROM claims.
                        Assert.That(knee,Is.InRange(1f,179f));
                        Assert.That(elbow,Is.InRange(1f,179f));
                        Assert.That(wrist,Is.InRange(0f,180f));
                        float wristError=Vector3.Distance(At("hand"),rig.wrists[i].position);
                        var c=p.controllerOrigin;
                        float front=c.z-(i==0?.036f:.065f);
                        var pad=new Bounds(new Vector3((2*i-1)*c.x,c.y-.019f,(front-.115f)/2),
                            new Vector3(.09f,.040f,front+.115f));
                        float padGap=Mathf.Sqrt(pad.SqrDistance(axle.InverseTransformPoint(At("hand"))));
                        var foot=rig.soles[i];
                        float depth=p.length-p.rearExtent-p.soleRight.z;
                        float y=points["Performance"].Select(v=>foot.InverseTransformPoint(v))
                            .Where(v=>Mathf.Abs(v.x)<=.085f && Mathf.Abs(v.z)<=depth)
                            .Min(v=>v.y);
                        var armPatch=pad;
                        armPatch.SetMinMax(pad.min,pad.max+Vector3.up*.25f);
                        var arm=rig.GetComponent<E50Model>().transform.Find("Frame").GetComponent<MeshFilter>();
                        var plate=rig.hinges[i].GetComponent<MeshFilter>();
                        var solePatch=new Bounds(foot.localPosition,new Vector3(.17f,.56f,2*depth));
                        var armGap=SurfaceGap(arm,vertices,armPatch);
                        var soleGap=SurfaceGap(plate,points["Performance"],solePatch);
                        if(!soleGap.HasValue)
                            gaps.Add($"{key} {phase} anchor {foot.position:F5}, ankle {At("foot"):F5}, lowest {y:F5}, mesh {plate.sharedMesh.bounds}, patch {solePatch}");
                        rows.Add(Common(side.Substring(1))+System.FormattableString.Invariant(
                            $",{hipOffset:F6},{shoulder:F4},{elbow:F4},{knee:F4},{wrist:F4},{fore.magnitude:F6},{wristError:F6},{Vector3.Distance(centre,grip):F6},{closest:F6},{padGap:F6},{Mathf.Max(0,y):F6},{Mathf.Max(0,-y):F6},{armGap:F6},{soleGap:F6},unobserved"));
                    }
                }
                prev=new Pose(eye,camera.transform.rotation);
            }
            try
            {
                // Empty reference omits rider meshes from the ray query only.
                Sample("empty","reference");
                WithMouse(step=>
                {
                    foreach(string name in new[]{"Atlas","Iris"})
                    {
                        if(name=="Iris")
                        {
                            step(Vector2.zero,false,Key.H);
                            step(Vector2.zero,false);
                            step(Vector2.zero);
                        }
                        Assert.IsTrue(room.Authorized);
                        Sample(name,"hold");
                        step(Vector2.up,count:6);
                        Sample(name,"forward");
                        step(Vector2.right,count:3);
                        Sample(name,"right");
                        step(Vector2.left,count:3);
                        Sample(name,"left");
                        step(Vector2.zero,false,count:45);
                        Assert.IsFalse(room.Authorized);
                        Sample(name,"park");
                        var start=prev;
                        foreach(var mode in new[]{WheelchairIndoor.ViewMode.Follow,WheelchairIndoor.ViewMode.Mechanism,
                            WheelchairIndoor.ViewMode.Rider,WheelchairIndoor.ViewMode.Driver})
                        {
                            step(Vector2.zero,false,Key.V);
                            step(Vector2.zero,false);
                            Assert.AreEqual(mode,room.Perspective);
                            Sample(name,"switch");
                        }
                        Assert.Less(Vector3.Distance(start.position,prev.position),.0001f);
                        Assert.Less(Quaternion.Angle(start.rotation,prev.rotation),.1f);
                    }
                });
                if(!string.IsNullOrEmpty(evidence))
                {
                    string folder=Path.Combine(evidence,"Review");
                    Directory.CreateDirectory(folder);
                    File.WriteAllLines(Path.Combine(folder,"pose.csv"),rows);
                }
                Assert.IsEmpty(gaps,"No sampled shoe vertex projects onto footplate\n"+string.Join("\n",gaps));
            }
            finally { Object.Destroy(mesh); }
        }
    }
}
#endif
