#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using static System.FormattableString;

namespace Neuralife.Wheelchair.Tests
{
    public sealed class E50AuditTests
    {
        Transform axle;
        SeatedDriver driver;
        OrbitRig rig;
        WheelchairProfile p;
        ChairCollisionGuard guard;

        void Build(WheelchairProfile profile)
        {
            if(axle) Object.DestroyImmediate(axle.gameObject);
            axle=new GameObject("E50 audit axle").transform;
            p=profile;
            driver=new SeatedDriver(axle,p);
            rig=driver.Rig;
            guard=new ChairCollisionGuard();
            new DockingTask().BindGeometry(axle,guard,p,.9f);
            Assert.AreEqual(19,guard.Envelope.Count);
        }
        [TearDown] public void End()
        {
            if(axle) Object.DestroyImmediate(axle.gameObject);
        }

        static void Write(string name,StringBuilder data)
        {
            var root=System.Environment.GetEnvironmentVariable("NEURALIFE_CHAIR_REPORT");
            if(string.IsNullOrWhiteSpace(root)) return;
            var dir=Path.Combine(root,"Review");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir,name),data.ToString());
        }

        static void Same(Vector3 a,Vector3 b,string message) =>
            Assert.Less(Vector3.Distance(a,b),.00002f,message);

        [Test] public void IndependentProfilePerturbations()
        {
            var csv=new StringBuilder("variant,seat_y,eye_y,grip_x,grip_y,top_y,cap_box_max_y,cap_box_x,palm_pivot_x,palm_pivot_y,target_px,target_py,simulated_grip_error_m\n");
            Vector3 pivot=default;
            foreach(var variant in new[]{"preview","controller_10mm","shaft_10mm","seat_20mm"})
            {
                var profile=WheelchairProfile.E50Preview();
                float mount=variant=="controller_10mm"?.01f:0;
                float shaft=variant=="shaft_10mm"?.01f:0;
                float seat=variant=="seat_20mm"?.02f:0;
                profile.controllerOrigin.x+=mount;
                profile.stickHeight+=shaft;
                profile.seatHeight+=seat;
                Build(profile);
                var camera=new GameObject("Projection audit").AddComponent<Camera>();
                camera.enabled=false;
                camera.transform.SetParent(axle,false);
                camera.transform.SetPositionAndRotation(rig.eye.position,Quaternion.Euler(28,0,0));
                camera.pixelRect=new Rect(0,0,1280,800);
                camera.aspect=1.6f;
                camera.fieldOfView=60;
                var target=camera.WorldToScreenPoint(driver.Target);
                var top=rig.handle.Find("Top");
                var cap=camera.WorldToScreenPoint(top.GetComponent<Renderer>().bounds.center);
                Assert.IsTrue(target.z>0 && camera.pixelRect.Contains(target));
                Assert.Less(Vector2.Distance(target,cap),1f);
                var capBox=guard.Envelope.Single(t=>t.name=="Stick cap");
                var seatBox=guard.Envelope.Single(t=>t.name=="Seat");
                var capBounds=new Bounds(capBox.localPosition,capBox.localScale);
                Assert.That(capBounds.max.y,Is.EqualTo(.826f+shaft).Within(.00002f));
                Assert.That(capBox.localPosition.x,Is.EqualTo(.270f+mount).Within(.00002f));
                Assert.That(seatBox.localPosition.y+seatBox.localScale.y/2,Is.EqualTo(.49f+seat).Within(.00002f));
                Same(rig.seat.position,new Vector3(0,.49f+seat,0),variant);
                Same(rig.pelvis.position,new Vector3(0,.586f+seat,.036f),variant);
                Same(rig.eye.position,new Vector3(0,1.168f+seat,0),variant);
                Same(rig.grip.position,new Vector3(.270f+mount,.799f+shaft,.261f),variant);
                Same(rig.wrists[1].position,new Vector3(.270f+mount,.760f+shaft,.170f),variant);
                Same(top.position,driver.Target,variant);
                var start=rig.grip.position;
                driver.Manipulate((Vector2)(cap-target)/84,true,true);
                Assert.IsTrue(driver.Holding);
                driver.Release();
                driver.Manipulate(Vector2.zero,true,true);
                var hand=driver.Fingers.transform.position;
                if(variant=="preview") pivot=hand;
                Same(hand,pivot+new Vector3(mount,shaft,0),"Elena simulated hand origin");
                foreach(var axis in new[]{Vector2.right,Vector2.left,Vector2.up,Vector2.down})
                {
                    var command=driver.Manipulate(axis,false,true);
                    Assert.Less(Vector2.Distance(command,axis),.0001f);
                    Same(rig.grip.position,start+p.stickTravel*new Vector3(axis.x,0,axis.y),variant);
                    Same(driver.Palm.position,rig.grip.position,variant);
                    foreach(var v in top.GetComponent<MeshFilter>().sharedMesh.vertices)
                        Assert.IsTrue(capBounds.Contains(top.TransformPoint(v)),variant);
                }
                driver.Release();
                Same(rig.grip.position,start,variant);
                csv.AppendLine(Invariant($"{variant},{rig.seat.position.y:R},{rig.eye.position.y:R},{start.x:R},{start.y:R},{top.position.y:R},{capBounds.max.y:R},{capBounds.center.x:R},{hand.x:R},{hand.y:R},{target.x:R},{target.y:R},{Vector3.Distance(driver.Grip,start):R}"));
            }
            Write("perturbations.csv",csv);
        }

        [Test] public void SignedReverseArcSpinAndFootplate()
        {
            Build(WheelchairProfile.E50Preview());
            axle.rotation=Quaternion.Euler(0,37,0);
            var csv=new StringBuilder("side,left_rad,right_rad,rear_rad,omni_rad,hinge_deg,sole_rise_m\n");
            foreach(var motion in new[]{new Vector2(-.30f,-.30f),new Vector2(.35f,.12f),new Vector2(.24f,-.24f)})
            {
                driver.Roll(motion);
                for(int i=0;i<2;i++)
                {
                    float x=(i==0?-.5f:.5f)*p.frontTrack;
                    float expected=p.radius*((motion.x+motion.y)/2-(motion.x-motion.y)*x/p.track)/p.frontRadius;
                    float Signed(Transform wheel)=>Vector3.SignedAngle(Vector3.up,wheel.localRotation*Vector3.up,Vector3.right)*Mathf.Deg2Rad;
                    float rear=Signed(rig.drives[i]), front=Signed(rig.rollers[i]);
                    Assert.That(rear,Is.EqualTo(motion[i]).Within(.0001f));
                    Assert.That(front,Is.EqualTo(expected).Within(.0001f));
                    var sole=rig.soles[i].position;
                    var pivot=rig.hinges[i].position;
                    rig.TiltPlate(i,12);
                    Same(rig.hinges[i].position,pivot,"stationary pivot");
                    Same(rig.soles[i].position,pivot+Quaternion.AngleAxis(-12,axle.right)*(sole-pivot),"sole follows hinge");
                    Assert.Greater(rig.soles[i].position.y,sole.y);
                    csv.AppendLine(Invariant($"{i},{motion.x:R},{motion.y:R},{rear:R},{front:R},12,{rig.soles[i].position.y-sole.y:R}"));
                    rig.TiltPlate(i,0);
                    Same(sole,rig.soles[i].position,"footplate restored");
                }
                driver.Roll(-motion);
            }
            Write("articulation.csv",csv);
        }

        // Orthographic silhouette sampled at 4 mm cell centres, independent of the
        // exact 3D vertex-to-union distances reported in the CSV.
        sealed class Projection
        {
            readonly int horizontal,vertical;
            readonly string name;
            const int Width=300,Height=410;
            readonly byte[,] mask=new byte[Width,Height];

            public Projection(int x,int y,string title) { horizontal=x; vertical=y; name=title; }
            Vector2 Project(Vector3 p)=>new Vector2(110+250*p[horizontal],310-250*p[vertical]);
            static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
            public void Face(Vector3 a,Vector3 b,Vector3 c)
            {
                var u=Project(a);var v=Project(b);var w=Project(c);
                var low=Vector2.Min(u,Vector2.Min(v,w));var high=Vector2.Max(u,Vector2.Max(v,w));
                float area=Cross(v-u,w-u);
                if(Mathf.Abs(area)<1e-8f)return;
                for(int x=Mathf.CeilToInt(low.x);x<=high.x;x++)
                for(int y=Mathf.CeilToInt(low.y);y<=high.y;y++)
                {
                    var q=new Vector2(x,y);
                    float s=Cross(q-u,w-u)/area,t=Cross(v-u,q-u)/area;
                    if(s>=0 && t>=0 && s+t<=1)mask[x,y]|=1;
                }
            }
            public void Box(Bounds box)
            {
                var a=Project(box.min);var b=Project(box.max);
                for(int x=Mathf.CeilToInt(a.x);x<=b.x;x++)
                for(int y=Mathf.CeilToInt(b.y);y<=a.y;y++)mask[x,y]|=2;
            }
            public void Draw(StringBuilder svg,int left,Transform[] anchors)
            {
                svg.AppendLine($"<g transform='translate({left} 18)'><text x='5' y='16'>{name}</text>");
                string[] colors={"","#e05531","#ebb849","#385675"};
                for(int y=0;y<Height;y++)
                for(int x=0;x<Width;)
                {
                    int start=x;byte value=mask[x,y];
                    while(x<Width && mask[x,y]==value)x++;
                    if(value!=0)svg.AppendLine($"<path stroke='{colors[value]}' d='M{start} {y}h{x-start}'/>");
                }
                svg.AppendLine("<path stroke='#93a5b5' fill='none' stroke-width='.6' d='M0 310H295M110 33V405'/>");
                for(int i=0;i<anchors.Length;i++)
                {
                    var t=anchors[i];
                    Vector2 point=Project(t.position);
                    int ix=Mathf.RoundToInt(point.x),iy=Mathf.RoundToInt(point.y);
                    svg.AppendLine($"<g><title>{i+1}. {t.name}</title><circle cx='{ix}' cy='{iy}' r='2.3' fill='#fff' stroke='#17293d'/>");
                    void Axis(Vector3 direction,string color)
                    {
                        Vector2 v=Project(t.position+.04f*direction);
                        svg.AppendLine($"<path d='M{ix} {iy}L{Mathf.RoundToInt(v.x)} {Mathf.RoundToInt(v.y)}' stroke='{color}' stroke-width='1.3'/>");
                    }
                    Axis(t.right,"#e52e45");Axis(t.up,"#32ab65");Axis(t.forward,"#398cf6");
                    svg.AppendLine("</g>");
                }
                svg.AppendLine("</g>");
            }
        }

        [Test] public void NearMeshVersusNineteenProxies()
        {
            Build(WheelchairProfile.E50Preview());
            var model=rig.GetComponent<E50Model>();
            Assert.IsFalse(model.DistantWheels);
            Assert.AreEqual(0,rig.GetComponentsInChildren<Collider>().Length);
            var anchors=rig.drives.Concat(rig.rollers).Concat(rig.wrists).Concat(rig.hinges).Concat(rig.soles)
                .Concat(new[]{rig.seat,rig.pelvis,rig.eye,rig.controller,rig.grip,rig.handle.Find("Top")}).ToArray();
            var anchorsCsv=new StringBuilder("node,x_m,y_m,z_m,right_x,right_y,right_z,up_x,up_y,up_z,forward_x,forward_y,forward_z\n");
            string Vec(Vector3 v)=>Invariant($"{v.x:R},{v.y:R},{v.z:R}");
            foreach(var t in anchors)
                anchorsCsv.AppendLine($"{t.name},{Vec(t.position)},{Vec(t.right)},{Vec(t.up)},{Vec(t.forward)}");
            var projections=new[]{new Projection(0,1,"Front  X / Y"),new Projection(2,1,"Side  Z / Y"),new Projection(0,2,"Plan  X / Z")};
            var boxes=guard.Envelope.Select(t=>new Bounds(t.localPosition,t.localScale)).ToArray();
            var boxesCsv=new StringBuilder("part,min_x_m,min_y_m,min_z_m,max_x_m,max_y_m,max_z_m\n");
            for(int i=0;i<boxes.Length;i++)
            {
                foreach(var projection in projections)projection.Box(boxes[i]);
                boxesCsv.AppendLine($"{guard.Envelope[i].name},{Vec(boxes[i].min)},{Vec(boxes[i].max)}");
            }
            var parts=new SortedDictionary<string,List<Vector3>>();
            foreach(var filter in rig.GetComponentsInChildren<MeshFilter>())
            {
                var mesh=filter.sharedMesh;
                var vertices=mesh.vertices;
                for(int j=0;j<vertices.Length;j++)
                {
                    string group=filter.name;
                    if(group=="Frame")
                    {
                        if(j>=model.FrameCableStart)group="Cable";
                        for(int k=0;k<2;k++)
                        {
                            var range=model.FrameArmVertices[k];
                            if(j>=range.x && j<range.y)group=k==0?"Armrest_L":"Armrest_R";
                        }
                    }
                    if(!parts.TryGetValue(group,out var list)) parts.Add(group,list=new List<Vector3>());
                    vertices[j]=axle.InverseTransformPoint(filter.transform.TransformPoint(vertices[j]));
                    list.Add(vertices[j]);
                }
                var triangles=mesh.triangles;
                for(int j=0;j<triangles.Length;j+=3)
                    foreach(var projection in projections)
                        projection.Face(vertices[triangles[j]],vertices[triangles[j+1]],vertices[triangles[j+2]]);
            }
            var csv=new StringBuilder("part,vertices,outside_gt_0.01mm,max_gap_mm,peak_x_m,peak_y_m,peak_z_m,min_y_m,nearest_box\n");
            foreach(var part in parts)
            {
                float max=-1,low=float.MaxValue;int outside=0;int index=0;
                Vector3 peak=default;
                foreach(var v in part.Value)
                {
                    low=Mathf.Min(low,v.y);
                    float nearest=float.MaxValue;int id=0;
                    for(int j=0;j<boxes.Length;j++)
                    {
                        float gap=boxes[j].SqrDistance(v);
                        if(gap<nearest){ nearest=gap;id=j; }
                    }
                    if(nearest>1e-10f)outside++;
                    if(nearest>max){max=nearest;peak=v;index=id;}
                }
                csv.AppendLine(Invariant($"{part.Key},{part.Value.Count},{outside},{1000*Mathf.Sqrt(max):F4},{Vec(peak)},{low:R},{guard.Envelope[index].name}"));
            }
            Assert.IsTrue(parts.ContainsKey("Cable") && parts.ContainsKey("Armrest_L") && parts.ContainsKey("Armrest_R"));
            var svg=new StringBuilder("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 940 548' width='1504' height='877' font-family='sans-serif' font-size='12' fill='#17293d'>\n");
            svg.AppendLine("<rect width='940' height='548' fill='#f7fafc'/>");
            for(int i=0;i<3;i++)projections[i].Draw(svg,12+i*310,anchors);
            svg.AppendLine("<text x='17' y='459'>E50 preview   /   4 mm samples   /   axle origin   /   stationary   /   axes 40 mm</text>");
            svg.AppendLine("<text x='17' y='485' fill='#cc401a'>Mesh only</text><text x='125' y='485' fill='#966900'>Envelope only</text><text x='260' y='485' fill='#385675'>Both</text>");
            svg.AppendLine("<text x='390' y='485' fill='#e52e45'>X right</text><text x='475' y='485' fill='#149050'>Y up</text><text x='550' y='485' fill='#2270de'>Z forward</text>");
            svg.AppendLine("<text x='17' y='520'>Hover a node for its name. Coincident nodes share a projection. See anchors.csv and envelope.csv for 3D distances.</text></svg>");
            Write("anchors.csv",anchorsCsv); Write("boxes.csv",boxesCsv);
            Write("envelope.csv",csv); Write("envelope.svg",svg);
        }
    }
}
#endif
