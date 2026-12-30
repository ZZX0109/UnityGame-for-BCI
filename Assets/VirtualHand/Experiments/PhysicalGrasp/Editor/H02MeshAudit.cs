using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Neuralife.LowerLimb.Editor
{
    // Batch validation reads the saved prefab, not the importer instance.
    // Only numerically measured skin, joint and LOD data is reported here.
    internal static class H02MeshAudit
    {
        static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
        static string Side(int i)=>i==0?"L":"R";
        static string Mm(float value)=>(value*1000).ToString("F5",Invariant);
        static string Vec(Vector3 value)=>string.Format(Invariant,"{0:F7},{1:F7},{2:F7}",value.x,value.y,value.z);
        static string Csv(string s)=>s.Replace(',','_').Replace('\r',' ').Replace('\n',' ');

        internal static void Write(string output,string[] roles)
        {
            using var joints=New("joints.csv");
            using var lod=New("lod.csv");
            using var materials=New("materials.csv");
            using var channels=New("shapes.csv");
            using var rows=New("h02-feet.csv");
            using var summary=New("h02-summary.csv");
            StreamWriter New(string name)=>new StreamWriter(new FileStream(Path.Combine(output,name),
                FileMode.CreateNew,FileAccess.Write,FileShare.Read));
            joints.WriteLine("body,side,landmark,bone,parent,centerX_m,centerY_m,centerZ_m,bindX,bindY,bindZ,bindW,childDistance_mm,control,axisLocalX,axisLocalY,axisLocalZ");
            lod.WriteLine("body,level,renderer,vertices,triangles,submeshes,bones,blendshapes,maxInfluences,maxWeightError,unweighted,uv0,normals,tangents,relativeHeight");
            materials.WriteLine("body,level,renderer,slot,name,color,normal,roughness,ao,opacity");
            channels.WriteLine("body,level,renderer,name,frames,neutralWeight");
            rows.WriteLine("body,trial,driven,frame,foot,locked,bakedFloor_mm,probeFloor_mm,lockedSlipXZ_mm,ikError_mm,limitMask,overlapHint,requestedKnee_deg,appliedKnee_deg,ankleOffsetError_mm,heelSlipXZ_mm,forefootSlipXZ_mm");
            summary.WriteLine("body,trial,driven,samples,lockedFootSamples,minAllFeet_mm,minLocked_mm,maxLockedGap_mm,maxSlipXZ_mm,maxProbeMismatch_mm,maxIKError_mm,overlapHintFrames,limitedFrames,maxAnkleOffsetError_mm,lockedPenetrationWithin2mm,lockedSlipWithin5mm,maxHeelSlipXZ_mm,maxForefootSlipXZ_mm,maxAllLandmarksSlipXZ_mm");
            foreach(string role in roles)
            {
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(H02Build.Prefab(role));
                if(!prefab)throw new InvalidDataException("Missing generated H02 prefab "+role);
                var go=Object.Instantiate(prefab);
                var baked=new Mesh();
                try
                {
                    var rig=go.GetComponent<AvatarRigAdapter>();
                    rig.Initialize();
                    rig.detail.ForceLOD(0);
                    Mapping(role,rig,joints);
                    Inventory(role,rig,lod,materials,channels);
                    Motions(role,rig,baked,summary,rows);
                }
                finally {Object.DestroyImmediate(baked);Object.DestroyImmediate(go);}
            }
            Debug.Log("[H02] Calibrations and continuous skinned motion samples saved to "+output);
        }

        static void Mapping(string role,AvatarRigAdapter rig,StreamWriter writer)
        {
            void Row(string side,string label,Transform bone,Transform next,string control,Vector3 axis)
            {
                Quaternion q=bone.rotation;
                string length=next?Mm(Vector3.Distance(next.position,bone.position)):"";
                writer.WriteLine(FormattableString.Invariant(
                    $"{role},{side},{label},{Csv(bone.name)},{Csv(bone.parent.name)},{Vec(bone.position)},{q.x:F8},{q.y:F8},{q.z:F8},{q.w:F8},{length},{control},{Vec(bone.InverseTransformDirection(axis))}"));
            }
            rig.ApplyTrial(0,0);
            Row("C","pelvis",rig.skin.pelvis,rig.skin.spine,"pitch",Vector3.right);
            Row("C","spine",rig.skin.spine,rig.skin.head,"lean",Vector3.right);
            Row("C","head",rig.skin.head,null,"yaw",Vector3.up);
            for(int i=0;i<2;i++)
            {
                var leg=rig.Leg(i);
                string s=Side(i);
                int sign=i==0?-1:1;
                Row(s,"hip",leg.hip,leg.knee,"flex",Vector3.left);
                Row(s,"hip",leg.hip,leg.knee,"abduct",sign*Vector3.forward);
                Row(s,"hip",leg.hip,leg.knee,"external",sign*(leg.hip.position-leg.knee.position).normalized);
                Row(s,"knee",leg.knee,leg.ankle,"flex",Vector3.right);
                Row(s,"ankle",leg.ankle,leg.toe,"dorsiflex",Vector3.left);
                Row(s,"ankle",leg.ankle,leg.toe,"invert",sign*Vector3.back);
                Row(s,"toe",leg.toe,null,"forefoot",Vector3.left);
                var arm=i==0?rig.leftArm:rig.rightArm;
                Row(s,"shoulder",arm.shoulder,arm.elbow,"swing",Vector3.left);
                Row(s,"elbow",arm.elbow,arm.wrist,"bend",Vector3.left);
                Row(s,"wrist",arm.wrist,null,"localX",arm.wrist.right);
            }
        }

        static void Inventory(string role,AvatarRigAdapter rig,StreamWriter detail,
            StreamWriter materials,StreamWriter channels)
        {
            LOD[] levels=rig.detail.GetLODs();
            if(levels.Length!=3)throw new InvalidDataException(role+" needs three LOD levels");
            var all=new HashSet<Renderer>();
            for(int level=0;level<levels.Length;level++)
            {
                int total=0;
                foreach(var renderer in levels[level].renderers)
                {
                    if(!renderer || !all.Add(renderer))throw new InvalidDataException("Missing or duplicated LOD renderer");
                    SkinnedMeshRenderer sm=renderer as SkinnedMeshRenderer;
                    var mesh=sm?sm.sharedMesh:renderer.GetComponent<MeshFilter>().sharedMesh;
                    int triangles=0;
                    for(int sub=0;sub<mesh.subMeshCount;sub++)triangles+=(int)mesh.GetIndexCount(sub)/3;
                    int unweighted=0,maxBones=0;
                    float error=0;
                    if(sm)
                    {
                        foreach(var w in mesh.boneWeights)
                        {
                            int n=(w.weight0>0?1:0)+(w.weight1>0?1:0)+(w.weight2>0?1:0)+(w.weight3>0?1:0);
                            maxBones=Math.Max(n,maxBones);
                            if(n==0)unweighted++;
                            error=Mathf.Max(error,Mathf.Abs(1-(w.weight0+w.weight1+w.weight2+w.weight3)));
                        }
                        if(sm.bones.Length!=mesh.bindposes.Length || sm.bones.Any(t=>!t) || unweighted!=0 || error>.001f)
                            throw new InvalidDataException("H02 invalid skin "+sm.name);
                    }
                    total+=triangles;
                    detail.WriteLine(FormattableString.Invariant(
                        $"{role},{level},{Csv(renderer.name)},{mesh.vertexCount},{triangles},{mesh.subMeshCount},{(sm?sm.bones.Length:0)},{mesh.blendShapeCount},{maxBones},{error:F8},{unweighted},{mesh.uv.Length},{mesh.normals.Length},{mesh.tangents.Length},{levels[level].screenRelativeTransitionHeight:F4}"));
                    var mats=renderer.sharedMaterials;
                    for(int j=0;j<mats.Length;j++)
                    {
                        var m=mats[j];
                        if(!m || !m.shader)throw new InvalidDataException("H02 broken material reference "+renderer.name);
                        var paths=new[]{"_MainTex","_BumpMap","_RoughnessMap","_OcclusionMap","_OpacityMap"}
                            .Select(id=>m.GetTexture(id)).Select(texture=>texture?Csv(AssetDatabase.GetAssetPath(texture)):"");
                        materials.WriteLine($"{role},{level},{Csv(renderer.name)},{j},{Csv(m.name)},{string.Join(",",paths)}");
                    }
                    for(int j=0;j<mesh.blendShapeCount;j++)
                        channels.WriteLine(FormattableString.Invariant(
                            $"{role},{level},{Csv(renderer.name)},{Csv(mesh.GetBlendShapeName(j))},{mesh.GetBlendShapeFrameCount(j)},{sm.GetBlendShapeWeight(j):F5}"));
                }
                Debug.Log($"[H02 LOD] {role} LOD{level} {total} triangles");
            }
            if(all.Count!=rig.skin.GetComponentsInChildren<Renderer>(true).Length)
                throw new InvalidDataException(role+" unassigned LOD renderer");
        }

        // Same centreline warning as LL01. This is not a triangle intersection test.
        static bool Overlap(AvatarRigAdapter rig)
        {
            Vector3 Point(LegBinding l,int k)=>k<=5?Vector3.Lerp(l.hip.position,l.knee.position,k*.2f):
                Vector3.Lerp(l.knee.position,l.ankle.position,(k-5)*.2f);
            for(int i=1;i<=10;i++)
            for(int j=1;j<=10;j++)
            {
                float radius=(i<5?.063f:.041f)+(j<5?.063f:.041f);
                if((Point(rig.skin.left,i)-Point(rig.skin.right,j)).sqrMagnitude<radius*radius)return true;
            }
            return false;
        }

        static void Motions(string role,AvatarRigAdapter rig,Mesh baked,StreamWriter summary,StreamWriter rows)
        {
            var skin=rig.skin.surface;
            var bones=skin.bones;
            var weights=skin.sharedMesh.boneWeights;
            var vertices=new List<Vector3>(weights.Length);
            var soleIndices=new int[2][];
            // Fix three material points per side in the standing mesh. A single
            // lowest vertex can hide a slipping heel if it lies under the toes.
            var markers=new int[2,3];
            skin.BakeMesh(baked,false);
            baked.GetVertices(vertices);
            var standing=Matrix4x4.TRS(skin.transform.position,skin.transform.rotation,Vector3.one);
            for(int i=0;i<2;i++)
            {
                var foot=rig.Leg(i).ankle;
                soleIndices[i]=Enumerable.Range(0,weights.Length)
                    .Where(n=>bones[weights[n].boneIndex0].IsChildOf(foot)).ToArray();
                var along=Vector3.ProjectOnPlane(rig.Leg(i).toe.position-foot.position,Vector3.up).normalized;
                float Length(int k)=>Vector3.Dot(standing.MultiplyPoint3x4(vertices[k]),along);
                float first=soleIndices[i].Min(Length), last=soleIndices[i].Max(Length);
                var lowToHigh=soleIndices[i].OrderBy(k=>standing.MultiplyPoint3x4(vertices[k]).y).ToArray();
                markers[i,0]=lowToHigh[0];
                markers[i,1]=lowToHigh.First(k=>Length(k)<=Mathf.Lerp(first,last,.3f));
                markers[i,2]=lowToHigh.First(k=>Length(k)>=Mathf.Lerp(first,last,.6f));
            }
            for(int index=0;index<H02Motion.Count;index++)
            {
                bool single=index>=3&&index<=9||index==12||index==13;
                for(int dir=0;dir<(single?2:1);dir++)
                {
                    bool right=dir==1;
                    string trial=H02Motion.Name(index),driven=single?Side(dir):"both";
                    var anchors=new Vector2?[2,3];
                    int locked=0,limited=0,overlap=0;
                    float minAll=float.PositiveInfinity,minLocked=minAll,slip=0,gap=0,mismatch=0,ik=0,ankle=0,heel=0,front=0;
                    for(int f=0;f<=60;f++)
                    {
                        float t=f/60f;
                        var frame=H02Motion.Sample(index,t,right);
                        rig.ApplyTrial(index,t,right);
                        if(!rig.InputValid)throw new InvalidDataException("Invalid H02 motion "+trial);
                        skin.BakeMesh(baked,false);
                        baked.GetVertices(vertices);
                        // BakeMesh(false) already includes the renderer scale.
                        var basis=Matrix4x4.TRS(skin.transform.position,skin.transform.rotation,Vector3.one);
                        bool crossing=Overlap(rig);
                        if(crossing)overlap++;
                        if(rig.Limited(0)||rig.Limited(1))limited++;
                        for(int i=0;i<2;i++)
                        {
                            float floor=float.PositiveInfinity;
                            int low=-1;
                            foreach(int k in soleIndices[i])
                            {
                                float y=basis.MultiplyPoint3x4(vertices[k]).y;
                                if(y<floor){low=k;floor=y;}
                            }
                            if(low<0 || !float.IsFinite(floor))throw new InvalidDataException("Nonfinite baked foot");
                            float observed=rig.Measure(i,out _);
                            mismatch=Mathf.Max(mismatch,Mathf.Abs(floor-observed));
                            bool support=i==0?frame.lockLeft:frame.lockRight;
                            float drift=0,heelSlip=0,frontSlip=0;
                            if(support)
                            {
                                locked++;
                                minLocked=Mathf.Min(minLocked,floor);gap=Mathf.Max(gap,floor);
                                float At(int j)
                                {
                                    Vector3 pos=basis.MultiplyPoint3x4(vertices[markers[i,j]]);
                                    Vector2 xz=new Vector2(pos.x,pos.z+frame.travel);
                                    anchors[i,j]??=xz;
                                    return Vector2.Distance(anchors[i,j].Value,xz);
                                }
                                drift=At(0);heelSlip=At(1);frontSlip=At(2);
                                slip=Mathf.Max(slip,drift);
                                heel=Mathf.Max(heel,heelSlip);front=Mathf.Max(front,frontSlip);
                            }
                            else for(int j=0;j<3;j++)anchors[i,j]=null;
                            minAll=Mathf.Min(minAll,floor);
                            float error=Vector3.Distance(rig.Leg(i).ankle.position,rig.ExpectedAnkle(i));
                            ankle=Mathf.Max(ankle,error);
                            if(frame.ik)ik=Mathf.Max(ik,error);
                            string knee=frame.ik?",":string.Format(Invariant,"{0:F4},{1:F4}",rig.Requested(i,3),rig.Actual(i,3));
                            rows.WriteLine($"{role},{trial},{driven},{f},{Side(i)},{support},{Mm(floor)},{Mm(observed)},{Mm(drift)},{(frame.ik?Mm(error):"")},{(frame.ik?"":rig.Mask(i).ToString())},{crossing},{knee},{Mm(error)},{Mm(heelSlip)},{Mm(frontSlip)}");
                        }
                    }
                    float all=Mathf.Max(slip,Mathf.Max(heel,front));
                    summary.WriteLine($"{role},{trial},{driven},61,{locked},{Mm(minAll)},{Mm(minLocked)},{Mm(gap)},{Mm(slip)},{Mm(mismatch)},{Mm(ik)},{overlap},{limited},{Mm(ankle)},{minLocked>=-.002f},{all<=.005f},{Mm(heel)},{Mm(front)},{Mm(all)}");
                    if(minLocked<-.002f || all>.005f || mismatch>.0005f || ankle>.001f)
                        Debug.LogWarning($"[H02] {role} {trial} floor={Mm(minLocked)} worstSlip={Mm(all)} probe={Mm(mismatch)} ankle={Mm(ankle)} mm");
                }
            }
        }
    }
}
