#if UNITY_EDITOR
using UnityEngine;
using NUnit.Framework;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace Neuralife.Wheelchair.Tests
{
    public sealed class E50SweepTests
    {
        Transform world,axle;
        WheelchairProfile p;
        DockingTask task;
        ChairCollisionGuard guard;
        TrialRecorder log;
        string report;
        readonly List<string> rows=new List<string>();
        const float dt=.02f;
        static Vector3 V(float x,float y,float z)=>new Vector3(x,y,z);
        [SetUp]
        public void Begin()
        {
            world=new GameObject("Isolated collision fixture").transform;
            world.position=Vector3.up*75;
            axle=new GameObject("Axle").transform;
            axle.SetParent(world,false);
            p=WheelchairProfile.E50Preview();
            var root=System.Environment.GetEnvironmentVariable("NEURALIFE_CHAIR_REPORT");
            if(!string.IsNullOrEmpty(root))
            {
                report=Path.Combine(root,"Collision");
                Directory.CreateDirectory(report);
            }
            rows.Clear();
            rows.Add("case,body_m,opening_m,side_gap_m,step_m,distance_m,turn_rad,applied,moved_x_m,moved_z_m,yaw_deg,pairs,impact_from,impact_to,axis_gap_m,remaining_m,remaining_yaw_deg,initial_overlap");
        }

        void Chair(float width=.90f)
        {
            task=new DockingTask();
            guard=new ChairCollisionGuard();
            task.BindGeometry(axle,guard,p,width);
            Assert.AreEqual(19,guard.Envelope.Count);
            log=new TrialRecorder(Path.Combine(Application.temporaryCachePath,"E50-Sweep"),
                "Synthetic",p,width,dt,task.Target);
        }
        void Post(string label,Vector3 center,Vector3 size)
        {
            var t=GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            t.SetParent(world,false);
            t.name=label;t.localPosition=center;t.localScale=size;
            Physics.SyncTransforms();
        }
        void Door(float width)
        {
            Chair(width);
            foreach(int s in new[]{-1,1})
                Post("Jamb "+s,V(s*(.5f+width*.25f),1.05f,3),V(1-width*.5f,2.1f,.12f));
        }

        [TearDown]
        public void End()
        {
            log?.Dispose();
            Object.DestroyImmediate(world.gameObject);
            if(report!=null && rows.Count>1)
                File.WriteAllLines(Path.Combine(report,TestContext.CurrentContext.Test.MethodName+".csv"),rows);
        }
        float Sweep(string label,float d,float a=0,int scale=1,float coarse=0)
        {
            guard.ProjectDoor(axle,task.DoorWidth,out _,out float side);
            var step=coarse>0 ? coarse : p.sweepResolution/scale;
            var f=guard.Move(axle,d,a,step);
            var hit=guard.LastContact;
            string detail=hit==null ? ",,,,,," : System.FormattableString.Invariant(
                $"{string.Join("|",hit.pairs)},{hit.interval_start:R},{hit.interval_end:R},{hit.min_axis_gap_m:R},{hit.remaining_m:R},{hit.remaining_yaw_deg:R},{hit.start_overlap}");
            var v=axle.localPosition;
            rows.Add(System.FormattableString.Invariant(
                $"{label},{p.width:R},{task.DoorWidth:R},{side:R},{step:R},{d:R},{a:R},{f:R},{v.x:R},{v.z:R},{axle.eulerAngles.y:R},{detail}"));
            return f;
        }

        void Observe(bool park=true,float speed=0,float omega=0,bool valid=true,float seconds=dt)
        {
            task.Observe(axle,new DriveSample {Valid=valid,Park=park},!park,speed,omega,
                guard.Hit,seconds,log);
        }

        [Test]
        public void DoorMatrix()
        {
            foreach(float width in new[]{.60f,.62f,.64f,.66f,.80f,.90f,1.10f})
                CheckDoor(width);
            p.width=.70f;
            p.track=.61f;
            foreach(float offset in new[]{-.02f,0,.02f}) CheckDoor(p.width+offset);

            void CheckDoor(float width)
            {
                Door(width);
                foreach(int direction in new[]{1,-1})
                {
                    axle.localPosition=Vector3.forward*(direction>0 ? 2.2f : 3.8f);
                    float applied=Sweep(direction>0?"forward":"reverse",1.6f*direction);
                    Assert.AreEqual(width>p.width,applied==1,$"width={width} dir={direction}");
                    if(width==p.width)
                    {
                        Assert.That(guard.LastContact.pairs.Count(s=>s.StartsWith("Drive wheel")),Is.EqualTo(2));
                        if(direction==1 && p.width==.64f) Capture("critical-width");
                    }
                }
                log.Dispose(); log=null;
                for(int j=world.childCount-1;j>=0;j--)
                    if(world.GetChild(j)!=axle) Object.DestroyImmediate(world.GetChild(j).gameObject);
                for(int j=axle.childCount-1;j>=0;j--)
                    Object.DestroyImmediate(axle.GetChild(j).gameObject);
            }
        }

        [Test]
        public void HalfCrossingAndReversal()
        {
            Door(.8f);
            axle.localPosition=Vector3.forward*2.3f;
            Assert.AreEqual(1,Sweep("half",.7f));Observe(false);
            Assert.IsFalse(task.PassedDoor);
            Assert.AreEqual(1,Sweep("return",-.7f));Observe(false);
            Assert.IsFalse(task.PassedDoor);
            axle.localRotation=Quaternion.Euler(0,18,0);
            Assert.Less(Sweep("oblique",1.2f),1);
        }

        [Test]
        public void CombinedTurnConvergence()
        {
            Door(.8f);
            foreach(int scale in new[]{1,2,4,16})
            {
                axle.localPosition=Vector3.forward*1.9f;
                axle.localRotation=Quaternion.identity;
                Assert.Less(Sweep("turn-through",2,1.2f,scale),1);
                Assert.IsTrue(guard.LastContact.gap_valid);
                Assert.LessOrEqual(guard.LastContact.min_axis_gap_m,p.sweepResolution/scale+.0001f);
            }
        }

        [Test]
        public void FinePostAndFastCorner()
        {
            Chair();
            Post("Thin",V(.47f,.11f,.47f),V(.002f,.04f,.002f));
            Assert.AreEqual(1,Sweep("start",0));
            axle.localRotation=Quaternion.Euler(0,90,0);
            Assert.AreEqual(1,Sweep("end",0));
            axle.localRotation=Quaternion.identity;
            // A single rotation interval with both endpoints clear.
            Assert.AreEqual(0,Sweep("coarse-turn",0,Mathf.PI*.5f,1,4));
            Assert.Greater(guard.LastContact.interval_start,0);
            Assert.Less(guard.LastContact.interval_end,1);
            foreach(int scale in new[]{1,2,4,16})
            {
                axle.localRotation=Quaternion.identity;
                Assert.Less(Sweep("thin-post",0,Mathf.PI*.5f,scale),1);
                StringAssert.StartsWith("Footplate",guard.Hit);
            }
            Capture("fast-turn");
        }

        [Test]
        public void NarrowCorner()
        {
            Chair();
            Post("inner-wall",V(.50f,.115f,.472f),V(.022f,.05f,.096f));
            Post("cross-wall",V(.459f,.115f,.517f),V(.102f,.05f,.020f));
            Assert.AreEqual(1,Sweep("approach",0));
            Assert.Less(Sweep("turn",0,Mathf.PI/2),1);
            Assert.AreEqual(1,Sweep("back-out",0,-.1f));
        }

        [Test]
        public void InitialOverlapAndStationaryContact()
        {
            Chair();
            var foot=p.soleRight;
            Post("Table leg",V(foot.x,.11f,foot.z),V(.018f,.055f,.018f));
            Assert.AreEqual(0,Sweep("already-overlapping",.1f));
            Assert.IsTrue(guard.LastContact.start_overlap);
            Assert.Less(guard.LastContact.min_axis_gap_m,0);
            Assert.AreEqual(0,Sweep("stationary-overlap",0));
        }

        [Test]
        public void TiedContactsPersistAfterStop()
        {
            Chair();
            Post("Late",V(.11f,.11f,.81f),V(.01f,.05f,.01f));
            foreach(int s in new[]{1,-1}) Post("Pin "+s,V(.11f*s,.11f,.784f),V(.01f,.05f,.01f));
            Post("Twin",V(.16f,.11f,.784f),V(.01f,.05f,.01f));
            Assert.AreEqual(1,Sweep("approach",.1f)); Observe(false);
            Assert.Less(Sweep("impact",.2f,0,1,1),1);Observe(false);
            var first=task.FirstContact;
            Assert.AreEqual(3,first.pairs.Length);
            Assert.IsFalse(first.pairs.Any(x=>x.EndsWith("/Late")));
            Assert.AreEqual(20000,first.tick_us);
            Assert.AreEqual(1,Sweep("released",0));Observe();
            Assert.IsNull(guard.LastContact);
            Assert.AreSame(first,task.FirstContact);
            Assert.IsFalse(task.TableClear);
            string path=Path.Combine(log.Folder,"first_contact.json");
            Assert.IsTrue(File.Exists(path));
            if(report!=null) File.Copy(path,Path.Combine(report,"first_contact.json"),true);
        }

        [Test]
        public void DockBoundaries()
        {
            Chair();
            rows[0]="gate,dx_m,requested_heading_deg,distance_m,heading_deg,speed_mps,omega_radps,expected,docked";
            void Target(float dx,float yaw)
            {
                axle.localPosition=V(task.Target.x+dx,0,task.Target.y);
                axle.localRotation=Quaternion.Euler(0,90+yaw,0);
            }
            void Verify(string key,float dx,float yaw,float speed,float angular,bool allowed)
            {
                Target(dx,yaw);
                Observe(valid:false);
                for(int i=0;i<25;i++) Observe(true,speed,angular);
                rows.Add(System.FormattableString.Invariant(
                    $"{key},{dx:R},{yaw:R},{task.Distance:R},{task.HeadingError:R},{speed:R},{angular:R},{allowed},{task.Docked}"));
                Assert.AreEqual(allowed,task.Docked,key+" "+task.Distance+" "+task.HeadingError);
            }
            foreach(int s in new[]{1,-1})
            {
                foreach(float k in new[]{.999f,1f,1.001f})
                {
                    Verify("distance",s*.1f*k,0,0,0,k<=1);
                    Verify("heading",0,s*10*k,0,0,k<=1);
                    Verify("speed",0,0,s*.02f*k,0,k<1);
                    Verify("yaw-rate",0,0,0,s*2*Mathf.Deg2Rad*k,k<1);
                }
            }
            Target(0,0); Observe(valid:false);
            for(int i=0;i<24;i++)Observe();
            Assert.IsFalse(task.Docked);
            Observe(omega:2*Mathf.Deg2Rad);
            for(int i=0;i<24;i++)Observe();
            Assert.IsFalse(task.Docked);
            Observe(); Assert.IsTrue(task.Docked);
            Observe(false); Assert.IsFalse(task.Docked);
            Observe(seconds:.4999995f); Assert.IsFalse(task.Docked);
            Observe(seconds:.000001f); Assert.IsTrue(task.Docked);
            Observe(valid:false); Observe(seconds:.5f);Assert.IsTrue(task.Docked);
        }

        [Test]
        public void SingleFrameBreaks()
        {
            Chair();
            rows[0]="invalid_gate,passed_door,table_clear,parked,input_valid,distance_m,heading_deg,docked,docked_after_24_valid,docked_after_25_valid";
            foreach(string gate in new[]{"distance","heading","speed","yaw-rate","park","input","trailing","blocked"})
            {
                void Center()
                {
                    axle.localPosition=V(task.Target.x,0,task.Target.y);
                    axle.localRotation=Quaternion.Euler(0,90,0);
                }
                Center();Observe(valid:false);
                for(int i=0;i<24;i++) Observe();
                Assert.IsFalse(task.Docked,gate);
                if(gate=="distance")axle.localPosition+=Vector3.right*.1001f;
                if(gate=="heading")axle.localRotation=Quaternion.Euler(0,100.01f,0);
                if(gate=="trailing")axle.localPosition=Vector3.forward*3.06f;
                if(gate=="blocked")
                {
                    // Inject a one-tick contact in zone, then clear it by a
                    // 10 mm retreat. Standing still must not release a block.
                    axle.localPosition+=Vector3.right*.01f;
                    task.Observe(axle,new DriveSample{Valid=true,Park=true},false,0,0,"Footplate 1/Pin",dt,log);
                }
                else Observe(gate!="park",gate=="speed"?.02f:0,gate=="yaw-rate"?2*Mathf.Deg2Rad:0,gate!="input");
                string detail=System.FormattableString.Invariant(
                    $"{gate},{task.PassedDoor},{task.TableClear},{task.Parked},{task.InputValid},{task.Distance:R},{task.HeadingError:R},{task.Docked}");
                if(gate=="trailing")Assert.IsFalse(task.PassedDoor);
                if(gate=="blocked")Assert.IsFalse(task.TableClear);
                Assert.IsFalse(task.Docked,gate);
                Center();
                for(int i=0;i<24;i++) Observe();
                bool early=task.Docked;
                Observe();
                rows.Add($"{detail},{early},{task.Docked}");
                Assert.IsFalse(early,gate);
                Assert.IsTrue(task.Docked,gate);
            }
        }

        void Capture(string name)
        {
            if(report==null || SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null)return;
            var model=E50Model.Build(axle,p);
            var go=new GameObject("Audit");
            var cam=go.AddComponent<Camera>();
            cam.enabled=false;
            cam.orthographic=true; cam.orthographicSize=.92f;
            cam.clearFlags=CameraClearFlags.SolidColor;
            cam.backgroundColor=new Color(.76f,.78f,.80f);
            cam.nearClipPlane=.03f;cam.farClipPlane=6;
            cam.transform.SetPositionAndRotation(axle.position+V(0,3,.23f),Quaternion.Euler(90,0,0));
            var old=RenderTexture.active;
            var rt=RenderTexture.GetTemporary(1024,1024,24);
            var pixels=new Texture2D(1024,1024,TextureFormat.RGB24,false);
            var ink=new Material(Shader.Find("Hidden/Internal-Colored"));
            try
            {
                cam.targetTexture=rt;
                cam.Render();
                RenderTexture.active=rt;
                ink.SetInt("_ZTest",(int)UnityEngine.Rendering.CompareFunction.Always);
                ink.SetInt("_ZWrite",0);
                GL.PushMatrix(); GL.LoadOrtho();ink.SetPass(0);GL.Begin(GL.LINES);
                foreach(var t in guard.Envelope)
                {
                    bool hit=guard.LastContact.pairs.Any(x=>x.StartsWith(t.name+"/",System.StringComparison.Ordinal));
                    GL.Color(hit?Color.red:new Color(.14f,.82f,.71f));
                    Vector3 Point(int k)
                    {
                        var q=cam.WorldToViewportPoint(t.TransformPoint(V(k==0||k==3?-.5f:.5f,0,k<2?-.5f:.5f)));
                        return V(q.x,q.y,0);
                    }
                    for(int i=0;i<4;i++){GL.Vertex(Point(i));GL.Vertex(Point((i+1)%4));}
                }
                GL.End();GL.PopMatrix();
                pixels.ReadPixels(new Rect(0,0,1024,1024),0,0);
                pixels.Apply();
                File.WriteAllBytes(Path.Combine(report,name+".png"),pixels.EncodeToPNG());
            }
            finally
            {
                cam.targetTexture=null;RenderTexture.active=old;RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(ink);Object.DestroyImmediate(pixels);
                Object.DestroyImmediate(go);Object.DestroyImmediate(model.gameObject);
            }
        }
    }
}
#endif
