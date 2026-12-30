#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;

namespace Neuralife.VirtualHand.PlayTests
{
    public class KitchenHullCheck
    {
        // ClosestPoint gives positive exterior distance, zero on or inside.
        // The signed residual is exterior distance minus one micron of float noise.
        const float NoiseM = .000001f;
        enum Region { Root, Tail, Slice }

        // A segment between two points on a convex body lies in the body.
        // Distance to that finite segment is an upper bound, independent of
        // ClosestPoint. Never extrapolate past an end or accept a missing hit.
        static float ChordDistance(Vector3 p, Vector3 a, Vector3 b)
        {
            var ab=b-a;
            float t=Mathf.Clamp01(Vector3.Dot(p-a,ab)/ab.sqrMagnitude);
            return ((p-a)-t*ab).magnitude;
        }

        struct Witness
        {
            public int pairs, unknown, exposed, contradicted, controls;
            public float maxDistance, minControl;

            public void Check(Collider hull,Vector3 p,Vector3 axis,RaycastHit near,float gap)
            {
                if(!(Vector3.Dot(near.normal,axis)>0f) ||
                   !hull.Raycast(new Ray(p-.25f*axis,axis),out var far,.5f) ||
                   !(Vector3.Dot(far.normal,axis)<0f) ||
                   !(Vector3.Dot(near.point-far.point,axis)>NoiseM))
                {
                    unknown++;
                    return;
                }
                float distance=ChordDistance(p,near.point,far.point);
                if(!float.IsFinite(distance)) { unknown++; return; }
                pairs++;
                maxDistance=Mathf.Max(maxDistance,distance);
                if(distance>NoiseM) exposed++;
                // A closer witness contradicts a reported minimum. Compare
                // against the measured bound plus the original noise budget.
                if(gap>distance+NoiseM) contradicted++;

                // Points beyond each supporting plane are definitely exterior.
                // Probe the same segment without moving any simulated body.
                float probe=Mathf.Min(
                    ChordDistance(near.point+near.normal*.00001f,near.point,far.point),
                    ChordDistance(far.point+far.normal*.00001f,near.point,far.point));
                if(!(probe>NoiseM)) return;
                minControl=controls==0?probe:Mathf.Min(minControl,probe);
                controls+=2;
            }
        }

        static int Scan(string stage, MeshFilter skin, Collider hull, Region region,float topY=0,bool rays=false,bool chords=false)
        {
            Assert.True(skin && skin.sharedMesh && skin.gameObject.activeInHierarchy && skin.GetComponent<Renderer>().enabled, stage);
            Assert.True(hull && hull.enabled && hull.gameObject.activeInHierarchy && !hull.isTrigger, stage);
            var rb = hull.attachedRigidbody;
            Assert.True(rb && rb.detectCollisions && !rb.isKinematic && rb.useGravity &&
                skin.GetComponentInParent<Rigidbody>() == rb, stage);
            if (region != Region.Root)
                Assert.True(hull is MeshCollider m && m.convex && m.sharedMesh && m.sharedMesh.vertexCount >= 4, stage);
            var bounds = hull.bounds;
            var outside = bounds.max + Vector3.one * .01f;
            Assert.True(bounds.size.sqrMagnitude > 0 && (hull.ClosestPoint(outside)-outside).sqrMagnitude > .000001f,
                stage + " missing cooked collider");

            // Use the current physics pose, not the interpolated draw pose. Keep
            // the partition in the Potato frame even for its sibling root sphere.
            var toBody = rb.transform.worldToLocalMatrix * skin.transform.localToWorldMatrix;
            var pose = Matrix4x4.TRS(rb.position, rb.rotation, rb.transform.lossyScale) * toBody;
            var toPotato = Matrix4x4.TRS(skin.transform.localPosition, skin.transform.localRotation, skin.transform.localScale);
            var vertices = skin.sharedMesh.vertices;
            int count=0, misses=0, first=-1;
            int behind=0, lost=0;
            Witness witness=default;
            float rayMax=0;Vector3 worst=default;
            Vector3 center=Vector3.zero;
            if(region!=Region.Root)
            {
                int n=0;
                foreach(var v in vertices)
                {
                    if(region==Region.Tail && toPotato.MultiplyPoint3x4(v).z<.016f)continue;
                    center+=pose.MultiplyPoint3x4(v);n++;
                }
                Assert.Positive(n);
                center/=n;
            }
            float max=0, firstGap=0, bottom=float.PositiveInfinity;
            for (int i=0; i<vertices.Length; i++)
            {
                var v=vertices[i];
                if (region != Region.Slice && (toPotato.MultiplyPoint3x4(v).z >= .016f) != (region == Region.Tail)) continue;
                var p=pose.MultiplyPoint3x4(v);
                bottom=Mathf.Min(bottom,p.y);
                float gap=Vector3.Distance(p,hull.ClosestPoint(p));
                if (!float.IsFinite(gap)) Assert.Fail(stage+" invalid vertex "+i);
                if(region!=Region.Root)
                {
                    var normal=(p-center).normalized;
                    // A ray from outside the convex must meet its outward plane
                    // before it can reach a vertex belonging to the enclosed mesh.
                    if(normal.sqrMagnitude<.99f || !hull.Raycast(new Ray(p+.25f*normal,-normal),out var hit,.5f))
                        lost++;
                    else
                    {
                        if(chords) witness.Check(hull,p,normal,hit,gap);
                        float d=Vector3.Dot(p-hit.point,hit.normal);
                        if(!float.IsFinite(d) || Vector3.Dot(normal,hit.normal)<=0f)lost++;
                        if(d>NoiseM)behind++;
                        if(d>rayMax){rayMax=d;worst=v;}
                    }
                }
                count++;
                max=Mathf.Max(max,gap);
                if (gap <= NoiseM) continue;
                if (misses++ == 0) { first=i; firstGap=gap; }
            }
            Assert.Positive(count, stage);
            string point=first<0 ? "none" : $"{first} localMm={vertices[first]*1000:F5} firstMm={firstGap*1000:F6}";
            Debug.Log($"[KitchenHull] {stage} region={region} valid=true points={count} outside={misses} maxMm={max*1000:F6} excessMm={(max-NoiseM)*1000:F6} first={point}");
            if(region==Region.Slice)
            {
                // Report the lowest rendered point relative to the board and to
                // the support of the input hull. Bounds may include an AABB margin.
                var col=(MeshCollider)hull;
                var local=rb.transform.worldToLocalMatrix * col.transform.localToWorldMatrix;
                var world=Matrix4x4.TRS(rb.position,rb.rotation,rb.transform.lossyScale)*local;
                float lower=col.sharedMesh.vertices.Min(v=>world.MultiplyPoint3x4(v).y);
                Debug.Log($"[SliceFloor] {stage} renderBoardMm={(bottom-topY)*1000:F5} hullBoardMm={(lower-topY)*1000:F5} expansionMm={(bottom-lower)*1000:F5} speedMm={rb.velocity.magnitude*1000:F4} spin={rb.angularVelocity.magnitude:F5}");
            }
            if(region!=Region.Root)
                Debug.Log($"[CookRay] {stage} region={region} rays={count} lost={lost} behind={behind} maxMm={rayMax*1000:F6} atLocalMm={worst*1000:F4}");
            if(chords && region!=Region.Root)
            {
                Debug.Log($"[CookWitness] {stage} region={region} points={count} pairs={witness.pairs} missing={witness.unknown+lost} exposed={witness.exposed} maxUm={witness.maxDistance*1e6f:F5} closestMisses={misses} contradictions={witness.contradicted} controls={witness.controls} minControlUm={witness.minControl*1e6f:F5}");
                Assert.AreEqual(count,witness.pairs,stage);
                Assert.AreEqual(count*2,witness.controls,stage+" outside control");
                Assert.Zero(witness.exposed,stage+" no finite chord within 1 micron");
            }
            return rays && region!=Region.Root ? lost+behind : misses;
        }

        // Compare local cooking scales at identical world-space geometry. A ray
        // through each vertex towards the centre cross-checks point queries.
        [Test,Explicit("Local PhysX hull diagnostics")]
        public void CookingScaleProbe()
        {
            var type=typeof(BilateralTaskMenu).Assembly.GetType("Neuralife.VirtualHand.Experiments.PhysicalGrasp.KitchenCut",true);
            const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static;
            var shape=type.GetMethod("Shape",flags);
            var cook=type.GetMethod("CookShape",flags);
            foreach(var pair in new[]{(16f,120f),(16f,105.6839f),(16f,92.89331f),(16f,79.92f),(105.6839f,120f),(92.89331f,105.6839f),(79.92f,92.89331f)})
            {
                float low=pair.Item1,high=pair.Item2;
                bool slice=low>16;
                var skin=new Mesh();
                var hull=new Mesh();
                try
                {
                    shape.Invoke(null,new object[]{skin,slice?low:-44,high});
                    cook.Invoke(null,new object[]{hull,skin,low,high,slice});
                    var vertices=skin.vertices.Where(p=>p.z>=low*.001f).ToArray();
                    var center=vertices.Aggregate(Vector3.zero,(a,b)=>a+b)/vertices.Length;
                    foreach(int variant in new[]{0,1,2,3,4,5,6,7,8,9})
                    {
                        var obj=new GameObject("isolated cooker");
                        var mesh=new Mesh();
                        try
                        {
                            float factor=variant==0?1:variant==8?1000:100;
                            float zfactor=variant>=3 && slice?factor*6:factor;
                            var shift=variant<2?Vector3.zero:hull.bounds.center;
                            var stretch=new Vector3(factor,factor,zfactor);
                            float pad=variant<4?0:variant==4?.00005f:variant==5?.0001f:variant==6?.00015f:.0002f;
                            float ends=variant<3?0:.000035f;
                            obj.transform.position=shift;
                            obj.transform.localScale=new Vector3(1f/factor,1f/factor,1f/zfactor);
                            mesh.vertices=hull.vertices.Select(v=>{
                                var origin=variant==9?center:skin.bounds.center;
                                var radial=new Vector3(v.x-origin.x,v.y-origin.y,0);
                                v+=radial.normalized*pad;
                                v.y=Mathf.Max(Mathf.Max(-.044f,skin.bounds.min.y-.00004f),v.y);
                                if(v.z>.11999f)v.z+=ends;
                                return Vector3.Scale(v-shift,stretch);
                            }).ToArray();
                            mesh.triangles=hull.triangles;
                            var col=obj.AddComponent<MeshCollider>();
                            col.convex=true;
                            col.sharedMesh=mesh;
                            Physics.SyncTransforms();
                            int outside=0,late=0,lost=0;
                            float max=0,peak=0;
                            foreach(var p in vertices)
                            {
                                float gap=(col.ClosestPoint(p)-p).magnitude;
                                max=Mathf.Max(max,gap);
                                if(gap>NoiseM)outside++;
                                Vector3 n=(p-center).normalized;
                                if(!col.Raycast(new Ray(p+.1f*n,-n),out var hit,.3f)){lost++; continue;}
                                float behind=Vector3.Dot(hit.point-p,hit.normal);
                                if(behind < -NoiseM)late++;
                                peak=Mathf.Max(peak,-behind);
                            }
                            Debug.Log($"[CookProbe] lo={low:F2} hi={high:F2} variant={variant} n={vertices.Length} exterior={outside} mm={max*1000:F6} rayBehind={late} rayMm={peak*1000:F6} lost={lost}");
                            Assert.Zero(lost);
                        }
                        finally { Object.DestroyImmediate(obj); Object.DestroyImmediate(mesh); }
                    }
                }
                finally { Object.DestroyImmediate(skin); Object.DestroyImmediate(hull); }
            }
        }

        // Explicit diagnostic only. These alternate IK requests are not an
        // acceptance run. Use a fresh player action and the real arm guards.
        [UnityTest,Explicit("Compare candidate support wrist angles before committing a preset"),Timeout(900000)]
        public IEnumerator CutApproachSurvey()=>CompareAngles(false);

        [UnityTest,Explicit("Compare support across roll and yaw in isolation"),Timeout(900000)]
        public IEnumerator CutRollSurvey()=>CompareAngles(true);

        [UnityTest,Explicit("Evaluate preflexion without changing the scored trial"),Timeout(900000)]
        public IEnumerator CutFoldSurvey()=>CompareAngles(false,true);

        [UnityTest,Explicit("Compare distal contact directions with delayed middle finger"),Timeout(900000)]
        public IEnumerator CutFingertipSurvey()=>CompareAngles(false,true,true);

        [UnityTest,Explicit("Compare the supported approach depth behind the shoulder"),Timeout(900000)]
        public IEnumerator CutSetbackSurvey()=>CompareAngles(false,true,true,true);

        [UnityTest,Explicit("Inspect the opposing thumb plane"),Timeout(900000)]
        public IEnumerator CutThumbSurvey()=>CompareAngles(false,true,true,true,true);

        static IEnumerator CompareAngles(bool varyRoll,bool fold=false,bool tips=false,bool offset=false,bool thumb=false)
        {
            yield return EditorSceneManager.LoadSceneInPlayMode("Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var menu=Object.FindObjectOfType<BilateralTaskMenu>();
            Assert.True(menu.BeginTask(BilateralTaskId.CutPotato));
            yield return new WaitForSeconds(1.2f);
            var app=menu.GetComponent<AdlPresetPlayer>();
            var d=menu.lab;
            const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
            var motion=typeof(AdlPresetPlayer).GetField("motion",flags);
            Assert.NotNull(motion);
            int tried=0,held=0;
            foreach(float angle in thumb?new[]{.03f,.36f,.83f}:offset?new[]{8f,12f,16f}:tips?new[]{.72f,.82f,.92f}:fold?new[]{.12f,.25f,.36f}:varyRoll?new[]{0f,6f,12f,-6f}:new[]{0f,-4f,-8f,4f})
            foreach(float yaw in fold?new[]{-5f,0f}:varyRoll?new[]{-5f,-2f,0f,2f,4f}:new[]{-10f,-5f,0f,5f,10f})
            foreach(float spread in thumb?new[]{.59f,.71f}:offset?new[]{.72f,.91f}:tips?new[]{.02f,.45f}:fold?new[]{.02f,.98f}:new[]{.5f})
            {
                Assert.True(app.Play(),app.Message);
                var instance=motion.GetValue(app);
                instance.GetType().GetField("cutPivot",flags).SetValue(instance,Quaternion.Euler(varyRoll || fold?0:angle,yaw,varyRoll?angle:0));
                if(thumb)
                {
                    instance.GetType().GetField("thumbPlane",flags).SetValue(instance,angle);
                    instance.GetType().GetField("indexFold",flags).SetValue(instance,new Vector4(.21f,spread,.88f,.015f));
                }
                else if(offset)
                {
                    instance.GetType().GetField("cutSetbackM",flags).SetValue(instance,angle*.001f);
                    instance.GetType().GetField("indexFold",flags).SetValue(instance,new Vector4(.25f,spread,.96f,.02f));
                }
                else if(fold)instance.GetType().GetField("indexFold",flags).SetValue(instance,tips?new Vector4(.25f,angle,.96f,spread):new Vector4(angle,.96f,.96f,spread));
                try
                {
                    int heldSteps=0,last=-1;
                    while(app.Running && !app.Completed && app.Frame<280)
                    {
                        yield return null;
                        if(last==app.Frame)continue;
                        last=app.Frame;
                        if((last==238 || last==247) && d.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,603,out var g))
                        {
                            Vector3 n=g._samples[0].Surface.SurfaceNormalWorld;
                            Vector3 m=g._samples[1].Surface.SurfaceNormalWorld;
                            var applied=d.ManualSampler(SeatedHandSide.Left).handDriver.LastControls;
                            Debug.Log($"[SeatNormals] frame={last} thumb={n:F3} index={m:F3} dot={Vector3.Dot(n,m):F4} actual={applied[4]:F3},{applied[5]:F3},{applied[6]:F3},{applied[7]:F3}");
                        }
                        if(d.executor.TryGetBinding(603,out var b) && b.Valid && b.OwnerHand==FingerContactHand.Left)
                            heldSteps++;
                    }
                    bool pair=d.executor.ActiveBindingCount==2 && app.Frame==280;
                    Debug.Log($"[CutSurvey] {(thumb?"thumb":offset?"setback":tips?"pip":fold?"fold":varyRoll?"roll":"tilt")}={angle} yaw={yaw} {(offset?"pip":"spread")}={spread} frame={app.Frame} steps={heldSteps} pair={pair} {app.Message}");
                    if(pair)held++;
                    tried++;
                }
                finally {if(app.Running)app.ResetDesk(false);}
                yield return new WaitForSeconds(.2f);
            }
            Debug.Log($"[CutSurvey] tried={tried} pairs={held}");
            Assert.AreEqual(fold?12:20,tried);
        }

        // The original ADL opening test measures the grasp root and handle.
        // Independently inspect both accepted skins against the rest of the
        // workpiece, every detached slice and the blade after physics.
        [UnityTest,Timeout(900000)]
        public IEnumerator C_CutFreeSurfaces()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode("Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var menu=Object.FindObjectOfType<BilateralTaskMenu>();
            Assert.True(menu.BeginTask(BilateralTaskId.CutPotato));
            yield return new WaitForSeconds(1.2f);
            var app=menu.GetComponent<AdlPresetPlayer>();
            Assert.True(app.Play(),app.Message);
            var lab=menu.lab;
            int[] items={603,605},remaining={0,0},count={0,0};
            bool[] had={false,false};
            int last=-1,through=0,queries=0,opening=0,approach=0;
            float depth=0;
            MeshCollider[] surfaces=null;
            int[,,] hits=new int[2,2,3];
            float[,,] maxima=new float[2,2,3];
            int[,,] near=new int[2,2,3];
            var potato=lab.ManualTargets.Single(t=>t.objectId==603).transform;
            string output=System.Environment.GetEnvironmentVariable("NEURALIFE_FINE_PINCH_EVIDENCE_DIR");
            try
            {
                while(app.Running && !app.Completed)
                {
                    yield return null;
                    if(lab.ManualStep==last)continue;
                    last=lab.ManualStep;
                    for(int i=0;i<2;i++)
                    {
                        bool bound=lab.executor.TryGetBinding(items[i],out var b) && b.Valid;
                        if(had[i] && !bound)
                        {
                            Assert.False(lab.contactDriver.ManualIntent[i],"Dropped while still requested");
                            remaining[i]=12;
                            surfaces=null;
                        }
                        had[i]=bound;
                    }
                    bool before=app.Frame>=170 && app.Frame<=248;
                    if(!before && remaining[0]+remaining[1]==0)continue;
                    bool inspect=app.Frame==225 || app.Frame==245 || remaining[0]==12 || remaining[1]==12;
                    if(inspect && !string.IsNullOrEmpty(output))
                        R19.PhysicalGraspLabScenePlayModeTests.CaptureScene(lab.experimentCamera,output,$"cut-skin-{app.Frame}.png");
                    if(surfaces==null)surfaces=Object.FindObjectsByType<MeshCollider>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
                        .Where(m=>m.name=="Tail hull" || m.name=="Slice hull" || m.name=="Chef knife").ToArray();
                    Assert.AreEqual(before?2:5,surfaces.Length);
                    for(int h=0;h<2;h++)
                    {
                        Assert.True(lab.contactDriver.TryGetLatestAuthorizedPalm((FingerContactHand)h,out var key,out _,out _));
                        var sampler=lab.ManualSampler(h==0?SeatedHandSide.Left:SeatedHandSide.Right);
                        Assert.True(sampler.TryReadAcceptedSkin(key.Epoch,key.Revision,out var skin));
                        foreach(var surface in surfaces)
                        {
                            Assert.True(surface.enabled && surface.convex && !surface.isTrigger);
                            var bounds=surface.bounds;
                            Vector3 center=Vector3.zero;
                            var vertices=surface.sharedMesh.vertices;
                            foreach(var p in vertices)center+=p;
                            center=surface.transform.TransformPoint(center/vertices.Length);
                            int phase=before?0:1;
                            int part=surface.name=="Tail hull"?0:surface.name=="Chef knife"?1:2;
                            if(inspect && h==0 && part==0)
                            {
                                // Rigid counterfactual about the original sphere centre.
                                // Do not write the hand, collider or trial score.
                                Vector3 pivot=potato.position;
                                for(int yaw=-100;yaw<=120;yaw+=5)
                                {
                                    Quaternion turn=Quaternion.AngleAxis(yaw,Vector3.up);
                                    int overlap=0;
                                    float widest=0;
                                    for(int k=0;k<skin.Count;k++)
                                    {
                                        var v=pivot+turn*(skin[k]-pivot);
                                        if(!bounds.Contains(v))continue;
                                        var n=(v-center).normalized;
                                        if(!surface.Raycast(new Ray(v+.4f*n,-n),out var hit,.8f))continue;
                                        float m=Vector3.Dot(hit.point-v,hit.normal);
                                        if(m>NoiseM){overlap++;widest=Mathf.Max(m,widest);}
                                    }
                                    Debug.Log($"[CutYaw] frame={app.Frame} yaw={yaw} inside={overlap} mm={1000*widest:F4}");
                                }
                            }
                            for(int k=0;k<skin.Count;k++)
                            {
                                var p=skin[k];
                                if(!bounds.Contains(p))continue;
                                var normal=(p-center).normalized;
                                queries++;
                                if(!surface.Raycast(new Ray(p+.4f*normal,-normal),out var hit,.8f))
                                    Assert.Fail($"No convex entry at {last} {surface.name} {k}");
                                float d=Vector3.Dot(hit.point-p,hit.normal);
                                if(!float.IsFinite(d))Assert.Fail("Invalid convex surface distance");
                                if(d<=NoiseM)continue;
                                if(before)approach++;else opening++;
                                hits[phase,h,part]++;
                                if((surface.ClosestPoint(p)-p).sqrMagnitude<=NoiseM*NoiseM)near[phase,h,part]++;
                                maxima[phase,h,part]=Mathf.Max(maxima[phase,h,part],d);
                                if(through++==0 || d>depth+.0001f)
                                    Debug.Log($"[FreeSurface] frame={app.Frame} step={last} hand={h} surface={surface.name} vertex={k} depthMm={1000*d:F5} localMm={surface.transform.parent.InverseTransformPoint(p)*1000:F3} deltaMm={(surface.ClosestPoint(p)-p).magnitude*1000:F5}");
                                depth=Mathf.Max(depth,d);
                            }
                        }
                        if(remaining[h]>0){remaining[h]--;count[h]++;}
                    }
                }
                Assert.True(app.Completed && app.Scored && !menu.HasAnyBinding,app.Message);
                Debug.Log($"[FreeSurface] releaseSteps={count[0]}/{count[1]} rays={queries} entry={approach} open={opening} maxMm={1000*depth:F5}");
                for(int phase=0;phase<2;phase++)
                for(int h=0;h<2;h++)
                for(int part=0;part<3;part++)
                    Debug.Log($"[FreePart] release={phase} hand={h} part={part} inside={hits[phase,h,part]} confirmed={near[phase,h,part]} maxMm={1000*maxima[phase,h,part]:F5}");
                Assert.AreEqual(12,count[0]);
                Assert.AreEqual(12,count[1]);
                Assert.Positive(queries);
                Assert.Zero(opening,"Contact with free surfaces after opening");
                Assert.Zero(approach,"Contact with free surfaces while approaching");
            }
            finally { if(app.Running)app.ResetDesk(false); }
        }

        [UnityTest,Timeout(900000)]
        public IEnumerator C_CutRenderedHullCoverage()=>Run(false);

        [UnityTest,Timeout(900000)]
        public IEnumerator C_CutRenderedRayCoverage()=>Run(true);

        [UnityTest,Timeout(900000)]
        public IEnumerator C_CutSliceRest()=>Run(true,true);

        [UnityTest,Timeout(900000)]
        public IEnumerator C_CutRenderedChordCoverage()=>Run(true,chords:true);

        // Sample each rendered slice in the board's physics frame throughout
        // opening and retraction. A stacked piece can rest on another
        // piece. Report its height without assuming that it is floating.
        static float BoardGap(MeshFilter piece, Vector3[] skin, Transform board)
        {
            var rb=piece.GetComponentInParent<Rigidbody>();
            var desk=board.GetComponentInParent<Rigidbody>();
            Assert.True(rb && desk && rb.useGravity && rb.detectCollisions && !rb.isKinematic);
            var local=rb.transform.worldToLocalMatrix*piece.transform.localToWorldMatrix;
            var pose=Matrix4x4.TRS(rb.position,rb.rotation,rb.transform.lossyScale)*local;
            var normal=desk.rotation*Vector3.up;
            var top=desk.position+normal*.006f;
            float gap=float.PositiveInfinity;
            foreach(var point in skin)
                gap=Mathf.Min(gap,Vector3.Dot(normal,pose.MultiplyPoint3x4(point)-top));
            return gap;
        }

        // Strict segment / triangle crossings on the unmodified render mesh.
        // Ignore tangencies and coplanar contacts. A separating support plane
        // is checked independently in the offline raw mesh report.
        static int Crossings(MeshFilter source,MeshFilter target)
        {
            var p=source.sharedMesh.vertices;
            var q=target.sharedMesh.vertices;
            var a=source.sharedMesh.triangles;
            var b=target.sharedMesh.triangles;
            for(int i=0;i<p.Length;i++)p[i]=source.transform.TransformPoint(p[i])*1000;
            for(int j=0;j<q.Length;j++)q[j]=target.transform.TransformPoint(q[j])*1000;
            var edges=new System.Collections.Generic.HashSet<(int,int)>();
            for(int i=0;i<a.Length;i++)
            {
                int u=a[i],v=a[i%3==2?i-2:i+1];
                edges.Add(u<v?(u,v):(v,u));
            }
            int hits=0;
            foreach(var (u,v) in edges)
            {
                var from=p[u];var dir=p[v]-from;
                var lo=Vector3.Min(from,p[v]);var hi=Vector3.Max(from,p[v]);
                for(int j=0;j<b.Length;j+=3)
                {
                    var origin=q[b[j]];var one=q[b[j+1]];var two=q[b[j+2]];
                    if((origin.y<lo.y && one.y<lo.y && two.y<lo.y) ||
                       (origin.y>hi.y && one.y>hi.y && two.y>hi.y))continue;
                    var e=one-origin;var f=two-origin;
                    var n=Vector3.Cross(e,f);
                    float denom=Vector3.Dot(n,dir);
                    if(Mathf.Abs(denom)<1e-10f || n.sqrMagnitude<1e-16f)continue;
                    float t=Vector3.Dot(n,origin-from)/denom;
                    if(t<=1e-7f || t>=1f-1e-7f)continue;
                    var d=from-origin+t*dir;
                    float x=Vector3.Dot(Vector3.Cross(d,f),n)/n.sqrMagnitude;
                    float y=Vector3.Dot(Vector3.Cross(e,d),n)/n.sqrMagnitude;
                    if(x>1e-7f && y>1e-7f && x+y<1f-1e-7f)hits++;
                }
            }
            return hits;
        }

        // Only after the scored trajectory and the unmodified rest probes,
        // look behind the top slice. Keep the player camera and all bodies intact.
        static void ObserveStack(MeshFilter[] pieces,Transform board,Camera source)
        {
            Assert.AreEqual(3,pieces.Length);
            Assert.AreEqual(3,pieces.Select(p=>p.GetComponentInParent<Rigidbody>()).Distinct().Count());
            var bounds=pieces[0].GetComponent<Renderer>().bounds;
            for(int i=0;i<pieces.Length;i++)
            {
                var piece=pieces[i];
                var rb=piece.GetComponentInParent<Rigidbody>();
                var skin=piece.GetComponent<Renderer>();
                Assert.True(skin.enabled && skin.gameObject.activeInHierarchy);
                var center=board.InverseTransformDirection(skin.bounds.center-board.position);
                Debug.Log($"[SliceView] piece={i} endMm={piece.sharedMesh.bounds.max.z*1000:F3} centerMm={center*1000:F3} sleeping={rb.IsSleeping()}");
                bounds.Encapsulate(skin.bounds);
                var a=rb.GetComponentInChildren<MeshCollider>();
                for(int j=0;j<i;j++)
                {
                    var b=pieces[j].GetComponentInParent<Rigidbody>().GetComponentInChildren<MeshCollider>();
                    bool overlap=UnityEngine.Physics.ComputePenetration(
                        a,a.transform.position,a.transform.rotation,b,b.transform.position,b.transform.rotation,
                        out _,out float depth);
                    Debug.Log($"[SlicePair] pair={j}-{i} hullDepthMm={(overlap?depth*1000:0):F5}");
                }
            }
            string folder=System.Environment.GetEnvironmentVariable("NEURALIFE_FINE_PINCH_EVIDENCE_DIR");
            if(string.IsNullOrEmpty(folder))return;
            System.IO.Directory.CreateDirectory(folder);
            using(var file=new System.IO.BinaryWriter(System.IO.File.Create(System.IO.Path.Combine(folder,"slice-mesh.bin"))))
            {
                file.Write(pieces.Length);
                foreach(var piece in pieces)
                {
                    var mesh=piece.sharedMesh;
                    var points=mesh.vertices;
                    var faces=mesh.triangles;
                    file.Write(mesh.bounds.max.z*1000f);
                    file.Write(points.Length);
                    file.Write(faces.Length);
                    foreach(var v in points)
                    {
                        var point=board.InverseTransformDirection(piece.transform.TransformPoint(v)-board.position)*1000f;
                        file.Write(point.x);file.Write(point.y);file.Write(point.z);
                    }
                    foreach(int index in faces) file.Write(index);
                }
            }
            var eye=new GameObject("Slice observation").AddComponent<Camera>();
            try
            {
                eye.enabled=false;
                eye.CopyFrom(source);
                eye.enabled=false;
                eye.targetTexture=null;
                eye.aspect=1440f/810f;
                eye.orthographic=true;
                eye.nearClipPlane=.002f;
                eye.farClipPlane=2f;
                eye.orthographicSize=bounds.extents.magnitude*1.12f;
                eye.ResetProjectionMatrix();
                void View(string label,Vector3 from)
                {
                    eye.transform.SetPositionAndRotation(bounds.center+from.normalized*.45f,
                        Quaternion.LookRotation(-from,board.up));
                    R19.PhysicalGraspLabScenePlayModeTests.CaptureScene(eye,folder,label+".png");
                }
                View("stack-front",board.up*.27f-board.forward);
                View("stack-side",board.up*.45f-board.right-board.forward*.4f);
                View("stack-top",board.up*3f-board.forward);
                View("stack-cut",board.up*.7f+board.forward*.9f+board.right);
                View("stack-rear",board.up*.32f+board.forward-board.right*.72f);
            }
            finally {Object.Destroy(eye.gameObject);}
        }

        static IEnumerator Run(bool rays,bool rest=false,bool chords=false)
        {
            yield return EditorSceneManager.LoadSceneInPlayMode("Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var menu=Object.FindObjectOfType<BilateralTaskMenu>();
            Assert.True(menu.BeginTask(BilateralTaskId.CutPotato));
            yield return new WaitForSeconds(1.2f);
            var app=menu.GetComponent<AdlPresetPlayer>();
            Transform Item(int id) => menu.lab.ManualTargets.Single(t=>t.objectId==id).transform;
            MeshFilter Skin() => Item(603).Find("Potato/Skin and cut face").GetComponent<MeshFilter>();
            int outside=0, rootOutside=0;
            void Sample(string phase, int expected)
            {
                string stage=$"{phase} frame={app.Frame} slices={expected}";
                var main=Skin();
                var surface=main.transform.parent.GetComponentInChildren<MeshCollider>();
                Debug.Log($"[SectionPose] {stage} endMm={main.sharedMesh.bounds.max.z*1000:F7} scale={surface.transform.lossyScale:F6} extent={surface.sharedMesh.bounds.size:F5}");
                rootOutside+=Scan(stage,main,Item(603).GetComponentInChildren<SphereCollider>(true),Region.Root);
                outside+=Scan(stage,main,main.transform.parent.GetComponentInChildren<MeshCollider>(),Region.Tail,rays:rays,chords:chords);
                var pieces=Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                    .Where(f=>f.name=="Slice" && f.transform.parent && f.transform.parent.name=="Potato slice")
                    .OrderByDescending(f=>f.sharedMesh.bounds.max.z).ToArray();
                Assert.AreEqual(expected,pieces.Length,stage);
                for(int i=0;i<pieces.Length;i++)
                    outside+=Scan(stage+" piece="+(i+1),pieces[i],pieces[i].transform.parent.GetComponentInChildren<MeshCollider>(),Region.Slice,Item(604).position.y+.006f,rays,chords);
            }

            Assert.True(app.Play(),app.Message);
            int cuts=0;
            int restCount=0,lastStep=-1,firstNegative=-1,opening=-1,observed=0;
            float smallest=float.PositiveInfinity;
            MeshFilter[] piecesAtRest=null;
            Vector3[][] restSkins=null;
            try
            {
                var skin=Skin();
                var blade=Item(605).Find("Chef knife");
                var board=Item(604);
                float end=skin.sharedMesh.bounds.max.z;
                bool raised=false, sampled=false;
                while(app.Running && !app.Completed)
                {
                    yield return null;
                    // Observe the falling edge before the kerf reaches the board.
                    float height=blade.TransformPoint(new Vector3(-.138f,-.060f,0)).y-board.position.y-.006f;
                    if(height>.079f) raised=true;
                    if(cuts<3 && raised && !sampled && height<.020f)
                    {
                        Assert.Greater(height,.004f,"Skipped pre-cut sample");
                        Sample("before-"+(cuts+1),cuts);
                        sampled=true;
                    }
                    if(rest && cuts==3 && opening<0 &&
                        (!menu.lab.executor.TryGetBinding(605,out var knife) || !knife.Valid ||
                         !menu.lab.executor.TryGetBinding(603,out var food) || !food.Valid))
                        opening=app.Frame;
                    if(rest && opening>=0 && lastStep!=menu.lab.ManualStep)
                    {
                        if(piecesAtRest==null)
                        {
                            piecesAtRest=Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
                                .Where(f=>f.name=="Slice" && f.transform.parent && f.transform.parent.name=="Potato slice").ToArray();
                            Assert.AreEqual(3,piecesAtRest.Length);
                            restSkins=piecesAtRest.Select(f=>f.sharedMesh.vertices).ToArray();
                        }
                        if(lastStep>=0) Assert.AreEqual(lastStep+1,menu.lab.ManualStep);
                        lastStep=menu.lab.ManualStep;
                        observed++;
                        if(app.Frame>app.Total-12)restCount++;
                        for(int j=0;j<piecesAtRest.Length;j++)
                        {
                            float gap=BoardGap(piecesAtRest[j],restSkins[j],board);
                            Assert.True(float.IsFinite(gap));
                            if(gap < -NoiseM)
                            {
                                if(firstNegative<0) firstNegative=app.Frame;
                                if(gap<smallest)
                                {
                                    var rb=piecesAtRest[j].GetComponentInParent<Rigidbody>();
                                    var z=piecesAtRest[j].sharedMesh.bounds.max.z;
                                    Debug.Log($"[SliceInside] frame={app.Frame} step={lastStep} endMm={z*1000:F3} gapMm={gap*1000:F5} speedMm={rb.velocity*1000:F3} spin={rb.angularVelocity:F3} sleep={rb.IsSleeping()}");
                                }
                            }
                            smallest=Mathf.Min(smallest,gap);
                        }
                    }
                    float next=skin.sharedMesh.bounds.max.z;
                    if(next>=end) continue;
                    Assert.True(sampled,"Cut without a pre-cut sample");
                    end=next;
                    cuts++;
                    Sample("after-"+cuts,cuts);
                    raised=sampled=false;
                }
                Assert.True(app.Completed && app.Scored && app.Frame==app.Total && !menu.HasAnyBinding,app.Message);
                Assert.AreEqual(3,cuts);
                if(rest) Assert.AreEqual(app.Total-opening+1,observed);
                Sample("before-reset",cuts);
                if(rest)
                {
                    // Probe a small downward displacement without moving any
                    // body. Record which neighbours can support a stacked slice.
                    foreach(var piece in piecesAtRest)
                    {
                        var c=piece.transform.parent.GetComponentInChildren<MeshCollider>();
                        var supports=new System.Collections.Generic.List<string>();
                        foreach(var other in Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude,FindObjectsSortMode.None))
                        {
                            if(other.attachedRigidbody==c.attachedRigidbody || !other.enabled || other.isTrigger ||
                               !other.bounds.Intersects(new Bounds(c.bounds.center,c.bounds.size+Vector3.one*.001f))) continue;
                            if(UnityEngine.Physics.ComputePenetration(c,c.transform.position-Vector3.up*.0005f,c.transform.rotation,
                                other,other.transform.position,other.transform.rotation,out var normal,out float depth) &&
                                normal.y>0)
                                supports.Add($"{other.name} nY={normal.y:F3} depthMm={depth*1000:F4}");
                        }
                        Debug.Log($"[SliceSupport] zEndMm={piece.sharedMesh.bounds.max.z*1000:F4} sleeping={c.attachedRigidbody.IsSleeping()} downwardProbeMm=0.5 contacts={string.Join(" / ",supports)}");
                    }
                }
                if(rest)
                {
                    ObserveStack(piecesAtRest,board,menu.lab.experimentCamera);
                    int hits=0;
                    foreach(var x in piecesAtRest)
                    foreach(var y in piecesAtRest)
                        if(x!=y)hits+=Crossings(x,y);
                    Debug.Log($"[SliceSkin] strictEdgeCrossings={hits}");
                    Assert.Zero(hits,"Detached slice meshes intersect at rest");
                }
                R19.PhysicalGraspLabScenePlayModeTests.CaptureScene(menu.lab.experimentCamera,
                    System.Environment.GetEnvironmentVariable("NEURALIFE_FINE_PINCH_EVIDENCE_DIR"),
                    chords?"cut-chord-final.png":rays?"cut-ray-final.png":"cut-point-final.png");
            }
            finally { if(app.Running) app.ResetDesk(false); }
            yield return new WaitForSeconds(.2f);
            Assert.True(menu.lab.ManualMode && !menu.HasAnyBinding && !app.Running);
            Assert.AreEqual(.120f,Skin().sharedMesh.bounds.max.z,NoiseM);
            Sample("after-reset",0);
            Debug.Log($"[KitchenHull] rootSphereOutside={rootOutside} convexOutside={outside} rayMode={rays}");
            if(rest)
            {
                Debug.Log($"[SliceRest] steps={restCount} opening={opening} observed={observed} firstNegative={firstNegative} minMm={1000*smallest:F5}");
                Assert.AreEqual(12,restCount);
                Assert.GreaterOrEqual(observed,12);
                Assert.GreaterOrEqual(smallest,-NoiseM,"Rendered slice intersects the board");
            }
            Assert.Zero(outside,"Exposed tail or detached slice vertices. See [KitchenHull] for root sphere diagnostics.");
        }
    }
}
#endif
