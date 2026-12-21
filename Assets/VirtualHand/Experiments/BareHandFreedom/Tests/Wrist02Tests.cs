using System.Collections;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.XR.Hands;

namespace Neuralife.VirtualHand.Tests
{
    public class Wrist02Tests
    {
        static readonly string[] Cases={"neutral","fist","flex","extend","radial","ulnar","pronate","supinate","cup","rapidA","rapidB","straight","cross","headTurn"};
        static BareHandJointFrame Frame(int i,bool left,Pose head)
        {
            var frame=new BareHandJointFrame();
            frame.BeginFrame((i+15)/90.0);
            float s=left?-1:1;
            var q=Quaternion.Euler(i==2?35:i==3?-35:0,i==4?-20*s:i==5?20*s:0,
                s*(i==6?65:i==7?-65:i==9?80:i==10?-80:0));
            var wrist=head.position+new Vector3(s*(i==12?-.12f:.17f),-.33f,i==11?.52f:.30f);
            void Put(int n,Vector3 mm)=>frame.SetJoint(XRHandJointIDUtility.FromIndex(n),
                new Pose(wrist+q*(mm*.001f),q));
            Put(0,Vector3.zero);
            Put(1,Vector3.forward*42);
            for(int j=0;j<4;j++) Put(2+j,new Vector3(s*(-29-j*11),-7-j*3,20+19*j));
            for(int f=0;f<4;f++)
            {
                Vector3 p=new Vector3(s*(-23+22*f),0,82);
                Put(6+5*f,p-Vector3.forward*52);
                Put(7+5*f,p);
                for(int j=1;j<=3;j++)
                {
                    p+=Quaternion.Euler(j*(i==1?68:i==8?38:0),0,0)*Vector3.forward*(f==3?19:24);
                    Put(7+5*f+j,p);
                }
            }
            return frame;
        }

        static Vector3[] Skin(SkinnedMeshRenderer r)
        {
            var m=new Mesh();
            r.BakeMesh(m,true);
            var v=m.vertices.Select(r.transform.TransformPoint).ToArray();
            Object.Destroy(m);
            return v;
        }

        static void CompareViews(SkinnedMeshRenderer skin,Transform w,Transform e,string mode,int trial,bool left)
        {
            var dir=System.Environment.GetEnvironmentVariable("NL_RUN");
            if(string.IsNullOrEmpty(dir) || (trial>=2 && trial<=5) || trial==9 || trial==10)return;
            Directory.CreateDirectory(dir);
            var go=new GameObject("W02 fixed comparison");
            var cam=go.AddComponent<Camera>();
            cam.enabled=false;cam.orthographic=true;cam.orthographicSize=.149f;
            cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=new Color(.17f,.21f,.25f);
            var toward=new Vector3(left?-.6f:.6f,-1,.55f).normalized;
            go.transform.SetPositionAndRotation(w.position-toward*.5f, Quaternion.LookRotation(toward));
            cam.nearClipPlane=.02f;
            var prev=RenderTexture.active;
            var rt=RenderTexture.GetTemporary(480,480,24);
            var pic=new Texture2D(480,480,TextureFormat.RGB24,false);
            var mesh=skin.sharedMesh;
            var save=mesh.vertices;
            var normals=mesh.normals;
            var bounds=mesh.bounds;
            try{
                cam.targetTexture=rt;
                void Snap(string kind){
                    // Bake each variant afresh; the renderer can cache a pose within the same editor frame.
                    var proxy=new GameObject("W02 frame");
                    var baked=new Mesh();
                    try{
                        proxy.transform.SetParent(skin.transform,false);
                        skin.BakeMesh(baked,true);
                        proxy.AddComponent<MeshFilter>().sharedMesh=baked;
                        proxy.AddComponent<MeshRenderer>().sharedMaterials=skin.sharedMaterials;
                        skin.forceRenderingOff=true;
                        cam.Render();
                    }finally{
                        skin.forceRenderingOff=false;
                        proxy.SetActive(false);Object.Destroy(proxy);Object.Destroy(baked);
                    }
                    RenderTexture.active=rt;
                    pic.ReadPixels(new Rect(0,0,480,480),0,0);
                    pic.Apply();
                    File.WriteAllBytes(Path.Combine(dir,$"{Cases[trial]}_{(left?"L":"R")}_{kind}.png"),pic.EncodeToPNG());
                }
                Snap(mode);
                if(mode=="full"){
                    LegacyForComparison(mesh,e,w);
                    var upper=GameObject.Find(left?"Left upper arm skin":"Right upper arm skin").GetComponent<SkinnedMeshRenderer>();
                    bool invisible=upper.forceRenderingOff;
                    try{upper.forceRenderingOff=true;Snap("legacy");}
                    finally{upper.forceRenderingOff=invisible;}
                }
            }finally{
                mesh.vertices=save;mesh.normals=normals;mesh.bounds=bounds;
                cam.targetTexture=null;RenderTexture.active=prev;
                RenderTexture.ReleaseTemporary(rt);
                Object.Destroy(pic);Object.Destroy(go);
            }
        }

        // Frozen a9814bb9 comparison only. Never invoked by runtime code.
        static void LegacyForComparison(Mesh mesh,Transform _elbow,Transform _wrist)
        {
                var vertices = mesh.vertices;
                var tags = mesh.uv3;
                var fromBone = mesh.bindposes[0].inverse;
                var wrist = fromBone.MultiplyPoint3x4(_elbow.InverseTransformPoint(_wrist.position));
                var axis = (fromBone.MultiplyPoint3x4(Vector3.zero) - wrist).normalized;
                float end = 0;
                for (int i=0; i<vertices.Length; i++)
                    end = Mathf.Max(end, Vector3.Dot(vertices[i]-wrist,axis));
                for (int i=0; i<vertices.Length; i++)
                {
                    var delta = vertices[i]-wrist;
                    float depth = Vector3.Dot(delta,axis);
                    if (depth<=.012f) continue;
                    float t = tags[i]==Vector2.right ? 1 : Mathf.InverseLerp(.04f,end,depth);
                    float round = Mathf.Clamp01((t-.65f)/.35f)*Mathf.PI*.5f;
                    float length = Mathf.Min(depth,.04f) + .022f*Mathf.Min(1,t/.65f) + .009f*Mathf.Sin(round);
                    // Avoid squeezing the thicker mid-forearm silhouette into the short wrist.
                    float radial=1f-.21f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.012f,.06f,depth));
                    vertices[i] = wrist + axis*length + (delta-axis*depth)*(radial*Mathf.Cos(round));
                }
                var normals = mesh.normals;
                mesh.vertices = vertices;
                mesh.RecalculateNormals();
                var rounded = mesh.normals;
                for (int i=0; i<vertices.Length; i++)
                    if (Vector3.Dot(vertices[i]-wrist,axis)<=.012f) rounded[i]=normals[i];
                mesh.normals = rounded;
        }
        [Test] public void SectionNeedsTwoVerifiedMeasurements()
        {
            var s=new WristCalibration.Side();
            var m=new Mesh();
            try{
                m.vertices=new[]{new Vector3(-.025f,-.02f,.038f),new Vector3(.025f,-.02f,.038f),
                    new Vector3(.025f,.02f,.042f),new Vector3(-.025f,.02f,.042f)};
                var front=m.vertices;
                m.vertices=front.Concat(front.Select(p=>new Vector3(p.x,p.y,.08f-p.z))).ToArray();
                m.triangles=new[]{0,1,5,5,4,0, 2,3,7,7,6,2, 1,2,6,6,5,1, 3,0,4,4,7,3};
                m.uv3=new Vector2[8];m.RecalculateNormals();
                bool Apply()=>WristEnd.Fit(m,Vector3.zero,Vector3.forward,Vector3.right,s);
                s.wristWidth=new WristCalibration.Size{origin=WristCalibration.Origin.Measured,mm=45,quality=1};
                Assert.False(Apply());s.confirm40mm=true;Assert.False(Apply());
                s.wristThickness=new WristCalibration.Size{origin=WristCalibration.Origin.Estimated,mm=70,quality=1};
                Assert.False(Apply());
                s.wristThickness.origin=WristCalibration.Origin.Measured;
                Assert.True(Apply());
                Assert.AreEqual(.045f,m.bounds.size.x,.00001f);
                Assert.AreEqual(.0448f,m.bounds.size.y,.00001f);
                var fitted=m.vertices;
                Assert.True(Apply()); CollectionAssert.AreEqual(fitted,m.vertices);
                s.wristWidth.mm=15; s.wristThickness.mm=10;
                Assert.True(Apply());
                Assert.AreEqual(.044f,m.bounds.size.x,.00001f);
                Assert.AreEqual(.0352f,m.bounds.size.y,.00001f);
                s.wristWidth.origin=WristCalibration.Origin.Preset;
                Assert.False(Apply());
                s.wristWidth.origin=WristCalibration.Origin.Measured;
                s.wristThickness.quality=float.NaN;
                Assert.False(Apply());
            }finally{Object.DestroyImmediate(m);}
        }

        static void Measure(TextWriter log,int i,string mode,bool left,BareHandDualArmRig rig)
        {
            var body=rig.GetComponent<FullBodyPoseController>();
            var twist=rig.GetComponentInChildren<UpperLimbForearmSkinTwist>();
            var r=left?twist.leftForearmSkin:twist.rightForearmSkin;
            Assert.AreNotSame(twist.leftForearmSkin.sharedMesh,twist.rightForearmSkin.sharedMesh);
            var w=left?body.leftWrist:body.rightWrist;
            var e=left?body.leftElbow:body.rightElbow;
            var palm=rig.VisiblePalm(left);
            Assert.IsTrue(palm);
            var bones=w.GetComponentsInChildren<Transform>();
            Vector3 Joint(XRHandJointID j)=>BareHandSkin.FindBone(bones,j).position;
            var across=Joint(XRHandJointID.LittleProximal)-Joint(XRHandJointID.IndexProximal);
            var z=(e.position-w.position).normalized;
            var y=Vector3.Cross(z,across).normalized;
            var x=Vector3.Cross(y,z);
            var mesh=r.sharedMesh;
            if(mode=="full" || mode=="fixed")CompareViews(r,w,e,mode,i,left);
            var v=Skin(r);
            var all=Skin(palm);
            var hand=palm.sharedMesh.triangles.Distinct().Select(n=>all[n]).ToArray();
            var tags=mesh.uv3;
            if(i==0 && left && mode!="fixed")
            {
                var source=mesh.vertices;
                var from=mesh.bindposes[0].inverse;
                var origin=from.MultiplyPoint3x4(e.InverseTransformPoint(w.position));
                var axis=(from.MultiplyPoint3x4(Vector3.zero)-origin).normalized;
                using(var output=new StreamWriter("Library/geometry-"+mode+".csv"))
                {
                    output.WriteLine("index,tag,depth,radius,nearestPalm,dx,dy,dz");
                    for(int j=0;j<v.Length;j++)
                    {
                        var a=source[j]-origin;
                        var p=(v[j]-w.position)*1000;
                        output.WriteLine(System.FormattableString.Invariant($"{j},{(tags[j]==Vector2.up?"up":tags[j]==Vector2.right?"right":"other")},{Vector3.Dot(a,axis)*1000},{Vector3.ProjectOnPlane(a,axis).magnitude*1000},{(tags[j]==Vector2.up?hand.Min(h=>Vector3.Distance(h,v[j]))*1000:-1)},{Vector3.Dot(p,x)},{Vector3.Dot(p,y)},{Vector3.Dot(p,z)}"));
                    }
                }
                File.WriteAllLines("Library/faces-"+mode+".txt",mesh.triangles.Select(n=>n.ToString()));
            }
            float gap=0;
            for(int k=0;k<v.Length;k++)
            {
                if(tags[k]==Vector2.up) gap=Mathf.Max(gap,hand.Min(p=>Vector3.Distance(p,v[k]))*1000);
                Vector3 a=(v[k]-w.position)*1000;
                v[k]=new Vector3(Vector3.Dot(x,a),Vector3.Dot(y,a),Vector3.Dot(z,a));
            }
            var t=mesh.triangles;
            int invalid=mesh.boneWeights.Count(b=>Mathf.Abs(b.weight0+b.weight1+b.weight2+b.weight3-1)>.001f);
            int normals=mesh.normals.Count(n=>!(n.sqrMagnitude>.9f && n.sqrMagnitude<1.1f));
            int degenerate=0;
            for(int j=0;j<t.Length;j+=3)
                if(Vector3.Cross(v[t[j+1]]-v[t[j]],v[t[j+2]]-v[t[j]]).magnitude<.0001f) degenerate++;
            Assert.Zero(invalid);
            Assert.Zero(normals);
            Assert.Zero(degenerate);
            Assert.Less(gap,1);
            foreach(int depth in new[]{0,10,20,40,55,65})
            {
                Bounds b=new Bounds();
                int count=0;
                for(int j=0;j<t.Length;j+=3)
                for(int k=0;k<3;k++)
                {
                    Vector3 a=v[t[j+k]],c=v[t[j+(k+1)%3]];
                    if((a.z<depth)==(c.z<depth)) continue;
                    var hit=Vector3.Lerp(a,c,(depth-a.z)/(c.z-a.z));
                    if(count++==0)b.center=hit;
                    else b.Encapsulate(hit);
                }
                string P(Vector3 p)=>System.FormattableString.Invariant($"{p.x*1000:F5},{p.y*1000:F5},{p.z*1000:F5}");
                var size=count==0?",":System.FormattableString.Invariant($"{b.size.x:F4},{b.size.y:F4}");
                log.WriteLine(System.FormattableString.Invariant($"W02,{Cases[i]},Editor-{Application.unityVersion},simulated,estimated,none,synthetic90Hz,{i},{(i+15)/90.0:F6},mm,{mode},{(left?"L":"R")},{depth},{size},{count},{gap:F5},{invalid},{normals},{degenerate},{P(w.position)},{P(Joint(XRHandJointID.Palm))},{P(Joint(XRHandJointID.IndexTip))},{P(e.position)},{r.transform.lossyScale.x},{r.transform.lossyScale.y},{r.transform.lossyScale.z},{r.sharedMaterial.shader.name}"));
            }
        }

        static WristCalibration.Size Input(float mm)=>new WristCalibration.Size
            {mm=mm,origin=WristCalibration.Origin.Preset,quality=1};

        sealed class TestSensor : IWristSegmentSource
        {
            public bool TrySample(WristSegment s,double now,out Quaternion q,out Quaternion offset,out double time)
            {
                q=Quaternion.Euler(0,40,0);
                offset=Quaternion.Euler(0,-10,0);
                time=s==WristSegment.Torso?now:now-.1;
                return true;
            }
        }

        [Test]
        public void SensorClockAndOffset()
        {
            var sample=new SegmentSample();
            sample.Read(new TestSensor(),0,42);
            Assert.True(sample.synchronized);
            Assert.AreEqual(30,(sample.sensor*sample.boneInSensor).eulerAngles.y,.001f);
            sample.Read(new TestSensor(),1,42);
            Assert.True(sample.present);
            Assert.False(sample.synchronized);
            sample.Read(null,2,43);
            Assert.False(sample.present);
        }

        [Test]
        public void RejectInvalidKeepLastGood()
        {
            var c=new WristCalibration();
            var path=Path.GetTempFileName();
            try
            {
                c.left.wristWidth=Input(55);
                c.right.fingers[1]=Input(80);
                c.Save(path);
                c.left.forearm=Input(float.NaN);
                Assert.Throws<System.ArgumentException>(()=>c.Save(path));
                var read=WristCalibration.Load(path);
                Assert.AreEqual(55,read.left.wristWidth.mm);
                Assert.AreEqual(80,read.right.fingers[1].mm);
                Assert.AreEqual(0,read.right.wristWidth.mm);
                read.version=2;
                Assert.False(read.Valid());
            }
            finally {File.Delete(path);}
        }

        [UnityTest]
        public IEnumerator Asymmetric()
        {
            yield return new EnterPlayMode();
            yield return AsymmetricInPlay();
            yield return new ExitPlayMode();
        }

        static IEnumerator AsymmetricInPlay()
        {
            var c=new WristCalibration{lockTorsoYaw=true,shoulderWidth=Input(380)};
            c.left.forearm=Input(235); c.right.forearm=Input(270);
            c.left.upperArm=Input(300); c.right.upperArm=Input(310);
            c.left.palmWidth=Input(68); c.right.palmWidth=Input(72);
            void Configure(Scene scene,LoadSceneMode mode)
            {
                SceneManager.sceneLoaded-=Configure;
                Object.FindObjectOfType<BareHandDualArmRig>().ConfirmDimensions(c,false);
            }
            SceneManager.sceneLoaded+=Configure;
            EditorSceneManager.LoadSceneInPlayMode(
                "Assets/VirtualHand/Experiments/BareHandFreedom/BareHandContactCheck.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            var rig=Object.FindObjectOfType<BareHandContactCheck>().lab.dualArms;
            var body=rig.GetComponent<FullBodyPoseController>();

            c.left.forearm=Input(200);
            var h=new Pose(new Vector3(0,1.4f,0),Quaternion.identity);
            for(int i=-12;i<14;i++)
            {
                var pose=h;
                if(i==13)pose.rotation=Quaternion.Euler(0,65,0);
                rig.Apply(Frame(i,true,h),Frame(i,false,h),pose);
                Assert.Less(Quaternion.Angle(rig.transform.localRotation,Quaternion.identity),.01f);
                Assert.AreEqual(.38f,Vector3.Distance(body.leftUpperArm.position,body.rightUpperArm.position),.0001f);
                Assert.AreEqual(.235f,Vector3.Distance(body.leftWrist.position,body.leftElbow.position),.0001f);
                Assert.AreEqual(.270f,Vector3.Distance(body.rightWrist.position,body.rightElbow.position),.0001f);
                Assert.AreEqual(.300f,Vector3.Distance(body.leftUpperArm.position,body.leftElbow.position),.0001f);
                Assert.AreEqual(.310f,Vector3.Distance(body.rightUpperArm.position,body.rightElbow.position),.0001f);
            }
            foreach(var bend in rig.GetComponentsInChildren<UpperLimbWristSkinBend>()) bend.SendMessage("LateUpdate");
            foreach(bool left in new[]{true,false}) Measure(TextWriter.Null,13,"personal",left,rig);
            Assert.AreEqual(.066f,rig.DisplayWidth(true),.0001f);
            Assert.AreEqual(.066f,rig.DisplayWidth(false),.0001f);
            rig.Apply(new BareHandJointFrame(),Frame(1,false,h),h);
            Assert.IsFalse(rig.VisiblePalm(true));
            Assert.IsTrue(rig.VisiblePalm(false));
            Assert.AreEqual(235,rig.Dimensions.left.forearm.mm);
            Assert.Throws<System.InvalidOperationException>(()=>rig.ConfirmDimensions(c,false));
            rig.Apply(Frame(2,true,h),Frame(2,false,h),h);
            Assert.IsTrue(rig.VisiblePalm(true));
        }

        [UnityTest]
        public IEnumerator PairedSkin()
        {
            yield return new EnterPlayMode();
            using(var log=new StreamWriter("Library/Wrist02.csv"))
            {
                log.AutoFlush=true;
                log.WriteLine("session,trial,deviceBuild,source,nature,assist,clock,seq,timeS,unit,mode,side,depth,width,thick,hits,seam,invalidWeights,badNormals,collapsed,wx,wy,wz,px,py,pz,tx,ty,tz,ex,ey,ez,sx,sy,sz,shader");
                for(int pass=0;pass<2;pass++)
                {
                    void Configure(Scene scene,LoadSceneMode mode)
                    {
                        SceneManager.sceneLoaded-=Configure;
                        Object.FindObjectOfType<BareHandDualArmRig>().ConfirmDimensions(new WristCalibration(),false);
                    }
                    SceneManager.sceneLoaded+=Configure;
                    EditorSceneManager.LoadSceneInPlayMode(
                        "Assets/VirtualHand/Experiments/BareHandFreedom/BareHandContactCheck.unity",
                        new LoadSceneParameters(LoadSceneMode.Single));
                    yield return null;
                    var check=Object.FindObjectOfType<BareHandContactCheck>();
                    var rig=check.lab.dualArms;

                    var head=new Pose(new Vector3(0,1.4f,0),Quaternion.identity);
                    if(pass==1)rig.ShowShortWrists();
                    for(int i=-12;i<Cases.Length;i++)
                    {
                        var pose=head;
                        if(i==13)pose.rotation=Quaternion.Euler(0,45,0);
                        rig.Apply(Frame(i,true,head),Frame(i,false,head),pose);
                        if(i<0)continue;
                        foreach(var bend in rig.GetComponentsInChildren<UpperLimbWristSkinBend>())
                            bend.SendMessage("LateUpdate");
                        foreach(bool left in new[]{true,false})
                            Measure(log,i,pass==0?"full":"short",left,rig);
                        if(pass==0)
                        {
                            rig.ShowShortWrists();
                            foreach(bool left in new[]{true,false}) Measure(log,i,"fixed",left,rig);
                            rig.SetShortWrists(false);
                        }
                    }
                    if(pass==0)
                    {
                        var arm=rig.GetComponentInChildren<UpperLimbForearmSkinTwist>().leftForearmSkin;
                        var saved=arm.sharedMesh.vertices;
                        var weights=arm.sharedMesh.boneWeights;
                        rig.ShowShortWrists();
                        rig.ShowShortWrists();
                        rig.SetShortWrists(false);
                        CollectionAssert.AreEqual(saved,arm.sharedMesh.vertices);
                        rig.ShowShortWrists();
                        CollectionAssert.AreEqual(weights,arm.sharedMesh.boneWeights);

                    }
                }
            }
            yield return new ExitPlayMode();
        }
    }
}
